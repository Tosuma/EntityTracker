using System.Text;

using ClosedXML.Excel;

using EntityTracker.Application.Projects;
using EntityTracker.Application.Schemas;
using EntityTracker.Domain;
using EntityTracker.Infrastructure.Persistence;
using EntityTracker.Infrastructure.Schemas;
using EntityTracker.Infrastructure.Tests.Persistence;

namespace EntityTracker.Infrastructure.Tests.Schemas;

public sealed class SchemaImportTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("entitytracker-import-").FullName;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    [Fact]
    public async Task Csv_DetectsTheDelimiter_ReadsQuotesAndBom_AndSplitsDependencyCells()
    {
        string path = Write("model.csv",
            "﻿Group;Entity name;Depends on\r\n" +
            "Sales;Order;\"Customer, Product\"\r\n" +
            "Sales;\"Order \"\"line\"\"\";Order|Product\n" +
            ";;\n" +
            "Sales;Customer;");

        SchemaImportFile file = await new SchemaImportFileReader().ReadAsync(path);

        Assert.Equal("model.csv", file.FileName);
        Assert.Empty(file.Problems);
        Assert.Collection(file.Rows,
            row => Assert.Equal("2:Order:Customer|Product", Row(row)),
            row => Assert.Equal("3:Order \"line\":Order|Product", Row(row)),
            row => Assert.Equal("5:Customer:", Row(row)));
    }

    [Fact]
    public async Task Csv_WithoutADependsOnColumn_LeavesDependenciesUnknown()
    {
        string path = Write("names.csv", "Name\tNotes\nOrder\tkeep\nCustomer\t\n");

        SchemaImportFile file = await new SchemaImportFileReader().ReadAsync(path);

        Assert.Equal(["Order", "Customer"], file.Rows.Select(static row => row.Name));
        Assert.All(file.Rows, static row => Assert.Null(row.DependencyNames));
    }

    [Fact]
    public async Task Excel_ReadsTheFirstWorksheet_WithLineBreaksInDependencyCells()
    {
        string path = Path.Combine(_folder, "model.xlsx");
        using (XLWorkbook workbook = new())
        {
            IXLWorksheet sheet = workbook.Worksheets.Add("Schema");
            sheet.Cell(2, 2).Value = "entity";
            sheet.Cell(2, 3).Value = "DEPENDENCIES";
            sheet.Cell(3, 2).Value = "Order";
            sheet.Cell(3, 3).Value = "Customer\nProduct";
            sheet.Cell(4, 2).Value = "Customer";
            workbook.Worksheets.Add("Ignored").Cell(1, 1).Value = "Something else";
            workbook.SaveAs(path);
        }

        SchemaImportFile file = await new SchemaImportFileReader().ReadAsync(path);

        Assert.Empty(file.Problems);
        Assert.Collection(file.Rows,
            row => Assert.Equal("3:Order:Customer|Product", Row(row)),
            row => Assert.Equal("4:Customer:", Row(row)));
    }

    [Theory]
    [InlineData("model.txt", "Entity\nOrder", "Only CSV")]
    [InlineData("empty.csv", "\n\n", "The file is empty.")]
    [InlineData("headerless.csv", "Order,Customer\n", "one called Entity")]
    [InlineData("broken.xlsx", "not a workbook", "couldn't be read")]
    public async Task UnreadableFiles_AreReportedAsProblems(string name, string content, string problem)
    {
        SchemaImportFile file = await new SchemaImportFileReader().ReadAsync(Write(name, content));

        Assert.Empty(file.Rows);
        Assert.Contains(problem, Assert.Single(file.Problems));
    }

    [Fact]
    public async Task Apply_MakesOnlyTheChosenChanges_AndRefusesAChangeWhoseNeedWasSkipped()
    {
        await using TemporarySqliteFile database = new();
        (SqliteDatabase sqlite, Project project) = await OpenAsync(database);
        Schema schema = await Management(sqlite).CreateAsync(project.Id, "Model", EntityNamingStyle.SnakeCase);
        SchemaEditingService editing = new(new SqliteSchemaStore(sqlite));
        await editing.SaveEntityAsync(schema.Id, new SchemaEntityEdit(null, "order", "Sales", ["customer"]));
        SchemaImportService import = Service(sqlite);

        SchemaImportPlan plan = await import.PlanAsync(schema.Id, await Read(
                "Entity,Depends on\nOrder,Product\nInvoice Line,Order\n"),
            SchemaImportMode.Partial);
        Assert.True(plan.CanImport);
        string addInvoice = Key(plan, SchemaImportChangeKind.AddEntity, "invoice_line");
        string addProduct = Key(plan, SchemaImportChangeKind.AddEntity, "product");
        string invoiceOnOrder = Key(plan, SchemaImportChangeKind.AddDependency, "invoice_line", "order");
        string orderOnProduct = Key(plan, SchemaImportChangeKind.AddDependency, "order", "product");
        Assert.Contains(plan.Changes, static change => change.Kind == SchemaImportChangeKind.RemoveDependency);

        SchemaImportResult refused = await import.ApplyAsync(schema.Id, plan,
            new HashSet<string> { addProduct, invoiceOnOrder });
        Assert.False(refused.Succeeded);
        Assert.Contains("invoice_line depending on order needs a change that was skipped", refused.ErrorMessage);

        SchemaImportResult result = await import.ApplyAsync(schema.Id, plan,
            new HashSet<string> { addInvoice, addProduct, invoiceOnOrder, orderOnProduct });
        Assert.True(result.Succeeded, result.ErrorMessage);
        Assert.Equal((2, 0, 2), (result.AddedEntities, result.RemovedEntities, result.DependencyChanges));

        SchemaContent content = await editing.GetContentAsync(schema.Id);
        Assert.Equal(["customer", "invoice_line", "order", "product"],
            content.Entities.Select(static entity => entity.Name).Order(StringComparer.Ordinal));
        Assert.Equal("Sales", content.Entities.Single(static entity => entity.Name == "order").GroupName);
        Assert.Equal(["invoice_line>order", "order>customer", "order>product"], Edges(content));
    }

    [Fact]
    public async Task Apply_RemovesAnEntityWithTheDependenciesOnIt_InAFullImport()
    {
        await using TemporarySqliteFile database = new();
        (SqliteDatabase sqlite, Project project) = await OpenAsync(database);
        Schema schema = await Management(sqlite).CreateAsync(project.Id, "Model");
        SchemaEditingService editing = new(new SqliteSchemaStore(sqlite));
        await editing.SaveEntityAsync(schema.Id, new SchemaEntityEdit(null, "Order", "", ["Customer", "Legacy"]));
        SchemaImportService import = Service(sqlite);

        SchemaImportPlan plan = await import.PlanAsync(schema.Id, await Read(
            "Entity,Depends on\norder,customer\nCUSTOMER,\n"), SchemaImportMode.Full);

        SchemaImportResult result = await import.ApplyAsync(schema.Id, plan,
            new HashSet<string> { Key(plan, SchemaImportChangeKind.RemoveEntity, "Legacy") });

        Assert.True(result.Succeeded, result.ErrorMessage);
        SchemaContent content = await editing.GetContentAsync(schema.Id);
        Assert.Equal(["Customer", "Order"], content.Entities.Select(static e => e.Name).Order(StringComparer.Ordinal));
        Assert.Equal(["Order>Customer"], Edges(content));
    }

    [Fact]
    public async Task Apply_RefusesAPlanMadeBeforeTheSchemaChanged_AndChoicesThatFormALoop()
    {
        await using TemporarySqliteFile database = new();
        (SqliteDatabase sqlite, Project project) = await OpenAsync(database);
        Schema schema = await Management(sqlite).CreateAsync(project.Id, "Model");
        SchemaEditingService editing = new(new SqliteSchemaStore(sqlite));
        await editing.SaveEntityAsync(schema.Id, new SchemaEntityEdit(null, "Order", "", ["Customer"]));
        SchemaImportService import = Service(sqlite);
        SchemaImportFile file = await Read("Entity,Depends on\nCustomer,Order\n");

        SchemaImportPlan stale = await import.PlanAsync(schema.Id, file, SchemaImportMode.Partial);
        await editing.SaveEntityAsync(schema.Id, new SchemaEntityEdit(null, "Product", "", []));
        SchemaImportResult refused = await import.ApplyAsync(schema.Id, stale,
            stale.Changes.Select(static change => change.Key).ToHashSet());
        Assert.False(refused.Succeeded);
        Assert.Contains("changed since this review", refused.ErrorMessage);

        SchemaImportPlan plan = await import.PlanAsync(schema.Id, file, SchemaImportMode.Partial);
        SchemaImportResult loop = await import.ApplyAsync(schema.Id, plan,
            new HashSet<string> { Key(plan, SchemaImportChangeKind.AddDependency, "Customer", "Order") });
        Assert.False(loop.Succeeded);
        Assert.Contains("would form a loop", loop.ErrorMessage);
        Assert.Equal(["Order>Customer"], Edges(await editing.GetContentAsync(schema.Id)));
    }

    [Fact]
    public async Task Create_MakesTheSchemaAndItsChosenContentTogether_InTheChosenStyle()
    {
        await using TemporarySqliteFile database = new();
        (SqliteDatabase sqlite, Project project) = await OpenAsync(database);
        SchemaImportService import = Service(sqlite);
        SchemaImportPlan plan = SchemaImportService.PlanNew(await Read(
            "Entity,Depends on\nOrder Line,\"Order, Product\"\nOrder,Customer\n"), EntityNamingStyle.KebabCase);
        HashSet<string> all = plan.Changes.Select(static change => change.Key).ToHashSet();
        all.Remove(Key(plan, SchemaImportChangeKind.AddDependency, "order", "customer"));
        all.Remove(Key(plan, SchemaImportChangeKind.AddEntity, "customer"));

        SchemaImportResult result = await import.CreateAsync(project.Id, " Imported ", EntityNamingStyle.KebabCase,
            plan, all);

        Assert.True(result.Succeeded, result.ErrorMessage);
        SqliteSchemaStore store = new(sqlite);
        Schema schema = Assert.IsType<Schema>(await store.GetAsync(result.SchemaId!));
        Assert.Equal(("Imported", EntityNamingStyle.KebabCase), (schema.Name, schema.NamingStyle));
        SchemaContent content = Assert.IsType<SchemaContent>(await store.GetContentAsync(schema.Id));
        Assert.Equal(["order", "order-line", "product"],
            content.Entities.Select(static e => e.Name).Order(StringComparer.Ordinal));
        Assert.Equal(["order-line>order", "order-line>product"], Edges(content));

        SchemaImportResult taken = await import.CreateAsync(project.Id, "imported", EntityNamingStyle.AsWritten,
            plan, all);
        Assert.False(taken.Succeeded);
        Assert.Contains("already reserved", taken.ErrorMessage);
    }

    private static string Key(SchemaImportPlan plan, SchemaImportChangeKind kind, string entity, string? dependency = null) =>
        Assert.Single(plan.Changes, change => change.Kind == kind && change.Entity.Name == entity &&
                                              change.Dependency?.Name == dependency).Key;

    private static string Row(SchemaImportRow row) =>
        $"{row.RowNumber}:{row.Name}:{string.Join("|", row.DependencyNames!)}";

    private static string[] Edges(SchemaContent content)
    {
        Dictionary<SchemaEntityId, string> names = content.Entities.ToDictionary(static e => e.Id, static e => e.Name);
        return content.Dependencies
            .Select(d => $"{names[d.DependentEntityId]}>{names[d.DependencyEntityId]}")
            .Order(StringComparer.Ordinal).ToArray();
    }

    private string Write(string name, string content)
    {
        string path = Path.Combine(_folder, name);
        File.WriteAllText(path, content, new UTF8Encoding(false));
        return path;
    }

    private Task<SchemaImportFile> Read(string csv) =>
        new SchemaImportFileReader().ReadAsync(Write($"{Guid.NewGuid():N}.csv", csv));

    private static SchemaImportService Service(SqliteDatabase database) =>
        new(new SqliteSchemaStore(database), new SchemaImportFileReader());

    private static SchemaManagementService Management(SqliteDatabase database) =>
        new(new SqliteProjectRepository(database), new SqliteSchemaStore(database));

    private static async Task<(SqliteDatabase, Project)> OpenAsync(TemporarySqliteFile file)
    {
        SqliteDatabase database = new(file.DatabasePath);
        await database.InitializeAsync();
        Project project = await new ProjectManagementService(
            new SqliteProjectRepository(database), new SqliteProjectTrackerStore(database))
            .CreateAsync("Import project");
        return (database, project);
    }
}
