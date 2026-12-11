using EntityTracker.Application.History;
using EntityTracker.Domain;

namespace EntityTracker.Application.Projects;

public sealed record TrackerProgressSummary(
    ProgressSnapshotState State,
    int UnresolvedReferenceCount,
    DateTimeOffset? LastActivityUtc,
    // Active entities that were reconciled and have changed since.
    int ReconciliationOutdatedCount = 0)
{
    public int ActiveEntityCount => State.TotalActiveCount;

    public int ImplementedEntityCount => State.ImplementedCount;

    public int NotStartedCount => State.NotStartedCount;

    public int InProgressCount => State.InProgressCount;

    public int ReworkNeededCount => State.ReworkNeededCount;

    public int ReworkingCount => State.ReworkingCount;

    public int ManuallyBlockedCount => State.ManuallyBlockedCount;

    public int DevelopmentCompletedCount => State.DevelopmentCompletedCount;

    public int ReconciledCount => State.ReconciledCount;

    public int ReadyCount => State.ReadyCount;

    public int BlockedCount => State.BlockedCount;

    public int WaitingOnDependenciesCount => State.WaitingOnDependenciesCount;

    public int DependencyIssueCount => UnresolvedReferenceCount;

    public double? ImplementedPercentage => ActiveEntityCount == 0
        ? null
        : ImplementedEntityCount * 100d / ActiveEntityCount;

    public double? ReconciledPercentage => ActiveEntityCount == 0
        ? null
        : ReconciledCount * 100d / ActiveEntityCount;

    public string ImplementedProgressText => ImplementedPercentage is null
        ? "No active entities"
        : $"{ImplementedPercentage.Value:0}% implemented";

    public string ReconciledProgressText => ReconciledPercentage is null
        ? "No active entities"
        : $"{ReconciledPercentage.Value:0}% reconciled";

    public string LastActivityText => LastActivityUtc is null
        ? "No recorded activity"
        : $"Last activity {LastActivityUtc.Value.ToLocalTime():g}";

    public static TrackerProgressSummary From(
        ProgressSnapshotState state,
        int unresolvedReferenceCount,
        DateTimeOffset? lastActivityUtc,
        int reconciliationOutdatedCount = 0) =>
        new(state, unresolvedReferenceCount, lastActivityUtc, reconciliationOutdatedCount);
}

public sealed record TrackerDashboardSummary(
    TrackerId TrackerId,
    ProjectId ProjectId,
    string Name,
    TrackerProgressSummary Progress,
    TrackerId? CopiedFromTrackerId,
    // The schema the Tracker was created from, while it is linked.
    string? SchemaName = null)
{
    public bool HasSchema => SchemaName is not null;

    /// <summary>Whether the Tracker can be turned into a schema: one made from a schema can't.</summary>
    public bool CanConvertToSchema => SchemaName is null;

    public string SchemaText => SchemaName is null ? "" : $"Schema: {SchemaName}";
}

public sealed record ProjectPortfolioSummary(
    ProjectId ProjectId,
    string Name,
    int ActiveTrackerCount,
    TrackerProgressSummary Progress);

public sealed record PortfolioDashboard(
    IReadOnlyList<ProjectPortfolioSummary> Projects,
    TrackerProgressSummary Progress);

public sealed record ProjectDashboard(
    Project Project,
    IReadOnlyList<TrackerDashboardSummary> Trackers,
    TrackerProgressSummary Progress);

public sealed record CatalogPurgeImpact(
    int TrackerCount,
    int ActiveEntityCount,
    int ArchivedEntityCount,
    int StatusHistoryCount,
    int ProgressSnapshotCount)
{
    public int EntityCount => ActiveEntityCount + ArchivedEntityCount;

    public int HistoryCount => StatusHistoryCount + ProgressSnapshotCount;
}
