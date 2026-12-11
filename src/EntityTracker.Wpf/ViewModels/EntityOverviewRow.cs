using EntityTracker.Application.Ranking;
using EntityTracker.Application.Overview;
using EntityTracker.Application.Planning;
using EntityTracker.Application.Workflow;
using EntityTracker.Domain;

namespace EntityTracker.Wpf.ViewModels;

public sealed record EntityOverviewRow(
    EntityId EntityId,
    EntityLifecycleState LifecycleState,
    DevelopmentStatus DevelopmentStatus,
    EntityWorkflowState WorkflowState,
    DependencyResolutionState? DependencyState,
    string Priority,
    string Rank,
    string SourceName,
    string ResponsibleDeveloper,
    string GroupName,
    string Status,
    string WorkStatus,
    string DependencyCount,
    IReadOnlyList<string> DependencyNames,
    IReadOnlyList<string> DependencyResolutionIssueNames,
    string GraphIssueTitle,
    string GraphIssueDescription,
    string GraphIssueNames,
    string MissingDependencies,
    string Notes,
    string ActionLabel,
    int? RequestedPriorityValue = null,
    IReadOnlyList<DependencyBlocker>? Blockers = null,
    DateTimeOffset? CreatedAtUtc = null,
    DateTimeOffset? SchemaUpdatedAtUtc = null,
    DateTimeOffset? ProgressUpdatedAtUtc = null,
    IReadOnlyList<EntityOverviewDeveloper>? CurrentDevelopers = null,
    string FilterActive = "",
    string SharedNotes = "",
    DateOnly? DueDateValue = null,
    DateOnly? EffectiveDueDateValue = null,
    bool ShowInheritedDueDate = false,
    ReconciliationOutdated? ReconciliationOutdated = null)
{
    public IReadOnlyList<EntityOverviewDeveloper> DeveloperItems => CurrentDevelopers ?? [];

    public bool HasCurrentDevelopers => DeveloperItems.Count > 0;

    public string ResponsibleDeveloperDisplay =>
        string.IsNullOrWhiteSpace(ResponsibleDeveloper) ? "—" : ResponsibleDeveloper;

    public string GroupNameDisplay =>
        string.IsNullOrWhiteSpace(GroupName) ? "—" : GroupName;

    /// <summary>
    /// The Due column: the entity's own due date, or, with "Show inherited due dates" on, the earliest one
    /// it inherits from the entities that depend on it.
    /// </summary>
    public string Due => DueDateText.Format(ShowInheritedDueDate
        ? EffectiveDueDateValue ?? DueDateValue
        : DueDateValue);

    public bool HasGraphIssue =>
        DependencyState is DependencyResolutionState.Unresolved or
            DependencyResolutionState.Blocked;

    public bool IsDirectlyUnresolved =>
        DependencyState == DependencyResolutionState.Unresolved;

    public string BlockersDisplay => MissingDependencies;

    /// <summary>The entity was reconciled and has changed since: "Recon. outdated" shows under its status.</summary>
    public bool IsReconciliationOutdated => ReconciliationOutdated is not null;

    public string ReconciliationOutdatedToolTip => ReconciliationOutdatedText.ToolTip(ReconciliationOutdated);

    public WorkStatusDisplay WorkStatusDisplay => WorkStatusDisplayMapper.From(WorkflowState);

    public IReadOnlyList<DependencyBlocker> ReadinessBlockers => Blockers ?? [];
}
