using EntityTracker.Application.Persistence;
using EntityTracker.Domain;

namespace EntityTracker.Application.Schemas;

/// <summary>
/// Plans an import of a file into a schema, or into a new schema, and applies the changes the user chose.
/// Everything chosen is applied in one transaction; nothing is applied when the schema changed since the
/// plan, a chosen change needs one that was skipped, or the result would have a dependency loop.
/// </summary>
public sealed class SchemaImportService(
    ISchemaStore store,
    ISchemaImportFileReader reader,
    TimeProvider? timeProvider = null)
{
    private readonly TimeProvider _timeProvider = timeProvider ?? TimeProvider.System;

    public IReadOnlyList<string> FilePatterns => reader.Patterns;

    public Task<SchemaImportFile> ReadAsync(string path, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        return reader.ReadAsync(path, cancellationToken);
    }

    /// <summary>What importing <paramref name="file"/> into the schema would change.</summary>
    public async Task<SchemaImportPlan> PlanAsync(
        SchemaId schemaId,
        SchemaImportFile file,
        SchemaImportMode mode,
        IReadOnlyDictionary<string, SchemaEntityId?>? resolutions = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(schemaId);
        SchemaContent content = await store.GetContentAsync(schemaId, cancellationToken)
            ?? throw new InvalidOperationException("The schema no longer exists.");
        return SchemaImportPlanner.Plan(content, file, mode, content.Schema.NamingStyle, resolutions);
    }

    /// <summary>What a new schema made from <paramref name="file"/> would hold.</summary>
    public static SchemaImportPlan PlanNew(SchemaImportFile file, EntityNamingStyle namingStyle) =>
        SchemaImportPlanner.Plan(null, file, SchemaImportMode.Partial, namingStyle);

    /// <summary>Applies the changes of <paramref name="plan"/> whose keys are in <paramref name="applied"/>.</summary>
    public async Task<SchemaImportResult> ApplyAsync(
        SchemaId schemaId,
        SchemaImportPlan plan,
        IReadOnlySet<string> applied,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(schemaId);
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(applied);
        SchemaContent? content = await store.GetContentAsync(schemaId, cancellationToken);
        if (content is null)
            return SchemaImportResult.Failed("The schema no longer exists.");
        if (content.Schema.LifecycleState != CatalogLifecycleState.Active)
            return SchemaImportResult.Failed("The schema is in the recycle bin. Restore it to import into it.");
        if (plan.PlannedAgainstUtc != content.Schema.UpdatedAtUtc)
            return SchemaImportResult.Failed("The schema changed since this review. Import the file again to review it.");

        Built built = Build(content.Entities, content.Dependencies, schemaId, plan, applied);
        if (built.Error is not null) return SchemaImportResult.Failed(built.Error);
        await store.ApplyAsync(schemaId, built.Changes!, cancellationToken);
        return built.Result(schemaId);
    }

    /// <summary>Creates a schema holding the changes of <paramref name="plan"/> that were chosen.</summary>
    public async Task<SchemaImportResult> CreateAsync(
        ProjectId projectId,
        string name,
        EntityNamingStyle namingStyle,
        SchemaImportPlan plan,
        IReadOnlySet<string> applied,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(projectId);
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(applied);
        string trimmed = name?.Trim() ?? string.Empty;
        if (trimmed.Length == 0)
            return SchemaImportResult.Failed("Enter a schema name.");
        if (await store.IsNameReservedAsync(projectId, trimmed, null, cancellationToken))
            return SchemaImportResult.Failed(
                "That schema name is already reserved in this project, including by recycled schemas.");

        DateTimeOffset now = _timeProvider.GetUtcNow().ToUniversalTime();
        Schema schema = new(SchemaId.New(), projectId, trimmed, now, now, namingStyle: namingStyle);
        Built built = Build([], [], schema.Id, plan, applied);
        if (built.Error is not null) return SchemaImportResult.Failed(built.Error);
        await store.CreateAsync(schema, built.Changes!, cancellationToken);
        return built.Result(schema.Id);
    }

    /// <summary>
    /// The changes applied with <paramref name="applied"/>: the chosen ones, and those a chosen change
    /// brings with it.
    /// </summary>
    public static IReadOnlySet<string> Effective(SchemaImportPlan plan, IReadOnlySet<string> applied) =>
        plan.Changes.Where(change => applied.Contains(change.Key) || change.ImpliedBy.Any(applied.Contains))
            .Select(static change => change.Key).ToHashSet(StringComparer.Ordinal);

    private static Built Build(
        IReadOnlyList<SchemaEntity> entities,
        IReadOnlyList<SchemaDependency> dependencies,
        SchemaId schemaId,
        SchemaImportPlan plan,
        IReadOnlySet<string> applied)
    {
        if (!plan.CanImport)
            return new Built("The file can't be imported until its problems are fixed and every name is chosen.");
        IReadOnlySet<string> effective = Effective(plan, applied);
        SchemaImportChange[] chosen = plan.Changes.Where(change => effective.Contains(change.Key)).ToArray();
        if (chosen.FirstOrDefault(change => change.Requires.Any(key => !effective.Contains(key))) is { } blocked)
            return new Built($"{Describe(blocked)} needs a change that was skipped.");

        Dictionary<string, SchemaEntity> added = new(StringComparer.Ordinal);
        foreach (SchemaImportChange change in chosen.Where(static c => c.Kind == SchemaImportChangeKind.AddEntity))
            added[change.Entity.Key] = new SchemaEntity(SchemaEntityId.New(), schemaId, change.Entity.Name);
        SchemaEntityId Id(SchemaImportEntityRef entity) => entity.ExistingId ?? added[entity.Key].Id;

        SchemaEntityId[] removedEntities = chosen.Where(static c => c.Kind == SchemaImportChangeKind.RemoveEntity)
            .Select(change => change.Entity.ExistingId!).ToArray();
        SchemaDependency[] addedDependencies = chosen
            .Where(static c => c.Kind == SchemaImportChangeKind.AddDependency)
            .Select(change => new SchemaDependency(Id(change.Entity), Id(change.Dependency!))).ToArray();
        SchemaDependency[] removedDependencies = chosen
            .Where(static c => c.Kind == SchemaImportChangeKind.RemoveDependency)
            .Select(change => new SchemaDependency(change.Entity.ExistingId!, change.Dependency!.ExistingId!))
            .ToArray();

        HashSet<SchemaEntityId> gone = [.. removedEntities];
        Dictionary<SchemaEntityId, string> names = entities.ToDictionary(static e => e.Id, static e => e.Name);
        foreach (SchemaEntity entity in added.Values) names[entity.Id] = entity.Name;
        IReadOnlyList<SchemaEntityId>? loop = SchemaGraph.FindCycle(dependencies.Except(removedDependencies)
            .Concat(addedDependencies)
            .Where(dependency => !gone.Contains(dependency.DependentEntityId) &&
                                 !gone.Contains(dependency.DependencyEntityId))
            .Select(static dependency => (dependency.DependentEntityId, dependency.DependencyEntityId)));
        if (loop is not null)
            return new Built("With these choices the schema's dependencies would form a loop: " +
                             string.Join(" → ", loop.Select(id => names[id])) +
                             ". Apply or skip the dependency changes on those entities together.");

        return new Built(null, new SchemaChangeSet([.. added.Values], removedEntities, addedDependencies,
            removedDependencies));
    }

    private static string Describe(SchemaImportChange change) => change.Kind switch
    {
        SchemaImportChangeKind.AddDependency => $"{change.Entity.Name} depending on {change.Dependency!.Name}",
        _ => change.Entity.Name
    };

    private sealed record Built(string? Error, SchemaChangeSet? Changes = null)
    {
        public SchemaImportResult Result(SchemaId schemaId) => new(true, null, schemaId,
            Changes!.UpsertedEntities.Count, Changes.RemovedEntityIds.Count,
            Changes.AddedDependencies.Count + Changes.RemovedDependencies.Count);
    }
}
