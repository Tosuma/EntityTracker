using EntityTracker.Domain;

namespace EntityTracker.Application.Schemas;

/// <summary>
/// How a file is imported into an existing schema. <see cref="Full"/>: the file is the whole schema, so the
/// schema's entities it doesn't name are offered for removal. <see cref="Partial"/>: only what the file
/// names changes.
/// </summary>
public enum SchemaImportMode
{
    Full,
    Partial
}

/// <summary>One entity of an import file: its name and the names it depends on, with the rows it came from.</summary>
/// <remarks><see cref="DependencyNames"/> is null when the file has no Depends on column: the entity keeps its own.</remarks>
public sealed record SchemaImportRow(int RowNumber, string Name, IReadOnlyList<string>? DependencyNames);

/// <summary>An import file as read: its rows, and problems that stop it from being imported.</summary>
public sealed record SchemaImportFile(
    string FileName,
    IReadOnlyList<SchemaImportRow> Rows,
    IReadOnlyList<string> Problems)
{
    public static SchemaImportFile Failed(string fileName, string problem) => new(fileName, [], [problem]);
}

/// <summary>Reads a CSV or Excel file of entities and their dependencies.</summary>
public interface ISchemaImportFileReader
{
    /// <summary>The file types it reads, as dialog filter patterns, e.g. "*.csv".</summary>
    IReadOnlyList<string> Patterns { get; }

    Task<SchemaImportFile> ReadAsync(string path, CancellationToken cancellationToken = default);
}

public enum SchemaImportChangeKind
{
    AddEntity,
    RemoveEntity,
    AddDependency,
    RemoveDependency
}

/// <summary>
/// An entity a change is about: one the schema has (<see cref="ExistingId"/>), or one the import adds,
/// known by its <see cref="Key"/> (<see cref="EntityTracker.Application.Dependencies.EntityNameMatching.LooseKey"/>).
/// </summary>
public sealed record SchemaImportEntityRef(SchemaEntityId? ExistingId, string Key, string Name);

/// <summary>
/// One change an import would make, decided as Apply or Skip. <see cref="Key"/> stays the same when the
/// import is planned again, so a decision survives choosing what an ambiguous name means.
/// <see cref="Requires"/>: changes that must be applied for this one to be (a dependency on a new entity
/// needs that entity). <see cref="ImpliedBy"/>: changes that apply this one with them (removing an entity
/// removes the dependencies on it).
/// </summary>
public sealed record SchemaImportChange(
    string Key,
    SchemaImportChangeKind Kind,
    SchemaImportEntityRef Entity,
    SchemaImportEntityRef? Dependency,
    IReadOnlyList<string> Requires,
    IReadOnlyList<string> ImpliedBy,
    string? WrittenAs = null,
    IReadOnlyList<string>? UsedBy = null);

/// <summary>
/// An existing entity whose dependencies the import changes: what it depends on now and what it depends on
/// in the file, each sorted by name, so the two can be compared.
/// </summary>
public sealed record SchemaImportDependencyComparison(
    SchemaImportEntityRef Entity,
    IReadOnlyList<SchemaImportDependencyName> Now,
    IReadOnlyList<SchemaImportDependencyName> InFile);

/// <summary>
/// One dependency in a <see cref="SchemaImportDependencyComparison"/>. <see cref="IsChanged"/>: the import
/// removes it (in Now) or adds it (in the file).
/// </summary>
public sealed record SchemaImportDependencyName(string Name, bool IsChanged);

/// <summary>A name in the file that could mean more than one of the schema's entities.</summary>
public sealed record SchemaImportAmbiguity(string Key, string FileName, IReadOnlyList<SchemaEntity> Candidates);

/// <summary>An entity the import leaves as it is, and how the file spelled it when that differs.</summary>
public sealed record SchemaImportUnchanged(string Name, string? WrittenAs);

/// <summary>
/// What importing a file would change. Nothing is applied until <see cref="SchemaImportService"/> is given
/// a decision for every change. A plan with <see cref="Problems"/> can't be imported.
/// </summary>
public sealed record SchemaImportPlan(
    SchemaImportMode Mode,
    EntityNamingStyle NamingStyle,
    DateTimeOffset? PlannedAgainstUtc,
    IReadOnlyList<string> Problems,
    IReadOnlyList<SchemaImportAmbiguity> Ambiguities,
    IReadOnlyList<SchemaImportChange> Changes,
    IReadOnlyList<SchemaImportUnchanged> Unchanged)
{
    public bool CanImport => Problems.Count == 0 && Ambiguities.Count == 0;

    /// <summary>Each existing entity whose dependencies change, with its dependencies now and in the file.</summary>
    public IReadOnlyList<SchemaImportDependencyComparison> DependencyComparisons { get; init; } = [];
}

/// <summary>The outcome of an import: a message when it was refused, and counts when it was applied.</summary>
public sealed record SchemaImportResult(
    bool Succeeded,
    string? ErrorMessage,
    SchemaId? SchemaId,
    int AddedEntities,
    int RemovedEntities,
    int DependencyChanges)
{
    public static SchemaImportResult Failed(string message) => new(false, message, null, 0, 0, 0);
}
