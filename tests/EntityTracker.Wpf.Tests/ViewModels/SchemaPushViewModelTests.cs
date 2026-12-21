using EntityTracker.Application.Schemas;
using EntityTracker.Domain;
using EntityTracker.Wpf.ViewModels;

namespace EntityTracker.Wpf.Tests.ViewModels;

/// <summary>The push review in the import review's layout: a tracker's changes in sections, decided with Apply or Skip.</summary>
public sealed class SchemaPushViewModelTests
{
    private static readonly Tracker TeamA = new(TrackerId.New(), ProjectId.New(), "Team A",
        DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch);

    [Fact]
    public void ATrackersChangesAreInTheImportReviewsSectionsWithTheirOwnCards()
    {
        SchemaEntityId order = SchemaEntityId.New(), payment = SchemaEntityId.New(), refund = SchemaEntityId.New(),
            customer = SchemaEntityId.New(), product = SchemaEntityId.New();
        SchemaPushDependencyComparison comparison = new(order,
            [new SchemaImportDependencyName("Customer", true)], [new SchemaImportDependencyName("Product", true)]);
        TrackerPushPlan plan = new(TeamA, "", [
            Change(refund, SchemaPushChangeKind.Added, "Refund"),
            Change(order, SchemaPushChangeKind.DependencyRemoved, "Order", customer),
            Change(order, SchemaPushChangeKind.DependencyAdded, "Order", product),
            Change(payment, SchemaPushChangeKind.Group, "Payment"),
            Change(payment, SchemaPushChangeKind.Name, "Payment"),
            Change(customer, SchemaPushChangeKind.Removed, "Customer")
        ], false) { DependencyComparisons = [comparison] };

        IReadOnlyList<SchemaPushSection> sections = SchemaPushViewModel.Sections(plan);

        Assert.Equal(["Removed entities", "Renamed and regrouped", "Changed dependencies", "New entities"],
            sections.Select(static section => section.Title));
        SchemaPushCard renamed = Assert.Single(sections[1].Cards);
        Assert.Equal(("Payment", 2), (renamed.Title, renamed.Changes.Count));
        SchemaPushCard dependencies = Assert.Single(sections[2].Cards);
        Assert.Equal("In the tracker: Customer (removed)", dependencies.InTrackerText!.PlainText);
        Assert.Equal("In the schema: Product (added)", dependencies.InSchemaText!.PlainText);
        Assert.False(sections[3].Cards[0].HasComparison);

        // Apply all and Skip all decide one section; the others stay undecided.
        sections[0].ApplyAllCommand.Execute(null);
        sections[2].SkipAllCommand.Execute(null);
        Assert.True(sections[0].Changes.Single().IsApplied);
        Assert.All(sections[2].Changes, static change => Assert.True(change.IsSkipped));
        Assert.All(sections[1].Changes, static change => Assert.False(change.IsDecided));

        SchemaPushTrackerItem tracker = new(TeamA.Name, sections);
        Assert.True(tracker.IsExpanded);
        Assert.Equal("3 of 6 decided", tracker.DecidedText);
        tracker.DecideLaterCommand.Execute(null);
        Assert.Equal("Nothing decided: this tracker is left for a later push.", tracker.DecidedText);
        tracker.ApplyAllCommand.Execute(null);
        Assert.All(tracker.Changes, static change => Assert.True(change.IsApplied));
    }

    [Fact]
    public void AnAddedEntityKeepsItsOwnDependencyChangesOnItsCard()
    {
        SchemaEntityId refund = SchemaEntityId.New();
        TrackerPushPlan plan = new(TeamA, "", [
            Change(refund, SchemaPushChangeKind.Linked, "Refund"),
            Change(refund, SchemaPushChangeKind.DependencyAdded, "Refund", SchemaEntityId.New())
        ], false);

        SchemaPushSection section = Assert.Single(SchemaPushViewModel.Sections(plan));

        Assert.Equal("New entities", section.Title);
        Assert.Equal(2, Assert.Single(section.Cards).Changes.Count);
    }

    private static SchemaPushChange Change(SchemaEntityId id, SchemaPushChangeKind kind, string entity,
        SchemaEntityId? dependency = null) =>
        new(TeamA.Id, TeamA.Name, id, dependency, kind, entity, false, $"{kind} {entity}", "Use it", "Keep it");
}
