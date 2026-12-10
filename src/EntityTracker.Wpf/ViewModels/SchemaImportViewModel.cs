using System.Collections.ObjectModel;
using System.IO;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows.Input;

using EntityTracker.Application;
using EntityTracker.Application.Schemas;
using EntityTracker.Domain;
using EntityTracker.Wpf.Commands;
using EntityTracker.Wpf.Services;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

using static EntityTracker.Application.EntityNameText;

namespace EntityTracker.Wpf.ViewModels;

/// <summary>
/// One change of an import, decided with Apply or Skip; neither is preselected. A change another decision
/// settles is locked and says why: a dependency on a skipped new entity is skipped with it, and removing an
/// entity removes the dependencies on it.
/// </summary>
public sealed class SchemaImportChangeItem : INotifyPropertyChanged
{
    private readonly SchemaImportViewModel _owner;

    internal SchemaImportChangeItem(SchemaImportViewModel owner, SchemaImportChange change)
    {
        _owner = owner;
        Change = change;
        SentenceText = Describe(change);
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public SchemaImportChange Change { get; }
    public string Key => Change.Key;
    public EntityNameText SentenceText { get; }
    public string Sentence => SentenceText.PlainText;

    /// <summary>A unique group for this change's two radio buttons.</summary>
    public string ChoiceGroup { get; } = Guid.NewGuid().ToString("N");

    public bool IsApplied
    {
        get => _owner.Decision(this) == true;
        set { if (value) _owner.Decide(this, true); }
    }

    public bool IsSkipped
    {
        get => _owner.Decision(this) == false;
        set { if (value) _owner.Decide(this, false); }
    }

    public bool IsDecided => _owner.Decision(this) is not null;
    public bool IsLocked => LockReason is not null;
    public bool CanChoose => !IsLocked;
    public EntityNameText? LockReasonText => _owner.LockReason(this);
    public string? LockReason => LockReasonText?.PlainText;
    public bool HasLockReason => IsLocked;
    public string ApplyAutomationName => $"Apply: {Sentence}";
    public string SkipAutomationName => $"Skip: {Sentence}";

    internal void Refresh()
    {
        foreach (string name in new[]
                 {
                     nameof(IsApplied), nameof(IsSkipped), nameof(IsDecided), nameof(IsLocked), nameof(CanChoose),
                     nameof(LockReason), nameof(LockReasonText), nameof(HasLockReason)
                 })
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }

    private static EntityNameText Describe(SchemaImportChange change) => change.Kind switch
    {
        SchemaImportChangeKind.AddEntity => change.WrittenAs is { } written
            ? new("Add ", Name(change.Entity.Name), " (written as ", Name(written), " in the file)")
            : new("Add ", Name(change.Entity.Name)),
        SchemaImportChangeKind.RemoveEntity => change.UsedBy is { Count: > 0 } usedBy
            ? new(["Remove ", Name(change.Entity.Name), ". ", .. JoinNames(usedBy, ", "),
                usedBy.Count == 1 ? " depends on it; " : " depend on it; ", "removing it removes those dependencies too."])
            : new("Remove ", Name(change.Entity.Name), ". It isn't in the file."),
        SchemaImportChangeKind.AddDependency =>
            new("Depends on ", Name(change.Dependency!.Name), change.Dependency.ExistingId is null ? " (new)" : ""),
        SchemaImportChangeKind.RemoveDependency => new("No longer depends on ", Name(change.Dependency!.Name)),
        _ => throw new ArgumentOutOfRangeException(nameof(change))
    };
}

/// <summary>
/// The changes of one entity in the review: a card with a title and a line per change. A card of changed
/// dependencies also shows what the entity depends on now and in the file, so the two can be compared.
/// </summary>
public sealed record SchemaImportCard(
    string Title,
    IReadOnlyList<SchemaImportChangeItem> Changes,
    SchemaImportDependencyComparison? Comparison = null)
{
    public bool HasComparison => Comparison is not null;
    public EntityNameText? NowText => Comparison is { } comparison ? List("Now: ", comparison.Now, " (removed)") : null;

    public EntityNameText? InFileText =>
        Comparison is { } comparison ? List("In the file: ", comparison.InFile, " (added)") : null;

    private static EntityNameText List(string label, IReadOnlyList<SchemaImportDependencyName> names, string changed)
    {
        if (names.Count == 0) return new(label, "Nothing");
        List<EntityNameTextPart> parts = [label];
        foreach (SchemaImportDependencyName name in names)
        {
            if (parts.Count > 1) parts.Add(", ");
            parts.Add(Name(name.Name));
            if (name.IsChanged) parts.Add(changed);
        }

        return new([.. parts]);
    }
}

/// <summary>A section of the review, with Apply all and Skip all for its changes.</summary>
public sealed class SchemaImportSection
{
    internal SchemaImportSection(string title, string description, IReadOnlyList<SchemaImportCard> cards,
        Action<SchemaImportSection, bool> decideAll)
    {
        Title = title;
        Description = description;
        Cards = cards;
        ApplyAllCommand = new RelayCommand(() => decideAll(this, true));
        SkipAllCommand = new RelayCommand(() => decideAll(this, false));
    }

    public string Title { get; }
    public string Description { get; }
    public IReadOnlyList<SchemaImportCard> Cards { get; }
    public IEnumerable<SchemaImportChangeItem> Changes => Cards.SelectMany(static card => card.Changes);
    public ICommand ApplyAllCommand { get; }
    public ICommand SkipAllCommand { get; }
    public string ApplyAllAutomationName => $"Apply all: {Title}";
    public string SkipAllAutomationName => $"Skip all: {Title}";
}

/// <summary>A name in the file that could mean several of the schema's entities, and the choice of which.</summary>
public sealed class SchemaImportAmbiguityItem
{
    private readonly Action<SchemaImportAmbiguityItem, SchemaImportAmbiguityOption> _choose;

    internal SchemaImportAmbiguityItem(SchemaImportAmbiguity ambiguity,
        Action<SchemaImportAmbiguityItem, SchemaImportAmbiguityOption> choose)
    {
        Ambiguity = ambiguity;
        _choose = choose;
        Options =
        [
            .. ambiguity.Candidates.Select(candidate =>
                new SchemaImportAmbiguityOption(this, candidate.Id, new EntityNameText("It is ", Name(candidate.Name)))),
            new SchemaImportAmbiguityOption(this, null, "Add it as a new entity")
        ];
    }

    public SchemaImportAmbiguity Ambiguity { get; }
    public string Title => Ambiguity.FileName;
    public EntityNameText SentenceText => new(["The file's ", Name(Ambiguity.FileName), " matches ",
        .. JoinNames(Ambiguity.Candidates.Select(candidate => candidate.Name), " and "), ". Choose which it is."]);
    public string Sentence => SentenceText.PlainText;
    public string ChoiceGroup { get; } = Guid.NewGuid().ToString("N");
    public IReadOnlyList<SchemaImportAmbiguityOption> Options { get; }

    internal void Choose(SchemaImportAmbiguityOption option) => _choose(this, option);
}

public sealed class SchemaImportAmbiguityOption(SchemaImportAmbiguityItem owner, SchemaEntityId? entityId, EntityNameText label)
{
    public SchemaEntityId? EntityId { get; } = entityId;
    public EntityNameText LabelText { get; } = label;
    public string Label => LabelText.PlainText;
    public string ChoiceGroup => owner.ChoiceGroup;

    public bool IsChosen
    {
        get => false;
        set { if (value) owner.Choose(this); }
    }
}

/// <summary>
/// Importing a CSV or Excel file into a schema, or as a new schema. The dialog first asks how (Full or Partial
/// for an existing schema; a name and naming style for a new one), then reviews every change. Nothing is
/// applied until Import; Cancel discards the import, and asks twice once anything is decided. A new schema has
/// nothing to review, since every change adds to it: Create schema makes it from the whole file at once, and
/// the review opens only to show a file's problems.
/// </summary>
public sealed class SchemaImportViewModel : INotifyPropertyChanged
{
    private readonly SchemaImportService _service;
    private readonly ISchemaImportFilePicker _picker;
    private readonly NotificationCenter? _notifications;
    private readonly ILogger _logger;
    private readonly AsyncCommand _continueCommand;
    private readonly AsyncCommand _importCommand;
    private readonly RelayCommand _cancelCommand;
    private readonly RelayCommand _backCommand;
    private readonly AsyncCommand _chooseFileCommand;
    private readonly Dictionary<string, bool> _decisions = new(StringComparer.Ordinal);
    private readonly Dictionary<string, SchemaEntityId?> _resolutions = new(StringComparer.Ordinal);
    private Dictionary<string, SchemaImportChangeItem> _items = new(StringComparer.Ordinal);
    private Schema? _schema;
    private Project? _project;
    private SchemaImportFile? _file;
    private SchemaImportPlan? _plan;
    private SchemaImportMode? _mode;
    private string _newSchemaName = string.Empty;
    private NamingStyleOption _selectedNamingStyle = NamingStyleOption.For(EntityNamingStyle.AsWritten);
    private bool _isReviewing;
    private bool _isBusy;
    private bool _isConfirmingCancel;
    private string? _errorMessage;

    public SchemaImportViewModel(SchemaImportService service, ISchemaImportFilePicker picker,
        NotificationCenter? notifications = null, ILogger? logger = null)
    {
        _service = service;
        _picker = picker;
        _notifications = notifications;
        _logger = logger ?? NullLogger.Instance;
        Problems = [];
        Ambiguities = [];
        Sections = [];
        Unchanged = [];
        _continueCommand = new AsyncCommand(ContinueAsync, () => !_isBusy && CanContinue);
        _importCommand = new AsyncCommand(ImportAsync, () => !_isBusy && CanImport);
        _cancelCommand = new RelayCommand(Cancel, () => !_isBusy);
        _backCommand = new RelayCommand(Back, () => !_isBusy && _isReviewing);
        _chooseFileCommand = new AsyncCommand(ChooseFileAsync, () => !_isBusy && IsOptionsStep);
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>Raised after an import was applied, with the schema it went into.</summary>
    public event EventHandler<SchemaId>? Imported;

    public bool IsOpen => _schema is not null || _project is not null;
    public bool IsNewSchema => _project is not null;
    public bool IsExistingSchema => _schema is not null;
    public bool IsOptionsStep => IsOpen && !_isReviewing;
    public bool IsReviewStep => IsOpen && _isReviewing;
    public string FileName => _file?.FileName ?? string.Empty;
    public bool HasFile => _file is not null;
    public string FileText => _file is null ? "No file chosen" : _file.FileName;
    public string ChooseFileLabel => _file is null ? "Choose file" : "Choose another file";

    /// <summary>Why the chosen file can't be read, shown above the description of the format.</summary>
    public string? FileProblem => _file?.Problems.FirstOrDefault() is { } problem && _file.Rows.Count == 0
        ? problem
        : null;

    public bool HasFileProblem => FileProblem is not null;

    public string Title => IsNewSchema ? "Import schema" : $"Import into {_schema?.Name}";

    public string Description => IsOptionsStep
        ? $"Choose a file in the format below. Nothing changes until you select {ContinueLabel}."
        : "Decide each change; nothing changes until you select Import.";

    /// <summary>The options step's button: a new schema is created from the file without a review.</summary>
    public string ContinueLabel => IsNewSchema ? "Create schema" : "Review changes";

    // The options step.
    public bool IsFullMode
    {
        get => _mode == SchemaImportMode.Full;
        set { if (value) SetMode(SchemaImportMode.Full); }
    }

    public bool IsPartialMode
    {
        get => _mode == SchemaImportMode.Partial;
        set { if (value) SetMode(SchemaImportMode.Partial); }
    }

    public string NewSchemaName
    {
        get => _newSchemaName;
        set
        {
            if (!SetField(ref _newSchemaName, value ?? string.Empty)) return;
            OnPropertyChanged(nameof(CanContinue));
            _continueCommand.NotifyCanExecuteChanged();
        }
    }

    public IReadOnlyList<NamingStyleOption> NamingStyleOptions => NamingStyleOption.All;

    public NamingStyleOption SelectedNamingStyle
    {
        get => _selectedNamingStyle;
        set => SetField(ref _selectedNamingStyle, value ?? NamingStyleOption.For(EntityNamingStyle.AsWritten));
    }

    /// <summary>How the entities an import into an existing schema adds are named.</summary>
    public string StyleNote => $"New entities are named in the schema's style: {SelectedNamingStyle.Label}.";

    public bool CanContinue => HasFile && !HasFileProblem &&
                               (IsNewSchema ? NewSchemaName.Trim().Length > 0 : _mode is not null);

    // The review step.
    public ObservableCollection<string> Problems { get; }
    public bool HasProblems => Problems.Count > 0;
    public ObservableCollection<SchemaImportAmbiguityItem> Ambiguities { get; }
    public bool HasAmbiguities => Ambiguities.Count > 0;
    public ObservableCollection<SchemaImportSection> Sections { get; }
    public ObservableCollection<SchemaImportUnchanged> Unchanged { get; }
    public bool HasUnchanged => Unchanged.Count > 0;
    public string UnchangedHeader => $"Unchanged ({Unchanged.Count})";

    /// <summary>The file names nothing the schema doesn't already have.</summary>
    public bool HasNothingToImport => _plan is { CanImport: true, Changes.Count: 0 };

    /// <summary>What the review covers and how far it is decided.</summary>
    public string Summary
    {
        get
        {
            if (_plan is not { } plan) return string.Empty;
            string how = IsNewSchema
                ? $"New schema {NewSchemaName.Trim()} from {FileName}"
                : $"{(plan.Mode == SchemaImportMode.Full ? "Full schema" : "Partial update")} from {FileName}";
            how += $" · names of new entities: {EntityNamingStyles.DisplayName(plan.NamingStyle)}";
            if (HasProblems) return how + ". The file can't be imported until these problems are fixed.";
            if (HasNothingToImport) return how + ". The schema already matches the file; there is nothing to import.";
            int total = _items.Count;
            int decided = _items.Values.Count(static item => item.IsDecided);
            string count = total == 1 ? "change" : "changes";
            return $"{how}. {decided} of {total} {count} decided" +
                   (HasAmbiguities ? "; choose what each matching name means first." : ".");
        }
    }

    public bool CanImport => _plan is { CanImport: true, Changes.Count: > 0 } &&
                             _items.Values.All(static item => item.IsDecided);

    public string ImportLabel => IsNewSchema ? "Create schema" : "Import";

    public bool IsConfirmingCancel
    {
        get => _isConfirmingCancel;
        private set
        {
            if (!SetField(ref _isConfirmingCancel, value)) return;
            OnPropertyChanged(nameof(CancelLabel));
        }
    }

    public string CancelLabel => IsConfirmingCancel ? "Confirm cancel" : "Cancel";
    public string CancelWarning => "Nothing from the file will be imported.";

    public string? ErrorMessage
    {
        get => _errorMessage;
        private set
        {
            if (SetField(ref _errorMessage, value)) OnPropertyChanged(nameof(HasError));
        }
    }

    public bool HasError => !string.IsNullOrWhiteSpace(ErrorMessage);

    public ICommand ContinueCommand => _continueCommand;
    public ICommand ImportCommand => _importCommand;
    public ICommand CancelCommand => _cancelCommand;
    public ICommand BackCommand => _backCommand;
    public ICommand ChooseFileCommand => _chooseFileCommand;

    /// <summary>Opens the dialog to import a file into <paramref name="schema"/>, starting with the file's format.</summary>
    public void Start(Schema schema)
    {
        ArgumentNullException.ThrowIfNull(schema);
        Reset();
        _schema = schema;
        _selectedNamingStyle = NamingStyleOption.For(schema.NamingStyle);
        NotifyAll();
    }

    /// <summary>Opens the dialog to make a new schema of <paramref name="project"/> from a file.</summary>
    public void StartNew(Project project)
    {
        ArgumentNullException.ThrowIfNull(project);
        Reset();
        _project = project;
        NotifyAll();
    }

    internal bool? Decision(SchemaImportChangeItem item)
    {
        if (ForcedSkipBy(item) is not null) return false;
        if (ForcedApplyBy(item) is not null) return true;
        return _decisions.TryGetValue(item.Key, out bool applied) ? applied : null;
    }

    internal EntityNameText? LockReason(SchemaImportChangeItem item) =>
        ForcedSkipBy(item) is { } skipped ? new("Skipped because ", Name(skipped.Change.Entity.Name), " is skipped.")
        : ForcedApplyBy(item) is { } applied ? new("Applied because ", Name(applied.Change.Entity.Name), " is removed.")
        : null;

    internal void Decide(SchemaImportChangeItem item, bool applied)
    {
        if (item.IsLocked) return;
        _decisions[item.Key] = applied;
        // Applying a dependency on a new entity adds that entity too.
        if (applied)
            foreach (string required in item.Change.Requires)
                _decisions[required] = true;
        OnDecisionsChanged();
    }

    private SchemaImportChangeItem? ForcedSkipBy(SchemaImportChangeItem item) =>
        item.Change.Requires.Select(key => _items.GetValueOrDefault(key))
            .FirstOrDefault(required => required is not null &&
                                        _decisions.TryGetValue(required.Key, out bool applied) && !applied);

    private SchemaImportChangeItem? ForcedApplyBy(SchemaImportChangeItem item) =>
        item.Change.ImpliedBy.Select(key => _items.GetValueOrDefault(key))
            .FirstOrDefault(implier => implier is not null &&
                                       _decisions.TryGetValue(implier.Key, out bool applied) && applied);


    private async Task ChooseFileAsync()
    {
        string? path = _picker.SelectFile(_service.FilePatterns);
        if (path is null) return;
        await RunAsync(async () =>
        {
            string? previousDefault = _file is null ? null : Path.GetFileNameWithoutExtension(_file.FileName);
            SchemaImportFile file = await _service.ReadAsync(path);
            _file = file;
            // A new schema is named after its file, unless a name was typed.
            if (IsNewSchema && (NewSchemaName.Trim().Length == 0 || NewSchemaName == previousDefault))
                _newSchemaName = Path.GetFileNameWithoutExtension(file.FileName);
            NotifyAll();
        });
    }

    private void SetMode(SchemaImportMode mode)
    {
        if (_mode == mode) return;
        _mode = mode;
        OnPropertyChanged(nameof(IsFullMode));
        OnPropertyChanged(nameof(IsPartialMode));
        OnPropertyChanged(nameof(CanContinue));
        _continueCommand.NotifyCanExecuteChanged();
    }

    private async Task ContinueAsync()
    {
        await RunAsync(async () =>
        {
            await PlanAsync();
            // Everything a new schema gets from the file is added, so there is nothing to decide.
            if (IsNewSchema && _plan is { CanImport: true, Changes.Count: > 0 } plan)
            {
                await ApplyAsync(plan, plan.Changes.Select(static change => change.Key)
                    .ToHashSet(StringComparer.Ordinal));
                return;
            }

            _isReviewing = true;
            NotifyAll();
        });
    }

    private async Task PlanAsync()
    {
        SchemaImportPlan plan = IsNewSchema
            ? SchemaImportService.PlanNew(_file!, SelectedNamingStyle.Style)
            : await _service.PlanAsync(_schema!.Id, _file!, _mode!.Value, _resolutions);
        SetPlan(plan);
    }

    private void SetPlan(SchemaImportPlan plan)
    {
        _plan = plan;
        _items = plan.Changes.ToDictionary(change => change.Key,
            change => new SchemaImportChangeItem(this, change), StringComparer.Ordinal);
        // A decision is kept when the plan is made again, as long as the change is still in it.
        foreach (string key in _decisions.Keys.Where(key => !_items.ContainsKey(key)).ToArray())
            _decisions.Remove(key);

        Problems.Clear();
        foreach (string problem in plan.Problems) Problems.Add(problem);
        Ambiguities.Clear();
        foreach (SchemaImportAmbiguity ambiguity in plan.Ambiguities)
            Ambiguities.Add(new SchemaImportAmbiguityItem(ambiguity, async (_, option) => await ResolveAsync(ambiguity, option)));
        Unchanged.Clear();
        foreach (SchemaImportUnchanged entity in plan.Unchanged) Unchanged.Add(entity);

        Sections.Clear();
        SchemaImportChangeItem[] items = [.. _items.Values];
        AddSection("Removed entities", "These entities aren't in the file. Removing one also removes the dependencies on it.",
            items.Where(static item => item.Change.Kind == SchemaImportChangeKind.RemoveEntity)
                .Select(static item => new SchemaImportCard(item.Change.Entity.Name, [item])));
        AddSection("Changed dependencies", "What these entities depend on differs from the file.",
            items.Where(static item => item.Change.Kind is SchemaImportChangeKind.AddDependency
                                           or SchemaImportChangeKind.RemoveDependency &&
                                       item.Change.Entity.ExistingId is not null)
                .GroupBy(static item => item.Change.Entity.Name)
                .Select(group => new SchemaImportCard(group.Key, group.ToArray(),
                    plan.DependencyComparisons.FirstOrDefault(comparison =>
                        comparison.Entity.ExistingId == group.First().Change.Entity.ExistingId))));
        AddSection("New entities", "The file names these entities; the schema doesn't have them yet.",
            items.Where(static item => item.Change.Kind == SchemaImportChangeKind.AddEntity)
                .Select(item => new SchemaImportCard(item.Change.Entity.Name,
                    [item, .. items.Where(other => other.Change.Kind == SchemaImportChangeKind.AddDependency &&
                                                   other.Change.Entity.ExistingId is null &&
                                                   other.Change.Entity.Key == item.Change.Entity.Key)])));
        OnDecisionsChanged();
    }

    private void AddSection(string title, string description, IEnumerable<SchemaImportCard> cards)
    {
        SchemaImportCard[] list = [.. cards];
        if (list.Length > 0) Sections.Add(new SchemaImportSection(title, description, list, DecideAll));
    }

    private void DecideAll(SchemaImportSection section, bool applied)
    {
        foreach (SchemaImportChangeItem item in section.Changes.Where(static item => !item.IsLocked))
        {
            _decisions[item.Key] = applied;
            if (applied)
                foreach (string required in item.Change.Requires) _decisions[required] = true;
        }

        OnDecisionsChanged();
    }

    private async Task ResolveAsync(SchemaImportAmbiguity ambiguity, SchemaImportAmbiguityOption option)
    {
        _resolutions[ambiguity.Key] = option.EntityId;
        await RunAsync(PlanAsync);
    }

    private async Task ImportAsync()
    {
        if (_plan is not { } plan) return;
        HashSet<string> applied = _items.Values.Where(item => Decision(item) == true).Select(static item => item.Key)
            .ToHashSet(StringComparer.Ordinal);
        await RunAsync(() => ApplyAsync(plan, applied));
    }

    private async Task ApplyAsync(SchemaImportPlan plan, IReadOnlySet<string> applied)
    {
        SchemaImportResult result = IsNewSchema
            ? await _service.CreateAsync(_project!.Id, NewSchemaName, SelectedNamingStyle.Style, plan, applied)
            : await _service.ApplyAsync(_schema!.Id, plan, applied);
        if (!result.Succeeded)
        {
            // A new schema that can't be created stays on its first step, where its name can be changed.
            if (IsNewSchema) _plan = null;
            ErrorMessage = result.ErrorMessage;
            return;
        }

        string name = IsNewSchema ? NewSchemaName.Trim() : _schema!.Name;
        _notifications?.Show(IsNewSchema ? "Schema created" : "Schema imported",
            $"{name}: {Count(result.AddedEntities, "entity", "entities")} added, " +
            $"{Count(result.RemovedEntities, "entity", "entities")} removed, " +
            $"{Count(result.DependencyChanges, "dependency change", "dependency changes")}.",
            NotificationKind.Success);
        Reset();
        NotifyAll();
        Imported?.Invoke(this, result.SchemaId!);
    }

    private void Cancel()
    {
        if (_isReviewing && _decisions.Count > 0 && !IsConfirmingCancel)
        {
            IsConfirmingCancel = true;
            return;
        }

        Reset();
        NotifyAll();
    }

    private void Back()
    {
        _isReviewing = false;
        _plan = null;
        _items = new Dictionary<string, SchemaImportChangeItem>(StringComparer.Ordinal);
        _decisions.Clear();
        _resolutions.Clear();
        IsConfirmingCancel = false;
        ErrorMessage = null;
        Sections.Clear();
        Problems.Clear();
        Ambiguities.Clear();
        Unchanged.Clear();
        NotifyAll();
    }

    private void Reset()
    {
        _file = null;
        _schema = null;
        _project = null;
        _mode = null;
        _newSchemaName = string.Empty;
        _selectedNamingStyle = NamingStyleOption.For(EntityNamingStyle.AsWritten);
        Back();
    }

    private void OnDecisionsChanged()
    {
        foreach (SchemaImportChangeItem item in _items.Values) item.Refresh();
        IsConfirmingCancel = false;
        OnPropertyChanged(nameof(Summary));
        OnPropertyChanged(nameof(CanImport));
        OnPropertyChanged(nameof(HasProblems));
        OnPropertyChanged(nameof(HasAmbiguities));
        OnPropertyChanged(nameof(HasUnchanged));
        OnPropertyChanged(nameof(UnchangedHeader));
        OnPropertyChanged(nameof(HasNothingToImport));
        _importCommand.NotifyCanExecuteChanged();
    }

    private void NotifyAll()
    {
        foreach (string name in new[]
                 {
                     nameof(IsOpen), nameof(IsNewSchema), nameof(IsExistingSchema), nameof(IsOptionsStep), nameof(IsReviewStep),
                     nameof(FileName), nameof(HasFile), nameof(FileText), nameof(ChooseFileLabel),
                     nameof(FileProblem), nameof(HasFileProblem), nameof(Title), nameof(Description), nameof(IsFullMode),
                     nameof(IsPartialMode), nameof(NewSchemaName), nameof(SelectedNamingStyle), nameof(StyleNote),
                     nameof(CanContinue), nameof(ContinueLabel), nameof(ImportLabel)
                 })
            OnPropertyChanged(name);
        OnDecisionsChanged();
        NotifyCommands();
    }

    private async Task RunAsync(Func<Task> action)
    {
        _isBusy = true;
        ErrorMessage = null;
        NotifyCommands();
        try
        {
            await action();
        }
        catch (InvalidOperationException exception)
        {
            _logger.LogWarning(exception, "A schema import failed.");
            ErrorMessage = exception.Message;
        }
        finally
        {
            _isBusy = false;
            NotifyCommands();
        }
    }

    private void NotifyCommands()
    {
        _continueCommand.NotifyCanExecuteChanged();
        _importCommand.NotifyCanExecuteChanged();
        _cancelCommand.NotifyCanExecuteChanged();
        _backCommand.NotifyCanExecuteChanged();
        _chooseFileCommand.NotifyCanExecuteChanged();
    }

    private static string Count(int count, string one, string many) => $"{count} {(count == 1 ? one : many)}";

    private bool SetField<T>(ref T field, T value, [CallerMemberName] string? propertyName = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return false;
        field = value;
        OnPropertyChanged(propertyName);
        return true;
    }

    private void OnPropertyChanged([CallerMemberName] string? propertyName = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
}
