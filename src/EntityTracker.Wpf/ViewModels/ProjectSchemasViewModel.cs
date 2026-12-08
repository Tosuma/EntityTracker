using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows.Input;

using EntityTracker.Application.Schemas;
using EntityTracker.Domain;
using EntityTracker.Wpf.Commands;
using EntityTracker.Wpf.Services;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace EntityTracker.Wpf.ViewModels;

/// <summary>A schema card on the Schemas page.</summary>
public sealed record SchemaCard(Schema Schema, int EntityCount)
{
    public string Name => Schema.Name;
    public string EntityCountText => EntityCount == 1 ? "1 entity" : $"{EntityCount} entities";
    public string UpdatedText => $"Updated {Schema.UpdatedAtUtc.ToLocalTime():d MMM yyyy}";
}

/// <summary>
/// The Schemas page, opened from the Project dashboard: the Project's schemas as cards, and the schema
/// editor for the one that is open. Creating, renaming and recycling go through the catalog dialogs.
/// </summary>
public sealed class ProjectSchemasViewModel : INotifyPropertyChanged
{
    private readonly SchemaManagementService _management;
    private readonly SchemaEditingService _editing;
    private readonly SchemaTrackerService? _trackers;
    private readonly CatalogManagementViewModel _catalog;
    private readonly NotificationCenter? _notifications;
    private readonly Func<string, bool>? _confirmDiscard;
    private readonly ILogger _logger;
    private SchemaEditorViewModel? _editor;
    private bool _isLoading;

    public ProjectSchemasViewModel(Project project, SchemaManagementService management,
        SchemaEditingService editing, CatalogManagementViewModel catalog, NotificationCenter? notifications = null,
        Func<string, bool>? confirmDiscard = null, ILogger? logger = null, SchemaTrackerService? trackers = null,
        SchemaImportViewModel? import = null)
    {
        Import = import;
        if (import is not null)
        {
            import.Imported += OnImported;
            import.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(SchemaImportViewModel.IsOpen)) OnPropertyChanged(nameof(IsDialogOpen));
            };
        }

        _trackers = trackers;
        _logger = logger ?? NullLogger.Instance;
        _confirmDiscard = confirmDiscard;
        ArgumentNullException.ThrowIfNull(project);
        Project = project;
        _management = management;
        _editing = editing;
        _catalog = catalog;
        _notifications = notifications;
        Schemas = [];
        CreateSchemaCommand = new RelayCommand(() => _catalog.OpenCreateSchema(Project));
        OpenSchemaCommand = new AsyncCommand<SchemaCard>(card => OpenAsync(card.Schema.Id), card => card is not null);
        BackToListCommand = new RelayCommand(BackToList);
        ImportSchemaCommand = new AsyncCommand(() => Import!.StartNewAsync(Project), () => CanImport);
        ImportIntoSchemaCommand = new AsyncCommand(
            () => Editor is { } editor ? Import!.StartAsync(editor.Schema) : Task.CompletedTask, () => CanImport);
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public Project Project { get; }
    public string ProjectName => Project.Name;
    public ObservableCollection<SchemaCard> Schemas { get; }
    public bool HasSchemas => Schemas.Count > 0;
    public bool ShowEmptyState => !HasSchemas && !_isLoading;

    /// <summary>The open schema's editor; null while the page lists the schemas.</summary>
    public SchemaEditorViewModel? Editor
    {
        get => _editor;
        private set
        {
            if (ReferenceEquals(_editor, value)) return;
            if (_editor is not null) _editor.PropertyChanged -= OnEditorPropertyChanged;
            _editor = value;
            if (_editor is not null) _editor.PropertyChanged += OnEditorPropertyChanged;
            OnPropertyChanged();
            OnPropertyChanged(nameof(IsEditing));
            OnPropertyChanged(nameof(IsListing));
            OnPropertyChanged(nameof(IsDialogOpen));
        }
    }

    public bool IsEditing => Editor is not null;

    /// <summary>Whether a dialog of the page is open: the import, or the open schema's entity dialog or push review.</summary>
    public bool IsDialogOpen => Import?.IsOpen == true || Editor?.IsDialogOpen == true;

    /// <summary>Imports a file into a schema or as a new one; null where importing isn't offered.</summary>
    public SchemaImportViewModel? Import { get; }

    public bool CanImport => Import is not null;

    private void OnEditorPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(SchemaEditorViewModel.IsDialogOpen))
            OnPropertyChanged(nameof(IsDialogOpen));
    }
    public bool IsListing => Editor is null;

    /// <summary>Whether the open schema's form has changes that are not saved.</summary>
    public bool HasUnsavedChanges => Editor?.HasUnsavedChanges == true;

    public ICommand CreateSchemaCommand { get; }
    public ICommand OpenSchemaCommand { get; }
    public ICommand BackToListCommand { get; }
    public ICommand ImportSchemaCommand { get; }
    public ICommand ImportIntoSchemaCommand { get; }

    public void RenameSchema(Schema schema) => _catalog.OpenRenameSchema(schema);

    public void ChangeNamingStyle(Schema schema) => _catalog.OpenSchemaNamingStyle(schema);

    public void RecycleSchema(Schema schema) => _catalog.RequestRecycle(schema);

    public void DiscardChanges() => Editor?.DiscardChanges();

    /// <summary>Reads the schemas again; an open schema that was recycled or purged closes.</summary>
    public async Task RefreshAsync(CancellationToken cancellationToken = default)
    {
        _isLoading = true;
        try
        {
            IReadOnlyList<SchemaSummary> summaries = await _management.GetByProjectAsync(Project.Id, cancellationToken);
            Schemas.Clear();
            foreach (SchemaSummary summary in summaries
                         .Where(static summary => summary.Schema.LifecycleState == CatalogLifecycleState.Active)
                         .OrderBy(static summary => summary.Schema.Name, StringComparer.CurrentCultureIgnoreCase))
                Schemas.Add(new SchemaCard(summary.Schema, summary.EntityCount));

            if (Editor is { } editor)
            {
                if (Schemas.Any(card => card.Schema.Id == editor.Schema.Id))
                    await editor.ReloadAsync(cancellationToken);
                else
                    Editor = null;
            }
        }
        finally
        {
            _isLoading = false;
            OnPropertyChanged(nameof(HasSchemas));
            OnPropertyChanged(nameof(ShowEmptyState));
        }
    }

    public async Task OpenAsync(SchemaId schemaId, CancellationToken cancellationToken = default)
    {
        try
        {
            SchemaEditorViewModel editor = new(await _editing.GetContentAsync(schemaId, cancellationToken),
                _editing, _notifications, _logger, _trackers);
            await editor.RefreshPushAsync(cancellationToken);
            Editor = editor;
        }
        catch (InvalidOperationException exception)
        {
            _logger.LogWarning(exception, "A schema could not be opened.");
            _notifications?.Show("Schema could not be opened", exception.Message, NotificationKind.Failure);
            await RefreshAsync(cancellationToken);
        }
    }

    public void CloseEditor() => Editor = null;

    /// <summary>After an import the schema it went into is opened, or read again when it is open.</summary>
    private async void OnImported(object? sender, SchemaId schemaId)
    {
        await RefreshAsync();
        await OpenAsync(schemaId);
    }

    /// <summary>Goes back to the list, asking first when the open entity has unsaved changes.</summary>
    public void BackToList()
    {
        if (HasUnsavedChanges && _confirmDiscard?.Invoke("The schema entity has unsaved changes.") == false)
            return;
        CloseEditor();
    }

    private void OnPropertyChanged([CallerMemberName] string? propertyName = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
}
