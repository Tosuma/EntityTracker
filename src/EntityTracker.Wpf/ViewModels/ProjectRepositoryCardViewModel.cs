using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.CompilerServices;
using System.Windows.Input;
using EntityTracker.Application.GitSync;
using EntityTracker.Domain;
using EntityTracker.Wpf.Commands;
using EntityTracker.Wpf.Services;
using Microsoft.Extensions.Logging;
using EntityTracker.Application.Diagnostics;

namespace EntityTracker.Wpf.ViewModels;

public sealed class ProjectRepositoryCardViewModel : INotifyPropertyChanged, IDisposable
{
    private readonly ProjectId _projectId;
    private readonly ProjectGitSyncService _service;
    private readonly IProjectRepositoryFolderPicker _picker;
    private readonly WpfProjectUnsavedEditsGate? _editGate;
    private readonly NotificationCenter? _notifications;
    private readonly ILogger<ProjectRepositoryCardViewModel>? _logger;
    private readonly ProjectAutoSyncService? _autoSync;
    private readonly Action<ProjectSyncTiming?>? _saveTiming;
    private readonly IClipboardService? _clipboard;
    private readonly Action<string> _openFolder;
    private CancellationTokenSource? _syncCancellation;
    private ProjectSyncLink? _link;
    private bool _busy;
    private bool _showDetails;
    private ProjectSyncTiming? _lastTiming;
    private readonly AsyncCommand _linkCommand;
    private readonly AsyncCommand _syncCommand;
    private readonly AsyncCommand _unlinkCommand;
    private readonly RelayCommand _cancelSyncCommand;
    private readonly RelayCommand _copyPathCommand;
    private readonly RelayCommand _openFolderCommand;

    public ProjectRepositoryCardViewModel(ProjectId projectId, ProjectGitSyncService service,
        IProjectRepositoryFolderPicker picker, WpfProjectUnsavedEditsGate? editGate = null,
        NotificationCenter? notifications = null,
        ILogger<ProjectRepositoryCardViewModel>? logger = null,
        ProjectSyncTiming? initialTiming = null,
        Action<ProjectSyncTiming?>? saveTiming = null,
        ProjectAutoSyncService? autoSync = null,
        IClipboardService? clipboard = null,
        Action<string>? openFolder = null)
    {
        _projectId = projectId;
        _service = service;
        _picker = picker;
        _editGate = editGate;
        _notifications = notifications;
        _logger = logger;
        _autoSync = autoSync;
        if (_autoSync is not null) _autoSync.StateChanged += OnAutoSyncStateChanged;
        _lastTiming = initialTiming;
        _saveTiming = saveTiming;
        _clipboard = clipboard;
        _openFolder = openFolder ?? OpenInExplorer;
        if (_editGate is not null) _editGate.WaitingChanged += (_, _) => Notify();
        _linkCommand = new AsyncCommand(LinkAsync, () => !_busy && !IsLinked);
        _syncCommand = new AsyncCommand(() => SyncAsync(), () => !_busy && IsLinked);
        _unlinkCommand = new AsyncCommand(UnlinkAsync, () => !_busy && _link is not null);
        _cancelSyncCommand = new RelayCommand(() => _syncCancellation?.Cancel(),
            () => _syncCancellation is not null);
        _copyPathCommand = new RelayCommand(CopyPath, () => IsLinked && _clipboard is not null);
        _openFolderCommand = new RelayCommand(OpenFolder, () => IsLinked);
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    public ICommand LinkCommand => _linkCommand;
    public ICommand SyncCommand => _syncCommand;
    public ICommand UnlinkCommand => _unlinkCommand;
    public ICommand CancelSyncCommand => _cancelSyncCommand;
    /// <summary>Copies the linked repository's folder path to the clipboard.</summary>
    public ICommand CopyPathCommand => _copyPathCommand;
    /// <summary>Opens the linked repository's folder in File Explorer.</summary>
    public ICommand OpenFolderCommand => _openFolderCommand;
    public bool CanCancelSync => _syncCancellation is not null;

    /// <summary>
    /// Whether the card shows one status row instead of the repository's details: while it is linked and
    /// nothing needs doing, also during a sync. An unlinked Project or a pending action shows the details,
    /// and a failed sync opens them as Details would.
    /// </summary>
    public bool IsCompact => IsLinked && !HasPendingAction && !_showDetails;

    /// <summary>Whether the details can be folded back into the status row.</summary>
    public bool CanHideDetails => IsLinked && !HasPendingAction && _showDetails;

    /// <summary>Whether the details fold under a Details header: while linked and nothing needs doing.</summary>
    public bool CanFoldDetails => IsLinked && !HasPendingAction;

    /// <summary>Gets or sets whether the folded details are shown.</summary>
    public bool ShowDetails
    {
        get => _showDetails;
        set
        {
            if (_showDetails == value) return;
            _showDetails = value;
            Notify();
        }
    }

    /// <summary>Shows or hides the repository's details while the card would be compact.</summary>
    public ICommand ToggleDetailsCommand => _toggleDetailsCommand ??= new RelayCommand(() =>
    {
        _showDetails = !_showDetails;
        Notify();
    });

    private RelayCommand? _toggleDetailsCommand;
    public bool IsLinked => _link is not null && _link.SyncStatus != "RemoteDeletedLocalKept";
    public bool IsBusy => _busy;
    public string RepositoryPath => IsLinked ? _link!.RepositoryPath : "No repository linked";
    public string Branch => !IsLinked ? string.Empty : "Branch: " + _link!.Branch;
    public string Upstream => !IsLinked ? string.Empty : _link!.UpstreamIdentity is null
        ? "Local only (no upstream)" : "Upstream: " + _link.UpstreamIdentity.Split(':', 2)[0];
    /// <summary>The Project whose repository this card shows; its sync icon follows it.</summary>
    public Guid ProjectId => _projectId.Value;
    private ProjectSyncState CurrentState
    {
        get
        {
            ProjectSyncState? state = _autoSync?.GetState(_projectId);
            return state is { Kind: not ProjectSyncStateKind.Unlinked } ? state :
                _link is null ? new(ProjectSyncStateKind.Unlinked, "No repository linked.") :
                ProjectAutoSyncService.FromLink(_link);
        }
    }
    public string LastResult => IsLinked ? CurrentState.LastResult :
        _link?.LastResult ?? "Select an existing clean repository to link this Project.";
    public bool HasLastSyncTiming => _lastTiming is not null;
    public string LastSyncTiming
    {
        get
        {
            if (_lastTiming is null) return string.Empty;
            return $"Last sync: {_lastTiming.Total.TotalSeconds:0.0}s.";
        }
    }
    public string PendingAction
    {
        get
        {
            if (_editGate?.WaitingProjectId == _projectId.Value)
                return "Sync is waiting for the unfinished edit to be saved or closed.";
            string action = CurrentState.Kind switch
            {
                ProjectSyncStateKind.DeletionApproval or ProjectSyncStateKind.Conflict =>
                    "Open this Project and use Sync now to review the change.",
                ProjectSyncStateKind.AuthenticationRequired =>
                    "Repair Git access outside EntityTracker, then use Sync now.",
                ProjectSyncStateKind.ConfigurationInvalid =>
                    "Repair or relink the checkout outside EntityTracker, then use Sync now.",
                ProjectSyncStateKind.UpdatePaused =>
                    "Update EntityTracker or restore access to the app release check.",
                ProjectSyncStateKind.Failed => "Check the repository and use Sync now to retry.",
                ProjectSyncStateKind.Offline =>
                    "Check the network connection. Sync tries again automatically, or use Sync now.",
                _ => string.Empty
            };
            if (action.Length > 0) return action;
            return _link?.SyncStatus switch
            {
                "Pending" => "Sync now to create the initial snapshot commit.",
                "PendingPush" => "A local commit is waiting for push. Retry sync after checking Git access.",
                "PendingRemote" => "The upstream advanced during sync. Retry to validate its changes.",
                "RemoteDeletedLocalKept" => "The shared repository Project was deleted. Local changes were kept; this Project is unlinked.",
                _ => string.Empty
            };
        }
    }
    public bool HasPendingAction => !string.IsNullOrEmpty(PendingAction);
    public bool HasNoPendingAction => !HasPendingAction;

    public async Task RefreshAsync(CancellationToken token = default)
    {
        try
        {
            _link = await _service.GetLinkAsync(_projectId, token);
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            _logger?.LogError(error, "The repository link of Project {ProjectId} could not be loaded.", _projectId.Value);
            ShowFailure("Repository link status could not be loaded: " + error.Message);
        }
        Notify();
    }

    private async Task LinkAsync()
    {
        string? path = _picker.Pick();
        if (path is null) return;
        // Git and snapshot work runs on a background thread, so the window keeps redrawing.
        await ExecuteAsync(async () => _link = await Task.Run(() => _service.LinkAsync(_projectId, path)));
    }

    private async Task SyncAsync(NotificationItem? existingNotice = null)
    {
        if (_busy) return;
        _busy = true;
        _autoSync?.BeginManual(_projectId);
        _autoSync?.ReportManual(_projectId, new(ProjectSyncStateKind.Syncing,
            "Manual sync is running…", DateTimeOffset.UtcNow));
        NotificationItem? notice = existingNotice ?? _notifications?.FindActionForProject(_projectId);
        if (notice is null) notice = _notifications?.BeginProgress("Project sync",
            "Checking for unfinished edits…", _projectId);
        else _notifications?.Restart(notice, "Checking for unfinished edits…");
        void OnWaitingChanged(object? sender, EventArgs args)
        {
            if (_editGate?.WaitingProjectId == _projectId.Value && notice is not null)
                _notifications?.Progress(notice, "Waiting for the unfinished edit to be saved or closed…");
        }
        if (_editGate is not null) _editGate.WaitingChanged += OnWaitingChanged;
        Notify();
        using CancellationTokenSource cancellation = new();
        _syncCancellation = cancellation;
        Notify();
        try
        {
            IProgress<ProjectSyncPhase>? progress = notice is null ? null :
                new ProjectSyncProgressReporter(phase =>
                    _notifications?.Progress(notice, NotificationCenter.DescribeProjectSyncPhase(phase)));
            IProgress<ProjectSyncTiming> timing = new ProjectSyncTimingReporter(RecordTiming);
            // The sync runs on a background thread, as automatic sync does, so the progress notice and
            // the turning sync icon keep moving; its dialogs and progress come back to the UI thread.
            try { _link = await Task.Run(() => _service.SyncNowAsync(_projectId, cancellation.Token, progress, timing)); }
            catch (ProjectNameCollisionException collision)
            {
                _logger?.LogInformation(collision, "The remote Project's name is already used here; asking for a local name.");
                string? name = ProjectLocalNameDialog.Prompt(System.Windows.Application.Current.MainWindow,
                    collision.ConflictingName);
                if (name is null)
                {
                    if (notice is not null) _notifications?.Complete(notice,
                        "Sync stopped. Choose a local Project name when you retry.",
                        NotificationKind.Information);
                    return;
                }
                _link = await Task.Run(() => _service.SyncNowAsync(_projectId, name, cancellation.Token, progress, timing));
            }
            if (_link is not null) _autoSync?.ReportManual(_projectId,
                ProjectAutoSyncService.FromLink(_link, DateTimeOffset.UtcNow));
            if (notice is not null)
            {
                if (_link?.SyncStatus is "PendingPush" or "PendingRemote")
                    _notifications?.NeedAction(notice, _link.LastResult, "Sync now",
                        () => SyncAsync(notice));
                else
                {
                    _notifications?.DismissProjectActions(_projectId, notice);
                    _notifications?.Complete(notice, _link?.LastResult ?? "Sync complete.",
                        _link?.SyncStatus == "RemoteDeletedLocalKept"
                            ? NotificationKind.Information : NotificationKind.Success);
                }
            }
        }
        catch (OperationCanceledException)
        {
            _logger?.LogInformation("Sync of Project {ProjectId} was cancelled.", _projectId.Value);
            if (_link is not null) _autoSync?.ReportManual(_projectId,
                ProjectAutoSyncService.FromLink(_link));
            if (notice is not null) _notifications?.Complete(notice, "Sync cancelled.",
                NotificationKind.Information);
        }
        catch (ProjectSyncReviewCancelledException)
        {
            _logger?.LogInformation("The sync review of Project {ProjectId} was cancelled.", _projectId.Value);
            if (_link is not null) _autoSync?.ReportManual(_projectId,
                ProjectAutoSyncService.FromLink(_link));
            if (notice is not null) _notifications?.Complete(notice,
                "Sync review was cancelled.", NotificationKind.Information);
        }
        catch (Exception error)
        {
            // The sync notice below carries the error.
            _logger?.LogHandled(error, "Sync of Project {ProjectId} failed.", _projectId.Value);
            _autoSync?.ReportManual(_projectId,
                ProjectAutoSyncService.FromError(error, DateTimeOffset.UtcNow));
            _showDetails = true;
            try { _link = await _service.GetLinkAsync(_projectId); }
            catch (Exception linkError)
            {
                // Keep the original sync error visible.
                _logger?.LogWarning(linkError, "The link of Project {ProjectId} could not be read again after the failed sync.",
                    _projectId.Value);
            }
            if (notice is not null)
            {
                bool review = error is ProjectSyncReviewRequiredException;
                bool retry = _link?.SyncStatus is "PendingPush" or "PendingRemote" ||
                             error is ProjectSyncNetworkException or ProjectSyncRepositoryBusyException;
                _notifications?.NeedAction(notice, error.Message,
                    review ? "Review" : retry ? "Sync now" : "Open project",
                    review || retry ? () => SyncAsync(notice) : () =>
                        _notifications?.NavigateToProjectAsync?.Invoke(_projectId) ?? Task.CompletedTask);
            }
        }
        finally
        {
            if (_editGate is not null) _editGate.WaitingChanged -= OnWaitingChanged;
            _syncCancellation = null;
            _busy = false;
            _autoSync?.EndManual(_projectId);
            Notify();
        }
    }

    private void RecordTiming(ProjectSyncTiming timing)
    {
        _logger?.LogInformation(
            "Project sync timing: outcome={Outcome} totalMs={TotalMs} stages={Stages} networkFetchMs={NetworkMs} gitSnapshotReadMs={SnapshotReadMs} snapshotFiles={SnapshotFiles} reusedSnapshots={ReusedSnapshots} blobReadProcesses={BlobReadProcesses}",
            timing.Outcome, timing.Total.TotalMilliseconds,
            string.Join(", ", timing.Stages.OrderBy(stage => stage.Key)
                .Select(stage => $"{stage.Key}={stage.Value.TotalMilliseconds:0}")),
            timing.NetworkFetch.TotalMilliseconds, timing.GitSnapshotRead.TotalMilliseconds,
            timing.GitSnapshotFileCount, timing.ReusedSnapshots, timing.BlobReadProcesses);
        ShowTiming(timing);
    }

    internal void ShowTiming(ProjectSyncTiming timing)
    {
        _lastTiming = timing;
        _saveTiming?.Invoke(timing);
        Notify();
    }

    private void CopyPath()
    {
        if (!IsLinked || _clipboard is null) return;
        string path = _link!.RepositoryPath;
        try
        {
            _clipboard.SetText(path);
            _notifications?.Show("Project repository", "Copied the repository path.", NotificationKind.Success);
        }
        catch (Exception error)
        {
            _logger?.LogHandled(error, "The repository path of Project {ProjectId} could not be copied.", _projectId.Value);
            ShowFailure("The repository path could not be copied. Try again.");
        }
    }

    private void OpenFolder()
    {
        if (!IsLinked) return;
        string path = _link!.RepositoryPath;
        try
        {
            if (!Directory.Exists(path)) throw new DirectoryNotFoundException($"The folder {path} does not exist.");
            _openFolder(path);
        }
        catch (Exception error)
        {
            _logger?.LogHandled(error, "The repository folder of Project {ProjectId} could not be opened.", _projectId.Value);
            ShowFailure($"The repository folder could not be opened. It is {path}.");
        }
    }

    private static void OpenInExplorer(string folder) =>
        Process.Start(new ProcessStartInfo("explorer.exe", $"\"{folder}\"") { UseShellExecute = true })?.Dispose();

    /// <summary>Shows a link as if it had been loaded; for tests.</summary>
    internal void ShowLink(ProjectSyncLink? link)
    {
        _link = link;
        Notify();
    }

    private Task UnlinkAsync() => ExecuteAsync(async () =>
    {
        await _service.UnlinkAsync(_projectId);
        _link = null;
        _lastTiming = null;
        _saveTiming?.Invoke(null);
        _notifications?.DismissProjectActions(_projectId);
        _autoSync?.ReportUnlinked(_projectId);
    });

    private async Task ExecuteAsync(Func<Task> action)
    {
        _busy = true;
        Notify();
        try { await action(); }
        catch (Exception error)
        {
            _logger?.LogHandled(error, "A repository action on Project {ProjectId} failed.", _projectId.Value);
            ShowFailure(error.Message);
        }
        finally { _busy = false; Notify(); }
    }

    private void ShowFailure(string message) =>
        _notifications?.Show("Project repository", message, NotificationKind.Failure);

    private void Notify()
    {
        foreach (string name in new[] { nameof(IsLinked), nameof(IsBusy), nameof(RepositoryPath),
                     nameof(Branch), nameof(Upstream), nameof(LastResult), nameof(LastSyncTiming),
                     nameof(HasLastSyncTiming), nameof(PendingAction),
                     nameof(HasPendingAction), nameof(HasNoPendingAction), nameof(CanCancelSync), nameof(IsCompact),
                     nameof(CanHideDetails), nameof(CanFoldDetails), nameof(ShowDetails) })
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
        _linkCommand.NotifyCanExecuteChanged();
        _syncCommand.NotifyCanExecuteChanged();
        _unlinkCommand.NotifyCanExecuteChanged();
        _cancelSyncCommand.NotifyCanExecuteChanged();
        _copyPathCommand.NotifyCanExecuteChanged();
        _openFolderCommand.NotifyCanExecuteChanged();
    }

    private void OnAutoSyncStateChanged(object? sender, ProjectId projectId)
    {
        if (projectId != _projectId) return;
        var dispatcher = System.Windows.Application.Current?.Dispatcher;
        if (dispatcher is null || dispatcher.CheckAccess()) Notify();
        else if (!dispatcher.HasShutdownStarted) dispatcher.BeginInvoke(Notify);
    }

    public void Dispose()
    {
        if (_autoSync is not null) _autoSync.StateChanged -= OnAutoSyncStateChanged;
    }
}

public sealed class ProjectRepositoryCardViewModelFactory(
    ProjectGitSyncService service, IProjectRepositoryFolderPicker picker,
    WpfProjectUnsavedEditsGate? editGate = null, NotificationCenter? notifications = null,
    ILogger<ProjectRepositoryCardViewModel>? logger = null,
    ProjectAutoSyncService? autoSync = null,
    IClipboardService? clipboard = null)
{
    private readonly Dictionary<Guid, ProjectSyncTiming> _timings = [];

    public ProjectRepositoryCardViewModel Create(ProjectId projectId) =>
        new(projectId, service, picker, editGate, notifications, logger,
            _timings.GetValueOrDefault(projectId.Value), timing =>
            {
                if (timing is null) _timings.Remove(projectId.Value);
                else _timings[projectId.Value] = timing;
            }, autoSync, clipboard);
}

internal sealed class ProjectSyncTimingReporter(Action<ProjectSyncTiming> report)
    : IProgress<ProjectSyncTiming>
{
    public void Report(ProjectSyncTiming value)
    {
        var dispatcher = System.Windows.Application.Current?.Dispatcher;
        if (dispatcher is null || dispatcher.CheckAccess()) report(value);
        else dispatcher.BeginInvoke(() => report(value));
    }
}
