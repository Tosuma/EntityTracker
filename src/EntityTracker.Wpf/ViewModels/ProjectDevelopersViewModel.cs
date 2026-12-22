using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows.Input;
using EntityTracker.Application.Projects;
using EntityTracker.Domain;
using EntityTracker.Wpf.Commands;
using EntityTracker.Wpf.Services;
using EntityTracker.Application.Diagnostics;
using Microsoft.Extensions.Logging;

namespace EntityTracker.Wpf.ViewModels;

public sealed class ProjectDevelopersViewModel : INotifyPropertyChanged
{
    private static readonly ILogger Logger = AppLogging.CreateLogger<ProjectDevelopersViewModel>();

    private readonly ProjectDeveloperService _service;
    private readonly ProjectId _projectId;
    private readonly Func<ProjectId, Task>? _onPersisted;
    private readonly AsyncCommand _saveCommand;
    private readonly AsyncCommand _confirmRetireCommand;
    private readonly AsyncCommand _createAnotherCommand;
    private IReadOnlyList<ProjectDeveloper> _all = [];
    private IReadOnlyList<ProjectDeveloper> _available = [];
    private IReadOnlyList<ProjectDeveloper> _retired = [];
    private DeveloperId? _editingId;
    private string _initials = string.Empty;
    private string _displayName = string.Empty;
    private string _baselineInitials = string.Empty;
    private string _baselineDisplayName = string.Empty;
    private string _searchQuery = string.Empty;
    private readonly NotificationCenter? _notifications;
    private bool _hasError;
    private bool _isBusy;
    private bool _isRetiredDialogOpen;
    private bool _isFormOpen;
    private string _errorMessage = string.Empty;
    private ProjectDeveloper? _pendingRetirement;

    public ProjectDevelopersViewModel(ProjectId projectId, ProjectDeveloperService service,
        Func<ProjectId, Task>? onPersisted = null, NotificationCenter? notifications = null)
    {
        _projectId = projectId;
        _notifications = notifications;
        _service = service;
        _onPersisted = onPersisted;
        EditCommand = new RelayCommand<ProjectDeveloper>(Edit, _ => !IsBusy && !HasUnsavedForm);
        CancelCommand = new RelayCommand(Cancel, () => !IsBusy);
        _saveCommand = new AsyncCommand(() => SaveAsync(),
            () => !IsBusy && !string.IsNullOrWhiteSpace(Initials));
        _createAnotherCommand = new AsyncCommand(() => SaveAsync(keepOpen: true),
            () => !IsBusy && !IsEditing && !string.IsNullOrWhiteSpace(Initials));
        OpenNewCommand = new RelayCommand(OpenNew, () => !IsBusy);
        RetireCommand = new RelayCommand<ProjectDeveloper>(BeginRetirement,
            developer => !IsBusy && !developer.IsRetired);
        _confirmRetireCommand = new AsyncCommand(ConfirmRetirementAsync,
            () => !IsBusy && _pendingRetirement is not null);
        CancelRetirementCommand = new RelayCommand(CancelRetirement,
            () => IsRetirementOpen && !IsBusy);
        OpenRetiredCommand = new RelayCommand(OpenRetired, () => !IsBusy);
        CloseRetiredCommand = new RelayCommand(CloseRetired,
            () => IsRetiredDialogOpen && !IsBusy);
        RestoreCommand = new AsyncCommand<ProjectDeveloper>(
            developer => SetRetiredAsync(developer, false),
            developer => !IsBusy && developer.IsRetired);
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    public ProjectId ProjectId => _projectId;
    public IReadOnlyList<ProjectDeveloper> Available => _available;
    public IReadOnlyList<ProjectDeveloper> Retired => _retired;
    public bool HasAvailable => Available.Count > 0;
    public bool HasRetired => Retired.Count > 0;
    public bool ShowNoRetired => !HasRetired;
    public bool IsRetiredDialogOpen
    {
        get => _isRetiredDialogOpen;
        private set { if (Set(ref _isRetiredDialogOpen, value)) NotifyCommands(); }
    }
    public bool IsEditing => _editingId is not null;
    public bool IsNew => _editingId is null;

    /// <summary>Whether the developer dialog is open, for a new developer or an edit.</summary>
    public bool IsFormOpen
    {
        get => _isFormOpen;
        private set { if (Set(ref _isFormOpen, value)) NotifyCommands(); }
    }

    /// <summary>Why the last save failed, shown in the dialog; empty when it didn't.</summary>
    public string ErrorMessage { get => _errorMessage; private set => Set(ref _errorMessage, value); }
    public bool HasUnsavedForm => Initials != _baselineInitials || DisplayName != _baselineDisplayName;
    public bool IsBusy { get => _isBusy; private set { if (Set(ref _isBusy, value)) NotifyCommands(); } }
    /// <summary>Gets whether the last save failed; the reason is in the sidebar notification center.</summary>
    public bool HasError { get => _hasError; private set => Set(ref _hasError, value); }
    public bool IsRetirementOpen => _pendingRetirement is not null;
    public string PendingRetirementInitials => _pendingRetirement?.Initials ?? string.Empty;
    /// <summary>
    /// What retiring does: it can be undone, so it is confirmed once instead of by typing the initials.
    /// </summary>
    public string PendingRetirementMessage => _pendingRetirement is not { } developer ? string.Empty :
        $"{DeveloperLabel(developer)} will no longer be offered when assigning developers. Entities already " +
        "assigned to them keep the assignment and its history. You can restore them from Retired developers.";
    public string EditorTitle => _editingId is null ? "New developer" : "Edit developer";
    public string SaveLabel => IsEditing ? "Save changes" : "Create developer";
    public string ResetLabel => IsEditing ? "Cancel edit" : "Clear";
    public string Initials
    {
        get => _initials;
        set { if (Set(ref _initials, value ?? string.Empty)) FormChanged(); }
    }
    public string DisplayName
    {
        get => _displayName;
        set { if (Set(ref _displayName, value ?? string.Empty)) FormChanged(); }
    }
    public string SearchQuery
    {
        get => _searchQuery;
        set { if (Set(ref _searchQuery, value ?? string.Empty)) Filter(); }
    }

    public ICommand EditCommand { get; }
    public ICommand CancelCommand { get; }
    public ICommand SaveCommand => _saveCommand;
    public ICommand CreateAnotherCommand => _createAnotherCommand;
    public ICommand OpenNewCommand { get; }
    public ICommand RetireCommand { get; }
    public ICommand ConfirmRetirementCommand => _confirmRetireCommand;
    public ICommand CancelRetirementCommand { get; }
    public ICommand OpenRetiredCommand { get; }
    public ICommand CloseRetiredCommand { get; }
    public ICommand RestoreCommand { get; }

    public async Task RefreshAsync(CancellationToken cancellationToken = default)
    {
        _all = await _service.ListAsync(_projectId, cancellationToken);
        Filter();
    }

    public void New()
    {
        CloseRetired();
        CancelRetirement();
        _editingId = null;
        _baselineInitials = string.Empty;
        _baselineDisplayName = string.Empty;
        Initials = string.Empty;
        DisplayName = string.Empty;
        HasError = false;
        ErrorMessage = string.Empty;
        FormModeChanged();
        NotifyCommands();
    }

    /// <summary>Opens the dialog for a new developer.</summary>
    public void OpenNew()
    {
        if (IsBusy) return;
        New();
        IsFormOpen = true;
    }

    public void Edit(ProjectDeveloper developer)
    {
        if (HasUnsavedForm || IsBusy) return;
        CloseRetired();
        CancelRetirement();
        _editingId = developer.Id;
        _baselineInitials = developer.Initials;
        _baselineDisplayName = developer.DisplayName;
        Initials = developer.Initials;
        DisplayName = developer.DisplayName;
        HasError = false;
        ErrorMessage = string.Empty;
        FormModeChanged();
        NotifyCommands();
        IsFormOpen = true;
    }

    /// <summary>Closes the dialog without saving.</summary>
    public void Cancel()
    {
        New();
        IsFormOpen = false;
    }

    /// <summary>
    /// Saves the dialog's developer. It closes afterwards, or with <paramref name="keepOpen"/> starts again
    /// for the next new developer; when the save fails it stays open with the reason.
    /// </summary>
    public async Task SaveAsync(bool keepOpen = false)
    {
        if (IsBusy || string.IsNullOrWhiteSpace(Initials)) return;
        IsBusy = true;
        HasError = false;
        ErrorMessage = string.Empty;
        try
        {
            if (_editingId is null)
                await _service.CreateAsync(_projectId, Initials, DisplayName);
            else
                await _service.ChangeDetailsAsync(_projectId, _editingId, Initials, DisplayName);
            New();
            IsFormOpen = keepOpen;
            await RefreshAsync();
            if (_onPersisted is not null) await _onPersisted(_projectId);
        }
        catch (Exception exception) when (exception is ArgumentException or InvalidOperationException)
        {
            Logger.LogWarning(exception, "A Developer change was not saved.");
            ReportError(exception.Message);
        }
        finally { IsBusy = false; NotifyCommands(); }
    }

    public async Task SetRetiredAsync(ProjectDeveloper developer, bool retired)
    {
        if (IsBusy) return;
        IsBusy = true;
        HasError = false;
        try
        {
            await _service.SetRetiredAsync(_projectId, developer.Id, retired);
            await RefreshAsync();
            if (_onPersisted is not null) await _onPersisted(_projectId);
        }
        catch (InvalidOperationException exception)
        {
            Logger.LogWarning(exception, "A Developer could not be retired or restored.");
            ReportError(exception.Message);
        }
        finally { IsBusy = false; NotifyCommands(); }
    }

    public void BeginRetirement(ProjectDeveloper developer)
    {
        if (IsBusy || developer.IsRetired) return;
        _pendingRetirement = developer;
        OnPropertyChanged(nameof(IsRetirementOpen));
        OnPropertyChanged(nameof(PendingRetirementInitials));
        OnPropertyChanged(nameof(PendingRetirementMessage));
        NotifyCommands();
    }

    public void CancelRetirement()
    {
        if (_pendingRetirement is null) return;
        _pendingRetirement = null;
        OnPropertyChanged(nameof(IsRetirementOpen));
        OnPropertyChanged(nameof(PendingRetirementInitials));
        OnPropertyChanged(nameof(PendingRetirementMessage));
        NotifyCommands();
    }

    private static string DeveloperLabel(ProjectDeveloper developer) =>
        string.IsNullOrWhiteSpace(developer.DisplayName)
            ? developer.Initials
            : $"{developer.Initials} — {developer.DisplayName}";

    public void OpenRetired() => IsRetiredDialogOpen = true;

    public void CloseRetired() => IsRetiredDialogOpen = false;

    public async Task ConfirmRetirementAsync()
    {
        ProjectDeveloper? developer = _pendingRetirement;
        if (developer is null || IsBusy) return;
        await SetRetiredAsync(developer, true);
        if (!HasError)
        {
            CancelRetirement();
            if (_editingId == developer.Id) Cancel();
        }
    }

    private void Filter()
    {
        string query = SearchQuery.Trim();
        IEnumerable<ProjectDeveloper> matches = _all.Where(d => query.Length == 0 ||
            d.Initials.Contains(query, StringComparison.OrdinalIgnoreCase) ||
            d.DisplayName.Contains(query, StringComparison.OrdinalIgnoreCase));
        _available = matches.Where(d => !d.IsRetired)
            .OrderBy(d => d.Initials, StringComparer.OrdinalIgnoreCase).ThenBy(d => d.Id.Value).ToArray();
        _retired = matches.Where(d => d.IsRetired)
            .OrderBy(d => d.Initials, StringComparer.OrdinalIgnoreCase).ThenBy(d => d.Id.Value).ToArray();
        OnPropertyChanged(nameof(Available));
        OnPropertyChanged(nameof(Retired));
        OnPropertyChanged(nameof(HasAvailable));
        OnPropertyChanged(nameof(HasRetired));
        OnPropertyChanged(nameof(ShowNoRetired));
    }

    private void NotifyCommands()
    {
        _saveCommand.NotifyCanExecuteChanged();
        _createAnotherCommand.NotifyCanExecuteChanged();
        ((RelayCommand)OpenNewCommand).NotifyCanExecuteChanged();
        ((RelayCommand)CancelCommand).NotifyCanExecuteChanged();
        ((RelayCommand<ProjectDeveloper>)EditCommand).NotifyCanExecuteChanged();
        ((RelayCommand<ProjectDeveloper>)RetireCommand).NotifyCanExecuteChanged();
        ((AsyncCommand<ProjectDeveloper>)RestoreCommand).NotifyCanExecuteChanged();
        _confirmRetireCommand.NotifyCanExecuteChanged();
        ((RelayCommand)CancelRetirementCommand).NotifyCanExecuteChanged();
        ((RelayCommand)OpenRetiredCommand).NotifyCanExecuteChanged();
        ((RelayCommand)CloseRetiredCommand).NotifyCanExecuteChanged();
    }

    private void FormChanged()
    {
        OnPropertyChanged(nameof(HasUnsavedForm));
        NotifyCommands();
    }

    private void FormModeChanged()
    {
        OnPropertyChanged(nameof(IsEditing));
        OnPropertyChanged(nameof(IsNew));
        OnPropertyChanged(nameof(EditorTitle));
        OnPropertyChanged(nameof(SaveLabel));
        OnPropertyChanged(nameof(ResetLabel));
        OnPropertyChanged(nameof(HasUnsavedForm));
    }

    private void ReportError(string message)
    {
        HasError = true;
        ErrorMessage = message;
        _notifications?.Show("Developers", message, NotificationKind.Failure);
    }

    private bool Set<T>(ref T field, T value, [CallerMemberName] string? property = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return false;
        field = value;
        OnPropertyChanged(property);
        return true;
    }

    private void OnPropertyChanged([CallerMemberName] string? property = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(property));
}
