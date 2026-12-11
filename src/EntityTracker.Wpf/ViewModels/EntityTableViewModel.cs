using System.ComponentModel;
using System.Runtime.CompilerServices;
using EntityTracker.Application.Dependencies;
using EntityTracker.Application.Workflow;
using EntityTracker.Domain;
using EntityTracker.Wpf.Commands;
using EntityTracker.Application.Diagnostics;
using Microsoft.Extensions.Logging;

namespace EntityTracker.Wpf.ViewModels;

/// <summary>A table's search: whether it is open and what it searches for.</summary>
internal readonly record struct TableSearchState(bool IsOpen, string Query);

internal sealed record TableViewState(
    TableSearchState Search,
    IReadOnlyDictionary<OverviewColumnKey, IReadOnlyList<object>> Filters,
    OverviewSort? Sort);

public sealed class EntityTableViewModel : INotifyPropertyChanged
{
    private static readonly ILogger Logger = AppLogging.CreateLogger<EntityTableViewModel>();

    private static readonly IReadOnlyDictionary<DevelopmentStatus, int> StatusOrder =
        new Dictionary<DevelopmentStatus, int>
        {
            [DevelopmentStatus.NotStarted] = 0,
            [DevelopmentStatus.Blocked] = 1,
            [DevelopmentStatus.InProgress] = 2,
            [DevelopmentStatus.ReworkNeeded] = 3,
            [DevelopmentStatus.Reworking] = 4,
            [DevelopmentStatus.DevelopmentCompleted] = 5,
            [DevelopmentStatus.Reconciled] = 6,
            [DevelopmentStatus.NotRelevant] = 7
        };

    private static readonly IReadOnlyDictionary<WorkStatusDisplay, int> WorkStatusOrder =
        new Dictionary<WorkStatusDisplay, int>
        {
            [WorkStatusDisplay.Ready] = 0,
            [WorkStatusDisplay.WaitingOnDependencies] = 1,
            [WorkStatusDisplay.Blocked] = 2,
            [WorkStatusDisplay.InProgress] = 3,
            [WorkStatusDisplay.Completed] = 4,
            [WorkStatusDisplay.Reconciled] = 5,
            [WorkStatusDisplay.NotRelevant] = 6,
            [WorkStatusDisplay.Archived] = 7
        };

    private readonly IReadOnlyList<OverviewColumnFilterState> _filters;
    private IReadOnlyList<EntityOverviewRow> _sourceItems = [];
    private IReadOnlyList<EntityOverviewRow> _items = [];
    private string _searchQuery = string.Empty;
    private bool _isSearchOpen;
    private OverviewSort? _sort;
    private CancellationTokenSource? _searchDebounce;

    private EntityTableViewModel(bool isArchived)
    {
        IsArchived = isArchived;

        ResponsibleDeveloperFilter = new ResponsibleDeveloperFilterState(this);
        GroupFilter = CreateStringFilter(
            OverviewColumnKey.Group,
            "Group",
            row => row.GroupName);
        StatusFilter = new OverviewColumnFilterState<DevelopmentStatus>(
            this,
            OverviewColumnKey.Status,
            "Development status",
            canSort: true,
            row => row.DevelopmentStatus,
            FormatDevelopmentStatus,
            sortComparer: Comparer<DevelopmentStatus>.Create(
                (left, right) => StatusOrder[left].CompareTo(StatusOrder[right])),
            extra: new ExtraFilter(
                ReconciliationOutdatedText.Label,
                static row => row.IsReconciliationOutdated));

        if (!isArchived)
        {
            WorkStatusFilter = new OverviewColumnFilterState<WorkStatusDisplay>(
                this,
                OverviewColumnKey.WorkStatus,
                "Work status",
                canSort: true,
                row => row.WorkStatusDisplay,
                WorkStatusDisplayMapper.Format,
                sortComparer: Comparer<WorkStatusDisplay>.Create(
                    (left, right) => WorkStatusOrder[left].CompareTo(WorkStatusOrder[right])));
        }

        _filters = WorkStatusFilter is null
            ? [ResponsibleDeveloperFilter, GroupFilter, StatusFilter]
            : [ResponsibleDeveloperFilter, GroupFilter, StatusFilter, WorkStatusFilter];

        OpenSearchCommand = new RelayCommand(() => IsSearchOpen = true);
        ClearSearchCommand = new RelayCommand(ClearSearch);
        CloseSearchCommand = new RelayCommand(CloseSearch);
        ClearAllFiltersCommand = new RelayCommand(ClearAllFiltersAndSort);
        CycleEntitySortCommand = new RelayCommand(CycleEntitySort);
    }

    public static EntityTableViewModel CreateActive() => new(isArchived: false);

    public static EntityTableViewModel CreateArchived() => new(isArchived: true);

    public bool IsArchived { get; }

    public IReadOnlyList<EntityOverviewRow> SourceItems => _sourceItems;

    public IReadOnlyList<EntityOverviewRow> Items
    {
        get => _items;
        private set
        {
            _items = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(HasItems));
            OnPropertyChanged(nameof(ResultSummary));
            OnPropertyChanged(nameof(ShowFilteredEmptyState));
        }
    }

    public OverviewColumnFilterState ResponsibleDeveloperFilter { get; }

    public OverviewColumnFilterState GroupFilter { get; }

    public OverviewColumnFilterState StatusFilter { get; }

    public OverviewColumnFilterState? WorkStatusFilter { get; }

    public IReadOnlyList<OverviewColumnFilterState> Filters => _filters;

    public OverviewSort? Sort
    {
        get => _sort;
        private set
        {
            if (_sort == value)
            {
                return;
            }

            _sort = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(HasSort));
            OnPropertyChanged(nameof(HasFiltersOrSort));
            foreach (OverviewColumnFilterState filter in _filters)
            {
                filter.NotifySortChanged();
            }

            OnPropertyChanged(nameof(IsEntitySortAscending));
            OnPropertyChanged(nameof(IsEntitySortDescending));
            OnPropertyChanged(nameof(EntitySortDescription));
        }
    }

    public bool IsEntitySortAscending =>
        Sort is { Column: OverviewColumnKey.Entity, Direction: OverviewSortDirection.Ascending };

    public bool IsEntitySortDescending =>
        Sort is { Column: OverviewColumnKey.Entity, Direction: OverviewSortDirection.Descending };

    /// <summary>What a click on the Entity header does next, for its tooltip and automation name.</summary>
    public string EntitySortDescription =>
        IsEntitySortAscending ? "Sorted by entity A to Z. Click to sort Z to A."
        : IsEntitySortDescending ? "Sorted by entity Z to A. Click to restore the default order."
        : "Sort by entity A to Z";

    public bool HasSort => Sort is not null;

    public bool HasFilters => _filters.Any(filter => filter.IsApplied);

    public bool HasFiltersOrSort => HasFilters || HasSort;

    public bool HasSourceItems => SourceItems.Count > 0;

    public bool HasItems => Items.Count > 0;

    public bool ShowFilteredEmptyState => HasSourceItems && !HasItems;

    public string ResultSummary => $"Showing {Items.Count} of {SourceItems.Count}";

    public string SearchQuery
    {
        get => _searchQuery;
        set
        {
            string normalized = value ?? string.Empty;
            if (_searchQuery == normalized)
            {
                return;
            }

            _searchQuery = normalized;
            OnPropertyChanged();
            OnPropertyChanged(nameof(HasSearchQuery));
            ProjectionChanging?.Invoke(this, EventArgs.Empty);
            ScheduleSearch();
        }
    }

    public bool HasSearchQuery => !string.IsNullOrWhiteSpace(SearchQuery);

    private bool _searchResponsibleNames = true;

    public bool SearchResponsibleNames
    {
        get => _searchResponsibleNames;
        set
        {
            if (_searchResponsibleNames == value) return;
            _searchResponsibleNames = value;
            OnPropertyChanged();
            RebuildProjectionWithSelectionClear();
        }
    }

    private bool _hideNotRelevant;

    /// <summary>
    /// Gets or sets whether Not relevant rows are left out unless the Status filter includes Not relevant,
    /// as the Not relevant card does.
    /// </summary>
    public bool HideNotRelevant
    {
        get => _hideNotRelevant;
        set
        {
            if (_hideNotRelevant == value) return;
            _hideNotRelevant = value;
            OnPropertyChanged();
            RebuildProjectionWithSelectionClear();
        }
    }

    public bool IsSearchOpen
    {
        get => _isSearchOpen;
        set
        {
            if (_isSearchOpen == value)
            {
                return;
            }

            _isSearchOpen = value;
            OnPropertyChanged();
        }
    }

    public RelayCommand OpenSearchCommand { get; }

    public RelayCommand ClearSearchCommand { get; }

    public RelayCommand CloseSearchCommand { get; }

    public RelayCommand ClearAllFiltersCommand { get; }

    /// <summary>Cycles the Entity column's sort: A to Z, Z to A, then the default order.</summary>
    public RelayCommand CycleEntitySortCommand { get; }

    public event EventHandler? ProjectionChanging;

    public event PropertyChangedEventHandler? PropertyChanged;

    public void ReplaceSourceItems(IReadOnlyList<EntityOverviewRow> items)
    {
        ArgumentNullException.ThrowIfNull(items);
        CloseAllFilters();
        _sourceItems = items;
        OnPropertyChanged(nameof(SourceItems));
        OnPropertyChanged(nameof(HasSourceItems));
        RebuildProjection();
    }

    public void SetSingleStatusFilter(DevelopmentStatus status)
    {
        StatusFilter.SetSingleAppliedValue(status);
        ApplyFilterChange();
    }

    /// <summary>Shows only these statuses, as the "% implemented" card does.</summary>
    public void SetStatusFilter(IEnumerable<DevelopmentStatus> statuses)
    {
        StatusFilter.SetAppliedValues(statuses.Cast<object>());
        ApplyFilterChange();
    }

    public bool FiltersExactlyStatuses(IEnumerable<DevelopmentStatus> statuses) =>
        StatusFilter.AppliesExactly(statuses.Cast<object>());

    /// <summary>Clears only the status filter; other filters, the search and the sort stay.</summary>
    public void ClearStatusFilter()
    {
        StatusFilter.ClearAppliedSelection();
        StatusFilter.CloseWithoutApplying();
        ApplyFilterChange();
    }

    public bool IncludesStatus(DevelopmentStatus status) =>
        StatusFilter.IsApplied && StatusFilter.IncludesAppliedValue(status);

    public void ClearAllFiltersAndSort()
    {
        foreach (OverviewColumnFilterState filter in _filters)
        {
            filter.ClearAppliedSelection();
            filter.CloseWithoutApplying();
        }

        Sort = null;
        ClearSearch();
        RebuildProjectionWithSelectionClear();
        OnPropertyChanged(nameof(HasFilters));
        OnPropertyChanged(nameof(HasFiltersOrSort));
    }

    public bool CloseOpenFilter()
    {
        OverviewColumnFilterState? openFilter = _filters.FirstOrDefault(filter => filter.IsOpen);
        if (openFilter is null)
        {
            return false;
        }

        openFilter.CloseWithoutApplying();
        return true;
    }

    internal void OpenFilter(OverviewColumnFilterState filter)
    {
        foreach (OverviewColumnFilterState other in _filters.Where(other => other != filter))
        {
            other.CloseWithoutApplying();
        }

        // The Status filter still offers Not relevant while it is hidden, so it can be chosen to show it.
        IReadOnlyList<EntityOverviewRow> candidates = SourceItems
            .Where(MatchesSearch)
            .Where(row => filter == StatusFilter || !IsHiddenByDefault(row))
            .Where(row => _filters
                .Where(other => other != filter)
                .All(other => other.Matches(row)))
            .ToArray();
        filter.BeginEdit(candidates);
        filter.IsOpen = true;
    }

    internal void ApplyFilterChange()
    {
        RebuildProjectionWithSelectionClear();
        OnPropertyChanged(nameof(HasFilters));
        OnPropertyChanged(nameof(HasFiltersOrSort));
    }

    internal void SetSort(OverviewColumnKey column, OverviewSortDirection direction)
    {
        // The Entity column has no filter; it sorts from its header alone.
        OverviewColumnFilterState? filter = _filters.SingleOrDefault(item => item.Key == column);
        if (column != OverviewColumnKey.Entity && filter?.CanSort != true)
        {
            return;
        }

        Sort = new OverviewSort(column, direction);
        RebuildProjectionWithSelectionClear();
    }

    private void CycleEntitySort()
    {
        if (IsEntitySortAscending)
        {
            SetSort(OverviewColumnKey.Entity, OverviewSortDirection.Descending);
        }
        else if (IsEntitySortDescending)
        {
            ClearSort();
        }
        else
        {
            SetSort(OverviewColumnKey.Entity, OverviewSortDirection.Ascending);
        }
    }

    internal void ClearSort()
    {
        if (Sort is null)
        {
            return;
        }

        Sort = null;
        RebuildProjectionWithSelectionClear();
    }

    private OverviewColumnFilterState<string> CreateStringFilter(
        OverviewColumnKey key,
        string title,
        Func<EntityOverviewRow, string> selector) =>
        new(
            this,
            key,
            title,
            canSort: false,
            row => NormalizeMetadataValue(selector(row)),
            value => string.IsNullOrWhiteSpace(value) ? "(Blank)" : value,
            StringComparer.OrdinalIgnoreCase,
            StringComparer.OrdinalIgnoreCase);

    private void ScheduleSearch()
    {
        _searchDebounce?.Cancel();
        CancellationTokenSource cancellation = new();
        _searchDebounce = cancellation;

        _ = ApplySearchAfterDelayAsync(cancellation);
    }

    private async Task ApplySearchAfterDelayAsync(CancellationTokenSource cancellation)
    {
        try
        {
            await Task.Delay(TimeSpan.FromMilliseconds(200), cancellation.Token);
            RebuildProjectionWithSelectionClear();
        }
        catch (OperationCanceledException)
        {
            Logger.LogDebug("A newer search superseded this one.");
        }
        finally
        {
            if (ReferenceEquals(_searchDebounce, cancellation))
            {
                _searchDebounce = null;
            }

            cancellation.Dispose();
        }
    }

    /// <summary>Gets whether a typed search is still waiting for its short typing delay before it filters.</summary>
    internal bool IsSearchPending => _searchDebounce is not null;

    /// <summary>Gets what the search looks like now, so it can be carried to another Tracker.</summary>
    internal TableSearchState CaptureSearch() => new(IsSearchOpen, _searchQuery);

    internal TableViewState CaptureView() => new(CaptureSearch(),
        _filters.Where(filter => filter.IsApplied).ToDictionary(
            filter => filter.Key, filter => filter.GetAppliedValues()), Sort);

    internal void RestoreView(TableViewState state)
    {
        CloseAllFilters();
        foreach (OverviewColumnFilterState filter in _filters)
        {
            if (state.Filters.TryGetValue(filter.Key, out IReadOnlyList<object>? values))
                filter.SetAppliedValues(values);
            else
                filter.ClearAppliedSelection();
        }

        Sort = state.Sort;
        RestoreSearch(state.Search);
        ApplyFilterChange();
    }

    /// <summary>
    /// Takes over a search from another Tracker's table, applying it at once (no debounce) so the
    /// table appears already filtered.
    /// </summary>
    internal void RestoreSearch(TableSearchState state)
    {
        _searchDebounce?.Cancel();
        _searchDebounce = null;
        IsSearchOpen = state.IsOpen;

        _searchQuery = state.Query;
        OnPropertyChanged(nameof(SearchQuery));
        OnPropertyChanged(nameof(HasSearchQuery));
        RebuildProjectionWithSelectionClear();
    }

    private void CloseSearch()
    {
        IsSearchOpen = false;
        ClearSearch();
    }

    private void ClearSearch()
    {
        _searchDebounce?.Cancel();
        _searchDebounce = null;

        if (_searchQuery.Length > 0)
        {
            _searchQuery = string.Empty;
            OnPropertyChanged(nameof(SearchQuery));
            OnPropertyChanged(nameof(HasSearchQuery));
            RebuildProjectionWithSelectionClear();
        }
    }

    private void CloseAllFilters()
    {
        foreach (OverviewColumnFilterState filter in _filters)
        {
            filter.CloseWithoutApplying();
        }
    }

    private void RebuildProjectionWithSelectionClear()
    {
        ProjectionChanging?.Invoke(this, EventArgs.Empty);
        RebuildProjection();
    }

    private void RebuildProjection()
    {
        IEnumerable<(EntityOverviewRow Row, int SourcePosition)> filtered = SourceItems
            .Select((row, index) => (row, index))
            .Where(item => MatchesSearch(item.row))
            .Where(item => !IsHiddenByDefault(item.row))
            .Where(item => _filters.All(filter => filter.Matches(item.row)));

        if (Sort is { } sort)
        {
            filtered = ApplySort(filtered, sort);
        }

        Items = filtered.Select(item => item.Row).ToArray();
    }

    /// <summary>A Not relevant row while they are hidden and the Status filter doesn't ask for them.</summary>
    private bool IsHiddenByDefault(EntityOverviewRow row) =>
        HideNotRelevant &&
        row.DevelopmentStatus == DevelopmentStatus.NotRelevant &&
        !IncludesStatus(DevelopmentStatus.NotRelevant);

    public IReadOnlyList<EntityOverviewRow> GetAllItemsInCurrentSortOrder()
    {
        IEnumerable<(EntityOverviewRow Row, int SourcePosition)> rows = SourceItems
            .Select((row, index) => (row, index));
        return (Sort is { } sort ? ApplySort(rows, sort) : rows)
            .Select(item => item.Row).ToArray();
    }

    private IEnumerable<(EntityOverviewRow Row, int SourcePosition)> ApplySort(
        IEnumerable<(EntityOverviewRow Row, int SourcePosition)> rows,
        OverviewSort sort)
    {
        if (sort.Column == OverviewColumnKey.Entity)
        {
            return sort.Direction == OverviewSortDirection.Ascending
                ? rows.OrderBy(item => item.Row.SourceName, StringComparer.CurrentCultureIgnoreCase)
                    .ThenBy(item => item.SourcePosition)
                : rows.OrderByDescending(item => item.Row.SourceName, StringComparer.CurrentCultureIgnoreCase)
                    .ThenBy(item => item.SourcePosition);
        }

        Func<(EntityOverviewRow Row, int SourcePosition), int> keySelector = sort.Column switch
        {
            OverviewColumnKey.Status => item => StatusOrder[item.Row.DevelopmentStatus],
            OverviewColumnKey.WorkStatus => item => WorkStatusOrder[item.Row.WorkStatusDisplay],
            _ => item => item.SourcePosition
        };

        return sort.Direction == OverviewSortDirection.Ascending
            ? rows.OrderBy(keySelector).ThenBy(item => item.SourcePosition)
            : rows.OrderByDescending(keySelector).ThenBy(item => item.SourcePosition);
    }

    private bool MatchesSearch(EntityOverviewRow row)
    {
        string query = SearchQuery.Trim();
        if (string.IsNullOrEmpty(query))
        {
            return true;
        }

        return MatchesName(row.SourceName, query) ||
               SearchResponsibleNames && row.DeveloperItems.Any(developer =>
                   developer.Initials.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                   developer.DisplayName.Contains(query, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// Finds text anywhere in a name, and also word by word, so
    /// "cust pref" and "legalentity" find "customer_preference" and "legal_entity".
    /// </summary>
    private static bool MatchesName(string name, string query) =>
        EntityNameWords.MatchPriority(name, query) < int.MaxValue;

    private static string FormatDevelopmentStatus(DevelopmentStatus status) => status switch
    {
        DevelopmentStatus.NotStarted => "Not started",
        DevelopmentStatus.InProgress => "In progress",
        DevelopmentStatus.ReworkNeeded => "Rework needed",
        DevelopmentStatus.Reworking => "Reworking",
        DevelopmentStatus.NotRelevant => "Not relevant",
        DevelopmentStatus.Blocked => "Blocked",
        DevelopmentStatus.DevelopmentCompleted => "Completed",
        DevelopmentStatus.Reconciled => "Reconciled",
        _ => status.ToString()
    };

    private static string NormalizeMetadataValue(string value) =>
        string.IsNullOrWhiteSpace(value) ? string.Empty : value.Trim();

    private void OnPropertyChanged([CallerMemberName] string? propertyName = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
}
