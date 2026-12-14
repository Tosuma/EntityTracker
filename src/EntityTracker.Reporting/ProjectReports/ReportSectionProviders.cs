using System.Globalization;

using EntityTracker.Application.Overview;
using EntityTracker.Application.Workflow;
using EntityTracker.Domain;
using EntityTracker.Theme;

namespace EntityTracker.Reporting.ProjectReports;

/// <summary>Headline numbers: active, implemented, reconciled, ready, waiting on dependencies and blocked.</summary>
public sealed class SummarySectionProvider : IReportSectionProvider
{
    public ReportSection Build(ReportContext context) => new SummarySection("summary", "Summary",
        ReportVisibility.Everyone,
        context.Scopes.ToDictionary(scope => scope.Key, scope => Cards(
            context.ReportFor(scope).ManagerSummary,
            // Internal only: how many reconciled entities have changed since and need checking again.
            context.Request.Audience == ReportAudience.Internal
                ? context.EntitiesFor(scope).Count(static item => item.ReconciliationOutdated is not null)
                : 0)),
        Notes);

    /// <summary>Gets what the summary covers, so it isn't read as the progress of the whole migration.</summary>
    public static IReadOnlyList<ReportNote> Notes { get; } =
    [
        new("This report covers the technical implementation only. It does not include workshops, mapping " +
            "meetings or other non-technical work.")
    ];

    private static IReadOnlyList<SummaryCard> Cards(ProgressManagerSummary summary, int reconciliationOutdatedCount) =>
    [
        new("Active entities", summary.ActiveEntityCount),
        new("Implemented", summary.ImplementedEntityCount, Detail:
            $"{summary.DevelopmentCompletedEntityCount} Completed, {summary.ReconciledEntityCount} Reconciled, " +
            $"{summary.ReworkNeededEntityCount} Rework needed, {summary.ReworkingEntityCount} Reworking"),
        new("Reconciled", summary.ReconciledEntityCount, Detail: reconciliationOutdatedCount == 0
            ? null
            : $"{ReportLabels.ReconciliationOutdated}: {reconciliationOutdatedCount}"),
        new("Ready to start", summary.ReadyEntityCount),
        new("Waiting on dependencies", summary.WaitingOnDependenciesEntityCount,
            Attention: summary.WaitingOnDependenciesEntityCount > 0),
        new("Blocked", summary.ManuallyBlockedEntityCount, Attention: summary.ManuallyBlockedEntityCount > 0)
    ];
}

/// <summary>
/// One of the progress charts the app shows, for every scope, with the notes a client needs to read
/// it.
/// </summary>
public sealed class ProgressChartSectionProvider(ProgressChartKind kind) : IReportSectionProvider
{
    /// <summary>Gets the progress chart's description when it has only a client's two lines.</summary>
    public const string ClientProgressDescription =
        "Each day, the implemented entities, against the active entities today.";

    public ReportSection Build(ReportContext context) => new ChartSection(
        ProgressChartPresentationBuilder.GetFileNameSegment(kind),
        ProgressChartPresentationBuilder.GetTitle(kind),
        ReportVisibility.Everyone,
        kind switch
        {
            ProgressChartKind.CurrentStatus => ReportChartType.Donut,
            ProgressChartKind.WeeklyNetImplementedChange => ReportChartType.Bars,
            _ => ReportChartType.Line
        },
        context.Scopes.ToDictionary(scope => scope.Key, scope => Chart(context.ReportFor(scope), context.Request.ProgressLines)),
        kind switch
        {
            ProgressChartKind.ImplementedOverTime when context.Request.ProgressLines == ProgressOverTimeLines.Client =>
                ClientProgressDescription,
            _ => ProgressChartPresentationBuilder.GetDescription(kind)
        },
        NotesFor(kind, context.Request.ProgressLines));

    /// <summary>
    /// Gets the lines that explain a chart's terms, leaving out the notes for "Progress over time" lines
    /// the report doesn't show; null when the chart needs none.
    /// </summary>
    public static IReadOnlyList<ReportNote>? NotesFor(ProgressChartKind kind, ProgressOverTimeLines lines) =>
        kind == ProgressChartKind.ImplementedOverTime && NotesFor(kind) is { } notes
            ? notes.Where(note => ProgressOverTimeLineNames.Keeps(lines, note.Term)).ToArray() is { Length: > 0 } kept ? kept : null
            : NotesFor(kind);

    /// <summary>Gets the lines shown under a chart that explain its terms, or null when it needs none.</summary>
    public static IReadOnlyList<ReportNote>? NotesFor(ProgressChartKind kind) => kind switch
    {
        ProgressChartKind.ImplementedOverTime =>
        [
            new("Entities that can be migrated with the tool. This includes entities in Rework needed, Reworking, " +
                "Completed and Reconciled.", "Implemented"),
            new("The dashed line: the projected number of entities to be migrated. It will be updated during the " +
                "project.", "Active entities")
        ],
        ProgressChartKind.CurrentStatus =>
        [
            new("Work on the entity hasn't begun.", "Not started"),
            new("The entity is being developed.", "In progress"),
            new("Development was done, but the entity needs changes.", "Rework needed"),
            new("The needed changes are being made.", "Reworking"),
            new("Development is done. This is not final: it can change if the physical data model changes.",
                "Completed"),
            new("Development is done and the entity has been reconciled.", "Reconciled"),
            new("Work on the entity was started and then stopped. An entity that hasn't started because it is " +
                "waiting on a dependency is not blocked.", "Blocked")
        ],
        ProgressChartKind.WeeklyNetImplementedChange =>
        [
            new("Entities that became implemented that week, minus those that stopped being implemented. It is " +
                "below zero when more stopped than became implemented.", "Net change"),
            new("Entities in progress at the end of the week, or today for the current week.", "In progress")
        ],
        _ => null
    };

    private ReportChart Chart(ProgressDashboardReport report, ProgressOverTimeLines lines) => kind switch
    {
        ProgressChartKind.CurrentStatus => new ReportChart(
            report.CurrentStatusCounts.Select(count => ReportLabels.Status(count.Status)).ToArray(),
            [new ReportSeries("Entities", ColorScheme.Chart.Entities,
                report.CurrentStatusCounts.Select(count => (double)count.Count).ToArray(),
                report.CurrentStatusCounts.Select(count => ReportLabels.SliceColor(count.Status)).ToArray())]),
        // The chosen lines only; a client's report starts with Implemented and Active entities, as the
        // other statuses are too much detail for a client.
        ProgressChartKind.ImplementedOverTime => new ReportChart(
            report.ImplementedOverTime.Select(point => Date(point.Date)).ToArray(),
            new[]
            {
                new ReportSeries("Implemented", ColorScheme.Chart.Implemented,
                    report.ImplementedOverTime.Select(point => (double)point.ImplementedCount).ToArray())
            }
            .Concat(OtherStatusLines(report))
            // The target: today's number of active entities, flat across the chart, dashed.
            .Append(new ReportSeries("Active entities", ColorScheme.Chart.Target,
                report.ImplementedOverTime.Select(_ => (double)report.ManagerSummary.ActiveEntityCount).ToArray(),
                Dashed: true))
            .Where(series => ProgressOverTimeLineNames.Keeps(lines, series.Name))
            .ToArray()),
        ProgressChartKind.ReadyAndBlockedOverTime => new ReportChart(
            report.ReadyAndBlockedOverTime.Select(point => Date(point.Date)).ToArray(),
            [
                new ReportSeries("Ready to start", ColorScheme.Chart.ReadyTrend,
                    report.ReadyAndBlockedOverTime.Select(point => (double)point.ReadyCount).ToArray()),
                new ReportSeries("Waiting on dependencies", ColorScheme.Chart.WaitingTrend,
                    report.ReadyAndBlockedOverTime.Select(point => (double)point.BlockedCount).ToArray())
            ]),
        ProgressChartKind.WeeklyNetImplementedChange => new ReportChart(
            report.WeeklyNetImplementedChange.Select(week => Date(week.WeekStartingMonday)).ToArray(),
            [
                new ReportSeries("Net change", ColorScheme.Chart.Implemented,
                    report.WeeklyNetImplementedChange.Select(week => (double)week.Net).ToArray()),
                // In the colour the progress chart and the pie give In progress.
                new ReportSeries("In progress", ReportLabels.SliceColor(ProgressStatusCategory.InProgress),
                    report.WeeklyNetImplementedChange.Select(week => (double)week.InProgressAtEnd).ToArray())
            ]),
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, null)
    };

    /// <summary>The statuses other than implemented, in the pie's colours for the same statuses.</summary>
    private static ReportSeries[] OtherStatusLines(ProgressDashboardReport report) =>
    [
        new("In progress", ReportLabels.SliceColor(ProgressStatusCategory.InProgress),
            report.ImplementedOverTime.Select(point => (double)point.InProgressCount).ToArray()),
        new("Not started", ReportLabels.SliceColor(ProgressStatusCategory.NotStarted),
            report.ImplementedOverTime.Select(point => (double)point.NotStartedCount).ToArray()),
        new("Blocked", ReportLabels.SliceColor(ProgressStatusCategory.Blocked),
            report.ImplementedOverTime.Select(point => (double)point.BlockedCount).ToArray())
    ];

    private static string Date(DateOnly date) => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
}

/// <summary>
/// Every active entity of the selected Trackers, one row each, without the Not relevant ones unless the
/// report includes them: then neither their rows, their names nor the filter choice reach the report. Columns marked internal-only, such
/// as internal notes and developer names, never reach a client report.
/// </summary>
public sealed class EntityTableSectionProvider : IReportSectionProvider
{
    public static IReadOnlyList<ReportColumn> Columns { get; } =
    [
        new("tracker", "Tracker", Filter: true, Scope: true),
        new("entity", "Entity", Searchable: true),
        new("group", "Group", Filter: true, Searchable: true),
        new("status", "Development status", Filter: true, Options: ReportLabels.StatusOrder),
        new("work", "Work status", Filter: true, Options: ReportLabels.WorkStatusOrder),
        new("priority", "Priority"),
        new("filterActive", "Filter active", Searchable: true),
        new("sharedNotes", "Shared notes", Searchable: true),
        new("dependencies", "Dependencies", Searchable: true),
        new("waitingOn", "Waiting on"),
        new("internalNotes", "Internal notes", ReportVisibility.InternalOnly, Searchable: true),
        new("developers", "Responsible developers", ReportVisibility.InternalOnly, Searchable: true, Filter: true),
        new("missing", "Missing dependencies", ReportVisibility.InternalOnly)
    ];

    public ReportSection Build(ReportContext context) => new TableSection("entities", "Entities",
        ReportVisibility.Everyone,
        context.Request.IncludeNotRelevant ? Columns : RelevantColumns,
        context.Trackers
            .SelectMany(tracker => Rows(tracker, context.Entities[tracker.Id], context.Request.IncludeNotRelevant))
            .ToArray());

    /// <summary>The columns without the Not relevant filter choices, which would always find nothing.</summary>
    private static IReadOnlyList<ReportColumn> RelevantColumns { get; } = Columns
        .Select(static column => column.Options is null
            ? column
            : column with { Options = column.Options.Where(static option => option != ReportLabels.NotRelevant).ToArray() })
        .ToArray();

    private static IEnumerable<IReadOnlyDictionary<string, string>> Rows(
        Tracker tracker, IReadOnlyList<EntityOverviewItem> items, bool includeNotRelevant)
    {
        // Per Tracker: an entity that is Not relevant here may be in scope in another Tracker.
        HashSet<string> leftOut = includeNotRelevant
            ? []
            : items.Where(static item => item.Status == DevelopmentStatus.NotRelevant)
                .Select(static item => item.SourceName)
                .ToHashSet(StringComparer.Ordinal);
        return items
            .Where(item => includeNotRelevant || item.Status != DevelopmentStatus.NotRelevant)
            .Select(item => Row(tracker, item, leftOut));
    }

    private static IReadOnlyDictionary<string, string> Row(
        Tracker tracker, EntityOverviewItem item, HashSet<string> leftOut) =>
        new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["tracker"] = tracker.Name,
            ["entity"] = item.SourceName,
            ["group"] = item.GroupName,
            ["status"] = ReportLabels.Status(item.Status),
            ["work"] = ReportLabels.WorkStatus(item.WorkflowState),
            ["priority"] = item.EffectivePriority?.ToString(CultureInfo.InvariantCulture) ?? string.Empty,
            ["filterActive"] = item.FilterActive,
            ["dependencies"] = string.Join(", ", item.DependencyNames.Where(name => !leftOut.Contains(name))),
            ["waitingOn"] = string.Join(", ", item.Blockers.Select(static blocker => blocker.SourceName)),
            ["sharedNotes"] = item.SharedNotes,
            ["internalNotes"] = item.Notes,
            ["developers"] = string.Join(", ", item.CurrentDevelopers.Select(static developer => developer.DisplayName)),
            ["missing"] = string.Join(", ", item.MissingDependencyNames)
        };
}
