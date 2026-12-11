using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows.Input;
using EntityTracker.Wpf.Commands;

namespace EntityTracker.Wpf.ViewModels;

public abstract class OverviewColumnFilterState : INotifyPropertyChanged
{
    private readonly EntityTableViewModel _owner;
    private IReadOnlyList<OverviewFilterOption> _options = [];
    private IReadOnlyList<OverviewFilterOption> _visibleOptions = [];
    private string _optionSearchQuery = string.Empty;
    private bool _isOpen;
    private OverviewFilterOption? _extraOption;

    protected OverviewColumnFilterState(
        EntityTableViewModel owner,
        OverviewColumnKey key,
        string title,
        bool canSort)
    {
        _owner = owner;
        Key = key;
        Title = title;
        CanSort = canSort;

        OpenCommand = new RelayCommand(() => _owner.OpenFilter(this));
        ApplyCommand = new RelayCommand(Apply);
        ClearFilterCommand = new RelayCommand(ClearFilter);
        SortAscendingCommand = new RelayCommand(
            () => SetSort(OverviewSortDirection.Ascending),
            () => CanSort);
        SortDescendingCommand = new RelayCommand(
            () => SetSort(OverviewSortDirection.Descending),
            () => CanSort);
        ClearSortCommand = new RelayCommand(
            ClearSort,
            () => CanSort && IsSorted);
        CycleSortCommand = new RelayCommand(CycleSort, () => CanSort);
    }

    public OverviewColumnKey Key { get; }

    public string Title { get; }

    public bool CanSort { get; }

    public IReadOnlyList<OverviewFilterOption> Options
    {
        get => _options;
        private set
        {
            _options = value;
            OnPropertyChanged();
        }
    }

    public IReadOnlyList<OverviewFilterOption> VisibleOptions
    {
        get => _visibleOptions;
        private set
        {
            _visibleOptions = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(HasVisibleOptions));
        }
    }

    public bool HasVisibleOptions => VisibleOptions.Count > 0;

    /// <summary>
    /// A check box above the values that narrows the column by something other than its value, such as
    /// "Recon. outdated" on the Status column. Null when the column has none, or no row it would match.
    /// </summary>
    public OverviewFilterOption? ExtraOption
    {
        get => _extraOption;
        protected set
        {
            _extraOption = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(HasExtraOption));
        }
    }

    public bool HasExtraOption => ExtraOption is not null;

    public string OptionSearchQuery
    {
        get => _optionSearchQuery;
        set
        {
            string normalized = value ?? string.Empty;
            if (_optionSearchQuery == normalized)
            {
                return;
            }

            _optionSearchQuery = normalized;
            OnPropertyChanged();
            RefreshVisibleOptions();
        }
    }

    public bool IsOpen
    {
        get => _isOpen;
        set
        {
            if (_isOpen == value)
            {
                return;
            }

            _isOpen = value;
            OnPropertyChanged();

            if (!value)
            {
                DiscardStagedChanges();
            }
        }
    }

    public abstract bool IsApplied { get; }

    public bool IsSorted => _owner.Sort?.Column == Key;

    public OverviewSortDirection? SortDirection =>
        IsSorted ? _owner.Sort?.Direction : null;

    public bool IsSortAscending => SortDirection == OverviewSortDirection.Ascending;

    public bool IsSortDescending => SortDirection == OverviewSortDirection.Descending;

    /// <summary>What the popup's sort button does next, for its tooltip and automation name.</summary>
    public string SortDescription =>
        IsSortAscending ? "Sorted ascending. Click to sort descending."
        : IsSortDescending ? "Sorted descending. Click to remove the sort."
        : "Sort ascending";

    public ICommand OpenCommand { get; }

    public ICommand ApplyCommand { get; }

    public ICommand ClearFilterCommand { get; }

    public ICommand SortAscendingCommand { get; }

    public ICommand SortDescendingCommand { get; }

    public ICommand ClearSortCommand { get; }

    /// <summary>
    /// Moves to the next sort, as the Entity header does: ascending, then descending, then none. The popup
    /// stays open, so the next click continues the cycle.
    /// </summary>
    public ICommand CycleSortCommand { get; }

    internal abstract bool Matches(EntityOverviewRow row);

    internal abstract void BeginEdit(IReadOnlyList<EntityOverviewRow> candidates);

    internal abstract void CommitStagedSelection();

    internal abstract void ClearAppliedSelection();

    internal abstract void SetSingleAppliedValue(object value);

    internal abstract void SetAppliedValues(IEnumerable<object> values);

    internal abstract IReadOnlyList<object> GetAppliedValues();

    /// <summary>Whether exactly these values are applied, no more and no fewer.</summary>
    internal abstract bool AppliesExactly(IEnumerable<object> values);

    internal abstract bool IncludesAppliedValue(object value);

    internal void CloseWithoutApplying() => IsOpen = false;

    internal void NotifySortChanged()
    {
        OnPropertyChanged(nameof(IsSorted));
        OnPropertyChanged(nameof(SortDirection));
        OnPropertyChanged(nameof(IsSortAscending));
        OnPropertyChanged(nameof(IsSortDescending));
        OnPropertyChanged(nameof(SortDescription));
        ((RelayCommand)ClearSortCommand).NotifyCanExecuteChanged();
    }

    protected void SetOptions(IReadOnlyList<OverviewFilterOption> options)
    {
        Options = options;
        OptionSearchQuery = string.Empty;
        RefreshVisibleOptions();
    }

    protected void NotifyAppliedChanged() => OnPropertyChanged(nameof(IsApplied));

    private void Apply()
    {
        CommitStagedSelection();
        _owner.ApplyFilterChange();
        IsOpen = false;
    }

    private void ClearFilter()
    {
        foreach (OverviewFilterOption option in Options)
        {
            option.IsSelected = false;
        }

        if (ExtraOption is { } extraOption)
            extraOption.IsSelected = false;

        OptionSearchQuery = string.Empty;
        ClearAppliedSelection();
        _owner.ApplyFilterChange();
    }

    private void SetSort(OverviewSortDirection direction)
    {
        _owner.SetSort(Key, direction);
        IsOpen = false;
    }

    private void ClearSort()
    {
        _owner.ClearSort();
        IsOpen = false;
    }

    private void CycleSort()
    {
        if (IsSortAscending)
        {
            _owner.SetSort(Key, OverviewSortDirection.Descending);
        }
        else if (IsSortDescending)
        {
            _owner.ClearSort();
        }
        else
        {
            _owner.SetSort(Key, OverviewSortDirection.Ascending);
        }
    }

    private void RefreshVisibleOptions()
    {
        string query = OptionSearchQuery.Trim();
        VisibleOptions = string.IsNullOrEmpty(query)
            ? Options
            : Options
                .Where(option => option.DisplayName.Contains(
                    query,
                    StringComparison.OrdinalIgnoreCase))
                .ToArray();
    }

    private void DiscardStagedChanges()
    {
        OptionSearchQuery = string.Empty;
        Options = [];
        VisibleOptions = [];
        ExtraOption = null;
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    protected void OnPropertyChanged([CallerMemberName] string? propertyName = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
}

internal sealed class OverviewColumnFilterState<T> : OverviewColumnFilterState
    where T : notnull
{
    private readonly Func<EntityOverviewRow, T> _selector;
    private readonly Func<T, string> _display;
    private readonly IEqualityComparer<T> _equalityComparer;
    private readonly IComparer<T> _sortComparer;
    private readonly ExtraFilter? _extra;
    private HashSet<T>? _appliedSelection;
    private bool _isExtraApplied;

    internal OverviewColumnFilterState(
        EntityTableViewModel owner,
        OverviewColumnKey key,
        string title,
        bool canSort,
        Func<EntityOverviewRow, T> selector,
        Func<T, string> display,
        IEqualityComparer<T>? equalityComparer = null,
        IComparer<T>? sortComparer = null,
        ExtraFilter? extra = null)
        : base(owner, key, title, canSort)
    {
        _selector = selector;
        _display = display;
        _equalityComparer = equalityComparer ?? EqualityComparer<T>.Default;
        _sortComparer = sortComparer ?? Comparer<T>.Default;
        _extra = extra;
    }

    public override bool IsApplied => _appliedSelection is not null || _isExtraApplied;

    /// <summary>Whether the extra option (see <see cref="OverviewColumnFilterState.ExtraOption"/>) is applied.</summary>
    internal bool IsExtraApplied => _isExtraApplied;

    // The extra option narrows together with the values: a row must match both.
    internal override bool Matches(EntityOverviewRow row) =>
        (!_isExtraApplied || _extra!.Matches(row)) &&
        (_appliedSelection is null || _appliedSelection.Contains(_selector(row)));

    internal override void BeginEdit(IReadOnlyList<EntityOverviewRow> candidates)
    {
        var distinct = new HashSet<T>(_equalityComparer);
        var values = new List<T>();

        foreach (EntityOverviewRow row in candidates)
        {
            T value = _selector(row);
            if (distinct.Add(value))
            {
                values.Add(value);
            }
        }

        values.Sort(_sortComparer);
        SetOptions(values
            .Select(value => new OverviewFilterOption(
                value,
                _display(value),
                _appliedSelection?.Contains(value) == true))
            .ToArray());
        ExtraOption = _extra is not null && (_isExtraApplied || candidates.Any(_extra.Matches))
            ? new OverviewFilterOption(ExtraFilter.Marker, _extra.Label, _isExtraApplied)
            : null;
    }

    internal override void CommitStagedSelection()
    {
        T[] selected = Options
            .Where(option => option.IsSelected)
            .Select(option => (T)option.Value!)
            .ToArray();

        _appliedSelection = selected.Length == 0
            ? null
            : new HashSet<T>(selected, _equalityComparer);
        _isExtraApplied = ExtraOption?.IsSelected == true;
        NotifyAppliedChanged();
    }

    internal override void ClearAppliedSelection()
    {
        _appliedSelection = null;
        _isExtraApplied = false;
        NotifyAppliedChanged();
    }

    internal override void SetSingleAppliedValue(object value)
    {
        _appliedSelection = new HashSet<T>([(T)value], _equalityComparer);
        _isExtraApplied = false;
        NotifyAppliedChanged();
    }

    /// <summary>Applies these values; <see cref="ExtraFilter.Marker"/> among them applies the extra option.</summary>
    internal override void SetAppliedValues(IEnumerable<object> values)
    {
        object[] all = values.ToArray();
        T[] selected = all.OfType<T>().ToArray();
        _appliedSelection = selected.Length == 0 && all.Length > 0
            ? null
            : new HashSet<T>(selected, _equalityComparer);
        _isExtraApplied = _extra is not null && all.Contains(ExtraFilter.Marker);
        NotifyAppliedChanged();
    }

    internal override bool AppliesExactly(IEnumerable<object> values) =>
        !_isExtraApplied && _appliedSelection?.SetEquals(values.Cast<T>()) == true;

    internal override IReadOnlyList<object> GetAppliedValues()
    {
        List<object> values = _appliedSelection?.Cast<object>().ToList() ?? [];
        if (_isExtraApplied)
            values.Add(ExtraFilter.Marker);
        return values;
    }

    internal override bool IncludesAppliedValue(object value) =>
        _appliedSelection?.Contains((T)value) == true;
}

/// <summary>
/// An extra check box on a column filter, which narrows by something other than the column's value: on the
/// Status column, "Recon. outdated".
/// </summary>
internal sealed record ExtraFilter(string Label, Func<EntityOverviewRow, bool> Matches)
{
    /// <summary>Stands for the extra option among a filter's applied values, so a captured view keeps it.</summary>
    internal static readonly object Marker = new();
}
