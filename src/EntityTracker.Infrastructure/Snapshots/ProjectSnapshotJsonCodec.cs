using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using EntityTracker.Application.Snapshots;
using EntityTracker.Application.GitSync;
using EntityTracker.Application.Tracking;

namespace EntityTracker.Infrastructure.Snapshots;

public sealed class ProjectSnapshotJsonCodec : IProjectSnapshotCodec
{
    private const string Root = ".entitytracker/";
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        // Indented with "\n" on every OS, so each file reads well in a Git diff and is byte-for-byte the
        // same wherever it was written.
        WriteIndented = true,
        NewLine = "\n",
        RespectRequiredConstructorParameters = true,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
    };

    public ProjectSnapshotPackage Encode(ProjectSnapshot snapshot)
    {
        ProjectSnapshotValidator.Validate(snapshot);
        SortedDictionary<string, byte[]> files = new(StringComparer.Ordinal)
        {
            [Root + "manifest.json"] = JsonSerializer.SerializeToUtf8Bytes(
                new Manifest(snapshot.FormatVersion, snapshot.Project.Id), JsonOptions),
            [Root + "project.json"] = JsonSerializer.SerializeToUtf8Bytes(snapshot.Project, JsonOptions)
        };

        if (snapshot.FormatVersion >= 2)
            foreach (SnapshotDeveloper developer in snapshot.Developers!.OrderBy(d => d.Id))
                files[Root + $"developers/{developer.Id:D}.json"] =
                    JsonSerializer.SerializeToUtf8Bytes(developer, JsonOptions);

        foreach (SnapshotTracker tracker in snapshot.Trackers.OrderBy(t => t.Id))
        {
            string prefix = TrackerPrefix(tracker.Id);
            files[prefix + "tracker.json"] = JsonSerializer.SerializeToUtf8Bytes(
                new TrackerDocument(tracker.Id, tracker.ProjectId, tracker.Name,
                    tracker.LifecycleState, tracker.CreatedAtUtc, tracker.UpdatedAtUtc,
                    tracker.RecycledAtUtc, tracker.CopiedFromTrackerId,
                    snapshot.FormatVersion >= 7 ? tracker.SyncBaseline?.Normalize() : null,
                    snapshot.FormatVersion >= 7 ? null : BaselineText(tracker.SyncBaseline),
                    snapshot.FormatVersion >= ProjectSnapshot.FirstSchemaLinkFormatVersion
                        ? tracker.SchemaLink?.Normalize()
                        : null), JsonOptions);
            foreach (SnapshotEntity entity in tracker.Entities.OrderBy(e => e.Id))
            {
                SnapshotEntity ordered = entity with
                {
                    Dependencies = entity.Dependencies.OrderBy(d => d.DependencyEntityId).ToArray(),
                    LegacyDependencies = entity.LegacyDependencies?.OrderBy(d => d.DependencyEntityId).ToArray(),
                    LegacyUnresolvedDependencies = entity.LegacyUnresolvedDependencies?.OrderBy(
                        d => d.DependencySourceName, StringComparer.Ordinal).ToArray(),
                    LegacyOverrides = entity.LegacyOverrides?.OrderBy(
                        d => d.DependencySourceName, StringComparer.Ordinal).ToArray(),
                    ResponsibilityPeriods = snapshot.FormatVersion >= 3
                        ? (entity.ResponsibilityPeriods ?? []).OrderBy(p => p.StartedAtUtc)
                            .ThenBy(p => p.Id).ToArray()
                        : entity.ResponsibilityPeriods
                };
                if (snapshot.FormatVersion >= 3 && ordered.ResponsibleDeveloper.Length > 0)
                    throw new InvalidDataException("Current snapshots cannot contain responsible text.");
                files[prefix + $"entities/{entity.Id:D}.json"] = snapshot.FormatVersion switch
                {
                    >= 6 => JsonSerializer.SerializeToUtf8Bytes(SnapshotEntityV6.From(ordered), JsonOptions),
                    >= 3 => JsonSerializer.SerializeToUtf8Bytes(SnapshotEntityV3.From(ordered, snapshot.FormatVersion >= 4, snapshot.FormatVersion >= 5), JsonOptions),
                    _ => JsonSerializer.SerializeToUtf8Bytes(SnapshotEntityLegacy.From(ordered), JsonOptions)
                };
            }
            foreach (SnapshotStatusEvent entry in tracker.StatusHistory.OrderBy(e => e.EventId))
                files[prefix + $"status-history/{entry.EventId:D}.json"] =
                    JsonSerializer.SerializeToUtf8Bytes(entry, JsonOptions);
            foreach (SnapshotProgress progress in tracker.ProgressHistory.OrderBy(p => p.SnapshotId))
                files[prefix + $"progress-history/{progress.SnapshotId:D}.json"] =
                    JsonSerializer.SerializeToUtf8Bytes(progress, JsonOptions);
            if (snapshot.FormatVersion >= ProjectSnapshot.FirstDependencyHistoryFormatVersion)
                foreach (SnapshotDependencyEvent entry in (tracker.DependencyHistory ?? []).OrderBy(e => e.EventId))
                    files[prefix + $"dependency-history/{entry.EventId:D}.json"] =
                        JsonSerializer.SerializeToUtf8Bytes(entry, JsonOptions);
            if (tracker.LegacyImportSummary is { } summary)
                files[prefix + "schema-import-summary.json"] =
                    JsonSerializer.SerializeToUtf8Bytes(summary, JsonOptions);
        }
        if (snapshot.FormatVersion >= ProjectSnapshot.FirstSchemaFormatVersion)
            foreach (SnapshotSchema schema in (snapshot.Schemas ?? []).OrderBy(s => s.Id))
            {
                string prefix = SchemaPrefix(schema.Id);
                files[prefix + "schema.json"] = JsonSerializer.SerializeToUtf8Bytes(
                    SchemaDocument.From(schema, snapshot.FormatVersion), JsonOptions);
                foreach (SnapshotSchemaEntity entity in schema.Entities.OrderBy(e => e.Id))
                    files[prefix + $"entities/{entity.Id:D}.json"] = JsonSerializer.SerializeToUtf8Bytes(
                        entity with { Dependencies = entity.Dependencies.Order().ToArray() }, JsonOptions);
            }
        return new ProjectSnapshotPackage(files, ContentHash(files));
    }

    public ProjectSnapshot Decode(IReadOnlyDictionary<string, byte[]> files)
    {
        ArgumentNullException.ThrowIfNull(files);
        Manifest manifest = Read<Manifest>(files, Root + "manifest.json");
        if (!ProjectSnapshot.IsSupportedFormat(manifest.FormatVersion))
            throw new ProjectSnapshotFormatVersionException(manifest.FormatVersion);
        SnapshotProject project = Read<SnapshotProject>(files, Root + "project.json");
        if (project.Id != manifest.ProjectId)
            throw new InvalidDataException("The manifest Project ID does not match project.json.");

        List<SnapshotTracker> trackers = [];
        foreach (string trackerPath in files.Keys.Where(p => p.StartsWith(Root + "trackers/", StringComparison.Ordinal) &&
                                                             p.EndsWith("/tracker.json", StringComparison.Ordinal))
                     .Order(StringComparer.Ordinal))
        {
            TrackerDocument doc = Read<TrackerDocument>(files, trackerPath);
            string prefix = TrackerPrefix(doc.Id);
            if (trackerPath != prefix + "tracker.json")
                throw new InvalidDataException("A Tracker document path does not match its ID.");
            SnapshotEntity[] entities = files.Keys.Where(p => p.StartsWith(prefix + "entities/", StringComparison.Ordinal))
                .Order(StringComparer.Ordinal).Select(p => manifest.FormatVersion switch
                {
                    >= 6 => ReadEntityV6(files, p, manifest.FormatVersion),
                    >= 3 => Read<SnapshotEntityV3>(files, p).ToSnapshotEntity(manifest.FormatVersion >= 4, manifest.FormatVersion >= 5),
                    _ => Read<SnapshotEntityLegacy>(files, p).ToSnapshotEntity()
                }).ToArray();
            SnapshotStatusEvent[] events = files.Keys.Where(p => p.StartsWith(prefix + "status-history/", StringComparison.Ordinal))
                .Order(StringComparer.Ordinal).Select(p => Read<SnapshotStatusEvent>(files, p)).ToArray();
            SnapshotProgress[] progress = files.Keys.Where(p => p.StartsWith(prefix + "progress-history/", StringComparison.Ordinal))
                .Order(StringComparer.Ordinal).Select(p => Read<SnapshotProgress>(files, p)).ToArray();
            SnapshotDependencyEvent[]? dependencyHistory =
                manifest.FormatVersion >= ProjectSnapshot.FirstDependencyHistoryFormatVersion
                    ? files.Keys.Where(p => p.StartsWith(prefix + "dependency-history/", StringComparison.Ordinal))
                        .Order(StringComparer.Ordinal).Select(p => Read<SnapshotDependencyEvent>(files, p))
                        .OrderBy(e => e.OccurredAtUtc).ThenBy(e => e.EventId).ToArray()
                    : null;
            string summaryPath = prefix + "schema-import-summary.json";
            SnapshotImportSummary? summary = files.ContainsKey(summaryPath)
                ? Read<SnapshotImportSummary>(files, summaryPath) : null;
            trackers.Add(new SnapshotTracker(doc.Id, doc.ProjectId, doc.Name, doc.LifecycleState,
                doc.CreatedAtUtc, doc.UpdatedAtUtc, doc.RecycledAtUtc, doc.CopiedFromTrackerId,
                entities, events, progress,
                manifest.FormatVersion >= 7 ? doc.SyncBaseline?.Normalize() : ReadBaselineText(doc.SyncBaselineJson),
                summary, doc.SchemaLink?.Normalize(), dependencyHistory));
        }
        SnapshotDeveloper[]? developers = manifest.FormatVersion >= 2
            ? files.Keys.Where(p => p.StartsWith(Root + "developers/", StringComparison.Ordinal))
                .Order(StringComparer.Ordinal).Select(p => Read<SnapshotDeveloper>(files, p)).ToArray()
            : null;
        List<SnapshotSchema>? schemas = manifest.FormatVersion >= ProjectSnapshot.FirstSchemaFormatVersion ? [] : null;
        foreach (string schemaPath in files.Keys.Where(p => p.StartsWith(Root + "schemas/", StringComparison.Ordinal) &&
                                                            p.EndsWith("/schema.json", StringComparison.Ordinal))
                     .Order(StringComparer.Ordinal))
        {
            if (schemas is null)
                throw new InvalidDataException("Schemas are not supported in this snapshot format.");
            SchemaDocument doc = Read<SchemaDocument>(files, schemaPath);
            string prefix = SchemaPrefix(doc.Id);
            if (schemaPath != prefix + "schema.json")
                throw new InvalidDataException("A schema document path does not match its ID.");
            SnapshotSchemaEntity[] entities = files.Keys
                .Where(p => p.StartsWith(prefix + "entities/", StringComparison.Ordinal))
                .Order(StringComparer.Ordinal).Select(p => Read<SnapshotSchemaEntity>(files, p)).ToArray();
            schemas.Add(doc.ToSnapshotSchema(entities));
        }
        ProjectSnapshot snapshot = new(manifest.FormatVersion, project, trackers, developers, schemas);
        ProjectSnapshotValidator.Validate(snapshot);

        ProjectSnapshotPackage canonical = Encode(snapshot);
        if (!files.Keys.Order(StringComparer.Ordinal).SequenceEqual(canonical.Files.Keys, StringComparer.Ordinal))
            throw new InvalidDataException("The snapshot contains an unknown, missing, or misnamed document.");
        foreach (string path in files.Keys)
        {
            if (!path.StartsWith(Root, StringComparison.Ordinal) ||
                path.Contains("..", StringComparison.Ordinal) || path.Contains('\\'))
                throw new InvalidDataException("A snapshot path is invalid.");
        }
        return snapshot;
    }

    public ProjectSnapshotPackage EncodeTombstone(ProjectTombstone tombstone)
    {
        ValidateTombstone(tombstone);
        SortedDictionary<string, byte[]> files = new(StringComparer.Ordinal)
        {
            [Root + "manifest.json"] = JsonSerializer.SerializeToUtf8Bytes(
                new Manifest(tombstone.FormatVersion, tombstone.ProjectId), JsonOptions),
            [Root + "deleted-project.json"] = JsonSerializer.SerializeToUtf8Bytes(tombstone, JsonOptions)
        };
        return new ProjectSnapshotPackage(files, ContentHash(files));
    }

    public bool TryDecodeTombstone(IReadOnlyDictionary<string, byte[]> files,
        out ProjectTombstone? tombstone)
    {
        tombstone = null;
        if (!files.ContainsKey(Root + "deleted-project.json")) return false;
        if (files.Count != 2 || files.Keys.Any(p => p is not
            (Root + "manifest.json" or Root + "deleted-project.json")))
            throw new InvalidDataException("A Project tombstone contains unexpected documents.");
        Manifest manifest = Read<Manifest>(files, Root + "manifest.json");
        if (!ProjectSnapshot.IsSupportedFormat(manifest.FormatVersion))
            throw new ProjectSnapshotFormatVersionException(manifest.FormatVersion);
        ProjectTombstone candidate = Read<ProjectTombstone>(files, Root + "deleted-project.json");
        ValidateTombstone(candidate);
        if (manifest.FormatVersion != candidate.FormatVersion ||
            manifest.ProjectId != candidate.ProjectId)
            throw new InvalidDataException("The Project tombstone does not match its manifest.");
        tombstone = candidate;
        return true;
    }

    private static void ValidateTombstone(ProjectTombstone tombstone)
    {
        if (!ProjectSnapshot.IsSupportedFormat(tombstone.FormatVersion))
            throw new ProjectSnapshotFormatVersionException(tombstone.FormatVersion);
        if (tombstone.ProjectId == Guid.Empty || tombstone.DeletedAtUtc.Offset != TimeSpan.Zero ||
            tombstone.BaseSnapshotHash.Length != 64 ||
            !tombstone.BaseSnapshotHash.All(Uri.IsHexDigit))
            throw new InvalidDataException("The Project tombstone is invalid or unsupported.");
    }

    /// <summary>The baseline as the JSON text tracker.json kept it in before format 7.</summary>
    private static string? BaselineText(TrackerSyncBaseline? baseline) =>
        baseline is null ? null : JsonSerializer.Serialize(baseline.Normalize());

    /// <summary>
    /// Reads a baseline kept as JSON text (formats 1–6). Baselines saved before dependency kinds were removed carry a
    /// "Kind" per dependency, which is ignored.
    /// </summary>
    private static TrackerSyncBaseline? ReadBaselineText(string? text)
    {
        if (text is null) return null;
        try
        {
            return (JsonSerializer.Deserialize<TrackerSyncBaseline>(text) ??
                    throw new InvalidDataException("A Tracker sync baseline is empty.")).Normalize();
        }
        catch (JsonException error)
        {
            throw new InvalidDataException("A Tracker sync baseline is invalid.", error);
        }
    }

    private static SnapshotEntity ReadEntityV6(IReadOnlyDictionary<string, byte[]> files, string path,
        int formatVersion)
    {
        SnapshotEntityV6 entity = Read<SnapshotEntityV6>(files, path);
        if (formatVersion >= 7 && entity.Provenance is not null ||
            formatVersion < ProjectSnapshot.FirstDueDateFormatVersion && entity.DueDate is not null)
            throw new InvalidDataException($"The snapshot document {path} is malformed.");
        return entity.ToSnapshotEntity();
    }

    private static T Read<T>(IReadOnlyDictionary<string, byte[]> files, string path)
    {
        if (!files.TryGetValue(path, out byte[]? bytes) || bytes is null)
            throw new InvalidDataException($"The snapshot is missing {path}.");
        try
        {
            using JsonDocument document = JsonDocument.Parse(bytes);
            RejectDuplicateProperties(document.RootElement);
            return JsonSerializer.Deserialize<T>(bytes, JsonOptions) ??
                throw new InvalidDataException($"The snapshot document {path} is empty.");
        }
        catch (JsonException exception)
        {
            throw new InvalidDataException($"The snapshot document {path} is malformed.", exception);
        }
    }

    private static void RejectDuplicateProperties(JsonElement element)
    {
        if (element.ValueKind == JsonValueKind.Object)
        {
            HashSet<string> names = new(StringComparer.Ordinal);
            foreach (JsonProperty property in element.EnumerateObject())
            {
                if (!names.Add(property.Name)) throw new InvalidDataException("A JSON property is duplicated.");
                RejectDuplicateProperties(property.Value);
            }
        }
        else if (element.ValueKind == JsonValueKind.Array)
            foreach (JsonElement child in element.EnumerateArray()) RejectDuplicateProperties(child);
    }

    private static string TrackerPrefix(Guid id) => Root + $"trackers/{id:D}/";

    private static string SchemaPrefix(Guid id) => Root + $"schemas/{id:D}/";

    /// <summary>
    /// The hash names the content, not the layout: it is taken over each document written compactly,
    /// as formats up to 6 wrote the files. Indenting the files (format 7) therefore left the hash of an
    /// unchanged format 6 snapshot as it was recorded at its last sync.
    /// </summary>
    private static string ContentHash(IReadOnlyDictionary<string, byte[]> files) =>
        Hash(files.ToDictionary(pair => pair.Key, pair => Compact(pair.Value), StringComparer.Ordinal));

    private static byte[] Compact(byte[] json)
    {
        using JsonDocument document = JsonDocument.Parse(json);
        using MemoryStream output = new(json.Length);
        using (Utf8JsonWriter writer = new(output)) document.WriteTo(writer);
        return output.ToArray();
    }

    private static string Hash(IReadOnlyDictionary<string, byte[]> files)
    {
        using IncrementalHash hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        Span<byte> length = stackalloc byte[8];
        foreach ((string path, byte[] value) in files.OrderBy(pair => pair.Key, StringComparer.Ordinal))
        {
            byte[] pathBytes = Encoding.UTF8.GetBytes(path);
            BinaryPrimitives.WriteInt64BigEndian(length, pathBytes.Length);
            hash.AppendData(length);
            hash.AppendData(pathBytes);
            BinaryPrimitives.WriteInt64BigEndian(length, value.Length);
            hash.AppendData(length);
            hash.AppendData(value);
        }
        return Convert.ToHexStringLower(hash.GetHashAndReset());
    }

    private sealed record Manifest(int FormatVersion, Guid ProjectId);

    private sealed record SnapshotEntityLegacy(
        Guid Id, Guid TrackerId, string SourceName, string DevelopmentStatus,
        string Notes, string LifecycleState, string Provenance,
        int? RequestedPriority, string ResponsibleDeveloper, string GroupName,
        DateTimeOffset CreatedAtUtc, DateTimeOffset SchemaUpdatedAtUtc,
        DateTimeOffset ProgressUpdatedAtUtc,
        IReadOnlyList<SnapshotLegacyDependency> Dependencies,
        IReadOnlyList<SnapshotLegacyUnresolvedDependency> UnresolvedDependencies,
        IReadOnlyList<SnapshotLegacyOverride> ManualOverrides,
        IReadOnlyList<SnapshotResponsibilityPeriod>? ResponsibilityPeriods = null)
    {
        public static SnapshotEntityLegacy From(SnapshotEntity entity) => new(
            entity.Id, entity.TrackerId, entity.SourceName, entity.DevelopmentStatus,
            entity.Notes, entity.LifecycleState, entity.LegacyProvenance ?? "ManualOnly",
            entity.RequestedPriority, entity.ResponsibleDeveloper, entity.GroupName,
            entity.CreatedAtUtc, entity.SchemaUpdatedAtUtc, entity.ProgressUpdatedAtUtc,
            entity.LegacyDependencies ?? [], entity.LegacyUnresolvedDependencies ?? [],
            entity.LegacyOverrides ?? [], entity.ResponsibilityPeriods);

        public SnapshotEntity ToSnapshotEntity() => new(Id, TrackerId, SourceName,
            DevelopmentStatus, Notes, LifecycleState, RequestedPriority,
            ResponsibleDeveloper, GroupName, CreatedAtUtc, SchemaUpdatedAtUtc,
            ProgressUpdatedAtUtc, [], ResponsibilityPeriods,
            LegacyDependencies: Dependencies, LegacyUnresolvedDependencies: UnresolvedDependencies,
            LegacyOverrides: ManualOverrides, LegacyProvenance: Provenance);
    }

    private sealed record SnapshotEntityV3(
        Guid Id, Guid TrackerId, string SourceName, string DevelopmentStatus,
        string Notes, string LifecycleState, string Provenance,
        int? RequestedPriority, string GroupName,
        DateTimeOffset CreatedAtUtc, DateTimeOffset SchemaUpdatedAtUtc,
        DateTimeOffset ProgressUpdatedAtUtc,
        IReadOnlyList<SnapshotLegacyDependency> Dependencies,
        IReadOnlyList<SnapshotLegacyUnresolvedDependency> UnresolvedDependencies,
        IReadOnlyList<SnapshotLegacyOverride> ManualOverrides,
        IReadOnlyList<SnapshotResponsibilityPeriod> ResponsibilityPeriods,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        string? FilterActive = null,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        string? SharedNotes = null)
    {
        // Empty Shared notes are left out, so adding the field does not rewrite every entity file.
        public static SnapshotEntityV3 From(SnapshotEntity entity, bool includeFilterActive, bool includeSharedNotes) => new(
            entity.Id, entity.TrackerId, entity.SourceName, entity.DevelopmentStatus,
            entity.Notes, entity.LifecycleState, entity.LegacyProvenance ?? "ManualOnly",
            entity.RequestedPriority, entity.GroupName,
            entity.CreatedAtUtc, entity.SchemaUpdatedAtUtc, entity.ProgressUpdatedAtUtc,
            entity.LegacyDependencies ?? [], entity.LegacyUnresolvedDependencies ?? [],
            entity.LegacyOverrides ?? [],
            entity.ResponsibilityPeriods ?? [], includeFilterActive ? entity.FilterActive : null,
            includeSharedNotes && entity.SharedNotes.Length > 0 ? entity.SharedNotes : null);

        public SnapshotEntity ToSnapshotEntity(bool includeFilterActive, bool includeSharedNotes) => new(Id, TrackerId, SourceName,
            DevelopmentStatus, Notes, LifecycleState, RequestedPriority,
            string.Empty, GroupName, CreatedAtUtc, SchemaUpdatedAtUtc,
            ProgressUpdatedAtUtc, [], ResponsibilityPeriods, includeFilterActive ? FilterActive ?? "" : "",
            includeSharedNotes ? SharedNotes ?? "" : "",
            Dependencies, UnresolvedDependencies, ManualOverrides, Provenance);
    }

    /// <summary>Format 6: one dependency list, by entity ID; no imported dependencies or corrections.</summary>
    private sealed record SnapshotEntityV6(
        Guid Id, Guid TrackerId, string SourceName, string DevelopmentStatus,
        string Notes, string LifecycleState,
        int? RequestedPriority, string GroupName,
        DateTimeOffset CreatedAtUtc, DateTimeOffset SchemaUpdatedAtUtc,
        DateTimeOffset ProgressUpdatedAtUtc,
        IReadOnlyList<SnapshotDependency> Dependencies,
        IReadOnlyList<SnapshotResponsibilityPeriod> ResponsibilityPeriods,
        string FilterActive,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        string? SharedNotes = null,
        // Written by format 6 versions from before provenance was removed (app-v2.0.0). It is read and
        // ignored, and never written; format 7 files must not have it.
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        string? Provenance = null,
        // Format 9: left out when the entity has none.
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        DateOnly? DueDate = null)
    {
        // Empty Shared notes are left out, as in format 5.
        public static SnapshotEntityV6 From(SnapshotEntity entity) => new(
            entity.Id, entity.TrackerId, entity.SourceName, entity.DevelopmentStatus,
            entity.Notes, entity.LifecycleState,
            entity.RequestedPriority, entity.GroupName,
            entity.CreatedAtUtc, entity.SchemaUpdatedAtUtc, entity.ProgressUpdatedAtUtc,
            entity.Dependencies, entity.ResponsibilityPeriods ?? [], entity.FilterActive,
            entity.SharedNotes.Length > 0 ? entity.SharedNotes : null,
            DueDate: entity.DueDate);

        public SnapshotEntity ToSnapshotEntity() => new(Id, TrackerId, SourceName,
            DevelopmentStatus, Notes, LifecycleState, RequestedPriority,
            string.Empty, GroupName, CreatedAtUtc, SchemaUpdatedAtUtc,
            ProgressUpdatedAtUtc, Dependencies, ResponsibilityPeriods, FilterActive, SharedNotes ?? "",
            DueDate: DueDate);
    }

    /// <summary>Format 11: a schema's catalog fields; its entities are documents of their own.</summary>
    private sealed record SchemaDocument(
        Guid Id, Guid ProjectId, string Name, string LifecycleState,
        DateTimeOffset CreatedAtUtc, DateTimeOffset UpdatedAtUtc, DateTimeOffset? RecycledAtUtc,
        // Format 14: the naming style. Older formats leave it out.
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        string? NamingStyle = null)
    {
        public static SchemaDocument From(SnapshotSchema schema, int formatVersion) => new(schema.Id,
            schema.ProjectId, schema.Name, schema.LifecycleState, schema.CreatedAtUtc, schema.UpdatedAtUtc,
            schema.RecycledAtUtc,
            formatVersion >= ProjectSnapshot.FirstNamingStyleFormatVersion ? schema.NamingStyle : null);

        public SnapshotSchema ToSnapshotSchema(IReadOnlyList<SnapshotSchemaEntity> entities) => new(Id, ProjectId,
            Name, LifecycleState, CreatedAtUtc, UpdatedAtUtc, RecycledAtUtc, entities,
            NamingStyle ?? SnapshotSchema.DefaultNamingStyle);
    }

    private sealed record TrackerDocument(
        Guid Id, Guid ProjectId, string Name, string LifecycleState,
        DateTimeOffset CreatedAtUtc, DateTimeOffset UpdatedAtUtc,
        DateTimeOffset? RecycledAtUtc, Guid? CopiedFromTrackerId,
        // Format 7: the baseline as nested JSON.
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        TrackerSyncBaseline? SyncBaseline = null,
        // Formats 1–6: the baseline as one JSON string.
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        string? SyncBaselineJson = null,
        // Format 12: the schema the Tracker was created from, and its baseline.
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        SnapshotSchemaLink? SchemaLink = null);
}
