using System.Text.Json;
using EntityTracker.Application.Snapshots;
using EntityTracker.Application.Tracking;
using EntityTracker.Domain.Collaboration;

namespace EntityTracker.Application.GitSync;

public enum ProjectConflictKind
{
    Field, Relationship, Addition, Deletion, Lifecycle, StatusBranch, ProgressHistory
}

public sealed record ProjectMergeConflict(string Path, ProjectConflictKind Kind,
    string? BaseValue, string? LocalValue, string? RemoteValue)
{
    public ProjectMergeConflictDisplay? Display { get; init; }
}

public sealed record ProjectMergeConflictDisplay(string Title,
    string BaseValue, string LocalValue, string RemoteValue);

public sealed record ProjectMergeResult(ProjectSnapshot Snapshot,
    IReadOnlyList<ProjectMergeConflict> Conflicts);

/// <summary>Reconciles portable Project state without storage or Git dependencies.</summary>
public sealed class ProjectSnapshotMerger
{
    private readonly IReadOnlyDictionary<string, MergeSide> _choices;
    private readonly List<ProjectMergeConflict> _conflicts = [];
    private bool _twoWay;

    public ProjectSnapshotMerger(IReadOnlyDictionary<string, MergeSide>? choices = null) =>
        _choices = choices ?? new Dictionary<string, MergeSide>();

    public ProjectMergeResult Merge(ProjectSnapshot? basis, ProjectSnapshot local,
        ProjectSnapshot remote)
    {
        if (local.Project.Id != remote.Project.Id ||
            (basis is not null && basis.Project.Id != local.Project.Id))
            throw new InvalidDataException("Merge inputs belong to different Projects.");
        DateTimeOffset convertedAtUtc = DateTimeOffset.UtcNow;
        ProjectSnapshot reference = local.FormatVersion == ProjectSnapshot.CurrentFormatVersion
            ? local : remote;
        basis = basis is null ? null : ProjectSnapshotUpgrade.ToCurrent(basis, convertedAtUtc, reference);
        local = ProjectSnapshotUpgrade.ToCurrent(local, convertedAtUtc, reference);
        remote = ProjectSnapshotUpgrade.ToCurrent(remote, convertedAtUtc, reference);
        _twoWay = basis is null;
        IReadOnlyList<SnapshotDeveloper> developers = ThreeWayMerge.Keyed("Developer",
            basis?.Developers, local.Developers ?? [], remote.Developers ?? [],
            d => d.Id, MergeDeveloper);
        developers = ResolveDuplicateInitials(developers, local.Developers ?? [],
            remote.Developers ?? []);
        ProjectSnapshot merged = new(ProjectSnapshot.CurrentFormatVersion,
            MergeProject(basis?.Project ?? local.Project, local.Project, remote.Project),
            ThreeWayMerge.Keyed("Tracker", basis?.Trackers, local.Trackers, remote.Trackers,
                t => t.Id, MergeTracker), developers,
            ThreeWayMerge.Keyed("Schema", basis?.Schemas, local.Schemas ?? [], remote.Schemas ?? [],
                s => s.Id, MergeSchema));
        merged = SettleSchemaLinks(merged);
        merged = ResolveRetiredAssignments(merged, basis, local, remote);
        if (_conflicts.Count == 0) ProjectSnapshotValidator.Validate(merged);
        ProjectMergeConflictPresenter presenter = new(basis, local, remote);
        return new ProjectMergeResult(merged, _conflicts.Select(presenter.Present).ToArray());
    }

    private ProjectSnapshot ResolveRetiredAssignments(ProjectSnapshot merged,
        ProjectSnapshot? basis, ProjectSnapshot local, ProjectSnapshot remote)
    {
        foreach (SnapshotDeveloper developer in merged.Developers ?? [])
        {
            if (!developer.IsRetired || !merged.Trackers.SelectMany(t => t.Entities)
                    .SelectMany(e => e.ResponsibilityPeriods ?? [])
                    .Any(p => p.DeveloperId == developer.Id && p.EndedAtUtc is null)) continue;

            string path = $"Developer/{developer.Id:D}/ResponsibilityLifecycle";
            _conflicts.Add(new ProjectMergeConflict(path, ProjectConflictKind.Relationship,
                Display(DeveloperHistory(basis, developer.Id)),
                Display(DeveloperHistory(local, developer.Id)),
                Display(DeveloperHistory(remote, developer.Id))));
            ProjectSnapshot selected = _choices.GetValueOrDefault(path) == MergeSide.Remote
                ? remote : local;
            SnapshotDeveloper? selectedDeveloper = selected.Developers?
                .FirstOrDefault(d => d.Id == developer.Id);
            if (selectedDeveloper is null) continue;
            merged = merged with
            {
                Developers = merged.Developers!.Select(d => d.Id == developer.Id
                    ? selectedDeveloper : d).ToArray(),
                Trackers = merged.Trackers.Select(tracker => tracker with
                {
                    Entities = tracker.Entities.Select(entity =>
                    {
                        SnapshotEntity? source = selected.Trackers.SelectMany(t => t.Entities)
                            .FirstOrDefault(e => e.Id == entity.Id);
                        return entity with
                        {
                            ResponsibilityPeriods = (entity.ResponsibilityPeriods ?? [])
                                .Where(p => p.DeveloperId != developer.Id)
                                .Concat((source?.ResponsibilityPeriods ?? [])
                                    .Where(p => p.DeveloperId == developer.Id))
                                .OrderBy(p => p.StartedAtUtc).ThenBy(p => p.Id).ToArray()
                        };
                    }).ToArray()
                }).ToArray()
            };
        }
        return merged;
    }

    private static object? DeveloperHistory(ProjectSnapshot? snapshot, Guid developerId) =>
        snapshot is null ? null : new
        {
            Developer = snapshot.Developers?.FirstOrDefault(d => d.Id == developerId),
            Periods = snapshot.Trackers.SelectMany(t => t.Entities)
                .SelectMany(e => e.ResponsibilityPeriods ?? [])
                .Where(p => p.DeveloperId == developerId).OrderBy(p => p.StartedAtUtc).ToArray()
        };

    private SnapshotProject MergeProject(SnapshotProject b, SnapshotProject l, SnapshotProject r) =>
        l with
        {
            Name = Field("Project/Name", b.Name, l.Name, r.Name),
            CreatedAtUtc = Field("Project/CreatedAtUtc", b.CreatedAtUtc,
                l.CreatedAtUtc, r.CreatedAtUtc),
            LifecycleState = Field("Project/LifecycleState", b.LifecycleState,
                l.LifecycleState, r.LifecycleState, ProjectConflictKind.Lifecycle),
            UpdatedAtUtc = l.UpdatedAtUtc > r.UpdatedAtUtc ? l.UpdatedAtUtc : r.UpdatedAtUtc,
            RecycledAtUtc = Field("Project/RecycledAtUtc", b.RecycledAtUtc,
                l.RecycledAtUtc, r.RecycledAtUtc, ProjectConflictKind.Lifecycle)
        };

    private SnapshotDeveloper? MergeDeveloper(string path, SnapshotDeveloper? basis,
        SnapshotDeveloper? local, SnapshotDeveloper? remote)
    {
        if (Same(local, remote)) return local;
        if (!_twoWay && Same(local, basis)) return remote;
        if (!_twoWay && Same(remote, basis)) return local;
        if (basis is null || local is null || remote is null)
            return Object(path, basis, local, remote,
                basis is null ? ProjectConflictKind.Addition : ProjectConflictKind.Deletion);
        return local with
        {
            Initials = Field(path + "/Initials", basis.Initials, local.Initials, remote.Initials),
            DisplayName = Field(path + "/DisplayName", basis.DisplayName,
                local.DisplayName, remote.DisplayName),
            IsRetired = Field(path + "/IsRetired", basis.IsRetired,
                local.IsRetired, remote.IsRetired, ProjectConflictKind.Lifecycle)
        };
    }

    private IReadOnlyList<SnapshotDeveloper> ResolveDuplicateInitials(
        IReadOnlyList<SnapshotDeveloper> developers,
        IReadOnlyList<SnapshotDeveloper> local, IReadOnlyList<SnapshotDeveloper> remote)
    {
        List<SnapshotDeveloper> resolved = developers.ToList();
        foreach (IGrouping<string, SnapshotDeveloper> group in developers
                     .Where(d => !d.IsRetired)
                     .GroupBy(d => d.Initials.Trim(), StringComparer.OrdinalIgnoreCase)
                     .Where(g => g.Count() > 1))
        {
            string path = "DeveloperInitials/" + group.Key.ToUpperInvariant();
            _conflicts.Add(new ProjectMergeConflict(path, ProjectConflictKind.Relationship,
                null, Display(local.Where(d => group.Any(g => g.Id == d.Id)).ToArray()),
                Display(remote.Where(d => group.Any(g => g.Id == d.Id)).ToArray())));
            IReadOnlyList<SnapshotDeveloper> preferred =
                _choices.GetValueOrDefault(path) == MergeSide.Remote ? remote : local;
            Guid winner = group.FirstOrDefault(d => preferred.Any(p => p.Id == d.Id && !p.IsRetired))?.Id
                ?? group.OrderBy(d => d.Id).First().Id;
            for (int index = 0; index < resolved.Count; index++)
                if (group.Any(g => g.Id == resolved[index].Id) && resolved[index].Id != winner)
                    resolved[index] = resolved[index] with { IsRetired = true };
        }
        return resolved;
    }

    private SnapshotTracker? MergeTracker(string path, SnapshotTracker? b,
        SnapshotTracker? l, SnapshotTracker? r)
    {
        if (Same(l, r)) return l;
        if (Same(l, b)) return r;
        if (Same(r, b)) return l;
        if (l is null || r is null || b is null)
            return Object(path, b, l, r, b is null ? ProjectConflictKind.Addition : ProjectConflictKind.Deletion);
        SnapshotTracker merged = l with
        {
            Name = Field(path + "/Name", b.Name, l.Name, r.Name),
            CreatedAtUtc = Field(path + "/CreatedAtUtc", b.CreatedAtUtc,
                l.CreatedAtUtc, r.CreatedAtUtc),
            LifecycleState = Field(path + "/LifecycleState", b.LifecycleState,
                l.LifecycleState, r.LifecycleState, ProjectConflictKind.Lifecycle),
            UpdatedAtUtc = l.UpdatedAtUtc > r.UpdatedAtUtc ? l.UpdatedAtUtc : r.UpdatedAtUtc,
            RecycledAtUtc = Field(path + "/RecycledAtUtc", b.RecycledAtUtc,
                l.RecycledAtUtc, r.RecycledAtUtc, ProjectConflictKind.Lifecycle),
            CopiedFromTrackerId = Field(path + "/CopiedFromTrackerId", b.CopiedFromTrackerId,
                l.CopiedFromTrackerId, r.CopiedFromTrackerId),
            SyncBaseline = MergeBaseline(b.SyncBaseline, l.SyncBaseline, r.SyncBaseline),
            SchemaLink = MergeSchemaLink(b.SchemaLink, l.SchemaLink, r.SchemaLink),
            Entities = ThreeWayMerge.Keyed(path + "/Entity", b.Entities, l.Entities, r.Entities,
                e => e.Id, MergeEntity)
        };
        merged = merged with
        {
            StatusHistory = MergeStatus(path, b, l, r),
            ProgressHistory = NormalizeProgress(ThreeWayMerge.Keyed(path + "/Progress",
                b.ProgressHistory, l.ProgressHistory, r.ProgressHistory,
                p => p.SnapshotId,
                MergeProgress)),
            // Entries are never changed, only added, so both sides' entries are kept, each once.
            DependencyHistory = l.DependencyHistory is null && r.DependencyHistory is null ? null
                : ThreeWayMerge.Keyed(path + "/DependencyHistory",
                    b.DependencyHistory ?? [], l.DependencyHistory ?? [], r.DependencyHistory ?? [],
                    e => e.EventId,
                    (field, basis, local, remote) => Object(field, basis, local, remote, ProjectConflictKind.ProgressHistory))
                    .OrderBy(e => e.OccurredAtUtc).ThenBy(e => e.EventId).ToArray()
        };
        foreach (ProjectMergeConflict branch in _conflicts.Where(c =>
                     c.Kind == ProjectConflictKind.StatusBranch &&
                     c.Path.EndsWith("/StatusBranch", StringComparison.Ordinal)).ToArray())
            _conflicts.RemoveAll(c => c.Path == branch.Path.Replace("/StatusBranch",
                "/DevelopmentStatus", StringComparison.Ordinal));
        merged = merged with
        {
            Entities = merged.Entities.Select(entity =>
            {
                SnapshotStatusEvent? latest = merged.StatusHistory
                    .Where(e => e.EntityId == entity.Id)
                    .OrderBy(e => e.Order).LastOrDefault();
                return latest is null ? entity : entity with { DevelopmentStatus = latest.NewStatus };
            }).ToArray()
        };
        return MergedPlaceholders.Normalize(merged, b, l, r);
    }

    private SnapshotSchema? MergeSchema(string path, SnapshotSchema? b,
        SnapshotSchema? l, SnapshotSchema? r)
    {
        if (Same(l, r)) return l;
        if (!_twoWay && Same(l, b)) return r;
        if (!_twoWay && Same(r, b)) return l;
        if (l is null || r is null || b is null)
            return Object(path, b, l, r, b is null ? ProjectConflictKind.Addition : ProjectConflictKind.Deletion);
        SnapshotSchema merged = l with
        {
            Name = Field(path + "/Name", b.Name, l.Name, r.Name),
            NamingStyle = Field(path + "/NamingStyle", b.NamingStyle, l.NamingStyle, r.NamingStyle),
            CreatedAtUtc = Field(path + "/CreatedAtUtc", b.CreatedAtUtc, l.CreatedAtUtc, r.CreatedAtUtc),
            LifecycleState = Field(path + "/LifecycleState", b.LifecycleState,
                l.LifecycleState, r.LifecycleState, ProjectConflictKind.Lifecycle),
            UpdatedAtUtc = l.UpdatedAtUtc > r.UpdatedAtUtc ? l.UpdatedAtUtc : r.UpdatedAtUtc,
            RecycledAtUtc = Field(path + "/RecycledAtUtc", b.RecycledAtUtc,
                l.RecycledAtUtc, r.RecycledAtUtc, ProjectConflictKind.Lifecycle),
            Entities = ThreeWayMerge.Keyed(path + "/SchemaEntity", b.Entities, l.Entities, r.Entities,
                e => e.Id, MergeSchemaEntity)
        };
        return SettleSchema(merged, b);
    }

    private SnapshotSchemaEntity? MergeSchemaEntity(string path, SnapshotSchemaEntity? b,
        SnapshotSchemaEntity? l, SnapshotSchemaEntity? r)
    {
        if (Same(l, r)) return l;
        if (!_twoWay && Same(l, b)) return r;
        if (!_twoWay && Same(r, b)) return l;
        if (l is null || r is null || b is null)
            return Object(path, b, l, r, b is null ? ProjectConflictKind.Addition : ProjectConflictKind.Deletion);
        // A dependency added on one side and another removed on the other both take effect.
        HashSet<Guid> removed = b.Dependencies.Except(l.Dependencies).Concat(b.Dependencies.Except(r.Dependencies)).ToHashSet();
        return l with
        {
            Name = Field(path + "/Name", b.Name, l.Name, r.Name),
            GroupName = Field(path + "/GroupName", b.GroupName, l.GroupName, r.GroupName),
            Dependencies = l.Dependencies.Union(r.Dependencies).Where(d => !removed.Contains(d)).Order().ToArray()
        };
    }

    /// <summary>
    /// Keeps a merged schema valid without asking: a dependency on an entity the other side removed is
    /// dropped, and two entities both sides added under the same name become one (the one with the lowest
    /// ID, or the one that already existed), taking the other's dependencies and dependants.
    /// </summary>
    private static SnapshotSchema SettleSchema(SnapshotSchema schema, SnapshotSchema? basis)
    {
        HashSet<Guid> existed = (basis?.Entities ?? []).Select(e => e.Id).ToHashSet();
        Dictionary<Guid, Guid> replaced = [];
        foreach (IGrouping<string, SnapshotSchemaEntity> sameName in schema.Entities
                     .GroupBy(e => e.Name.Trim().ToUpperInvariant(), StringComparer.Ordinal).Where(g => g.Count() > 1))
        {
            SnapshotSchemaEntity kept = sameName.OrderBy(e => existed.Contains(e.Id) ? 0 : 1).ThenBy(e => e.Id).First();
            foreach (SnapshotSchemaEntity other in sameName.Where(e => e.Id != kept.Id)) replaced[other.Id] = kept.Id;
        }

        SnapshotSchemaEntity[] entities = schema.Entities.Where(e => !replaced.ContainsKey(e.Id)).ToArray();
        HashSet<Guid> ids = entities.Select(e => e.Id).ToHashSet();
        return schema with
        {
            Entities = entities.Select(entity => entity with
            {
                Dependencies = schema.Entities
                    .Where(e => e.Id == entity.Id || replaced.GetValueOrDefault(e.Id) == entity.Id)
                    .SelectMany(e => e.Dependencies)
                    .Select(d => replaced.GetValueOrDefault(d, d))
                    .Where(d => d != entity.Id && ids.Contains(d))
                    .Distinct().Order().ToArray()
            }).ToArray()
        };
    }

    private SnapshotEntity? MergeEntity(string path, SnapshotEntity? b,
        SnapshotEntity? l, SnapshotEntity? r)
    {
        if (Same(l, r)) return l;
        if (Same(l, b)) return r;
        if (Same(r, b)) return l;
        if (MergedPlaceholders.Settle(b, l, r) is { } settled) return settled;
        if (l is null || r is null || b is null)
            return Object(path, b, l, r, b is null ? ProjectConflictKind.Addition : ProjectConflictKind.Deletion);
        // Purging a real entity leaves a placeholder when it still has dependents. Treat a
        // concurrent edit as a whole-entity choice so its fields cannot leak into the placeholder.
        if (MergedPlaceholders.IsPlaceholder(l) != MergedPlaceholders.IsPlaceholder(r))
            return Object(path, b, l, r, ProjectConflictKind.Lifecycle);
        return l with
        {
            SourceName = Field(path + "/SourceName", b.SourceName, l.SourceName, r.SourceName),
            CreatedAtUtc = Field(path + "/CreatedAtUtc", b.CreatedAtUtc,
                l.CreatedAtUtc, r.CreatedAtUtc),
            DevelopmentStatus = Field(path + "/DevelopmentStatus", b.DevelopmentStatus,
                l.DevelopmentStatus, r.DevelopmentStatus, ProjectConflictKind.StatusBranch),
            Notes = Field(path + "/Notes", b.Notes, l.Notes, r.Notes),
            FilterActive = Field(path + "/FilterActive", b.FilterActive, l.FilterActive, r.FilterActive),
            SharedNotes = Field(path + "/SharedNotes", b.SharedNotes, l.SharedNotes, r.SharedNotes),
            LifecycleState = Field(path + "/LifecycleState", b.LifecycleState,
                l.LifecycleState, r.LifecycleState, ProjectConflictKind.Lifecycle),
            RequestedPriority = Field(path + "/RequestedPriority", b.RequestedPriority,
                l.RequestedPriority, r.RequestedPriority),
            DueDate = Field(path + "/DueDate", b.DueDate, l.DueDate, r.DueDate),
            ResponsibleDeveloper = string.Empty,
            ResponsibilityPeriods = MergeResponsibility(path, b, l, r),
            GroupName = Field(path + "/GroupName", b.GroupName, l.GroupName, r.GroupName),
            SchemaUpdatedAtUtc = l.SchemaUpdatedAtUtc > r.SchemaUpdatedAtUtc ?
                l.SchemaUpdatedAtUtc : r.SchemaUpdatedAtUtc,
            ProgressUpdatedAtUtc = l.ProgressUpdatedAtUtc > r.ProgressUpdatedAtUtc ?
                l.ProgressUpdatedAtUtc : r.ProgressUpdatedAtUtc,
            // A dependency added on one side and another removed on the other both take effect.
            Dependencies = ThreeWayMerge.Keyed(path + "/Dependency", b.Dependencies,
                l.Dependencies, r.Dependencies,
                d => d.DependencyEntityId.ToString("D"),
                (p, prior, own, other) => Object(p, prior, own, other, ProjectConflictKind.Relationship))
        };
    }

    private IReadOnlyList<SnapshotResponsibilityPeriod> MergeResponsibility(string path,
        SnapshotEntity basis, SnapshotEntity local, SnapshotEntity remote)
    {
        IReadOnlyList<SnapshotResponsibilityPeriod> merged = ThreeWayMerge.Keyed(
            path + "/ResponsibilityPeriod", basis.ResponsibilityPeriods,
            local.ResponsibilityPeriods ?? [], remote.ResponsibilityPeriods ?? [],
            p => p.Id, MergeResponsibilityPeriod);
        List<SnapshotResponsibilityPeriod> resolved = merged.ToList();
        foreach (IGrouping<Guid, SnapshotResponsibilityPeriod> group in merged.GroupBy(p => p.DeveloperId))
        {
            SnapshotResponsibilityPeriod[] ordered = group.OrderBy(p => p.StartedAtUtc)
                .ThenBy(p => p.Id).ToArray();
            if (!ordered.Skip(1).Where((period, index) => ordered[index].EndedAtUtc is null ||
                    period.StartedAtUtc < ordered[index].EndedAtUtc).Any()) continue;
            string conflictPath = path + "/ResponsibilityOverlap/" + group.Key.ToString("D");
            _conflicts.Add(new ProjectMergeConflict(conflictPath, ProjectConflictKind.Relationship,
                Display(basis.ResponsibilityPeriods?.Where(p => p.DeveloperId == group.Key).ToArray()),
                Display(local.ResponsibilityPeriods?.Where(p => p.DeveloperId == group.Key).ToArray()),
                Display(remote.ResponsibilityPeriods?.Where(p => p.DeveloperId == group.Key).ToArray())));
            resolved.RemoveAll(p => p.DeveloperId == group.Key);
            SnapshotEntity selected = _choices.GetValueOrDefault(conflictPath) == MergeSide.Remote
                ? remote : local;
            resolved.AddRange((selected.ResponsibilityPeriods ?? []).Where(p => p.DeveloperId == group.Key));
        }
        return resolved.OrderBy(p => p.StartedAtUtc).ThenBy(p => p.Id).ToArray();
    }

    private SnapshotResponsibilityPeriod? MergeResponsibilityPeriod(string path,
        SnapshotResponsibilityPeriod? basis, SnapshotResponsibilityPeriod? local,
        SnapshotResponsibilityPeriod? remote)
    {
        if (Same(local, remote)) return local;
        if (!_twoWay && Same(local, basis)) return remote;
        if (!_twoWay && Same(remote, basis)) return local;
        if (basis is null || local is null || remote is null)
            return Object(path, basis, local, remote,
                basis is null ? ProjectConflictKind.Addition : ProjectConflictKind.Deletion);
        return local with
        {
            StartedAtUtc = Field(path + "/StartedAtUtc", basis.StartedAtUtc,
                local.StartedAtUtc, remote.StartedAtUtc),
            EndedAtUtc = Field(path + "/EndedAtUtc", basis.EndedAtUtc,
                local.EndedAtUtc, remote.EndedAtUtc)
        };
    }

    private IReadOnlyList<SnapshotStatusEvent> MergeStatus(string path, SnapshotTracker b,
        SnapshotTracker l, SnapshotTracker r)
    {
        Guid[] entities = b.StatusHistory.Concat(l.StatusHistory).Concat(r.StatusHistory)
            .Select(e => e.EntityId).Distinct().Order().ToArray();
        List<SnapshotStatusEvent> merged = [];
        foreach (Guid entityId in entities)
        {
            SnapshotStatusEvent[] basis = b.StatusHistory.Where(e => e.EntityId == entityId).ToArray();
            SnapshotStatusEvent[] own = l.StatusHistory.Where(e => e.EntityId == entityId).ToArray();
            SnapshotStatusEvent[] other = r.StatusHistory.Where(e => e.EntityId == entityId).ToArray();
            if (SameStatus(own, other)) merged.AddRange(own);
            else if (SameStatus(own, basis)) merged.AddRange(other);
            else if (SameStatus(other, basis)) merged.AddRange(own);
            else if (ContainsBranch(own, other)) merged.AddRange(other);
            else if (ContainsBranch(other, own)) merged.AddRange(own);
            else
            {
                string field = $"{path}/Entity/{entityId:D}/StatusBranch";
                _conflicts.Add(new ProjectMergeConflict(field, ProjectConflictKind.StatusBranch,
                    Display(basis), Display(own), Display(other)));
                merged.AddRange(_choices.GetValueOrDefault(field) == MergeSide.Remote ? other : own);
            }
        }
        return merged.OrderBy(e => e.OccurredAtUtc).ThenBy(e => e.EventId)
            .Select((e, index) => e with { Order = index }).ToArray();
    }

    private static IReadOnlyList<SnapshotProgress> NormalizeProgress(IReadOnlyList<SnapshotProgress> source) =>
        source.OrderBy(p => p.RecordedAtUtc).ThenBy(p => p.SnapshotId)
            .Select((p, index) => p with { Order = index }).ToArray();

    private SnapshotProgress? MergeProgress(string path, SnapshotProgress? basis,
        SnapshotProgress? local, SnapshotProgress? remote) =>
        Object(path, basis is null ? null : basis with { Order = 0 },
            local is null ? null : local with { Order = 0 },
            remote is null ? null : remote with { Order = 0 },
            ProjectConflictKind.ProgressHistory);

    private static bool SameStatus(IEnumerable<SnapshotStatusEvent> left,
        IEnumerable<SnapshotStatusEvent> right) => Same(
        left.Select(e => e with { Order = 0 }).OrderBy(e => e.EventId).ToArray(),
        right.Select(e => e with { Order = 0 }).OrderBy(e => e.EventId).ToArray());

    private static bool ContainsBranch(IEnumerable<SnapshotStatusEvent> subset,
        IEnumerable<SnapshotStatusEvent> superset)
    {
        Dictionary<Guid, SnapshotStatusEvent> all = superset.ToDictionary(e => e.EventId);
        return subset.All(e => all.TryGetValue(e.EventId, out SnapshotStatusEvent? match) &&
                               Same(e with { Order = 0 }, match with { Order = 0 }));
    }

    /// <summary>
    /// Merges a Tracker's Sync from source baseline without asking: it is bookkeeping of what both
    /// Trackers looked like at the last Sync from source, not something a person decides. Entities
    /// changed on only one side are taken from that side. An entity both sides changed differently is
    /// left out of the baseline, so the next Sync from source treats it as new and asks about any
    /// difference again: a wrong guess could hide a difference, while leaving it out can at most ask
    /// a question twice.
    /// </summary>
    private TrackerSyncBaseline? MergeBaseline(TrackerSyncBaseline? basis,
        TrackerSyncBaseline? local, TrackerSyncBaseline? remote)
    {
        basis = _twoWay ? null : basis?.Normalize();
        local = local?.Normalize();
        remote = remote?.Normalize();
        if (Same(local, remote)) return local;
        if (!_twoWay && Same(local, basis)) return remote;
        if (!_twoWay && Same(remote, basis)) return local;
        // One side has no baseline while the other changed it: start over, so everything is asked.
        if (local is null || remote is null) return null;

        HashSet<string> dropped = new(StringComparer.Ordinal);
        Dictionary<string, TrackerSyncEntity> source = MergeBaselineSide(
            basis?.Source, local.Source, remote.Source, dropped);
        Dictionary<string, TrackerSyncEntity> destination = MergeBaselineSide(
            basis?.Destination, local.Destination, remote.Destination, dropped);
        return new TrackerSyncBaseline(Kept(source), Kept(destination)).Normalize();

        TrackerSyncStructure Kept(Dictionary<string, TrackerSyncEntity> entities) =>
            new(entities.Where(pair => !dropped.Contains(pair.Key)).Select(pair => pair.Value).ToArray());
    }

    /// <summary>
    /// Merges one side of a baseline by entity name. Without a base, only entities both sides agree on
    /// are kept. Names that can't be merged are added to <paramref name="dropped"/>.
    /// </summary>
    private static Dictionary<string, TrackerSyncEntity> MergeBaselineSide(TrackerSyncStructure? basis,
        TrackerSyncStructure local, TrackerSyncStructure remote, HashSet<string> dropped)
    {
        Dictionary<string, TrackerSyncEntity> b = ByName(basis);
        Dictionary<string, TrackerSyncEntity> l = ByName(local);
        Dictionary<string, TrackerSyncEntity> r = ByName(remote);
        Dictionary<string, TrackerSyncEntity> merged = new(StringComparer.Ordinal);
        foreach (string key in b.Keys.Union(l.Keys).Union(r.Keys))
        {
            l.TryGetValue(key, out TrackerSyncEntity? lv);
            r.TryGetValue(key, out TrackerSyncEntity? rv);
            b.TryGetValue(key, out TrackerSyncEntity? bv);
            TrackerSyncEntity? kept;
            if (Same(lv, rv)) kept = lv;
            else if (basis is not null && Same(lv, bv)) kept = rv;
            else if (basis is not null && Same(rv, bv)) kept = lv;
            else
            {
                dropped.Add(key);
                continue;
            }
            if (kept is not null) merged[key] = kept;
        }
        return merged;

        static Dictionary<string, TrackerSyncEntity> ByName(TrackerSyncStructure? structure)
        {
            Dictionary<string, TrackerSyncEntity> byName = new(StringComparer.Ordinal);
            foreach (TrackerSyncEntity entity in structure?.Entities ?? [])
                byName.TryAdd(TrackerSyncPlanner.Key(entity.Name), entity);
            return byName;
        }
    }

    /// <summary>
    /// Merges a Tracker's schema link without asking: like the Sync from source baseline, it is bookkeeping.
    /// A detach on either side wins, since it was someone's decision. A schema entity both sides pushed
    /// differently is left out of the baseline, so the next push links it again by name and asks about any
    /// difference.
    /// </summary>
    private SnapshotSchemaLink? MergeSchemaLink(SnapshotSchemaLink? basis, SnapshotSchemaLink? local,
        SnapshotSchemaLink? remote)
    {
        basis = _twoWay ? null : basis?.Normalize();
        local = local?.Normalize();
        remote = remote?.Normalize();
        if (Same(local, remote)) return local;
        if (!_twoWay && Same(local, basis)) return remote;
        if (!_twoWay && Same(remote, basis)) return local;
        if (local is null || remote is null || local.SchemaId != remote.SchemaId) return null;

        Dictionary<Guid, SnapshotSchemaLinkEntity> b = (basis?.SchemaId == local.SchemaId ? basis.Entities : [])
            .ToDictionary(static e => e.SchemaEntityId);
        Dictionary<Guid, SnapshotSchemaLinkEntity> l = local.Entities.ToDictionary(static e => e.SchemaEntityId);
        Dictionary<Guid, SnapshotSchemaLinkEntity> r = remote.Entities.ToDictionary(static e => e.SchemaEntityId);
        List<SnapshotSchemaLinkEntity> kept = [];
        foreach (Guid id in l.Keys.Union(r.Keys).Union(b.Keys))
        {
            l.TryGetValue(id, out SnapshotSchemaLinkEntity? lv);
            r.TryGetValue(id, out SnapshotSchemaLinkEntity? rv);
            b.TryGetValue(id, out SnapshotSchemaLinkEntity? bv);
            SnapshotSchemaLinkEntity? entity = Same(lv, rv) ? lv
                : !_twoWay && Same(lv, bv) ? rv
                : !_twoWay && Same(rv, bv) ? lv
                : null;
            if (entity is not null) kept.Add(entity);
        }
        return new SnapshotSchemaLink(local.SchemaId, kept).Normalize();
    }

    /// <summary>
    /// After a merge, a link to a schema that is gone is dropped, a link to an entity that is gone or
    /// linked twice is cleared, and a baseline dependency on a schema entity the baseline lost is dropped.
    /// </summary>
    private static ProjectSnapshot SettleSchemaLinks(ProjectSnapshot merged)
    {
        HashSet<Guid> schemas = (merged.Schemas ?? []).Select(static s => s.Id).ToHashSet();
        return merged with
        {
            Trackers = merged.Trackers.Select(tracker =>
            {
                if (tracker.SchemaLink is not { } link) return tracker;
                if (!schemas.Contains(link.SchemaId)) return tracker with { SchemaLink = null };
                HashSet<Guid> entities = tracker.Entities
                    .Where(static e => e.LifecycleState != nameof(EntityTracker.Domain.EntityLifecycleState.Placeholder))
                    .Select(static e => e.Id).ToHashSet();
                HashSet<Guid> baseline = link.Entities.Select(static e => e.SchemaEntityId).ToHashSet();
                HashSet<Guid> linked = [];
                return tracker with
                {
                    SchemaLink = link with
                    {
                        Entities = link.Entities.Select(e => e with
                        {
                            EntityId = e.EntityId is { } id && entities.Contains(id) && linked.Add(id) ? id : null,
                            Dependencies = e.Dependencies.Where(baseline.Contains).ToArray()
                        }).ToArray()
                    }
                };
            }).ToArray()
        };
    }

    private T Field<T>(string path, T basis, T local, T remote,
        ProjectConflictKind kind = ProjectConflictKind.Field)
    {
        if (Same(local, remote)) return local;
        if (!_twoWay && Same(local, basis)) return remote;
        if (!_twoWay && Same(remote, basis)) return local;
        _conflicts.Add(new ProjectMergeConflict(path, kind, Display(basis), Display(local), Display(remote)));
        return _choices.GetValueOrDefault(path) == MergeSide.Remote ? remote : local;
    }

    private T? Object<T>(string path, T? basis, T? local, T? remote,
        ProjectConflictKind kind) where T : class
    {
        if (Same(local, remote)) return local;
        if (!_twoWay && Same(local, basis)) return remote;
        if (!_twoWay && Same(remote, basis)) return local;
        _conflicts.Add(new ProjectMergeConflict(path, kind, Display(basis), Display(local), Display(remote)));
        return _choices.GetValueOrDefault(path) == MergeSide.Remote ? remote : local;
    }

    private static bool Same<T>(T? a, T? b) =>
        JsonSerializer.Serialize(a) == JsonSerializer.Serialize(b);

    private static string? Display<T>(T? value) => value is null ? null :
        value is string text ? text : JsonSerializer.Serialize(value);
}
