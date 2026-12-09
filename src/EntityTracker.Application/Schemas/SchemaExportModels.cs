using EntityTracker.Domain;

namespace EntityTracker.Application.Schemas;

/// <summary>The file a schema is exported to: an Excel workbook or a CSV file.</summary>
public enum SchemaExportFormat
{
    Excel,
    Csv
}

/// <summary>One entity of an exported schema: its name and the names of the entities it depends on.</summary>
public sealed record SchemaExportRow(string Name, IReadOnlyList<string> DependencyNames);

/// <summary>
/// The rows of a schema export, in the layout schema import reads: an <see cref="EntityHeader"/> column and a
/// <see cref="DependsOnHeader"/> column, so an exported file can be imported again as it is.
/// </summary>
public static class SchemaExportRows
{
    public const string EntityHeader = "Entity";
    public const string DependsOnHeader = "Depends on";

    /// <summary>The schema's entities by name, each with the names it depends on, also by name.</summary>
    public static IReadOnlyList<SchemaExportRow> From(SchemaContent content)
    {
        ArgumentNullException.ThrowIfNull(content);
        Dictionary<SchemaEntityId, string> names = content.Entities.ToDictionary(
            static entity => entity.Id, static entity => entity.Name);
        ILookup<SchemaEntityId, string> dependencies = content.Dependencies
            .Where(dependency => names.ContainsKey(dependency.DependencyEntityId))
            .ToLookup(static dependency => dependency.DependentEntityId,
                dependency => names[dependency.DependencyEntityId]);
        return content.Entities
            .OrderBy(static entity => entity.Name, StringComparer.OrdinalIgnoreCase)
            .ThenBy(static entity => entity.Name, StringComparer.Ordinal)
            .Select(entity => new SchemaExportRow(entity.Name, dependencies[entity.Id]
                .OrderBy(static name => name, StringComparer.OrdinalIgnoreCase)
                .ThenBy(static name => name, StringComparer.Ordinal)
                .ToArray()))
            .ToArray();
    }
}

/// <summary>Writes a schema export to a CSV or Excel file.</summary>
public interface ISchemaExportFileWriter
{
    /// <summary>
    /// Writes <paramref name="rows"/> to <paramref name="path"/>, replacing the file only once it is complete.
    /// <paramref name="csvDelimiter"/> separates a CSV file's columns.
    /// </summary>
    Task WriteAsync(string path, SchemaExportFormat format, IReadOnlyList<SchemaExportRow> rows,
        char csvDelimiter, CancellationToken cancellationToken = default);
}
