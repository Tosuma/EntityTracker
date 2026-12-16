using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using EntityTracker.Application.Diagnostics;
using EntityTracker.Application.GitSync;
using EntityTracker.Application.Snapshots;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace EntityTracker.Infrastructure.GitSync;

/// <summary>Runs the fixed Git operations needed for a user-managed Project checkout.</summary>
public sealed class SystemGitTransport : ILocalGitTransport
{
    // Room for the file list of a snapshot with MaxSnapshotFiles files.
    private const int MaxOutput = 64 * 1024 * 1024;
    internal const int MaxSnapshotFiles = 100_000;
    private const int MaxSnapshotFileBytes = 8 * 1024 * 1024;
    private const long MaxSnapshotBytes = 512L * 1024 * 1024;
    private static readonly StringComparison PathComparison = OperatingSystem.IsWindows()
        ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

    /// <summary>Commands that change the repository or reach the remote; the rest only read.</summary>
    private static readonly HashSet<string> NotableVerbs = new(StringComparer.Ordinal)
    {
        "fetch", "push", "commit", "merge", "add", "write-tree", "commit-tree", "update-ref"
    };

    /// <summary>
    /// Commands that write the repository. They run to their end even when the sync is cancelled or their
    /// time limit passes: killing one part-way leaves <c>index.lock</c> and a half-staged checkout.
    /// </summary>
    private static readonly HashSet<string> RunToEndVerbs = new(StringComparer.Ordinal)
    {
        "add", "commit", "write-tree", "commit-tree", "update-ref", "merge", "restore"
    };

    private static readonly string[] RestoreSnapshotArgs =
        ["restore", "--source=HEAD", "--staged", "--worktree", "--", ".entitytracker"];

    /// <summary>
    /// A Git lock file this old belongs to no running Git command: every command EntityTracker runs has a
    /// shorter time limit, and other Git tools hold a lock only for a moment.
    /// </summary>
    internal static readonly TimeSpan StaleLockAge = TimeSpan.FromMinutes(10);

    /// <summary>How long a sync waits for a recent lock file to go away before it reports it.</summary>
    private static readonly TimeSpan RecentLockWait = TimeSpan.FromSeconds(3);

    /// <summary>
    /// The time limits count only time the computer is awake: the watchdog adds at most
    /// <see cref="MaxWatchdogStep"/> per check, so a computer that sleeps mid-command doesn't kill it on wake.
    /// </summary>
    private static readonly TimeSpan WatchdogTick = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan MaxWatchdogStep = TimeSpan.FromSeconds(5);

    private const int MaxLoggedErrorChars = 4096;
    private const int MaxLoggedDirtyPaths = 5;

    private readonly ILogger<SystemGitTransport> _logger;
    private readonly string _recoveryDirectory;
    private readonly TimeProvider _clock;

    /// <summary>
    /// The snapshot files read so far, by Git object ID, for each repository that is locked. An object ID
    /// names its content, so a file is read once per sync, however many commits and checks it is in.
    /// </summary>
    private readonly ConcurrentDictionary<string, ConcurrentDictionary<string, byte[]>> _readBlobs = new(StringComparer.Ordinal);

    /// <summary>
    /// Every Git command is logged: commands that change the repository or reach the remote at
    /// Information, read-only ones at Debug, and every failure at Error with Git's own message, with
    /// any credentials removed (<see cref="LogRedaction"/>). Snapshot files that
    /// <see cref="RepairInterruptedSyncAsync"/> discards are first copied under
    /// <paramref name="recoveryDirectory"/> (by default a folder in the temporary folder).
    /// </summary>
    public SystemGitTransport(ILogger<SystemGitTransport>? logger = null, string? recoveryDirectory = null,
        TimeProvider? clock = null)
    {
        _logger = logger ?? NullLogger<SystemGitTransport>.Instance;
        _recoveryDirectory = recoveryDirectory ?? Path.Combine(Path.GetTempPath(), "entitytracker-sync-recovery");
        _clock = clock ?? TimeProvider.System;
    }

    public async Task<IAsyncDisposable> LockAsync(string path, CancellationToken cancellationToken = default)
    {
        string full = Path.GetFullPath(path).TrimEnd(Path.DirectorySeparatorChar);
        string repository = RepositoryKey(full);
        string key = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(repository)));
        string lockPath = Path.Combine(Path.GetTempPath(), "entitytracker-git-" + key + ".lock");
        for (int attempt = 0; attempt < 200; attempt++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                FileStream stream = new(lockPath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
                _readBlobs[repository] = new ConcurrentDictionary<string, byte[]>(StringComparer.Ordinal);
                return new GitFileLock(stream, () => _readBlobs.TryRemove(repository, out _));
            }
            catch (IOException exception)
            {
                if (attempt == 0)
                    _logger.LogDebug(exception, "Waiting for another Git operation on {Repository} to finish.", full);
                await Task.Delay(100, cancellationToken);
            }
        }
        _logger.LogWarning("Gave up waiting for another Git operation on {Repository} after 20 seconds.", full);
        throw new TimeoutException("Another Git operation is using this repository. Retry shortly.");
    }

    private static string RepositoryKey(string path)
    {
        string full = Path.GetFullPath(path).TrimEnd(Path.DirectorySeparatorChar);
        return OperatingSystem.IsWindows() ? full.ToUpperInvariant() : full;
    }

    public async Task<GitCheckoutRepair> RepairInterruptedSyncAsync(string path, bool discardSnapshotChanges,
        CancellationToken cancellationToken = default)
    {
        string root = Path.GetFullPath(path).TrimEnd(Path.DirectorySeparatorChar);
        string gitDirectory = Path.Combine(root, ".git");
        // Anything else (a missing folder, a linked worktree) is reported by InspectAsync.
        if (!Directory.Exists(gitDirectory)) return GitCheckoutRepair.None;

        IReadOnlyList<string> removedLocks = await RemoveStaleLocksAsync(root, gitDirectory, cancellationToken);
        if (!discardSnapshotChanges ||
            File.Exists(Path.Combine(gitDirectory, "MERGE_HEAD")) ||
            Directory.Exists(Path.Combine(gitDirectory, "rebase-merge")) ||
            Directory.Exists(Path.Combine(gitDirectory, "rebase-apply")) ||
            (await RunAsync(root, ["symbolic-ref", "--quiet", "--short", "HEAD"], cancellationToken, true)).Trim().Length == 0 ||
            (await RunAsync(root, ["rev-parse", "--verify", "HEAD"], cancellationToken, true)).Trim().Length == 0)
            return new GitCheckoutRepair(removedLocks, [], null);

        IReadOnlyList<(string Code, string Path)> dirty = ParseStatus(await RunBytesAsync(root,
            ["status", "--porcelain=v1", "-z", "--untracked-files=all"], cancellationToken));
        // Changes outside the snapshot are the user's; the sync stops and InspectAsync names them.
        if (dirty.Count == 0 || dirty.Any(entry => !IsSnapshotPath(entry.Path)))
            return new GitCheckoutRepair(removedLocks, [], null);

        // The snapshot files are an export of the local database, which the sync writes again, so nothing
        // is lost. They are copied aside anyway, for anyone who wants to see what was there.
        string[] paths = dirty.Select(entry => entry.Path).Distinct(StringComparer.Ordinal).ToArray();
        string folder = Path.Combine(_recoveryDirectory,
            _clock.GetUtcNow().ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture) + "-" + Path.GetFileName(root));
        string? recoveryFolder = null;
        foreach (string relative in paths)
        {
            string source = SafeSnapshotPath(root, relative);
            if (!File.Exists(source)) continue;
            string copy = Path.Combine(folder, relative.Replace('/', Path.DirectorySeparatorChar));
            Directory.CreateDirectory(Path.GetDirectoryName(copy)!);
            File.Copy(source, copy, overwrite: true);
            recoveryFolder = folder;
        }

        foreach ((string code, string relative) in dirty.Where(entry => entry.Code == "??"))
            File.Delete(SafeSnapshotPath(root, relative));
        if (dirty.Any(entry => entry.Code != "??"))
            await RunAsync(root, RestoreSnapshotArgs, CancellationToken.None);
        _logger.LogInformation(
            "Put {Count} snapshot files in {Repository} back as they are at HEAD; an interrupted sync had left them changed, staged or new. Copies are in {RecoveryFolder}.",
            paths.Length, root, recoveryFolder ?? "(none: the files had been deleted)");
        return new GitCheckoutRepair(removedLocks, paths, recoveryFolder);
    }

    /// <summary>
    /// Removes the Git lock files a killed Git command leaves behind: those in <c>.git</c> itself (such as
    /// <c>index.lock</c>) and under <c>.git/refs</c>. Only a lock older than the last system start or older
    /// than <see cref="StaleLockAge"/> is removed; a recent one may belong to another Git tool that is
    /// running, so the sync waits briefly for it and then reports it.
    /// </summary>
    private async Task<IReadOnlyList<string>> RemoveStaleLocksAsync(string root, string gitDirectory,
        CancellationToken token)
    {
        DateTime now = _clock.GetUtcNow().UtcDateTime;
        DateTime started = DateTime.UtcNow - TimeSpan.FromMilliseconds(Environment.TickCount64);
        DateTime threshold = started > now - StaleLockAge ? started : now - StaleLockAge;
        List<string> removed = [];
        Stopwatch waited = Stopwatch.StartNew();
        while (true)
        {
            List<string> recent = [];
            foreach (string lockFile in FindLockFiles(gitDirectory))
            {
                string name = Path.GetRelativePath(root, lockFile).Replace(Path.DirectorySeparatorChar, '/');
                DateTime written;
                try { written = File.GetLastWriteTimeUtc(lockFile); }
                catch (IOException)
                {
                    // Not logged: the Git command that held the lock removed it meanwhile.
                    continue;
                }
                if (written >= threshold)
                {
                    recent.Add(name);
                    continue;
                }
                try
                {
                    File.Delete(lockFile);
                    removed.Add(name);
                    _logger.LogInformation("Removed the stale Git lock {LockFile} in {Repository}, last written {Written:u}.",
                        name, root, written);
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
                {
                    _logger.LogWarning(exception, "Could not remove the stale Git lock {LockFile} in {Repository}.", name, root);
                    recent.Add(name);
                }
            }
            if (recent.Count == 0) return removed;
            if (waited.Elapsed >= RecentLockWait)
            {
                _logger.LogWarning("Another Git program seems to be using {Repository}: {LockFiles}.",
                    root, string.Join(", ", recent));
                throw new ProjectSyncRepositoryBusyException(
                    $"Another Git program is using this repository ({recent[0]} exists). Retry shortly. " +
                    "If no Git program is running, EntityTracker removes the lock itself after 10 minutes.");
            }
            await Task.Delay(TimeSpan.FromMilliseconds(250), token);
        }
    }

    private static IEnumerable<string> FindLockFiles(string gitDirectory)
    {
        IEnumerable<string> top = Directory.EnumerateFiles(gitDirectory, "*.lock", SearchOption.TopDirectoryOnly);
        string refs = Path.Combine(gitDirectory, "refs");
        return Directory.Exists(refs)
            ? top.Concat(Directory.EnumerateFiles(refs, "*.lock", SearchOption.AllDirectories))
            : top;
    }

    /// <summary>
    /// Checks the checkout and returns its snapshot. The checkout must be clean, which Git establishes from
    /// each file's size and times without opening it, so its files are the ones of HEAD. They are read from
    /// Git's own store in one go: opening thousands of small files one by one takes minutes on a PC that
    /// scans every file that is opened.
    /// </summary>
    public async Task<GitWorkingTreeState> InspectAsync(string path, CancellationToken cancellationToken = default)
    {
        string selected = Path.GetFullPath(path).TrimEnd(Path.DirectorySeparatorChar);
        if (!Directory.Exists(selected)) throw new ProjectSyncConfigurationException("The linked repository folder is missing. Restore it or relink an existing checkout.");
        EnsureNoLinks(selected, string.Empty);
        string version = (await RunAsync(null, ["--version"], cancellationToken)).Trim();
        string[] parts = version.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < 3 || !Version.TryParse(parts[2].Split('-', '.')[0] + "." +
            parts[2].Split('.')[1], out Version? parsed) || parsed < new Version(2, 30))
            throw new InvalidOperationException("System Git 2.30 or later is required.");

        string root = (await RunAsync(selected, ["rev-parse", "--show-toplevel"], cancellationToken)).Trim();
        root = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar);
        if (!string.Equals(root, selected, PathComparison))
            throw new ProjectSyncConfigurationException("The linked path is not the repository root. Relink the existing checkout.");
        if (!Directory.Exists(Path.Combine(root, ".git")))
            throw new ProjectSyncConfigurationException("Linked worktrees and submodules are unsupported. Relink a regular repository root.");
        if ((await RunAsync(root, ["rev-parse", "--is-bare-repository"], cancellationToken)).Trim() != "false")
            throw new InvalidOperationException("A non-bare working tree is required.");
        // A merge or rebase someone started with Git by hand, which may have left conflicts in the
        // snapshot. EntityTracker merges Project snapshots itself, so say how to get back to a state it
        // can sync from. Checked before the branch, since a rebase detaches HEAD.
        string gitDirectory = Path.Combine(root, ".git");
        if (File.Exists(Path.Combine(gitDirectory, "MERGE_HEAD")))
            throw new ProjectSyncConfigurationException(
                "A Git merge is in progress in this repository. Abort it with \"git merge --abort\" " +
                "(EntityTracker merges Project snapshots itself), or finish it outside EntityTracker, then retry Project sync.");
        if (Directory.Exists(Path.Combine(gitDirectory, "rebase-merge")) ||
            Directory.Exists(Path.Combine(gitDirectory, "rebase-apply")))
            throw new ProjectSyncConfigurationException(
                "A Git rebase is in progress in this repository. Abort it with \"git rebase --abort\" " +
                "(EntityTracker merges Project snapshots itself), or finish it outside EntityTracker, then retry Project sync.");
        string branch = (await RunAsync(root, ["symbolic-ref", "--quiet", "--short", "HEAD"], cancellationToken)).Trim();
        if (string.IsNullOrWhiteSpace(branch)) throw new ProjectSyncConfigurationException("Check out the linked branch with Git outside EntityTracker, then retry.");
        await RequireCommitIdentityAsync(root, cancellationToken);
        string head = (await RunAsync(root, ["rev-parse", "--verify", "HEAD"], cancellationToken, true)).Trim();
        byte[] status = await RunBytesAsync(root, ["status", "--porcelain=v1", "-z", "--untracked-files=all"], cancellationToken);
        if (status.Length > 0)
        {
            IReadOnlyList<(string Code, string Path)> dirty = ParseStatus(status);
            _logger.LogWarning("The checkout {Repository} has {Count} changed, staged or untracked paths, such as {Paths}.",
                root, dirty.Count, string.Join(", ", dirty.Take(MaxLoggedDirtyPaths).Select(entry => $"{entry.Code} {entry.Path}")));
            throw new InvalidOperationException("The working tree must be clean before linking or syncing.");
        }
        // Each entry is a tag, a space and the path.
        (char Tag, string Path)[] tracked = SplitNull(await RunBytesAsync(root, ["ls-files", "-v", "-z"], cancellationToken))
            .Select(entry => (entry[0], entry[2..])).ToArray();
        if (tracked.Length > MaxSnapshotFiles)
            throw new InvalidDataException("The repository has too many tracked files.");
        foreach ((_, string trackedPath) in tracked)
        {
            if (!IsAllowed(trackedPath))
                throw new InvalidOperationException($"Unsupported tracked path: {trackedPath}. Use a dedicated Project repository.");
            if (!IsSnapshotPath(trackedPath)) EnsureNoLinks(root, trackedPath);
        }
        EnsureNoSnapshotLinks(root, tracked.Select(entry => entry.Path));
        string upstream = (await RunAsync(root, ["for-each-ref", "--format=%(upstream:short)", "refs/heads/" + branch], cancellationToken)).Trim();
        string? upstreamIdentity = null;
        if (upstream.Length > 0)
        {
            string remote = (await RunAsync(root, ["config", "--get", "branch." + branch + ".remote"], cancellationToken, true)).Trim();
            string remoteUrl = remote.Length == 0 ? string.Empty :
                (await RunAsync(root, ["config", "--get", "remote." + remote + ".url"], cancellationToken, true)).Trim();
            upstreamIdentity = upstream + ":" + Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(remoteUrl)));
        }
        Dictionary<string, byte[]> files = new(StringComparer.Ordinal);
        if (head.Length > 0)
            foreach ((string trackedPath, byte[] bytes) in await ReadSnapshotTreeAsync(root, head, cancellationToken))
                files.Add(trackedPath, WithUnixLineEndings(bytes));
        // Git doesn't look for changes in a file marked assume-unchanged or skip-worktree, so read those.
        foreach ((_, string trackedPath) in tracked.Where(entry => entry.Tag != 'H' && IsSnapshotPath(entry.Path)))
            files[trackedPath] = await ReadSnapshotFileAsync(
                SafeSnapshotPath(root, trackedPath), MaxSnapshotBytes, cancellationToken);
        if ((await RunAsync(root, ["rev-parse", "--verify", "HEAD"], cancellationToken, true)).Trim() != head)
            throw new InvalidOperationException("The checkout changed while it was being read. Retry.");
        return new GitWorkingTreeState(root, branch, upstreamIdentity, head.Length == 0 ? null : head, files);
    }

    public async Task<string> CommitSnapshotAsync(string path, IReadOnlyDictionary<string, byte[]> oldFiles,
        ProjectSnapshotPackage package, CancellationToken cancellationToken = default)
    {
        string root = Path.GetFullPath(path);
        ValidateSnapshotBudget(package.Files);
        cancellationToken.ThrowIfCancellationRequested();
        // From here the checkout changes. The steps run to their end, so a cancelled sync never leaves it
        // half-written or half-staged.
        await WriteSnapshotFilesAsync(root, oldFiles, package);
        await RunAsync(root, ["commit", "-m", "Update EntityTracker project snapshot", "--only", "--", ".entitytracker"], CancellationToken.None);
        return (await RunAsync(root, ["rev-parse", "--verify", "HEAD"], CancellationToken.None)).Trim();
    }

    public Task<GitRemoteState> FetchAsync(string path, CancellationToken cancellationToken = default) =>
        FetchAsync(path, null, cancellationToken, null);

    public Task<GitRemoteState> FetchAsync(string path, GitRemoteState? reusableSnapshot,
        CancellationToken cancellationToken = default) =>
        FetchAsync(path, reusableSnapshot, cancellationToken, null);

    public async Task<GitRemoteState> FetchAsync(string path, GitRemoteState? reusableSnapshot,
        CancellationToken cancellationToken, IProgress<GitFetchTiming>? timing)
    {
        Stopwatch clock = Stopwatch.StartNew();
        string root = Path.GetFullPath(path);
        string branch = (await RunAsync(root, ["symbolic-ref", "--quiet", "--short", "HEAD"], cancellationToken)).Trim();
        (string remote, string upstream) = await UpstreamAsync(root, branch, cancellationToken);
        await RunRemoteAsync(root, ["fetch", "--no-tags", "--", remote], cancellationToken);
        string head = (await RunAsync(root, ["rev-parse", "--verify", upstream], cancellationToken)).Trim();
        TimeSpan network = clock.Elapsed;
        if (reusableSnapshot is not null &&
            string.Equals(reusableSnapshot.Head, head, StringComparison.Ordinal))
        {
            timing?.Report(new GitFetchTiming(network, TimeSpan.Zero,
                reusableSnapshot.SnapshotFiles.Count, true, 0));
            return reusableSnapshot;
        }
        IReadOnlyDictionary<string, byte[]> files = await ReadSnapshotTreeAsync(root, head, cancellationToken);
        timing?.Report(new GitFetchTiming(network, clock.Elapsed - network, files.Count, false,
            files.Count == 0 ? 0 : 1));
        return new GitRemoteState(head, files);
    }

    public async Task<bool> IsAncestorAsync(string path, string ancestor, string descendant,
        CancellationToken cancellationToken = default)
    {
        string mergeBase = (await RunAsync(path, ["merge-base", ancestor, descendant], cancellationToken, true)).Trim();
        return string.Equals(mergeBase, ancestor, StringComparison.Ordinal);
    }

    public async Task<string?> MergeBaseAsync(string path, string localHead, string remoteHead,
        CancellationToken cancellationToken = default)
    {
        string value = (await RunAsync(path, ["merge-base", localHead, remoteHead],
            cancellationToken, true)).Trim();
        return value.Length == 0 ? null : value;
    }

    public async Task<IReadOnlyList<GitCommitSummary>> ListCommitsAsync(string path, string from, string to,
        CancellationToken cancellationToken = default)
    {
        foreach (string commit in new[] { from, to })
            if (commit.Length is not (40 or 64) || !commit.All(Uri.IsHexDigit))
                throw new ArgumentException("A full Git commit ID is required.", nameof(from));
        // Each record starts with \x1e and holds "id parents\x1fsubject", then one changed path per line.
        string output = await RunAsync(path, ["log", "--reverse", "--format=%x1e%H %P%x1f%s",
            "--name-only", "--diff-merges=first-parent", from + ".." + to], cancellationToken);
        List<GitCommitSummary> commits = [];
        foreach (string record in output.Split('\x1e', StringSplitOptions.RemoveEmptyEntries))
        {
            string[] lines = record.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            if (lines.Length == 0) continue;
            string[] header = lines[0].Split('\x1f', 2);
            string[] ids = header[0].Split(' ', StringSplitOptions.RemoveEmptyEntries);
            commits.Add(new GitCommitSummary(ids[0], ids[1..], header.Length > 1 ? header[1] : string.Empty,
                lines[1..]));
        }

        return commits;
    }

    public async Task<IReadOnlyDictionary<string, byte[]>> ReadSnapshotAtCommitAsync(
        string path, string commit, CancellationToken cancellationToken = default)
    {
        if (commit.Length is not (40 or 64) || !commit.All(Uri.IsHexDigit))
            throw new ArgumentException("A full Git commit ID is required.", nameof(commit));
        return await ReadSnapshotTreeAsync(path, commit, cancellationToken);
    }

    private async Task<IReadOnlyDictionary<string, byte[]>> ReadSnapshotTreeAsync(
        string path, string commit, CancellationToken token)
    {
        string[] entries = SplitNull(await RunBytesAsync(path,
            ["ls-tree", "-r", "-z", commit], token));
        List<(string Path, string ObjectId)> blobs = [];
        foreach (string entry in entries)
        {
            int tab = entry.IndexOf('\t');
            if (tab < 0) throw new InvalidDataException("Git tree entry is invalid.");
            string[] metadata = entry[..tab].Split(' ');
            string trackedPath = entry[(tab + 1)..];
            if (metadata.Length != 3 || metadata[1] != "blob" ||
                metadata[0] == "120000" || metadata[2].Length is not (40 or 64) ||
                !metadata[2].All(Uri.IsHexDigit))
                throw new InvalidDataException("Git tree entry is invalid or unsupported.");
            if (!IsAllowed(trackedPath))
                throw new InvalidOperationException($"Unsupported tracked path: {trackedPath}.");
            if (IsSnapshotPath(trackedPath)) blobs.Add((trackedPath, metadata[2]));
            if (blobs.Count > MaxSnapshotFiles)
                throw new InvalidDataException("The repository snapshot has too many files.");
        }
        return await ReadBlobsAsync(path, blobs, token);
    }

    private async Task<IReadOnlyDictionary<string, byte[]>> ReadBlobsAsync(
        string path, IReadOnlyList<(string Path, string ObjectId)> blobs, CancellationToken token)
    {
        ConcurrentDictionary<string, byte[]> read = _readBlobs.TryGetValue(RepositoryKey(path), out var known)
            ? known : new ConcurrentDictionary<string, byte[]>(StringComparer.Ordinal);
        await ReadMissingBlobsAsync(path, blobs.Select(blob => blob.ObjectId).Distinct(StringComparer.Ordinal)
            .Where(id => !read.ContainsKey(id)).ToArray(), read, token);
        Dictionary<string, byte[]> files = new(blobs.Count, StringComparer.Ordinal);
        long totalBytes = 0;
        foreach ((string relative, string objectId) in blobs)
        {
            byte[] bytes = read[objectId];
            totalBytes += bytes.Length;
            if (totalBytes > MaxSnapshotBytes)
                throw new InvalidDataException("The repository snapshot exceeds the supported size.");
            files.Add(relative, bytes);
        }
        return files;
    }

    private async Task ReadMissingBlobsAsync(string path, IReadOnlyList<string> objectIds,
        ConcurrentDictionary<string, byte[]> read, CancellationToken token)
    {
        long totalBytes = 0;
        if (objectIds.Count == 0) return;
        string[] args = ["cat-file", "--batch"];
        ValidateCommand(args);
        Stopwatch elapsed = Stopwatch.StartNew();
        using CancellationTokenSource timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(60));
        ProcessStartInfo start = new("git")
        {
            WorkingDirectory = path,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        start.ArgumentList.Add("-C");
        start.ArgumentList.Add(path);
        foreach (string arg in args) start.ArgumentList.Add(arg);
        start.Environment["GIT_TERMINAL_PROMPT"] = "0";
        start.Environment["GCM_INTERACTIVE"] = "Never";
        using Process process = new() { StartInfo = start };
        try
        {
            if (!process.Start()) throw new InvalidOperationException("System Git could not start.");
            Task writer = WriteObjectIdsAsync(process.StandardInput, objectIds, timeout.Token);
            Task<byte[]> error = ReadBoundedAsync(process.StandardError.BaseStream, timeout.Token);
            // Buffered, since the headers are read byte by byte.
            await using BufferedStream output = new(process.StandardOutput.BaseStream, 64 * 1024);
            foreach (string objectId in objectIds)
            {
                string header = await ReadBatchHeaderAsync(output, timeout.Token);
                int length = ParseBatchHeader(header, objectId);
                totalBytes += length;
                if (totalBytes > MaxSnapshotBytes)
                    throw new InvalidDataException("The repository snapshot exceeds the supported size.");
                byte[] bytes = new byte[length];
                await output.ReadExactlyAsync(bytes, timeout.Token);
                byte[] terminator = new byte[1];
                await output.ReadExactlyAsync(terminator, timeout.Token);
                if (terminator[0] != (byte)'\n')
                    throw new InvalidDataException("Git returned an invalid snapshot blob terminator.");
                read[objectId] = bytes;
            }
            await writer;
            await process.WaitForExitAsync(timeout.Token);
            // Git's stderr is never shown to the user (it can contain remote URLs or credentials); it is logged redacted.
            byte[] stderr = await error;
            if (process.ExitCode != 0 || await output.ReadAsync(new byte[1], timeout.Token) != 0)
            {
                LogFailure(path, args, process.ExitCode, elapsed, stderr);
                throw new InvalidDataException("Git returned unexpected snapshot data.");
            }
            _logger.LogDebug("Git cat-file --batch in {Repository} read {FileCount} snapshot files ({Bytes} bytes) in {ElapsedMs} ms.",
                path, objectIds.Count, totalBytes, elapsed.ElapsedMilliseconds);
        }
        catch (OperationCanceledException)
        {
            if (!process.HasExited) process.Kill(entireProcessTree: true);
            if (token.IsCancellationRequested)
            {
                _logger.LogInformation("Git cat-file in {Repository} was cancelled.", path);
                throw;
            }
            _logger.LogError("Git cat-file in {Repository} timed out after {ElapsedMs} ms.", path, elapsed.ElapsedMilliseconds);
            throw new TimeoutException("Git cat-file timed out. Check the repository and retry.");
        }
        catch (System.ComponentModel.Win32Exception exception)
        {
            _logger.LogError(exception, "Git could not be started; is Git installed and on PATH?");
            throw new InvalidOperationException("System Git is unavailable. Install Git 2.30 or later.", exception);
        }
        catch
        {
            if (!process.HasExited) process.Kill(entireProcessTree: true);
            throw;
        }
    }

    private static async Task WriteObjectIdsAsync(StreamWriter writer,
        IReadOnlyList<string> objectIds, CancellationToken token)
    {
        writer.NewLine = "\n";
        foreach (string objectId in objectIds)
            await writer.WriteLineAsync(objectId.AsMemory(), token);
        await writer.FlushAsync(token);
        writer.Close();
    }

    private static async Task<string> ReadBatchHeaderAsync(Stream output, CancellationToken token)
    {
        byte[] single = new byte[1];
        using MemoryStream line = new();
        while (line.Length < 128)
        {
            if (await output.ReadAsync(single, token) == 0)
                throw new EndOfStreamException("Git stopped before returning all snapshot blobs.");
            if (single[0] == (byte)'\n') return Encoding.ASCII.GetString(line.ToArray());
            line.WriteByte(single[0]);
        }
        throw new InvalidDataException("Git returned an invalid snapshot blob header.");
    }

    internal static int ParseBatchHeader(string header, string objectId)
    {
        string[] parts = header.Split(' ');
        if (parts.Length != 3 || parts[0] != objectId || parts[1] != "blob" ||
            !int.TryParse(parts[2], NumberStyles.None, CultureInfo.InvariantCulture,
                out int length) || length > MaxSnapshotFileBytes)
            throw new InvalidDataException("Git returned an invalid or oversized snapshot blob.");
        return length;
    }

    public async Task ValidateMergeScopeAsync(string path, string localHead,
        string remoteHead, CancellationToken cancellationToken = default)
    {
        string[] changedPaths = SplitNull(await RunBytesAsync(path,
            ["diff", "--name-only", "-z", localHead, remoteHead], cancellationToken));
        if (changedPaths.Any(changed => !IsSnapshotPath(changed)))
            throw new InvalidOperationException(
                "The checkout and upstream changed repository files outside .entitytracker. Merge those files with command-line Git, then retry Project sync.");
    }

    public async Task<string> CommitMergeSnapshotAsync(string path, string localHead,
        string remoteHead, IReadOnlyDictionary<string, byte[]> oldFiles,
        ProjectSnapshotPackage package, CancellationToken cancellationToken = default)
    {
        await ValidateMergeScopeAsync(path, localHead, remoteHead, cancellationToken);
        GitWorkingTreeState current = await InspectAsync(path, cancellationToken);
        if (current.Head != localHead ||
            current.SnapshotFiles.Count != oldFiles.Count ||
            oldFiles.Any(pair => !current.SnapshotFiles.TryGetValue(pair.Key, out byte[]? bytes) ||
                                 !bytes.AsSpan().SequenceEqual(pair.Value)))
            throw new InvalidOperationException("The checkout changed before the merge commit. Retry.");
        cancellationToken.ThrowIfCancellationRequested();
        // From here the checkout changes; the steps run to their end (see CommitSnapshotAsync).
        await WriteSnapshotFilesAsync(path, oldFiles, package);
        string tree = (await RunAsync(path, ["write-tree"], CancellationToken.None)).Trim();
        string commit = (await RunAsync(path,
            ["commit-tree", tree, "-p", localHead, "-p", remoteHead,
             "-m", "Merge EntityTracker project snapshots"], CancellationToken.None)).Trim();
        await RunAsync(path, ["update-ref", "refs/heads/" + current.Branch,
            commit, localHead], CancellationToken.None);
        GitWorkingTreeState finished = await InspectAsync(path, cancellationToken);
        if (finished.Head != commit || finished.SnapshotFiles.Count != package.Files.Count ||
            package.Files.Any(pair => !finished.SnapshotFiles.TryGetValue(pair.Key, out byte[]? bytes) ||
                                      !bytes.AsSpan().SequenceEqual(pair.Value)))
            throw new InvalidOperationException("The merge commit did not match the canonical snapshot.");
        return commit;
    }

    /// <summary>
    /// Writes the snapshot into the checkout and stages it. <paramref name="oldFiles"/> are the snapshot files
    /// of the clean checkout: files that are gone are deleted, and only files whose content changed are
    /// written. That keeps the checkout changed for as short a time as possible (a large Project has
    /// thousands of files). Not cancellable: once it starts, it finishes.
    /// </summary>
    private async Task WriteSnapshotFilesAsync(string path,
        IReadOnlyDictionary<string, byte[]> oldFiles, ProjectSnapshotPackage package)
    {
        string root = Path.GetFullPath(path);
        ValidateSnapshotBudget(package.Files);
        foreach (string oldPath in oldFiles.Keys.Except(package.Files.Keys, StringComparer.Ordinal))
        {
            File.Delete(SafeSnapshotPath(root, oldPath));
        }
        int written = 0;
        foreach ((string relative, byte[] bytes) in package.Files)
        {
            if (oldFiles.TryGetValue(relative, out byte[]? previous) && previous.AsSpan().SequenceEqual(bytes))
                continue;
            string destination = SafeSnapshotPath(root, relative);
            Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
            EnsureNoLinks(root, relative);
            await File.WriteAllBytesAsync(destination, bytes, CancellationToken.None);
            written++;
        }
        _logger.LogDebug("Wrote {Written} of {Total} snapshot files in {Repository}; the others were unchanged.",
            written, package.Files.Count, root);
        await RunAsync(root, ["add", "-A", "--", ".entitytracker"], CancellationToken.None);
        string staged = await RunAsync(root, ["diff", "--cached", "--name-only", "-z"], CancellationToken.None);
        if (SplitNull(Encoding.UTF8.GetBytes(staged)).Any(p => !IsSnapshotPath(p)))
            throw new InvalidOperationException("Unexpected staged paths. Unstage them outside EntityTracker before retrying.");
    }

    public async Task FastForwardAsync(string path, string expectedHead, string remoteHead,
        CancellationToken cancellationToken = default)
    {
        GitWorkingTreeState current = await InspectAsync(path, cancellationToken);
        if (current.Head != expectedHead || !await IsAncestorAsync(path, expectedHead, remoteHead, cancellationToken))
            throw new InvalidOperationException("The checkout changed or cannot fast-forward. Review it outside EntityTracker.");
        await RunAsync(path, ["merge", "--ff-only", remoteHead], cancellationToken);
        GitWorkingTreeState updated = await InspectAsync(path, cancellationToken);
        if (updated.Head != remoteHead)
            throw new InvalidOperationException("The checkout did not reach the expected upstream commit.");
    }

    public async Task PushAsync(string path, CancellationToken cancellationToken = default)
    {
        string root = Path.GetFullPath(path);
        string branch = (await RunAsync(root, ["symbolic-ref", "--quiet", "--short", "HEAD"], cancellationToken)).Trim();
        (string remote, _) = await UpstreamAsync(root, branch, cancellationToken);
        string mergeRef = (await RunAsync(root, ["config", "--get", "branch." + branch + ".merge"], cancellationToken)).Trim();
        if (!mergeRef.StartsWith("refs/heads/", StringComparison.Ordinal))
            throw new InvalidOperationException("The upstream must be a branch configured outside EntityTracker.");
        await RunRemoteAsync(root, ["push", "--", remote, "HEAD:" + mergeRef], cancellationToken);
    }

    private async Task<(string Remote, string Upstream)> UpstreamAsync(
        string root, string branch, CancellationToken token)
    {
        string remote = (await RunAsync(root, ["config", "--get", "branch." + branch + ".remote"], token)).Trim();
        string upstream = (await RunAsync(root,
            ["for-each-ref", "--format=%(upstream:short)", "refs/heads/" + branch], token)).Trim();
        if (remote.Length == 0 || remote == "." || upstream.Length == 0)
            throw new ProjectSyncConfigurationException("Configure a remote branch upstream with command-line Git, then relink.");
        return (remote, upstream);
    }

    /// <summary>How long a fetch or push that couldn't reach the remote waits before its one retry.</summary>
    internal TimeSpan NetworkRetryDelay { get; init; } = TimeSpan.FromSeconds(5);

    /// <summary>
    /// Runs a fetch or push. One that can't reach the remote is tried once more after
    /// <see cref="NetworkRetryDelay"/>, since a connection often comes back within seconds (for example just
    /// after waking). Authentication and other failures are not retried.
    /// </summary>
    private async Task RunRemoteAsync(string root, string[] args, CancellationToken token)
    {
        try { await RunRemoteOnceAsync(root, args, token); }
        catch (ProjectSyncNetworkException)
        {
            _logger.LogWarning("Git {Verb} in {Repository} couldn't reach the remote; trying once more in {DelaySeconds} s.",
                args[0], root, NetworkRetryDelay.TotalSeconds);
            await Task.Delay(NetworkRetryDelay, token);
            await RunRemoteOnceAsync(root, args, token);
        }
    }

    private async Task RunRemoteOnceAsync(string root, string[] args, CancellationToken token)
    {
        try { await RunAsync(root, args, token); }
        catch (Exception exception) when (exception is ProjectSyncAuthenticationException or
                                              ProjectSyncNetworkException or ProjectSyncRepositoryBusyException)
        {
            throw;
        }
        catch (InvalidOperationException error)
        {
            throw new InvalidOperationException(
                $"Git {args[0]} failed. Verify remote access with command-line Git outside EntityTracker, then retry. " +
                "If the remote advanced, retry sync to fetch and validate its changes.", error);
        }
    }

    private static bool IsAllowed(string p) => IsSnapshotPath(p) ||
        p is ".gitignore" or ".gitattributes" ||
        (!p.Contains('/') && (p.StartsWith("README", StringComparison.OrdinalIgnoreCase) ||
                             p.StartsWith("LICENSE", StringComparison.OrdinalIgnoreCase)));

    private static bool IsSnapshotPath(string p) => p.StartsWith(".entitytracker/", StringComparison.Ordinal) &&
        !p.Contains("..", StringComparison.Ordinal) && !p.Contains('\\') && !p.Contains(':') &&
        p.Split('/').All(segment => segment.Length > 0 && segment != ".");

    private static void EnsureNoLinks(string root, string relative)
    {
        string absoluteRoot = Path.GetFullPath(root);
        if ((File.GetAttributes(absoluteRoot) & FileAttributes.ReparsePoint) != 0)
            throw new InvalidOperationException("Symlinked repository roots are unsupported.");
        string current = root;
        foreach (string segment in relative.Split('/'))
        {
            current = Path.Combine(current, segment);
            if (File.Exists(current) || Directory.Exists(current))
                if ((File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0)
                    throw new InvalidOperationException("Symlinks inside the snapshot are unsupported.");
        }
    }

    /// <summary>
    /// Does what <see cref="EnsureNoLinks"/> does for every snapshot file at once. Listing a folder tells
    /// which entries are links, so no file has to be looked up by itself.
    /// </summary>
    private static void EnsureNoSnapshotLinks(string root, IEnumerable<string> trackedPaths)
    {
        EnsureNoLinks(root, ".entitytracker");
        DirectoryInfo snapshot = new(Path.Combine(root, ".entitytracker"));
        if (!snapshot.Exists) return;
        HashSet<string> links = new(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
        Stack<DirectoryInfo> folders = new([snapshot]);
        while (folders.TryPop(out DirectoryInfo? folder))
        {
            foreach (FileSystemInfo entry in folder.EnumerateFileSystemInfos())
            {
                if ((entry.Attributes & FileAttributes.ReparsePoint) != 0)
                    links.Add(Path.GetRelativePath(root, entry.FullName).Replace(Path.DirectorySeparatorChar, '/'));
                else if (entry is DirectoryInfo child)
                    folders.Push(child);
            }
        }
        if (links.Count == 0) return;
        foreach (string trackedPath in trackedPaths)
            for (int end = trackedPath.Length; end > 0; end = trackedPath.LastIndexOf('/', end - 1))
                if (links.Contains(trackedPath[..end]))
                    throw new InvalidOperationException("Symlinks inside the snapshot are unsupported.");
    }

    private static string SafeSnapshotPath(string root, string relative)
    {
        if (!IsSnapshotPath(relative)) throw new InvalidDataException("A snapshot path is invalid.");
        string fullRoot = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar);
        string full = Path.GetFullPath(Path.Combine(fullRoot,
            relative.Replace('/', Path.DirectorySeparatorChar)));
        if (!full.StartsWith(fullRoot + Path.DirectorySeparatorChar, PathComparison))
            throw new InvalidDataException("A snapshot path escapes the repository.");
        EnsureNoLinks(fullRoot, relative);
        return full;
    }

    private static void ValidateSnapshotBudget(IReadOnlyDictionary<string, byte[]> files)
    {
        if (files.Count > MaxSnapshotFiles ||
            files.Values.Any(bytes => bytes.Length > MaxSnapshotFileBytes) ||
            files.Values.Sum(bytes => (long)bytes.Length) > MaxSnapshotBytes)
            throw new InvalidDataException("The repository snapshot exceeds the supported size.");
    }

    private static async Task<byte[]> ReadSnapshotFileAsync(string path, long remaining,
        CancellationToken token)
    {
        await using FileStream stream = new(path, FileMode.Open, FileAccess.Read, FileShare.Read,
            8192, FileOptions.Asynchronous | FileOptions.SequentialScan);
        if (stream.Length > MaxSnapshotFileBytes || stream.Length > remaining)
            throw new InvalidDataException("The repository snapshot exceeds the supported size.");
        using MemoryStream output = new();
        byte[] buffer = new byte[8192];
        while (true)
        {
            int read = await stream.ReadAsync(buffer, token);
            if (read == 0) return WithUnixLineEndings(output.ToArray());
            if (output.Length + read > MaxSnapshotFileBytes || output.Length + read > remaining)
                throw new InvalidDataException("The repository snapshot exceeds the supported size.");
            output.Write(buffer, 0, read);
        }
    }

    /// <summary>
    /// Snapshot files are written with "\n" line breaks, but Git on Windows usually checks text
    /// files out with "\r\n" (core.autocrlf), so the copy on disk is turned back into what Git
    /// stores. This loses nothing: the JSON writer escapes line breaks inside values, so a raw "\r" in a
    /// snapshot file can only come from that conversion.
    /// </summary>
    internal static byte[] WithUnixLineEndings(byte[] bytes)
    {
        if (Array.IndexOf(bytes, (byte)'\r') < 0) return bytes;
        using MemoryStream output = new(bytes.Length);
        for (int i = 0; i < bytes.Length; i++)
        {
            if (bytes[i] == (byte)'\r' && i + 1 < bytes.Length && bytes[i + 1] == (byte)'\n') continue;
            output.WriteByte(bytes[i]);
        }
        return output.ToArray();
    }

    /// <summary>
    /// Requires the Git commit identity that sync commits are made with. <c>git config --get</c> fails when
    /// a setting is missing, so the failure is allowed and reported as the missing setting, with the
    /// commands that set it.
    /// </summary>
    private async Task RequireCommitIdentityAsync(string root, CancellationToken cancellationToken)
    {
        string name = (await RunAsync(root, ["config", "--get", "user.name"], cancellationToken, allowFailure: true)).Trim();
        string email = (await RunAsync(root, ["config", "--get", "user.email"], cancellationToken, allowFailure: true)).Trim();
        List<string> missing = [];
        if (name.Length == 0) missing.Add("user.name");
        if (email.Length == 0) missing.Add("user.email");

        if (missing.Count == 0) return;
        string settings = string.Join(" and ", missing);
        string commands = string.Join(" and ", missing.Select(static setting => setting == "user.name"
            ? "git config --global user.name \"Your Name\""
            : "git config --global user.email \"you@example.com\""));
        throw new ProjectSyncIdentityRequiredException(
            $"Git has no {settings} set, which EntityTracker needs to commit Project changes. " +
            $"Set {(missing.Count == 1 ? "it" : "them")} with {commands} in a terminal, then retry.",
            root, name.Length == 0 ? null : name, email.Length == 0 ? null : email);
    }

    public async Task SetCommitIdentityAsync(string path, string name, string email, GitConfigScope scope,
        CancellationToken cancellationToken = default)
    {
        string root = Path.GetFullPath(path);
        string where = scope == GitConfigScope.Global ? "--global" : "--local";
        await RunAsync(root, ["config", where, "user.name", name], cancellationToken);
        await RunAsync(root, ["config", where, "user.email", email], cancellationToken);
    }

    private static string[] SplitNull(byte[] bytes) => Encoding.UTF8.GetString(bytes)
        .Split('\0', StringSplitOptions.RemoveEmptyEntries);

    private async Task<string> RunAsync(string? root, string[] args, CancellationToken token, bool allowFailure = false) =>
        Encoding.UTF8.GetString(await RunBytesAsync(root, args, token, allowFailure));

    private async Task<byte[]> RunBytesAsync(string? root, string[] args, CancellationToken token, bool allowFailure = false)
    {
        ValidateCommand(args);
        TimeSpan limit = TimeSpan.FromSeconds(args[0] is "fetch" or "push" ? 120 : 30);
        // A command that writes the repository finishes even when the sync is cancelled or out of time.
        bool runToEnd = RunToEndVerbs.Contains(args[0]);
        CancellationToken caller = runToEnd ? CancellationToken.None : token;
        using CancellationTokenSource timeout = CancellationTokenSource.CreateLinkedTokenSource(caller);
        Stopwatch elapsed = Stopwatch.StartNew();
        ProcessStartInfo start = new("git")
        {
            WorkingDirectory = root ?? Environment.CurrentDirectory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        if (root is not null) start.ArgumentList.Add("-C");
        if (root is not null) start.ArgumentList.Add(root);
        foreach (string arg in args) start.ArgumentList.Add(arg);
        start.Environment["GIT_TERMINAL_PROMPT"] = "0";
        start.Environment["GCM_INTERACTIVE"] = "Never";
        start.Environment["GIT_CONFIG_NOSYSTEM"] = "0";
        using Process process = new() { StartInfo = start };
        try
        {
            if (!process.Start()) throw new InvalidOperationException("System Git could not start.");
            Task<byte[]> output = ReadBoundedAsync(process.StandardOutput.BaseStream, timeout.Token);
            Task<byte[]> error = ReadBoundedAsync(process.StandardError.BaseStream, timeout.Token);
            Task exited = process.WaitForExitAsync(timeout.Token);
            if (!await CompletesWithinAwakeTimeAsync(exited, runToEnd ? null : limit, caller))
                timeout.Cancel();
            await exited;
            byte[] result = await output;
            // Git's stderr is never shown to the user (URLs and credentials may appear); it is logged redacted.
            byte[] stderr = await error;
            if (process.ExitCode != 0 && !allowFailure)
            {
                LogFailure(root, args, process.ExitCode, elapsed, stderr);
                throw ClassifyFailure(args[0], stderr) switch
                {
                    GitFailureKind.Authentication => new ProjectSyncAuthenticationException(AuthenticationMessage),
                    GitFailureKind.Network => new ProjectSyncNetworkException(NetworkMessage),
                    GitFailureKind.RepositoryBusy => new ProjectSyncRepositoryBusyException(RepositoryBusyMessage),
                    _ => new InvalidOperationException($"Git {args[0]} failed. Check the repository with system Git and retry.")
                };
            }
            if (process.ExitCode != 0)
                _logger.LogDebug("Git {Command} in {Repository} returned {ExitCode} (allowed) in {ElapsedMs} ms.",
                    Describe(args), root ?? "(no repository)", process.ExitCode, elapsed.ElapsedMilliseconds);
            else
                _logger.Log(NotableVerbs.Contains(args[0]) ? LogLevel.Information : LogLevel.Debug,
                    "Git {Command} in {Repository} finished in {ElapsedMs} ms.",
                    Describe(args), root ?? "(no repository)", elapsed.ElapsedMilliseconds);
            return process.ExitCode == 0 ? result : [];
        }
        catch (OperationCanceledException)
        {
            if (!process.HasExited) process.Kill(entireProcessTree: true);
            if (caller.IsCancellationRequested)
            {
                _logger.LogInformation("Git {Command} in {Repository} was cancelled.", Describe(args), root ?? "(no repository)");
                throw;
            }
            _logger.LogError("Git {Command} in {Repository} timed out after {LimitSeconds} s awake.",
                Describe(args), root ?? "(no repository)", limit.TotalSeconds);
            // Fetch and push spend their time on the network, so running out of time means the remote is out of reach.
            if (args[0] is "fetch" or "push") throw new ProjectSyncNetworkException(NetworkMessage);
            throw new TimeoutException($"Git {args[0]} timed out. Check the repository and retry.");
        }
        catch (System.ComponentModel.Win32Exception exception)
        {
            _logger.LogError(exception, "Git could not be started; is Git installed and on PATH?");
            throw new InvalidOperationException("System Git is unavailable. Install Git 2.30 or later.", exception);
        }
    }

    /// <summary>
    /// Waits for <paramref name="task"/>, and returns false when it is still running after
    /// <paramref name="limit"/> of time awake (no limit when null). Time the computer spends asleep, when the
    /// command can't make progress, doesn't count: each check adds at most <see cref="MaxWatchdogStep"/>.
    /// </summary>
    private static async Task<bool> CompletesWithinAwakeTimeAsync(Task task, TimeSpan? limit, CancellationToken token)
    {
        TimeSpan counted = TimeSpan.Zero;
        long last = Stopwatch.GetTimestamp();
        while (!task.IsCompleted)
        {
            using CancellationTokenSource tick = CancellationTokenSource.CreateLinkedTokenSource(token);
            await Task.WhenAny(task, Task.Delay(WatchdogTick, tick.Token));
            tick.Cancel();
            if (task.IsCompleted || token.IsCancellationRequested) return true;
            long now = Stopwatch.GetTimestamp();
            TimeSpan step = Stopwatch.GetElapsedTime(last, now);
            last = now;
            counted += step > MaxWatchdogStep ? MaxWatchdogStep : step;
            if (limit is { } max && counted >= max) return false;
        }
        return true;
    }

    /// <summary>
    /// Parses <c>git status --porcelain=v1 -z</c>: the two-letter code and path of each entry. A rename or
    /// copy also lists its source path, with the same code.
    /// </summary>
    internal static IReadOnlyList<(string Code, string Path)> ParseStatus(byte[] status)
    {
        string[] parts = SplitNull(status);
        List<(string Code, string Path)> entries = [];
        for (int i = 0; i < parts.Length; i++)
        {
            if (parts[i].Length < 4) continue;
            string code = parts[i][..2];
            entries.Add((code, parts[i][3..]));
            if ((code.Contains('R') || code.Contains('C')) && i + 1 < parts.Length)
                entries.Add((code, parts[++i]));
        }
        return entries;
    }

    private void LogFailure(string? root, string[] args, int exitCode, Stopwatch elapsed, byte[] stderr)
    {
        string message = Encoding.UTF8.GetString(stderr).Trim();
        if (message.Length > MaxLoggedErrorChars) message = message[..MaxLoggedErrorChars] + " [...]";
        _logger.LogError("Git {Command} in {Repository} failed with exit code {ExitCode} after {ElapsedMs} ms{Kind}: {GitError}",
            Describe(args), root ?? "(no repository)", exitCode, elapsed.ElapsedMilliseconds,
            ClassifyFailure(args[0], stderr) is var kind && kind != GitFailureKind.Other ? $" ({kind})" : "",
            LogRedaction.Redact(message));
    }

    /// <summary>
    /// Gets the command as it is logged, such as "fetch --prune origin", with secrets removed. A value
    /// being set (a name or email) is left out.
    /// </summary>
    private static string Describe(string[] args) => LogRedaction.Redact(string.Join(' ',
        args is ["config", "--global" or "--local", _, _] ? args[..3].Append("<value>") : args));

    private static readonly HashSet<string> AllowedVerbs = new(StringComparer.Ordinal)
    {
        "--version", "rev-parse", "symbolic-ref", "config", "status", "ls-files",
        "for-each-ref", "add", "diff", "commit", "fetch", "merge-base", "merge", "push", "ls-tree", "show",
        "write-tree", "commit-tree", "update-ref", "cat-file", "log", "restore"
    };

    internal const string AuthenticationMessage =
        "Git authentication failed. Repair access with command-line Git outside EntityTracker, then retry.";

    internal const string NetworkMessage =
        "EntityTracker couldn't reach the Git remote. Check the network connection; sync tries again automatically.";

    internal const string RepositoryBusyMessage =
        "Another Git program is using this repository. Retry shortly.";

    /// <summary>Why a Git command failed, as far as its error output tells.</summary>
    internal enum GitFailureKind { Other, Authentication, Network, RepositoryBusy }

    private static readonly string[] AuthenticationFragments =
    [
        "authentication failed", "permission denied", "could not read username",
        "terminal prompts disabled", "publickey", "access denied", "invalid credentials"
    ];

    private static readonly string[] NetworkFragments =
    [
        "could not resolve host", "could not resolve hostname", "connection was reset", "connection reset",
        "connection refused", "connection timed out", "operation timed out", "timed out after",
        "failed to connect", "couldn't connect", "network is unreachable", "no route to host",
        "recv failure", "send failure", "schannel: failed to receive"
    ];

    /// <summary>
    /// Sorts a failed command by Git's error output. Authentication and network problems only count for
    /// fetch and push, which reach the remote; a lock another Git program holds counts for any command.
    /// </summary>
    internal static GitFailureKind ClassifyFailure(string verb, byte[] stderr)
    {
        string message = Encoding.UTF8.GetString(stderr);
        bool Has(string fragment) => message.Contains(fragment, StringComparison.OrdinalIgnoreCase);
        if (verb is "fetch" or "push")
        {
            if (AuthenticationFragments.Any(Has)) return GitFailureKind.Authentication;
            if (NetworkFragments.Any(Has)) return GitFailureKind.Network;
        }
        if (Has("cannot lock ref") || (Has(".lock") && (Has("unable to create") || Has("file exists"))))
            return GitFailureKind.RepositoryBusy;
        return GitFailureKind.Other;
    }

    internal static void ValidateCommand(IReadOnlyList<string> args)
    {
        if (args.Count == 0 || !AllowedVerbs.Contains(args[0]) ||
            args.Any(arg => arg is "--force" or "--force-with-lease" or "-f" or "--no-ff") ||
            (args[0] == "config" && !IsAllowedConfig(args)) ||
            (args[0] == "fetch" && (args.Count != 4 || args[1] != "--no-tags" || args[2] != "--")) ||
            (args[0] == "push" && (args.Count != 4 || args[1] != "--" ||
                                    !args[3].StartsWith("HEAD:refs/heads/", StringComparison.Ordinal))) ||
            (args[0] == "merge" && (args.Count != 3 || args[1] != "--ff-only")) ||
            (args[0] == "cat-file" && (args.Count != 2 || args[1] != "--batch")) ||
            (args[0] == "write-tree" && args.Count != 1) ||
            (args[0] == "restore" && !args.SequenceEqual(RestoreSnapshotArgs)) ||
            (args[0] == "commit-tree" && (args.Count != 8 || args[2] != "-p" ||
                args[4] != "-p" || args[6] != "-m")) ||
            (args[0] == "log" && (args.Count != 6 || args[1] != "--reverse" ||
                args[2] != "--format=%x1e%H %P%x1f%s" || args[3] != "--name-only" ||
                args[4] != "--diff-merges=first-parent" || !args[5].Contains("..", StringComparison.Ordinal) ||
                args[5].StartsWith('-'))) ||
            (args[0] == "update-ref" && (args.Count != 4 ||
                !args[1].StartsWith("refs/heads/", StringComparison.Ordinal))))
            throw new InvalidOperationException("This Git command is outside the Project sync transport boundary.");
    }

    // Reading any setting, or saving the commit identity (Portfolio › Import project asks for it).
    private static bool IsAllowedConfig(IReadOnlyList<string> args) =>
        (args.Count >= 2 && args[1] == "--get") ||
        (args.Count == 4 && args[1] is "--global" or "--local" && args[2] is "user.name" or "user.email" &&
         args[3].Trim().Length > 0 && !args[3].StartsWith('-'));

    private static async Task<byte[]> ReadBoundedAsync(Stream stream, CancellationToken token)
    {
        using MemoryStream output = new();
        byte[] buffer = new byte[8192];
        while (true)
        {
            int read = await stream.ReadAsync(buffer, token);
            if (read == 0) break;
            if (output.Length + read > MaxOutput)
                throw new InvalidOperationException("Git output exceeded the supported limit.");
            output.Write(buffer, 0, read);
        }
        return output.ToArray();
    }

    private sealed class GitFileLock(FileStream stream, Action released) : IAsyncDisposable
    {
        public ValueTask DisposeAsync()
        {
            released();
            stream.Dispose();
            return ValueTask.CompletedTask;
        }
    }
}
