using System.Collections.ObjectModel;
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
/// One change in the push review, decided with Apply (take the schema's) or Skip (keep the tracker's); neither
/// is preselected, and a change left undecided is offered again at a later push.
/// </summary>
public sealed class SchemaPushChangeItem : INotifyPropertyChanged
{
    public SchemaPushChangeItem(SchemaPushChange change)
    {
        Change = change ?? throw new ArgumentNullException(nameof(change));
        change.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName != nameof(SchemaPushChange.Choice)) return;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsApplied)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsSkipped)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsDecided)));
        };
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public SchemaPushChange Change { get; }

    /// <summary>A unique group for this change's two radio buttons.</summary>
    public string ChoiceGroup { get; } = Guid.NewGuid().ToString("N");

    public EntityNameText SentenceText => Change.DescriptionText;
    public string Sentence => Change.Description;
    public bool IsConflict => Change.IsConflict;

    /// <summary>Marks a change the Tracker made too, so its own value is about to be replaced.</summary>
    public string ConflictNote => Change.IsConflict ? " This tracker changed it too." : string.Empty;

    /// <summary>What Apply does, such as "Use group Sales"; shown as the Apply choice's tooltip.</summary>
    public string UseSchemaLabel => Change.UseSchemaLabel;

    /// <summary>What Skip does, such as "Keep group Billing"; shown as the Skip choice's tooltip.</summary>
    public string KeepTrackerLabel => Change.KeepTrackerLabel;

    public string ApplyAutomationName => $"Apply: {Sentence} {UseSchemaLabel}";
    public string SkipAutomationName => $"Skip: {Sentence} {KeepTrackerLabel}";

    public bool IsApplied
    {
        get => Change.Choice == SchemaPushChoice.Schema;
        set { if (value) Change.Choice = SchemaPushChoice.Schema; }
    }

    public bool IsSkipped
    {
        get => Change.Choice == SchemaPushChoice.Tracker;
        set { if (value) Change.Choice = SchemaPushChoice.Tracker; }
    }

    public bool IsDecided => Change.Choice is not null;
}

/// <summary>
/// The changes of one entity in a tracker's part of the push review: a card with a title and a line per change.
/// A card of changed dependencies also shows what the entity depends on in the tracker and in the schema.
/// </summary>
public sealed record SchemaPushCard(
    string Title,
    IReadOnlyList<SchemaPushChangeItem> Changes,
    SchemaPushDependencyComparison? Comparison = null)
{
    public bool HasComparison => Comparison is not null;

    public EntityNameText? InTrackerText =>
        Comparison is { } comparison ? List("In the tracker: ", comparison.InTracker, " (removed)") : null;

    public EntityNameText? InSchemaText =>
        Comparison is { } comparison ? List("In the schema: ", comparison.InSchema, " (added)") : null;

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

/// <summary>A section of a tracker's part of the push review, with Apply all and Skip all for its changes.</summary>
public sealed class SchemaPushSection
{
    internal SchemaPushSection(string trackerName, string title, string description, IReadOnlyList<SchemaPushCard> cards)
    {
        TrackerName = trackerName;
        Title = title;
        Description = description;
        Cards = cards;
        ApplyAllCommand = new RelayCommand(() => SchemaPushViewModel.Choose(Changes, SchemaPushChoice.Schema));
        SkipAllCommand = new RelayCommand(() => SchemaPushViewModel.Choose(Changes, SchemaPushChoice.Tracker));
    }

    public string TrackerName { get; }
    public string Title { get; }
    public string Description { get; }
    public IReadOnlyList<SchemaPushCard> Cards { get; }
    public IEnumerable<SchemaPushChangeItem> Changes => Cards.SelectMany(static card => card.Changes);
    public ICommand ApplyAllCommand { get; }
    public ICommand SkipAllCommand { get; }
    public string ApplyAllAutomationName => $"Apply all: {Title} in {TrackerName}";
    public string SkipAllAutomationName => $"Skip all: {Title} in {TrackerName}";
}

/// <summary>
/// What a push offers one Tracker, in the import review's sections, with choices for all its changes at once.
/// It can be folded; a tracker with changes starts open.
/// </summary>
public sealed class SchemaPushTrackerItem : INotifyPropertyChanged
{
    private bool _isExpanded;

    public SchemaPushTrackerItem(string trackerName, IReadOnlyList<SchemaPushSection> sections)
    {
        TrackerName = trackerName;
        Sections = sections;
        Changes = sections.SelectMany(static section => section.Changes).ToArray();
        _isExpanded = HasChanges;
        ApplyAllCommand = new RelayCommand(() => SchemaPushViewModel.Choose(Changes, SchemaPushChoice.Schema), () => HasChanges);
        SkipAllCommand = new RelayCommand(() => SchemaPushViewModel.Choose(Changes, SchemaPushChoice.Tracker), () => HasChanges);
        DecideLaterCommand = new RelayCommand(() => SchemaPushViewModel.Choose(Changes, null), () => HasChanges);
        foreach (SchemaPushChangeItem change in Changes)
            change.Change.PropertyChanged += (_, _) =>
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(DecidedText)));
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public string TrackerName { get; }
    public IReadOnlyList<SchemaPushSection> Sections { get; }
    public IReadOnlyList<SchemaPushChangeItem> Changes { get; }
    public bool HasChanges => Changes.Count > 0;

    public bool IsExpanded
    {
        get => _isExpanded;
        set
        {
            if (_isExpanded == value) return;
            _isExpanded = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsExpanded)));
        }
    }

    /// <summary>How far this Tracker's changes are decided: "2 of 3 decided", or that it is left for later.</summary>
    public string DecidedText
    {
        get
        {
            int decided = Changes.Count(static change => change.IsDecided);
            return decided == 0
                ? "Nothing decided: this tracker is left for a later push."
                : $"{decided} of {Changes.Count} decided";
        }
    }

    public ICommand ApplyAllCommand { get; }
    public ICommand SkipAllCommand { get; }
    public ICommand DecideLaterCommand { get; }
    public string ApplyAllAutomationName => $"Apply all changes to {TrackerName}";
    public string SkipAllAutomationName => $"Skip all changes to {TrackerName}";
    public string DecideLaterAutomationName => $"Decide later for {TrackerName}";
}

/// <summary>
/// The schema's changes since its last push, and the push review, laid out as the import review: a folding
/// block per Tracker made from the schema, with the changes in sections, each decided with Apply or Skip.
/// Apply takes the schema's change, Skip declines it, and a change left undecided is offered again at a later
/// push. Trackers that are up to date are folded away together. Cancel asks twice once anything is decided.
/// </summary>
public sealed class SchemaPushViewModel : INotifyPropertyChanged
{
    private readonly SchemaId _schemaId;
    private readonly SchemaTrackerService _service;
    private readonly NotificationCenter? _notifications;
    private readonly ILogger _logger;
    private readonly AsyncCommand _openReviewCommand;
    private readonly AsyncCommand _applyCommand;
    private readonly RelayCommand _applyAllCommand;
    private readonly RelayCommand _skipAllCommand;
    private readonly RelayCommand _cancelReviewCommand;
    private SchemaPendingChanges? _pending;
    private SchemaPushReview? _review;
    private string? _errorMessage;
    private bool _isEditable;
    private bool _isBusy;
    private bool _isConfirmingCancel;

    public SchemaPushViewModel(SchemaId schemaId, SchemaTrackerService service, bool isEditable,
        NotificationCenter? notifications = null, ILogger? logger = null)
    {
        _schemaId = schemaId;
        _service = service;
        _isEditable = isEditable;
        _notifications = notifications;
        _logger = logger ?? NullLogger.Instance;
        PendingChanges = [];
        ReviewTrackers = [];
        UpToDateTrackers = [];
        _openReviewCommand = new AsyncCommand(OpenReviewAsync, () => !_isBusy && CanPush);
        _applyCommand = new AsyncCommand(ApplyAsync, () => !_isBusy && _review?.CanApply == true);
        _applyAllCommand = new RelayCommand(() => Choose(Items, SchemaPushChoice.Schema), () => HasReviewChanges);
        _skipAllCommand = new RelayCommand(() => Choose(Items, SchemaPushChoice.Tracker), () => HasReviewChanges);
        _cancelReviewCommand = new RelayCommand(CancelReview, () => !_isBusy);
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>Raised after a push was applied, so pages that show the Trackers can reload.</summary>
    public event EventHandler? Pushed;

    public ObservableCollection<string> PendingChanges { get; }
    public bool HasPendingChanges => _pending?.HasChanges == true;
    public bool ShowSummaryOnly => !HasPendingChanges;
    public bool CanPush => _isEditable && HasPendingChanges;

    /// <summary>One line on where the schema's Trackers stand.</summary>
    public string Summary => _pending switch
    {
        null => "",
        { LinkedTrackerCount: 0 } =>
            "No trackers are made from this schema yet. Create one from the Project dashboard: Create tracker, From schema.",
        { HasChanges: false, LinkedTrackerCount: 1 } => "The tracker made from this schema is up to date.",
        { HasChanges: false } p => $"All {p.LinkedTrackerCount} trackers made from this schema are up to date.",
        var p => $"{Count(p.Changes.Count, "change")} not yet pushed to {Count(p.TrackersBehindCount, "tracker")}",
    };

    /// <summary>The Trackers with changes to decide, each in its own folding block.</summary>
    public ObservableCollection<SchemaPushTrackerItem> ReviewTrackers { get; }

    /// <summary>The Trackers that already have the schema's changes, folded away together.</summary>
    public ObservableCollection<string> UpToDateTrackers { get; }
    public bool HasUpToDate => UpToDateTrackers.Count > 0;
    public string UpToDateHeader => $"Already up to date ({UpToDateTrackers.Count})";

    public bool IsReviewOpen => _review is not null;
    public bool HasReviewChanges => _review?.HasChanges == true;
    public int PendingChoiceCount => _review?.Changes.Count(static c => c.Choice is null) ?? 0;

    /// <summary>How many changes are decided; the undecided ones wait for a later push.</summary>
    public string ReviewSummary => _review is null ? "" : !_review.HasChanges
        ? "Nothing to decide: the trackers already have these changes, so the push only records that."
        : PendingChoiceCount == 0
            ? $"All {Count(_review.Changes.Count, "change")} decided."
            : $"{_review.DecidedCount} of {Count(_review.Changes.Count, "change")} decided. " +
              "Undecided changes aren't pushed now and are offered again next time.";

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
    public string CancelWarning => "Nothing will be pushed.";

    public string? ErrorMessage
    {
        get => _errorMessage;
        private set
        {
            if (SetField(ref _errorMessage, value)) OnPropertyChanged(nameof(HasError));
        }
    }

    public bool HasError => !string.IsNullOrWhiteSpace(ErrorMessage);

    public ICommand OpenReviewCommand => _openReviewCommand;
    public ICommand ApplyCommand => _applyCommand;
    public ICommand ApplyAllCommand => _applyAllCommand;
    public ICommand SkipAllCommand => _skipAllCommand;
    public ICommand CancelReviewCommand => _cancelReviewCommand;

    private IEnumerable<SchemaPushChangeItem> Items => ReviewTrackers.SelectMany(static tracker => tracker.Changes);

    /// <summary>Reads the changes since the last push again.</summary>
    public async Task RefreshAsync(bool isEditable, CancellationToken cancellationToken = default)
    {
        _isEditable = isEditable;
        try
        {
            _pending = await _service.GetPendingChangesAsync(_schemaId, cancellationToken);
        }
        catch (InvalidOperationException exception)
        {
            _logger.LogWarning(exception, "The schema's unpushed changes could not be read.");
            _pending = null;
        }
        PendingChanges.Clear();
        foreach (string change in _pending?.Changes ?? []) PendingChanges.Add(change);
        OnPropertyChanged(nameof(HasPendingChanges));
        OnPropertyChanged(nameof(ShowSummaryOnly));
        OnPropertyChanged(nameof(CanPush));
        OnPropertyChanged(nameof(Summary));
        _openReviewCommand.NotifyCanExecuteChanged();
    }

    public async Task OpenReviewAsync()
    {
        await RunAsync(async () =>
        {
            SchemaPushReview review = await _service.ReviewPushAsync(_schemaId);
            SetReview(review);
        });
    }

    internal static void Choose(IEnumerable<SchemaPushChangeItem> changes, SchemaPushChoice? choice)
    {
        foreach (SchemaPushChangeItem change in changes.ToArray()) change.Change.Choice = choice;
    }

    /// <summary>
    /// A tracker's changes in the import review's sections: removed entities, renamed and regrouped ones, changed
    /// dependencies (with what the entity depends on each side) and new entities. Empty sections are left out.
    /// </summary>
    internal static IReadOnlyList<SchemaPushSection> Sections(TrackerPushPlan plan)
    {
        string tracker = plan.Tracker.Name;
        SchemaPushChangeItem[] items = plan.Changes.Select(static change => new SchemaPushChangeItem(change)).ToArray();
        HashSet<SchemaEntityId> added = items
            .Where(static item => item.Change.Kind is SchemaPushChangeKind.Added or SchemaPushChangeKind.Linked)
            .Select(static item => item.Change.SchemaEntityId).ToHashSet();
        List<SchemaPushSection> sections = [];

        void Add(string title, string description, IEnumerable<SchemaPushCard> cards)
        {
            SchemaPushCard[] list = [.. cards];
            if (list.Length > 0) sections.Add(new SchemaPushSection(tracker, title, description, list));
        }

        IEnumerable<SchemaPushCard> PerEntity(Func<SchemaPushChangeItem, bool> include,
            Func<SchemaEntityId, SchemaPushDependencyComparison?>? compare = null) =>
            items.Where(include).GroupBy(static item => item.Change.SchemaEntityId)
                .Select(group => new SchemaPushCard(group.First().Change.EntityName, group.ToArray(), compare?.Invoke(group.Key)));

        Add("Removed entities", "The schema no longer has these entities. Apply archives them in this tracker.",
            PerEntity(static item => item.Change.Kind == SchemaPushChangeKind.Removed));
        Add("Renamed and regrouped", "The schema renamed these entities or moved them to another group.",
            PerEntity(static item => item.Change.Kind is SchemaPushChangeKind.Name or SchemaPushChangeKind.Group));
        Add("Changed dependencies", "What these entities depend on in the schema differs from this tracker.",
            PerEntity(item => item.Change.Kind is SchemaPushChangeKind.DependencyAdded or SchemaPushChangeKind.DependencyRemoved &&
                              !added.Contains(item.Change.SchemaEntityId),
                id => plan.DependencyComparisons.FirstOrDefault(comparison => comparison.SchemaEntityId == id)));
        Add("New entities", "The schema has these entities; this tracker doesn't yet.",
            PerEntity(item => added.Contains(item.Change.SchemaEntityId)));
        return sections;
    }

    private async Task ApplyAsync()
    {
        if (_review is not { } review) return;
        await RunAsync(async () =>
        {
            await _service.ApplyPushAsync(review);
            int trackers = review.Trackers.Count(static tracker =>
                tracker.HasBaselineUpdate || tracker.Changes.Any(static change => change.Choice is not null));
            SetReview(null);
            _notifications?.Show("Schema pushed",
                $"{review.Schema.Schema.Name} was pushed to {Count(trackers, "tracker")}.", NotificationKind.Success);
            await RefreshAsync(_isEditable);
            Pushed?.Invoke(this, EventArgs.Empty);
        });
    }

    /// <summary>Closes the review; once anything is decided, only on the second Cancel.</summary>
    private void CancelReview()
    {
        if (_review is { DecidedCount: > 0 } && !IsConfirmingCancel)
        {
            IsConfirmingCancel = true;
            return;
        }

        SetReview(null);
        ErrorMessage = null;
    }

    private void SetReview(SchemaPushReview? review)
    {
        if (_review is not null)
            foreach (SchemaPushChange change in _review.Changes) change.PropertyChanged -= OnChoiceChanged;
        _review = review;
        ReviewTrackers.Clear();
        UpToDateTrackers.Clear();
        if (review is not null)
        {
            foreach (SchemaPushChange change in review.Changes) change.PropertyChanged += OnChoiceChanged;
            foreach (TrackerPushPlan plan in review.Trackers)
                if (plan.HasChanges) ReviewTrackers.Add(new SchemaPushTrackerItem(plan.Tracker.Name, Sections(plan)));
                else UpToDateTrackers.Add(plan.Tracker.Name);
        }
        OnPropertyChanged(nameof(IsReviewOpen));
        OnPropertyChanged(nameof(HasReviewChanges));
        OnPropertyChanged(nameof(HasUpToDate));
        OnPropertyChanged(nameof(UpToDateHeader));
        OnChoiceChanged(null, EventArgs.Empty);
        IsConfirmingCancel = false;
    }

    private void OnChoiceChanged(object? sender, EventArgs e)
    {
        IsConfirmingCancel = false;
        OnPropertyChanged(nameof(PendingChoiceCount));
        OnPropertyChanged(nameof(ReviewSummary));
        _applyCommand.NotifyCanExecuteChanged();
        _applyAllCommand.NotifyCanExecuteChanged();
        _skipAllCommand.NotifyCanExecuteChanged();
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
            _logger.LogWarning(exception, "A schema push failed.");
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
        _openReviewCommand.NotifyCanExecuteChanged();
        _applyCommand.NotifyCanExecuteChanged();
        _cancelReviewCommand.NotifyCanExecuteChanged();
    }

    private static string Count(int count, string noun) => count == 1 ? $"1 {noun}" : $"{count} {noun}s";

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
