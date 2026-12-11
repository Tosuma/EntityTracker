using EntityTracker.Domain;

namespace EntityTracker.Application.Workflow;

/// <summary>
/// An entity that was reconciled and has changed since: it should be checked and set to Reconciled again.
/// </summary>
/// <param name="LastReconciledAtUtc">When the entity was last set to Reconciled.</param>
/// <param name="ChangedAtUtc">When its status first changed after that; null if the history does not show it.</param>
public sealed record ReconciliationOutdated(DateTimeOffset LastReconciledAtUtc, DateTimeOffset? ChangedAtUtc);

/// <summary>
/// Decides from the status history whether an entity's reconciliation is outdated. Reconciled stays a status;
/// once an entity moves away from it (to rework, say), the history still shows it was reconciled, so it can
/// be flagged for checking again. Setting Reconciled again, or Not relevant, clears it.
/// </summary>
public static class ReconciliationFreshness
{
    /// <summary>
    /// Gets whether an entity in this status can have an outdated reconciliation: every status except
    /// Reconciled itself and Not relevant, where verification no longer matters.
    /// </summary>
    public static bool CanBeOutdated(DevelopmentStatus status) =>
        status is not (DevelopmentStatus.Reconciled or DevelopmentStatus.NotRelevant);

    /// <summary>
    /// Evaluates one entity.
    /// </summary>
    /// <param name="currentStatus">The entity's current status.</param>
    /// <param name="historyOldestFirst">The entity's status history, oldest first.</param>
    public static ReconciliationOutdated? Evaluate(
        DevelopmentStatus currentStatus,
        IEnumerable<EntityStatusHistoryEntry> historyOldestFirst)
    {
        ArgumentNullException.ThrowIfNull(historyOldestFirst);
        if (!CanBeOutdated(currentStatus))
            return null;

        DateTimeOffset? lastReconciled = null;
        DateTimeOffset? changed = null;
        foreach (EntityStatusHistoryEntry entry in historyOldestFirst)
        {
            if (entry.NewStatus == DevelopmentStatus.Reconciled)
            {
                lastReconciled = entry.OccurredAtUtc;
                changed = null;
            }
            else if (lastReconciled is not null && changed is null)
            {
                changed = entry.OccurredAtUtc;
            }
        }

        return lastReconciled is { } reconciledAt ? new ReconciliationOutdated(reconciledAt, changed) : null;
    }

    /// <summary>
    /// Evaluates every given entity against a Tracker's status history (oldest first), and returns the
    /// outdated ones.
    /// </summary>
    public static IReadOnlyDictionary<EntityId, ReconciliationOutdated> EvaluateAll(
        IEnumerable<TrackedEntity> entities,
        IEnumerable<EntityStatusHistoryEntry> historyOldestFirst)
    {
        ArgumentNullException.ThrowIfNull(entities);
        ArgumentNullException.ThrowIfNull(historyOldestFirst);
        ILookup<EntityId, EntityStatusHistoryEntry> historyByEntity =
            historyOldestFirst.ToLookup(static entry => entry.EntityId);
        Dictionary<EntityId, ReconciliationOutdated> outdated = [];
        foreach (TrackedEntity entity in entities)
        {
            if (Evaluate(entity.Status, historyByEntity[entity.Id]) is { } result)
                outdated[entity.Id] = result;
        }

        return outdated;
    }
}
