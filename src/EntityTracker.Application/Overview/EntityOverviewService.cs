using EntityTracker.Application.Dependencies;
using EntityTracker.Application.Persistence;
using EntityTracker.Application.Planning;
using EntityTracker.Application.Projects;
using EntityTracker.Application.Ranking;
using EntityTracker.Application.Workflow;
using EntityTracker.Application.Tracking;
using EntityTracker.Domain;

namespace EntityTracker.Application.Overview;

public sealed class EntityOverviewService
{
    private readonly IEntityRepository _entityRepository;
    private readonly IEntityAuditReader _entityAuditReader;
    private readonly IDependencyRepository _dependencyRepository;
    private readonly IDependencyRankingService _dependencyRanker;
    private readonly EffectiveDependencyResolver _effectiveDependencyResolver;
    private readonly WorkflowReadinessEvaluator _readinessEvaluator;
    private readonly PriorityPlanningService _priorityPlanningService;
    private readonly IResponsibilityPeriodRepository? _responsibilityPeriods;
    private readonly ProjectDeveloperService? _developers;
    private readonly IProgressHistoryRepository? _statusHistory;

    public EntityOverviewService(
        IEntityRepository entityRepository,
        IEntityAuditReader entityAuditReader,
        IDependencyRepository dependencyRepository,
        IDependencyRankingService dependencyRanker,
        EffectiveDependencyResolver effectiveDependencyResolver,
        WorkflowReadinessEvaluator readinessEvaluator,
        PriorityPlanningService priorityPlanningService,
        IResponsibilityPeriodRepository? responsibilityPeriods = null,
        ProjectDeveloperService? developers = null,
        IProgressHistoryRepository? statusHistory = null)
    {
        ArgumentNullException.ThrowIfNull(entityRepository);
        ArgumentNullException.ThrowIfNull(entityAuditReader);
        ArgumentNullException.ThrowIfNull(dependencyRepository);
        ArgumentNullException.ThrowIfNull(dependencyRanker);
        ArgumentNullException.ThrowIfNull(effectiveDependencyResolver);
        ArgumentNullException.ThrowIfNull(readinessEvaluator);
        ArgumentNullException.ThrowIfNull(priorityPlanningService);

        _entityRepository = entityRepository;
        _entityAuditReader = entityAuditReader;
        _dependencyRepository = dependencyRepository;
        _dependencyRanker = dependencyRanker;
        _effectiveDependencyResolver = effectiveDependencyResolver;
        _readinessEvaluator = readinessEvaluator;
        _priorityPlanningService = priorityPlanningService;
        _responsibilityPeriods = responsibilityPeriods;
        _developers = developers;
        _statusHistory = statusHistory;
    }

    public async Task<EntityOverviewResult> GetAsync(
        TrackerId trackerId,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(trackerId);
        Task<IReadOnlyList<TrackedEntity>> entityTask =
            _entityRepository.GetAllAsync(trackerId, cancellationToken);
        Task<IReadOnlyList<EntityAuditTimestamps>> auditTask =
            _entityAuditReader.GetAllAsync(trackerId, cancellationToken);
        Task<IReadOnlyList<EntityDependency>> dependenciesTask =
            _dependencyRepository.GetAllAsync(trackerId, cancellationToken);
        Task<IReadOnlyList<EntityStatusHistoryEntry>> statusHistoryTask = _statusHistory is null
            ? Task.FromResult<IReadOnlyList<EntityStatusHistoryEntry>>([])
            : _statusHistory.GetStatusHistoryAsync(trackerId, cancellationToken);

        await Task.WhenAll(
            entityTask,
            auditTask,
            dependenciesTask,
            statusHistoryTask);

        IReadOnlyList<TrackedEntity> allEntities = await entityTask;
        IReadOnlyDictionary<EntityId, IReadOnlyList<EntityOverviewDeveloper>> currentDevelopers =
            await CurrentDevelopersAsync(trackerId, cancellationToken);
        IReadOnlyList<EntityDependency> persistedDependencies = await dependenciesTask;
        TrackerStateValidator.EnsureOwned(trackerId, allEntities, persistedDependencies);
        IReadOnlyDictionary<EntityId, EntityAuditTimestamps> auditByEntityId =
            (await auditTask).ToDictionary(static audit => audit.EntityId);
        // Placeholders are not shown, so they need no audit timestamps.
        foreach (TrackedEntity entity in allEntities.Where(static entity => !entity.IsPlaceholder))
        {
            if (!auditByEntityId.ContainsKey(entity.Id))
            {
                throw new InvalidDataException(
                    $"Persisted audit timestamps are missing for entity '{entity.SourceName}'.");
            }
        }
        IReadOnlyDictionary<EntityId, ReconciliationOutdated> outdatedReconciliations =
            ReconciliationFreshness.EvaluateAll(allEntities, await statusHistoryTask);
        IReadOnlyList<TrackedEntity> entities = allEntities
            .Where(static entity => entity.LifecycleState == EntityLifecycleState.Active)
            .ToArray();
        IReadOnlyList<TrackedEntity> archivedEntities = allEntities
            .Where(static entity => entity.LifecycleState == EntityLifecycleState.Archived)
            .ToArray();
        EffectiveDependencyState effectiveState = _effectiveDependencyResolver.Resolve(
            allEntities,
            persistedDependencies);

        DependencyRankingResult rankingResult = await Task.Run(
            () => _dependencyRanker.Rank(
                entities,
                effectiveState.ResolvedDependencies.Select(static dependency => dependency.Edge),
                effectiveState.UnresolvedDependencies.Select(
                    static dependency => dependency.Dependency)),
            cancellationToken);

        if (!rankingResult.IsSuccess)
        {
            return new EntityOverviewResult([], rankingResult.Diagnostics);
        }

        DependencyRankingResult knownGraphOrdering = await Task.Run(
            () => _dependencyRanker.Rank(
                entities,
                effectiveState.ResolvedDependencies.Select(static dependency => dependency.Edge),
                []),
            cancellationToken);
        if (!knownGraphOrdering.IsSuccess)
        {
            return new EntityOverviewResult([], knownGraphOrdering.Diagnostics);
        }

        IReadOnlyDictionary<EntityId, int?> effectivePriorities =
            _priorityPlanningService.CalculateEffectivePriorities(allEntities, effectiveState);
        IReadOnlyDictionary<EntityId, DateOnly?> effectiveDueDates =
            _priorityPlanningService.CalculateEffectiveDueDates(allEntities, effectiveState);
        IReadOnlyDictionary<EntityId, int> knownGraphPositions = knownGraphOrdering.Rankings
            .ToDictionary(static ranking => ranking.EntityId, static ranking => ranking.Rank);

        IReadOnlyDictionary<EntityId, TrackedEntity> entitiesById =
            entities.ToDictionary(static entity => entity.Id);
        IReadOnlyDictionary<EntityId, EntityReadiness> readinessById =
            _readinessEvaluator.Evaluate(entities, effectiveState);

        Dictionary<EntityId, int> dependencyCounts = entities.ToDictionary(
            static entity => entity.Id,
            static _ => 0);
        Dictionary<EntityId, Dictionary<EntitySourceKey, string>> dependencyNames =
            entities.ToDictionary(
                static entity => entity.Id,
                static _ => new Dictionary<EntitySourceKey, string>());

        foreach (PersistedDependency dependency in effectiveState.ResolvedDependencies)
        {
            if (dependencyCounts.ContainsKey(dependency.Edge.DependentEntityId))
            {
                dependencyCounts[dependency.Edge.DependentEntityId]++;
            }

            if (dependencyNames.TryGetValue(
                    dependency.Edge.DependentEntityId,
                    out Dictionary<EntitySourceKey, string>? ownerNames) &&
                entitiesById.TryGetValue(
                    dependency.Edge.DependencyEntityId,
                    out TrackedEntity? dependencyEntity))
            {
                ownerNames.TryAdd(
                    EntitySourceKey.From(dependencyEntity.SourceName),
                    dependencyEntity.SourceName);
            }
        }

        foreach (PersistedUnresolvedDependency dependency in effectiveState.UnresolvedDependencies)
        {
            dependencyCounts[dependency.Dependency.DependentEntityId]++;
            if (dependencyNames.TryGetValue(
                    dependency.Dependency.DependentEntityId,
                    out Dictionary<EntitySourceKey, string>? ownerNames))
            {
                ownerNames.TryAdd(
                    EntitySourceKey.From(dependency.Dependency.DependencySourceName),
                    dependency.Dependency.DependencySourceName);
            }
        }

        IReadOnlyDictionary<EntityId, string[]> orderedDependencyNames = dependencyNames
            .ToDictionary(
                static item => item.Key,
                static item => item.Value.Values
                    .Order(StringComparer.OrdinalIgnoreCase)
                    .ThenBy(static name => name, StringComparer.Ordinal)
                    .ToArray());

        IEnumerable<EntityOverviewItem> rankedItems = rankingResult.Rankings
            .Select(ranking =>
            {
                TrackedEntity entity = entitiesById[ranking.EntityId];
                EntityReadiness readiness = readinessById[entity.Id];
                return new EntityOverviewItem(
                    entity.Id,
                    ranking.Rank,
                    entity.RequestedPriority,
                    effectivePriorities[entity.Id],
                    entity.SourceName,
                    entity.Status,
                    entity.Notes,
                    CurrentDeveloperText(entity, currentDevelopers),
                    entity.GroupName,
                    entity.LifecycleState,
                    dependencyCounts[entity.Id],
                    orderedDependencyNames[entity.Id],
                    DependencyResolutionState.Resolved,
                    [],
                    _readinessEvaluator.Classify(entity, readiness),
                    readiness.Blockers,
                    auditByEntityId[entity.Id],
                    currentDevelopers.GetValueOrDefault(entity.Id),
                    entity.FilterActive,
                    entity.SharedNotes,
                    entity.DueDate,
                    effectiveDueDates[entity.Id],
                    outdatedReconciliations.GetValueOrDefault(entity.Id));
            });

        IEnumerable<EntityOverviewItem> unrankedItems = rankingResult.UnrankedEntities
            .Select(unrankedEntity =>
            {
                TrackedEntity entity = entitiesById[unrankedEntity.EntityId];
                EntityReadiness readiness = readinessById[entity.Id];
                return new EntityOverviewItem(
                    entity.Id,
                    null,
                    entity.RequestedPriority,
                    effectivePriorities[entity.Id],
                    entity.SourceName,
                    entity.Status,
                    entity.Notes,
                    CurrentDeveloperText(entity, currentDevelopers),
                    entity.GroupName,
                    entity.LifecycleState,
                    dependencyCounts[entity.Id],
                    orderedDependencyNames[entity.Id],
                    unrankedEntity.State,
                    unrankedEntity.MissingDependencyNames,
                    _readinessEvaluator.Classify(entity, readiness),
                    readiness.Blockers,
                    auditByEntityId[entity.Id],
                    currentDevelopers.GetValueOrDefault(entity.Id),
                    entity.FilterActive,
                    entity.SharedNotes,
                    entity.DueDate,
                    effectiveDueDates[entity.Id],
                    outdatedReconciliations.GetValueOrDefault(entity.Id));
            });

        IReadOnlyDictionary<EntityId, string[]> archivedDependencyNames =
            BuildArchivedDependencyNames(allEntities, archivedEntities, persistedDependencies);

        IEnumerable<EntityOverviewItem> archivedItems = archivedEntities
            .OrderBy(static entity => entity.SourceName, StringComparer.OrdinalIgnoreCase)
            .ThenBy(static entity => entity.SourceName, StringComparer.Ordinal)
            .Select(entity => new EntityOverviewItem(
                entity.Id,
                null,
                entity.RequestedPriority,
                null,
                entity.SourceName,
                entity.Status,
                entity.Notes,
                CurrentDeveloperText(entity, currentDevelopers),
                entity.GroupName,
                entity.LifecycleState,
                archivedDependencyNames[entity.Id].Length,
                archivedDependencyNames[entity.Id],
                null,
                [],
                _readinessEvaluator.Classify(entity),
                [],
                auditByEntityId[entity.Id],
                currentDevelopers.GetValueOrDefault(entity.Id),
                entity.FilterActive,
                entity.SharedNotes,
                entity.DueDate,
                reconciliationOutdated: outdatedReconciliations.GetValueOrDefault(entity.Id)));

        return new EntityOverviewResult(
            rankedItems
                .Concat(unrankedItems)
                // A due date counts for more than a priority. Both pass down to dependencies, so a
                // dependency never sorts after an entity that needs it.
                .OrderBy(static item => item.EffectiveDueDate ?? DateOnly.MaxValue)
                .ThenBy(static item => item.EffectivePriority ?? int.MaxValue)
                .ThenBy(static item => item.Rank is null ? 1 : 0)
                .ThenBy(item => item.Rank ?? knownGraphPositions[item.EntityId])
                .ThenBy(static item => item.SourceName, StringComparer.OrdinalIgnoreCase)
                .ThenBy(static item => item.SourceName, StringComparer.Ordinal)
                .ThenBy(static item => item.EntityId.Value),
            [],
            archivedItems);
    }

    private string CurrentDeveloperText(TrackedEntity entity,
        IReadOnlyDictionary<EntityId, IReadOnlyList<EntityOverviewDeveloper>> currentDevelopers) =>
        _responsibilityPeriods is null || _developers is null
            ? entity.ResponsibleDeveloper
            : string.Join(", ", currentDevelopers.GetValueOrDefault(entity.Id, [])
                .Select(static developer => developer.Initials));

    private async Task<IReadOnlyDictionary<EntityId, IReadOnlyList<EntityOverviewDeveloper>>> CurrentDevelopersAsync(
        TrackerId trackerId, CancellationToken cancellationToken)
    {
        if (_responsibilityPeriods is null || _developers is null)
            return new Dictionary<EntityId, IReadOnlyList<EntityOverviewDeveloper>>();
        IReadOnlyList<ResponsibilityPeriod> periods =
            await _responsibilityPeriods.GetByTrackerAsync(trackerId, cancellationToken);
        Dictionary<DeveloperId, ProjectDeveloper> developers =
            (await _developers.ListForTrackerAsync(trackerId, cancellationToken))
            .ToDictionary(d => d.Id);
        return periods.Where(static period => period.IsCurrent)
            .GroupBy(static period => period.EntityId)
            .ToDictionary(group => group.Key,
                group => (IReadOnlyList<EntityOverviewDeveloper>)group
                    .Select(period => developers.TryGetValue(period.DeveloperId,
                        out ProjectDeveloper? developer)
                        ? new EntityOverviewDeveloper(developer.Id, developer.Initials,
                            developer.DisplayName)
                        : null)
                    .OfType<EntityOverviewDeveloper>()
                    .OrderBy(static developer => developer.Initials,
                        StringComparer.OrdinalIgnoreCase)
                    .ThenBy(static developer => developer.Id.Value)
                    .ToArray());
    }

    private static IReadOnlyDictionary<EntityId, string[]> BuildArchivedDependencyNames(
        IReadOnlyList<TrackedEntity> allEntities,
        IReadOnlyList<TrackedEntity> archivedEntities,
        IReadOnlyList<EntityDependency> dependencies)
    {
        Dictionary<EntityId, string> names = allEntities.ToDictionary(
            static entity => entity.Id, static entity => entity.SourceName);
        ILookup<EntityId, string> targetNames = dependencies
            .Where(item => names.ContainsKey(item.DependencyEntityId))
            .ToLookup(static item => item.DependentEntityId, item => names[item.DependencyEntityId]);

        return archivedEntities.ToDictionary(
            static entity => entity.Id,
            entity => targetNames[entity.Id]
                .Distinct(StringComparer.Ordinal)
                .OrderBy(static name => name, StringComparer.OrdinalIgnoreCase)
                .ThenBy(static name => name, StringComparer.Ordinal)
                .ToArray());
    }
}
