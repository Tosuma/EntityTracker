using EntityTracker.Application.Schemas;
using EntityTracker.Domain;

namespace EntityTracker.Application.Tests.Schemas;

public sealed class SchemaImportPlannerTests
{
    private static readonly DateTimeOffset Time = new(2026, 12, 1, 0, 0, 0, TimeSpan.Zero);
    private static readonly SchemaId SchemaId = SchemaId.New();

    [Fact]
    public void Partial_AddsNewEntitiesAndChangesListedDependencies_AndLeavesTheRestAlone()
    {
        SchemaContent schema = Content(
            ("CustomerOrder", ["Customer"]),
            ("Customer", []),
            ("Product", []),
            ("Invoice", ["CustomerOrder"]));

        SchemaImportPlan plan = SchemaImportPlanner.Plan(schema, File(
                ("customer_order", "Product; Price list"),
                ("Customer", "")),
            SchemaImportMode.Partial, EntityNamingStyle.PascalCase);

        Assert.True(plan.CanImport);
        Assert.Equal(SchemaId, schema.Schema.Id);
        Assert.Equal(Time, plan.PlannedAgainstUtc);
        SchemaImportChange added = Assert.Single(plan.Changes, c => c.Kind == SchemaImportChangeKind.AddEntity);
        Assert.Equal("PriceList", added.Entity.Name);
        Assert.Equal("Price list", added.WrittenAs);
        Assert.Equal(
            [("CustomerOrder", "PriceList", true), ("CustomerOrder", "Product", false)],
            plan.Changes.Where(c => c.Kind == SchemaImportChangeKind.AddDependency)
                .Select(c => (c.Entity.Name, c.Dependency!.Name, c.Requires.Count == 1)));
        SchemaImportChange removed = Assert.Single(plan.Changes, c => c.Kind == SchemaImportChangeKind.RemoveDependency);
        Assert.Equal(("CustomerOrder", "Customer"), (removed.Entity.Name, removed.Dependency!.Name));
        // Invoice isn't in the file, so a partial import leaves it; nothing is offered for removal.
        Assert.DoesNotContain(plan.Changes, c => c.Kind == SchemaImportChangeKind.RemoveEntity);
        // Customer is listed with no dependencies, as it has; Product is only named, so it keeps its own.
        Assert.Equal([new SchemaImportUnchanged("Customer", null), new SchemaImportUnchanged("Product", null)],
            plan.Unchanged);
    }

    [Fact]
    public void Full_OffersEntitiesTheFileDoesntNameForRemoval_WithTheDependenciesOnThem()
    {
        SchemaContent schema = Content(
            ("Order", ["Customer", "Legacy"]),
            ("Customer", []),
            ("Legacy", []));

        SchemaImportPlan plan = SchemaImportPlanner.Plan(schema, File(("order", "customer")),
            SchemaImportMode.Full, EntityNamingStyle.AsWritten);

        SchemaImportChange removeLegacy = Assert.Single(plan.Changes, c => c.Kind == SchemaImportChangeKind.RemoveEntity);
        Assert.Equal("Legacy", removeLegacy.Entity.Name);
        Assert.Equal(["Order"], removeLegacy.UsedBy);
        SchemaImportChange dependency = Assert.Single(plan.Changes, c => c.Kind == SchemaImportChangeKind.RemoveDependency);
        Assert.Equal([removeLegacy.Key], dependency.ImpliedBy);
        // Spelling-only differences are unchanged, with how the file wrote them.
        Assert.Equal([new SchemaImportUnchanged("Customer", "customer")], plan.Unchanged);
    }

    [Fact]
    public void AnEntityWhoseDependenciesChange_ListsThemNowAndInTheFile_ToCompare()
    {
        SchemaContent schema = Content(
            ("Order", ["Inventory", "Customer", "Billing"]),
            ("Customer", []),
            ("Billing", []),
            ("Inventory", []),
            ("Product", ["Customer"]));

        SchemaImportPlan plan = SchemaImportPlanner.Plan(schema, File(
                ("order", "Customer; Billing; Shipping"),
                ("Product", "Customer"),
                ("Customer", "")),
            SchemaImportMode.Partial, EntityNamingStyle.PascalCase);

        // Only Order changes: Product and Customer have the dependencies the file gives them.
        SchemaImportDependencyComparison comparison = Assert.Single(plan.DependencyComparisons);
        Assert.Equal("Order", comparison.Entity.Name);
        Assert.Equal([new("Billing", false), new("Customer", false), new SchemaImportDependencyName("Inventory", true)],
            comparison.Now);
        Assert.Equal([new("Billing", false), new("Customer", false), new SchemaImportDependencyName("Shipping", true)],
            comparison.InFile);

        // An entity that loses every dependency is compared with an empty list.
        SchemaImportPlan cleared = SchemaImportPlanner.Plan(schema, File(("Product", "")),
            SchemaImportMode.Partial, EntityNamingStyle.PascalCase);
        SchemaImportDependencyComparison product = Assert.Single(cleared.DependencyComparisons);
        Assert.Equal([new SchemaImportDependencyName("Customer", true)], product.Now);
        Assert.Empty(product.InFile);
    }

    [Fact]
    public void RowsForTheSameEntityMerge_SoAnEdgeListWorks()
    {
        SchemaImportPlan plan = SchemaImportPlanner.Plan(null, File(
                ("Order line", "Order"),
                ("order_line", "Product"),
                ("Order", "Customer")),
            SchemaImportMode.Partial, EntityNamingStyle.SnakeCase);

        Assert.Equal(["customer", "order", "order_line", "product"], plan.Changes
            .Where(c => c.Kind == SchemaImportChangeKind.AddEntity).Select(c => c.Entity.Name).Order());
        Assert.Equal(3, plan.Changes.Count(c => c.Kind == SchemaImportChangeKind.AddDependency));
        Assert.All(plan.Changes.Where(c => c.Kind == SchemaImportChangeKind.AddDependency),
            c => Assert.Equal(2, c.Requires.Count));
    }

    [Fact]
    public void WithoutADependsOnColumn_EntitiesKeepTheirDependencies()
    {
        SchemaContent schema = Content(("Order", ["Customer"]), ("Customer", []));
        SchemaImportFile file = new("entities.csv",
            [new SchemaImportRow(2, "Order", null), new SchemaImportRow(3, "Product", null)], []);

        SchemaImportPlan plan = SchemaImportPlanner.Plan(schema, file, SchemaImportMode.Full, EntityNamingStyle.AsWritten);

        Assert.Equal([SchemaImportChangeKind.AddEntity, SchemaImportChangeKind.RemoveEntity],
            plan.Changes.Select(c => c.Kind));
        Assert.Equal("Customer", plan.Changes[1].Entity.Name);
    }

    [Fact]
    public void ANameMatchingSeveralEntities_IsAskedAbout_AndPlannedOnceChosen()
    {
        SchemaContent schema = Content(("Order Line", []), ("OrderLine", []), ("Order", []));
        SchemaImportFile file = File(("order_line", "Order"));

        SchemaImportPlan plan = SchemaImportPlanner.Plan(schema, file, SchemaImportMode.Full, EntityNamingStyle.AsWritten);

        Assert.False(plan.CanImport);
        SchemaImportAmbiguity ambiguity = Assert.Single(plan.Ambiguities);
        Assert.Equal(["Order Line", "OrderLine"], ambiguity.Candidates.Select(c => c.Name));
        // Neither candidate is offered for removal until one is chosen.
        Assert.Empty(plan.Changes);

        SchemaEntityId chosen = ambiguity.Candidates[1].Id;
        plan = SchemaImportPlanner.Plan(schema, file, SchemaImportMode.Full, EntityNamingStyle.AsWritten,
            new Dictionary<string, SchemaEntityId?> { [ambiguity.Key] = chosen });

        Assert.True(plan.CanImport);
        Assert.Equal(
            [(SchemaImportChangeKind.RemoveEntity, "Order Line"), (SchemaImportChangeKind.AddDependency, "OrderLine")],
            plan.Changes.Select(c => (c.Kind, c.Entity.Name)));

        // An exact spelling needs no question.
        plan = SchemaImportPlanner.Plan(schema, File(("OrderLine", "")), SchemaImportMode.Partial,
            EntityNamingStyle.AsWritten);
        Assert.Empty(plan.Ambiguities);
    }

    [Theory]
    [InlineData("Order", "order", "depends on itself")]
    [InlineData("", "Order", "has dependencies but no entity name")]
    public void ProblemsInTheFile_StopTheImport(string name, string dependencies, string problem)
    {
        SchemaImportPlan plan = SchemaImportPlanner.Plan(null, File((name, dependencies)),
            SchemaImportMode.Partial, EntityNamingStyle.AsWritten);

        Assert.False(plan.CanImport);
        Assert.Contains(problem, Assert.Single(plan.Problems));
        Assert.Empty(plan.Changes);
    }

    [Fact]
    public void ALoopInTheFile_IsAProblem()
    {
        SchemaImportPlan plan = SchemaImportPlanner.Plan(null, File(("A", "B"), ("B", "C"), ("c", "a")),
            SchemaImportMode.Partial, EntityNamingStyle.AsWritten);

        Assert.Equal("The file's dependencies form a loop: A → B → C → A.", Assert.Single(plan.Problems));
    }

    [Fact]
    public void AFileThatMatchesTheSchema_HasNothingToImport()
    {
        SchemaContent schema = Content(("Order", ["Customer"]), ("Customer", []));

        SchemaImportPlan plan = SchemaImportPlanner.Plan(schema, File(("Order", "Customer"), ("Customer", "")),
            SchemaImportMode.Full, EntityNamingStyle.AsWritten);

        Assert.True(plan.CanImport);
        Assert.Empty(plan.Changes);
        Assert.Equal(2, plan.Unchanged.Count);
    }

    private static SchemaImportFile File(params (string Name, string Dependencies)[] rows) => new("schema.csv",
        rows.Select((row, index) => new SchemaImportRow(index + 2, row.Name,
            row.Dependencies.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)))
            .ToArray(), []);

    private static SchemaContent Content(params (string Name, string[] Dependencies)[] entities)
    {
        Schema schema = new(SchemaId, ProjectId.New(), "Model", Time, Time);
        SchemaEntity[] list = entities.Select(e => new SchemaEntity(SchemaEntityId.New(), SchemaId, e.Name)).ToArray();
        SchemaEntity Find(string name) => list.Single(e => e.Name == name);
        SchemaDependency[] dependencies = entities.SelectMany(e => e.Dependencies.Select(d =>
            new SchemaDependency(Find(e.Name).Id, Find(d).Id))).ToArray();
        return new SchemaContent(schema, list, dependencies);
    }
}
