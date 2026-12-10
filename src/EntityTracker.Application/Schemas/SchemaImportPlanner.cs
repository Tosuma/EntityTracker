using EntityTracker.Application.Dependencies;
using EntityTracker.Domain;

namespace EntityTracker.Application.Schemas;

/// <summary>
/// Works out what importing a file into a schema would change. Names are matched across spellings
/// (<see cref="EntityNameMatching"/>); rows for the same entity are merged. An entity with a row gets the
/// file's dependencies; one only named in another row's Depends on keeps its own. Entities the import adds
/// are spelled in the schema's naming style. Without a Depends on column, every entity keeps its own.
/// For each existing entity whose dependencies change, the plan also lists what it depends on now and in
/// the file, so the review can show them side by side.
/// </summary>
public static class SchemaImportPlanner
{
    /// <param name="existing">The schema now, or null for a new schema made from the file.</param>
    /// <param name="resolutions">
    /// What an ambiguous name means, by its key: one of the candidates, or null to add it as a new entity.
    /// </param>
    public static SchemaImportPlan Plan(
        SchemaContent? existing,
        SchemaImportFile file,
        SchemaImportMode mode,
        EntityNamingStyle namingStyle,
        IReadOnlyDictionary<string, SchemaEntityId?>? resolutions = null)
    {
        ArgumentNullException.ThrowIfNull(file);
        resolutions ??= new Dictionary<string, SchemaEntityId?>();
        DateTimeOffset? plannedAgainst = existing?.Schema.UpdatedAtUtc;
        List<string> problems = [.. file.Problems];

        // The file's entities, by key, in the order the file names them.
        Dictionary<string, FileEntity> entities = new(StringComparer.Ordinal);
        List<FileEntity> order = [];
        FileEntity Named(string name)
        {
            string key = EntityNameMatching.LooseKey(name);
            if (entities.TryGetValue(key, out FileEntity? entity))
            {
                entity.Spellings.Add(name);
                return entity;
            }

            entity = new FileEntity(key, name);
            entities[key] = entity;
            order.Add(entity);
            return entity;
        }

        foreach (SchemaImportRow row in file.Rows)
        {
            string name = row.Name.Trim();
            string[] dependencyNames = (row.DependencyNames ?? []).Select(static name => name.Trim())
                .Where(static name => name.Length > 0).ToArray();
            if (name.Length == 0)
            {
                if (dependencyNames.Length > 0)
                    problems.Add($"Row {row.RowNumber} has dependencies but no entity name.");
                continue;
            }

            FileEntity entity = Named(name);
            entity.HasRow |= row.DependencyNames is not null;
            foreach (string dependencyName in dependencyNames)
            {
                FileEntity target = Named(dependencyName);
                if (target == entity)
                {
                    problems.Add($"Row {row.RowNumber}: {name} depends on itself.");
                    continue;
                }

                if (!entity.Dependencies.Contains(target)) entity.Dependencies.Add(target);
            }
        }

        if (problems.Count == 0 && order.Count == 0)
            problems.Add("The file has no entities.");
        IReadOnlyList<FileEntity>? loop = SchemaGraph.FindCycle(order
            .SelectMany(static entity => entity.Dependencies.Select(target => (entity, target))));
        if (loop is not null)
            problems.Add("The file's dependencies form a loop: " +
                         string.Join(" → ", loop.Select(static entity => entity.Name)) + ".");
        if (problems.Count > 0)
            return new SchemaImportPlan(mode, namingStyle, plannedAgainst, problems, [], [], []);

        // Which of the schema's entities each file entity is.
        IReadOnlyList<SchemaEntity> schemaEntities = existing?.Entities ?? [];
        ILookup<string, SchemaEntity> byKey = schemaEntities.ToLookup(
            static entity => EntityNameMatching.LooseKey(entity.Name), StringComparer.Ordinal);
        List<SchemaImportAmbiguity> ambiguities = [];
        HashSet<SchemaEntityId> undecided = [];
        foreach (FileEntity entity in order)
        {
            SchemaEntity[] candidates = byKey[entity.Key].ToArray();
            if (candidates.Length == 1)
            {
                entity.Existing = candidates[0];
                continue;
            }

            if (candidates.Length == 0) continue;
            SchemaEntity[] exact = candidates.Where(candidate => entity.Spellings.Any(spelling =>
                EntitySourceKey.From(spelling) == EntitySourceKey.From(candidate.Name))).ToArray();
            if (exact.Length == 1)
            {
                entity.Existing = exact[0];
            }
            else if (resolutions.TryGetValue(entity.Key, out SchemaEntityId? chosen) &&
                     (chosen is null || candidates.Any(candidate => candidate.Id == chosen)))
            {
                entity.Existing = candidates.FirstOrDefault(candidate => candidate.Id == chosen);
            }
            else
            {
                entity.IsAmbiguous = true;
                foreach (SchemaEntity candidate in candidates) undecided.Add(candidate.Id);
                ambiguities.Add(new SchemaImportAmbiguity(entity.Key, entity.Name,
                    candidates.OrderBy(static candidate => candidate.Name, StringComparer.CurrentCultureIgnoreCase)
                        .ToArray()));
            }
        }

        Dictionary<SchemaEntityId, SchemaEntity> byId = schemaEntities.ToDictionary(static entity => entity.Id);
        HashSet<SchemaEntityId> matched = order.Where(static entity => entity.Existing is not null)
            .Select(static entity => entity.Existing!.Id).ToHashSet();
        HashSet<SchemaEntityId> removable = mode == SchemaImportMode.Full
            ? byId.Keys.Where(id => !matched.Contains(id) && !undecided.Contains(id)).ToHashSet()
            : [];
        IReadOnlyList<SchemaDependency> current = existing?.Dependencies ?? [];

        List<SchemaImportChange> changes = [];
        List<SchemaImportUnchanged> unchanged = [];
        List<SchemaImportDependencyComparison> comparisons = [];
        foreach (FileEntity entity in order.Where(static entity => !entity.IsAmbiguous))
        {
            SchemaImportEntityRef self = Ref(entity);
            bool changed = false;
            if (entity.Existing is null)
            {
                string written = entity.Name.Trim();
                changes.Add(new SchemaImportChange(AddKey(entity), SchemaImportChangeKind.AddEntity, self, null,
                    [], [], written == self.Name ? null : written));
            }

            if (entity.HasRow)
            {
                HashSet<SchemaEntityId> now = entity.Existing is { } schemaEntity
                    ? current.Where(dependency => dependency.DependentEntityId == schemaEntity.Id)
                        .Select(static dependency => dependency.DependencyEntityId).ToHashSet()
                    : [];
                SchemaEntityId[] before = [.. now];
                HashSet<FileEntity> added = [];
                foreach (FileEntity target in entity.Dependencies.Where(static target => !target.IsAmbiguous))
                {
                    if (target.Existing is { } existingTarget && now.Remove(existingTarget.Id)) continue;
                    added.Add(target);
                    List<string> requires = [];
                    if (entity.Existing is null) requires.Add(AddKey(entity));
                    if (target.Existing is null) requires.Add(AddKey(target));
                    changes.Add(new SchemaImportChange($"dep+:{entity.Key}>{target.Key}",
                        SchemaImportChangeKind.AddDependency, self, Ref(target), requires, []));
                    changed = true;
                }

                // A dependency on an entity whose name is still ambiguous is left until it is chosen.
                SchemaEntityId[] removedIds = now.Where(id => !undecided.Contains(id)).ToArray();
                foreach (SchemaEntityId removed in removedIds)
                {
                    SchemaEntity target = byId[removed];
                    changes.Add(new SchemaImportChange($"dep-:{entity.Existing!.Id.Value:D}>{removed.Value:D}",
                        SchemaImportChangeKind.RemoveDependency, self,
                        new SchemaImportEntityRef(removed, EntityNameMatching.LooseKey(target.Name), target.Name), [],
                        removable.Contains(removed) ? [RemoveKey(removed)] : []));
                    changed = true;
                }

                if (changed && entity.Existing is not null)
                    comparisons.Add(new SchemaImportDependencyComparison(self,
                        Sorted(before.Select(id => new SchemaImportDependencyName(byId[id].Name,
                            removedIds.Contains(id)))),
                        Sorted(entity.Dependencies.Select(target => new SchemaImportDependencyName(
                            target.IsAmbiguous ? target.Name : Ref(target).Name, added.Contains(target))))));
            }

            if (entity.Existing is { } kept && !changed)
            {
                string? writtenAs = entity.Spellings.FirstOrDefault(spelling => spelling.Trim() != kept.Name);
                unchanged.Add(new SchemaImportUnchanged(kept.Name,
                    entity.Spellings.Any(spelling => spelling.Trim() == kept.Name) ? null : writtenAs?.Trim()));
            }
        }

        foreach (SchemaEntityId id in removable)
        {
            SchemaEntity entity = byId[id];
            string[] usedBy = current.Where(dependency => dependency.DependencyEntityId == id)
                .Select(dependency => byId[dependency.DependentEntityId].Name)
                .Order(StringComparer.CurrentCultureIgnoreCase).ToArray();
            changes.Add(new SchemaImportChange(RemoveKey(id), SchemaImportChangeKind.RemoveEntity,
                new SchemaImportEntityRef(id, EntityNameMatching.LooseKey(entity.Name), entity.Name), null, [], [],
                UsedBy: usedBy));
        }

        return new SchemaImportPlan(mode, namingStyle, plannedAgainst, [], ambiguities,
            changes.OrderBy(static change => change.Kind)
                .ThenBy(static change => change.Entity.Name, StringComparer.CurrentCultureIgnoreCase)
                .ThenBy(static change => change.Dependency?.Name, StringComparer.CurrentCultureIgnoreCase)
                .ToArray(),
            unchanged.OrderBy(static entity => entity.Name, StringComparer.CurrentCultureIgnoreCase).ToArray())
        {
            DependencyComparisons = comparisons
                .OrderBy(static comparison => comparison.Entity.Name, StringComparer.CurrentCultureIgnoreCase).ToArray()
        };

        SchemaImportEntityRef Ref(FileEntity entity) => entity.Existing is { } schemaEntity
            ? new SchemaImportEntityRef(schemaEntity.Id, entity.Key, schemaEntity.Name)
            : new SchemaImportEntityRef(null, entity.Key, EntityNamingStyles.Apply(entity.Name, namingStyle));
    }

    private static SchemaImportDependencyName[] Sorted(IEnumerable<SchemaImportDependencyName> names) =>
        names.OrderBy(static name => name.Name, StringComparer.CurrentCultureIgnoreCase).ToArray();

    internal static string AddKey(string key) => "entity+:" + key;

    private static string AddKey(FileEntity entity) => AddKey(entity.Key);

    private static string RemoveKey(SchemaEntityId id) => $"entity-:{id.Value:D}";

    private sealed class FileEntity(string key, string name)
    {
        public string Key { get; } = key;
        public string Name { get; } = name;
        public List<string> Spellings { get; } = [name];
        public List<FileEntity> Dependencies { get; } = [];
        public bool HasRow { get; set; }
        public SchemaEntity? Existing { get; set; }
        public bool IsAmbiguous { get; set; }
    }
}
