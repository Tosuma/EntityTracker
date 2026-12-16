using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;

using EntityTracker.Application.GitSync;
using EntityTracker.Infrastructure.GitSync;

namespace EntityTracker.Infrastructure.Tests.GitSync;

/// <summary>
/// A sync looks at the checkout several times. It reads each snapshot file once, and still sees every change
/// made meanwhile.
/// </summary>
public sealed class SnapshotReadTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "entitytracker-reads-" + Guid.NewGuid().ToString("N"));
    private readonly CapturingLogger<SystemGitTransport> _log = new();
    private readonly SystemGitTransport _git;

    public SnapshotReadTests()
    {
        _git = new SystemGitTransport(_log);
        Directory.CreateDirectory(_root);
        Git(null, "init", "-b", "main");
        Git(null, "config", "user.name", "Test");
        Git(null, "config", "user.email", "test@example.invalid");
        Git(null, "config", "core.autocrlf", "false");
        for (int i = 0; i < 5; i++) Write($"{i}.json", $"file {i}\n");
        Commit();
    }

    [Fact]
    public async Task AFileIsReadOncePerSyncHoweverOftenTheCheckoutIsInspected()
    {
        await using IAsyncDisposable sync = await _git.LockAsync(_root);

        await _git.InspectAsync(_root);
        GitWorkingTreeState again = await _git.InspectAsync(_root);
        Assert.Equal([5], FilesRead());
        Assert.Equal("file 3\n", Text(again, "3.json"));

        Write("3.json", "changed\n");
        Commit();
        GitWorkingTreeState changed = await _git.InspectAsync(_root);

        Assert.Equal([5, 1], FilesRead());
        Assert.Equal("changed\n", Text(changed, "3.json"));
        Assert.Equal("file 4\n", Text(changed, "4.json"));
        Assert.NotEqual(again.Head, changed.Head);
    }

    [Fact]
    public async Task TheNextSyncReadsTheFilesAgain()
    {
        await using (await _git.LockAsync(_root)) await _git.InspectAsync(_root);
        await using (await _git.LockAsync(_root)) await _git.InspectAsync(_root);

        Assert.Equal([5, 5], FilesRead());
    }

    [Theory]
    [InlineData("3.json", "FILE 3\n")]
    [InlineData("3.json", null)]
    [InlineData("new.json", "new\n")]
    public async Task AChangeToTheCheckoutDuringASyncIsDetected(string file, string? content)
    {
        await using IAsyncDisposable sync = await _git.LockAsync(_root);
        await _git.InspectAsync(_root);

        if (content is null) File.Delete(Full(file));
        else Write(file, content);

        InvalidOperationException error = await Assert.ThrowsAsync<InvalidOperationException>(() => _git.InspectAsync(_root));
        Assert.Contains("must be clean", error.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("--assume-unchanged")]
    [InlineData("--skip-worktree")]
    public async Task AFileGitDoesNotCheckIsReadFromTheCheckout(string flag)
    {
        Git(null, "update-index", flag, ".entitytracker/3.json");
        Write("3.json", "hidden change\n");

        Assert.Equal("hidden change\n", Text(await _git.InspectAsync(_root), "3.json"));
    }

    [Fact]
    public async Task ASnapshotOfMoreThanTwentyThousandFilesIsRead()
    {
        // The tree is made directly, with one blob under every name, since writing the files takes minutes.
        string blob = Git(null, "rev-parse", "HEAD:.entitytracker/0.json");
        StringBuilder entries = new();
        for (int i = 0; i < 30_000; i++) entries.Append($"100644 blob {blob}\t{i:D5}.json\n");
        string folder = Git(entries.ToString(), "mktree");
        string tree = Git($"040000 tree {folder}\t.entitytracker\n", "mktree");
        string commit = Git(null, "commit-tree", tree, "-m", "Large");

        IReadOnlyDictionary<string, byte[]> files = await _git.ReadSnapshotAtCommitAsync(_root, commit);

        Assert.Equal(30_000, files.Count);
        Assert.Equal("file 0\n", Encoding.UTF8.GetString(files[".entitytracker/29999.json"]));
    }

    public void Dispose()
    {
        foreach (string path in Directory.EnumerateFiles(_root, "*", SearchOption.AllDirectories))
            File.SetAttributes(path, FileAttributes.Normal);
        Directory.Delete(_root, true);
    }

    /// <summary>How many files each read from Git's store covered.</summary>
    private int[] FilesRead() => _log.Entries
        .Select(entry => Regex.Match(entry.Message, @"cat-file --batch in .* read (\d+) snapshot files"))
        .Where(match => match.Success).Select(match => int.Parse(match.Groups[1].Value)).ToArray();

    private static string Text(GitWorkingTreeState state, string file) =>
        Encoding.UTF8.GetString(state.SnapshotFiles[".entitytracker/" + file]);

    private string Full(string file) => Path.Combine(_root, ".entitytracker", file);

    private void Write(string file, string content)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Full(file))!);
        File.WriteAllText(Full(file), content);
    }

    private void Commit()
    {
        Git(null, "add", "-A");
        Git(null, "commit", "-q", "-m", "Snapshot");
    }

    private string Git(string? input, params string[] args)
    {
        ProcessStartInfo start = new("git")
        {
            WorkingDirectory = _root, RedirectStandardInput = true, RedirectStandardOutput = true,
            RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true
        };
        foreach (string arg in args) start.ArgumentList.Add(arg);
        using Process process = Process.Start(start)!;
        Task<string> error = process.StandardError.ReadToEndAsync();
        Task<string> output = process.StandardOutput.ReadToEndAsync();
        if (input is not null) process.StandardInput.Write(input);
        process.StandardInput.Close();
        process.WaitForExit();
        Assert.True(process.ExitCode == 0, $"git {string.Join(' ', args)}: {error.Result}");
        return output.Result.Trim();
    }
}
