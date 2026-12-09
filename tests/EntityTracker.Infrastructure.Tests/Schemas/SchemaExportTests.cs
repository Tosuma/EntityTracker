using System.Text;

using EntityTracker.Application.Projects;
using EntityTracker.Application.Schemas;
using EntityTracker.Domain;
using EntityTracker.Infrastructure.Persistence;
using EntityTracker.Infrastructure.Schemas;
using EntityTracker.Infrastructure.Tests.Persistence;

namespace EntityTracker.Infrastructure.Tests.Schemas;

public sealed class SchemaExportTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("entitytracker-export-").FullName;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    [Fact]
    public void Rows_ListEveryEntityByName_WithItsDependenciesByName()
    {
        SchemaId schemaId = SchemaId.New();
        SchemaEntity order = new(SchemaEntityId.New(), schemaId, "Order");
        SchemaEntity customer = new(SchemaEntityId.New(), schemaId, "customer");
        SchemaEntity product = new(SchemaEntityId.New(), schemaId, "Product");
        DateTimeOffset now = DateTimeOffset.UtcNow;
        SchemaContent content = new(new Schema(schemaId, ProjectId.New(), "Model", now, now),
            [product, order, customer],
            [new SchemaDependency(order.Id, product.Id), new SchemaDependency(order.Id, customer.Id)]);

        IReadOnlyList<SchemaExportRow> rows = SchemaExportRows.From(content);

        Assert.Equal(["customer:", "Order:customer|Product", "Product:"],
            rows.Select(static row => $"{row.Name}:{string.Join("|", row.DependencyNames)}"));
    }

    [Theory]
    [InlineData(SchemaExportFormat.Csv, ';')]
    [InlineData(SchemaExportFormat.Csv, ',')]
    [InlineData(SchemaExportFormat.Excel, ';')]
    public async Task ExportedFile_ReadsBackAsTheSameRows(SchemaExportFormat format, char delimiter)
    {
        SchemaExportRow[] rows =
        [
            new("=Total", []),
            new("Customer", []),
            new("Order \"line\"", ["-Discount", "=Total", "Customer"]),
            new("-Discount", ["@Mention"]),
            new("@Mention", [])
        ];
        string path = Path.Combine(_folder, format == SchemaExportFormat.Excel ? "model.xlsx" : "model.csv");

        await new SchemaExportFileWriter().WriteAsync(path, format, rows, delimiter);
        SchemaImportFile file = await new SchemaImportFileReader().ReadAsync(path);

        Assert.Empty(file.Problems);
        Assert.Equal(rows.Select(static row => $"{row.Name}:{string.Join("|", row.DependencyNames)}"),
            file.Rows.Select(static row => $"{row.Name}:{string.Join("|", row.DependencyNames!)}"));
        Assert.DoesNotContain(Directory.GetFiles(_folder), static name => Path.GetFileName(name).StartsWith('.'));
    }

    [Fact]
    public async Task Csv_GuardsCellsThatASpreadsheetWouldReadAsFormulas()
    {
        string path = Path.Combine(_folder, "guarded.csv");

        await new SchemaExportFileWriter().WriteAsync(path, SchemaExportFormat.Csv,
            [new SchemaExportRow("=Total", ["+Tax"]), new SchemaExportRow("Customer", ["Order", "Product"])], ',');

        string[] lines = (await File.ReadAllTextAsync(path, Encoding.UTF8)).TrimEnd().Split("\r\n");
        Assert.Equal(["Entity,Depends on", "'=Total,'+Tax", "Customer,\"Order\nProduct\""], lines);
    }

    [Fact]
    public async Task Export_ReplacesAnExistingFile()
    {
        string path = Path.Combine(_folder, "model.csv");
        await File.WriteAllTextAsync(path, "old content");

        await new SchemaExportFileWriter().WriteAsync(path, SchemaExportFormat.Csv,
            [new SchemaExportRow("Order", [])], ';');

        Assert.StartsWith("Entity;Depends on", (await File.ReadAllTextAsync(path)).TrimStart('﻿'));
    }

    [Theory]
    [InlineData(SchemaExportFormat.Csv)]
    [InlineData(SchemaExportFormat.Excel)]
    public async Task ExportedSchema_ImportsAsTheSameSchema_AndBackIntoItWithoutChanges(SchemaExportFormat format)
    {
        await using TemporarySqliteFile database = new();
        SqliteDatabase sqlite = new(database.DatabasePath);
        await sqlite.InitializeAsync();
        Project project = await new ProjectManagementService(
                new SqliteProjectRepository(sqlite), new SqliteProjectTrackerStore(sqlite))
            .CreateAsync("Export project");
        SqliteSchemaStore store = new(sqlite);
        Schema schema = await new SchemaManagementService(new SqliteProjectRepository(sqlite), store)
            .CreateAsync(project.Id, "Model", EntityNamingStyle.AsWritten);
        SchemaEditingService editing = new(store);
        await editing.SaveEntityAsync(schema.Id, new SchemaEntityEdit(null, "Order Line", "", ["Order", "Product"]));
        await editing.SaveEntityAsync(schema.Id, new SchemaEntityEdit(null, "Lonely", "", []));
        SchemaContent original = await editing.GetContentAsync(schema.Id);
        SchemaImportService import = new(store, new SchemaImportFileReader());
        string path = Path.Combine(_folder, format == SchemaExportFormat.Excel ? "model.xlsx" : "model.csv");

        await new SchemaExportFileWriter().WriteAsync(path, format, SchemaExportRows.From(original), ';');
        SchemaImportFile file = await import.ReadAsync(path);

        SchemaImportPlan back = await import.PlanAsync(schema.Id, file, SchemaImportMode.Full);
        Assert.True(back.CanImport, string.Join(" ", back.Problems));
        Assert.Empty(back.Changes);

        SchemaImportPlan fresh = SchemaImportService.PlanNew(file, EntityNamingStyle.AsWritten);
        SchemaImportResult created = await import.CreateAsync(project.Id, "Copy", EntityNamingStyle.AsWritten, fresh,
            fresh.Changes.Select(static change => change.Key).ToHashSet());
        Assert.True(created.Succeeded, created.ErrorMessage);
        SchemaContent copy = await editing.GetContentAsync(created.SchemaId!);
        Assert.Equal(Describe(original), Describe(copy));
    }

    private static string[] Describe(SchemaContent content) =>
        SchemaExportRows.From(content)
            .Select(static row => $"{row.Name}:{string.Join("|", row.DependencyNames)}")
            .ToArray();
}
