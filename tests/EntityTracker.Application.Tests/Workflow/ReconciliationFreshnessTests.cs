using EntityTracker.Application.Workflow;
using EntityTracker.Domain;

namespace EntityTracker.Application.Tests.Workflow;

public sealed class ReconciliationFreshnessTests
{
    private static readonly EntityId Id = new(new Guid(1, 0, 0, new byte[8]));
    private static readonly DateTimeOffset Start = new(2026, 12, 1, 8, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Evaluate_NeverReconciled_IsNotOutdated()
    {
        Assert.Null(ReconciliationFreshness.Evaluate(
            DevelopmentStatus.DevelopmentCompleted,
            History(DevelopmentStatus.NotStarted, DevelopmentStatus.InProgress,
                DevelopmentStatus.DevelopmentCompleted)));
    }

    [Fact]
    public void Evaluate_CurrentlyReconciled_IsNotOutdated()
    {
        Assert.Null(ReconciliationFreshness.Evaluate(
            DevelopmentStatus.Reconciled,
            History(DevelopmentStatus.DevelopmentCompleted, DevelopmentStatus.Reconciled)));
    }

    [Theory]
    [InlineData(DevelopmentStatus.NotStarted)]
    [InlineData(DevelopmentStatus.InProgress)]
    [InlineData(DevelopmentStatus.ReworkNeeded)]
    [InlineData(DevelopmentStatus.Reworking)]
    [InlineData(DevelopmentStatus.DevelopmentCompleted)]
    [InlineData(DevelopmentStatus.Blocked)]
    public void Evaluate_MovedAwayFromReconciled_IsOutdatedWithBothDates(DevelopmentStatus current)
    {
        ReconciliationOutdated? outdated = ReconciliationFreshness.Evaluate(
            current,
            History(DevelopmentStatus.DevelopmentCompleted, DevelopmentStatus.Reconciled, current));

        Assert.NotNull(outdated);
        Assert.Equal(Start.AddDays(1), outdated.LastReconciledAtUtc);
        Assert.Equal(Start.AddDays(2), outdated.ChangedAtUtc);
    }

    [Fact]
    public void Evaluate_NotRelevant_IsNotOutdated()
    {
        Assert.Null(ReconciliationFreshness.Evaluate(
            DevelopmentStatus.NotRelevant,
            History(DevelopmentStatus.Reconciled, DevelopmentStatus.NotRelevant)));
    }

    [Fact]
    public void Evaluate_ThroughRework_KeepsTheFirstChangeAfterTheLatestReconciliation()
    {
        ReconciliationOutdated? outdated = ReconciliationFreshness.Evaluate(
            DevelopmentStatus.DevelopmentCompleted,
            History(
                DevelopmentStatus.DevelopmentCompleted,
                DevelopmentStatus.Reconciled,
                DevelopmentStatus.ReworkNeeded,
                DevelopmentStatus.Reconciled,
                DevelopmentStatus.ReworkNeeded,
                DevelopmentStatus.Reworking,
                DevelopmentStatus.DevelopmentCompleted));

        Assert.NotNull(outdated);
        Assert.Equal(Start.AddDays(3), outdated.LastReconciledAtUtc);
        Assert.Equal(Start.AddDays(4), outdated.ChangedAtUtc);
    }

    [Fact]
    public void Evaluate_ReconciledAgainAfterRework_IsNotOutdated()
    {
        Assert.Null(ReconciliationFreshness.Evaluate(
            DevelopmentStatus.Reconciled,
            History(
                DevelopmentStatus.Reconciled,
                DevelopmentStatus.ReworkNeeded,
                DevelopmentStatus.DevelopmentCompleted,
                DevelopmentStatus.Reconciled)));
    }

    [Fact]
    public void Evaluate_BaselineReconciled_CountsAsAReconciliation()
    {
        EntityStatusHistoryEntry[] history =
        [
            new(Id, null, DevelopmentStatus.Reconciled, Start, StatusHistoryEntryKind.Baseline),
            new(Id, DevelopmentStatus.Reconciled, DevelopmentStatus.ReworkNeeded, Start.AddDays(1),
                StatusHistoryEntryKind.Transition)
        ];

        ReconciliationOutdated? outdated =
            ReconciliationFreshness.Evaluate(DevelopmentStatus.ReworkNeeded, history);

        Assert.NotNull(outdated);
        Assert.Equal(Start, outdated.LastReconciledAtUtc);
    }

    [Fact]
    public void EvaluateAll_ReturnsOnlyOutdatedEntities()
    {
        EntityId otherId = new(new Guid(2, 0, 0, new byte[8]));
        TrackedEntity outdatedEntity = new(Id, TestTrackerId, "Outdated", DevelopmentStatus.ReworkNeeded);
        TrackedEntity freshEntity = new(otherId, TestTrackerId, "Fresh", DevelopmentStatus.Reconciled);
        EntityStatusHistoryEntry[] history =
        [
            new(Id, null, DevelopmentStatus.Reconciled, Start, StatusHistoryEntryKind.Created),
            new(otherId, null, DevelopmentStatus.Reconciled, Start, StatusHistoryEntryKind.Created),
            new(Id, DevelopmentStatus.Reconciled, DevelopmentStatus.ReworkNeeded, Start.AddDays(1),
                StatusHistoryEntryKind.Transition)
        ];

        IReadOnlyDictionary<EntityId, ReconciliationOutdated> outdated =
            ReconciliationFreshness.EvaluateAll([outdatedEntity, freshEntity], history);

        Assert.Equal([Id], outdated.Keys);
    }

    private static EntityStatusHistoryEntry[] History(params DevelopmentStatus[] statuses) =>
        statuses.Select((status, index) => new EntityStatusHistoryEntry(
                Id,
                index == 0 ? null : statuses[index - 1],
                status,
                Start.AddDays(index),
                index == 0 ? StatusHistoryEntryKind.Created : StatusHistoryEntryKind.Transition))
            .ToArray();
}
