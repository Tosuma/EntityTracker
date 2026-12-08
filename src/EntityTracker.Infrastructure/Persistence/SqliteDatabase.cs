using System.Text.RegularExpressions;
using Microsoft.Data.Sqlite;
using EntityTracker.Application.Dependencies;
using EntityTracker.Domain;

namespace EntityTracker.Infrastructure.Persistence;

public sealed class SqliteDatabase
{
    internal const int CurrentSchemaVersion = 30;

    private const string InitialSchemaSql = """
        CREATE TABLE tracked_entities
        (
            id TEXT NOT NULL PRIMARY KEY,
            source_key TEXT NOT NULL UNIQUE,
            source_name TEXT NOT NULL,
            development_status TEXT NOT NULL
                CHECK (development_status IN
                    ('NotStarted', 'InProgress', 'ReworkNeeded', 'DevelopmentCompleted', 'Reconciled')),
            notes TEXT NOT NULL,
            created_at_utc TEXT NOT NULL,
            schema_updated_at_utc TEXT NOT NULL,
            progress_updated_at_utc TEXT NOT NULL
        );

        CREATE TABLE schema_dependencies
        (
            dependent_entity_id TEXT NOT NULL,
            dependency_entity_id TEXT NOT NULL,
            dependency_kind TEXT NOT NULL
                CHECK (dependency_kind IN ('Mandatory', 'Optional')),
            created_at_utc TEXT NOT NULL,
            updated_at_utc TEXT NOT NULL,
            PRIMARY KEY (dependent_entity_id, dependency_entity_id),
            CHECK (dependent_entity_id <> dependency_entity_id),
            FOREIGN KEY (dependent_entity_id) REFERENCES tracked_entities (id) ON DELETE CASCADE,
            FOREIGN KEY (dependency_entity_id) REFERENCES tracked_entities (id) ON DELETE CASCADE
        );

        CREATE INDEX ix_schema_dependencies_dependency_entity_id
            ON schema_dependencies (dependency_entity_id);
        """;

    private const string WorkflowStatusSchemaSql = """
        CREATE TABLE tracked_entities_v7
        (
            id TEXT NOT NULL PRIMARY KEY,
            source_key TEXT NOT NULL UNIQUE,
            source_name TEXT NOT NULL,
            development_status TEXT NOT NULL
                CHECK (development_status IN
                    ('NotStarted', 'InProgress', 'ReworkNeeded', 'DevelopmentCompleted', 'Reconciled')),
            notes TEXT NOT NULL,
            created_at_utc TEXT NOT NULL,
            schema_updated_at_utc TEXT NOT NULL,
            progress_updated_at_utc TEXT NOT NULL,
            lifecycle_state TEXT NOT NULL DEFAULT 'Active'
                CHECK (lifecycle_state IN ('Active', 'Archived')),
            provenance TEXT NOT NULL DEFAULT 'Imported'
                CHECK (provenance IN ('Imported', 'ManualOnly', 'ManualAndImported'))
        );

        INSERT INTO tracked_entities_v7
        (
            id, source_key, source_name, development_status, notes,
            created_at_utc, schema_updated_at_utc, progress_updated_at_utc,
            lifecycle_state, provenance
        )
        SELECT id,
               source_key,
               source_name,
               CASE development_status
                   WHEN 'Completed' THEN 'DevelopmentCompleted'
                   ELSE development_status
               END,
               notes,
               created_at_utc,
               schema_updated_at_utc,
               progress_updated_at_utc,
               lifecycle_state,
               provenance
        FROM tracked_entities;

        DROP TABLE tracked_entities;
        ALTER TABLE tracked_entities_v7 RENAME TO tracked_entities;
        """;

    private const string ProgressHistorySchemaSql = """
        CREATE TABLE entity_status_history
        (
            id INTEGER NOT NULL PRIMARY KEY AUTOINCREMENT,
            entity_id TEXT NOT NULL,
            previous_status TEXT NULL
                CHECK (previous_status IS NULL OR previous_status IN
                    ('NotStarted', 'InProgress', 'ReworkNeeded', 'DevelopmentCompleted', 'Reconciled')),
            new_status TEXT NOT NULL
                CHECK (new_status IN
                    ('NotStarted', 'InProgress', 'ReworkNeeded', 'DevelopmentCompleted', 'Reconciled')),
            entry_kind TEXT NOT NULL
                CHECK (entry_kind IN ('Baseline', 'Created', 'Transition')),
            occurred_at_utc TEXT NOT NULL,
            CHECK (
                (entry_kind = 'Transition' AND previous_status IS NOT NULL) OR
                (entry_kind IN ('Baseline', 'Created') AND previous_status IS NULL)),
            FOREIGN KEY (entity_id) REFERENCES tracked_entities (id) ON DELETE RESTRICT
        );

        CREATE INDEX ix_entity_status_history_entity_time
            ON entity_status_history (entity_id, occurred_at_utc, id);
        CREATE INDEX ix_entity_status_history_time
            ON entity_status_history (occurred_at_utc, id);

        CREATE TABLE progress_snapshots
        (
            id INTEGER NOT NULL PRIMARY KEY AUTOINCREMENT,
            recorded_at_utc TEXT NOT NULL,
            ready_count INTEGER NOT NULL CHECK (ready_count >= 0),
            blocked_count INTEGER NOT NULL CHECK (blocked_count >= 0),
            in_progress_count INTEGER NOT NULL CHECK (in_progress_count >= 0),
            rework_needed_count INTEGER NOT NULL CHECK (rework_needed_count >= 0),
            development_completed_count INTEGER NOT NULL CHECK (development_completed_count >= 0),
            reconciled_count INTEGER NOT NULL CHECK (reconciled_count >= 0)
        );

        CREATE INDEX ix_progress_snapshots_time
            ON progress_snapshots (recorded_at_utc, id);
        """;

    private const string SchemaImportSummarySql = """
        CREATE TABLE schema_import_summary
        (
            singleton_id INTEGER NOT NULL PRIMARY KEY CHECK (singleton_id = 1),
            applied_at_utc TEXT NOT NULL,
            source_file_name TEXT NOT NULL CHECK (length(trim(source_file_name)) > 0),
            import_mode TEXT NOT NULL CHECK (import_mode IN ('Complete', 'Partial')),
            new_entity_count INTEGER NOT NULL CHECK (new_entity_count >= 0),
            changed_entity_count INTEGER NOT NULL CHECK (changed_entity_count >= 0),
            archived_entity_count INTEGER NOT NULL CHECK (archived_entity_count >= 0),
            unchanged_entity_count INTEGER NOT NULL CHECK (unchanged_entity_count >= 0),
            unresolved_entity_count INTEGER NOT NULL CHECK (unresolved_entity_count >= 0)
        );
        """;

    private const string TrackerSchemaImportSummarySql = """
        CREATE TABLE schema_import_summary
        (
            tracker_id TEXT NOT NULL PRIMARY KEY,
            applied_at_utc TEXT NOT NULL,
            source_file_name TEXT NOT NULL CHECK (length(trim(source_file_name)) > 0),
            import_mode TEXT NOT NULL CHECK (import_mode IN ('Complete', 'Partial')),
            new_entity_count INTEGER NOT NULL CHECK (new_entity_count >= 0),
            changed_entity_count INTEGER NOT NULL CHECK (changed_entity_count >= 0),
            archived_entity_count INTEGER NOT NULL CHECK (archived_entity_count >= 0),
            unchanged_entity_count INTEGER NOT NULL CHECK (unchanged_entity_count >= 0),
            unresolved_entity_count INTEGER NOT NULL CHECK (unresolved_entity_count >= 0),
            FOREIGN KEY (tracker_id) REFERENCES trackers (id) ON DELETE CASCADE
        );
        """;

    private const string RequestedPrioritySchemaSql = """
        ALTER TABLE tracked_entities
            ADD COLUMN requested_priority INTEGER NULL
                CHECK (requested_priority IS NULL OR requested_priority BETWEEN 1 AND 5);
        """;

    private const string ResponsibleDeveloperSchemaSql = """
        ALTER TABLE tracked_entities
            ADD COLUMN responsible_developer TEXT NOT NULL DEFAULT '';
        """;

    private const string GroupNameSchemaSql = """
        ALTER TABLE tracked_entities
            ADD COLUMN group_name TEXT NOT NULL DEFAULT '';
        """;

    private const string ProjectTrackerSchemaSql = """
        CREATE TABLE projects
        (
            id TEXT NOT NULL PRIMARY KEY,
            name_key TEXT NOT NULL UNIQUE,
            name TEXT NOT NULL CHECK (length(trim(name)) > 0),
            lifecycle_state TEXT NOT NULL
                CHECK (lifecycle_state IN ('Active', 'Recycled')),
            created_at_utc TEXT NOT NULL,
            updated_at_utc TEXT NOT NULL,
            recycled_at_utc TEXT NULL,
            CHECK ((lifecycle_state = 'Recycled') = (recycled_at_utc IS NOT NULL))
        );

        CREATE TABLE trackers
        (
            id TEXT NOT NULL PRIMARY KEY,
            project_id TEXT NOT NULL,
            name_key TEXT NOT NULL,
            name TEXT NOT NULL CHECK (length(trim(name)) > 0),
            lifecycle_state TEXT NOT NULL
                CHECK (lifecycle_state IN ('Active', 'Recycled')),
            created_at_utc TEXT NOT NULL,
            updated_at_utc TEXT NOT NULL,
            recycled_at_utc TEXT NULL,
            copied_from_tracker_id TEXT NULL,
            UNIQUE (project_id, name_key),
            CHECK ((lifecycle_state = 'Recycled') = (recycled_at_utc IS NOT NULL)),
            FOREIGN KEY (project_id) REFERENCES projects (id) ON DELETE RESTRICT,
            FOREIGN KEY (copied_from_tracker_id) REFERENCES trackers (id) ON DELETE SET NULL
        );

        CREATE INDEX ix_trackers_project_lifecycle
            ON trackers (project_id, lifecycle_state, name_key);

        INSERT INTO projects
        (
            id, name_key, name, lifecycle_state,
            created_at_utc, updated_at_utc, recycled_at_utc
        )
        VALUES
        (
            $defaultProjectId, $defaultProjectNameKey, $defaultProjectName, 'Active',
            $migrationTimestamp, $migrationTimestamp, NULL
        );

        INSERT INTO trackers
        (
            id, project_id, name_key, name, lifecycle_state,
            created_at_utc, updated_at_utc, recycled_at_utc, copied_from_tracker_id
        )
        VALUES
        (
            $defaultTrackerId, $defaultProjectId, $defaultTrackerNameKey,
            $defaultTrackerName, 'Active',
            $migrationTimestamp, $migrationTimestamp, NULL, NULL
        );

        CREATE TABLE tracked_entities_v12
        (
            id TEXT NOT NULL PRIMARY KEY,
            tracker_id TEXT NOT NULL,
            source_key TEXT NOT NULL,
            source_name TEXT NOT NULL,
            development_status TEXT NOT NULL
                CHECK (development_status IN
                    ('NotStarted', 'InProgress', 'ReworkNeeded', 'DevelopmentCompleted', 'Reconciled')),
            notes TEXT NOT NULL,
            created_at_utc TEXT NOT NULL,
            schema_updated_at_utc TEXT NOT NULL,
            progress_updated_at_utc TEXT NOT NULL,
            lifecycle_state TEXT NOT NULL
                CHECK (lifecycle_state IN ('Active', 'Archived')),
            provenance TEXT NOT NULL
                CHECK (provenance IN
                    ('Imported', 'ManualOnly', 'ManualAndImported', 'Copied', 'CopiedAndImported')),
            requested_priority INTEGER NULL
                CHECK (requested_priority IS NULL OR requested_priority BETWEEN 1 AND 5),
            responsible_developer TEXT NOT NULL,
            group_name TEXT NOT NULL,
            UNIQUE (tracker_id, source_key),
            FOREIGN KEY (tracker_id) REFERENCES trackers (id) ON DELETE RESTRICT
        );

        INSERT INTO tracked_entities_v12
        (
            id, tracker_id, source_key, source_name, development_status, notes,
            created_at_utc, schema_updated_at_utc, progress_updated_at_utc,
            lifecycle_state, provenance, requested_priority,
            responsible_developer, group_name
        )
        SELECT id, $defaultTrackerId, source_key, source_name, development_status, notes,
               created_at_utc, schema_updated_at_utc, progress_updated_at_utc,
               lifecycle_state, provenance, requested_priority,
               responsible_developer, group_name
        FROM tracked_entities;

        DROP TABLE tracked_entities;
        ALTER TABLE tracked_entities_v12 RENAME TO tracked_entities;
        CREATE INDEX ix_tracked_entities_tracker_lifecycle
            ON tracked_entities (tracker_id, lifecycle_state, source_key);

        CREATE TABLE progress_snapshots_v12
        (
            id INTEGER NOT NULL PRIMARY KEY AUTOINCREMENT,
            tracker_id TEXT NOT NULL,
            recorded_at_utc TEXT NOT NULL,
            ready_count INTEGER NOT NULL CHECK (ready_count >= 0),
            blocked_count INTEGER NOT NULL CHECK (blocked_count >= 0),
            in_progress_count INTEGER NOT NULL CHECK (in_progress_count >= 0),
            rework_needed_count INTEGER NOT NULL CHECK (rework_needed_count >= 0),
            development_completed_count INTEGER NOT NULL CHECK (development_completed_count >= 0),
            reconciled_count INTEGER NOT NULL CHECK (reconciled_count >= 0),
            FOREIGN KEY (tracker_id) REFERENCES trackers (id) ON DELETE CASCADE
        );

        INSERT INTO progress_snapshots_v12
        (
            id, tracker_id, recorded_at_utc, ready_count, blocked_count,
            in_progress_count, rework_needed_count, development_completed_count,
            reconciled_count
        )
        SELECT id, $defaultTrackerId, recorded_at_utc, ready_count, blocked_count,
               in_progress_count, rework_needed_count, development_completed_count,
               reconciled_count
        FROM progress_snapshots;

        DROP TABLE progress_snapshots;
        ALTER TABLE progress_snapshots_v12 RENAME TO progress_snapshots;
        CREATE INDEX ix_progress_snapshots_tracker_time
            ON progress_snapshots (tracker_id, recorded_at_utc, id);

        CREATE TABLE schema_import_summary_v12
        (
            tracker_id TEXT NOT NULL PRIMARY KEY,
            applied_at_utc TEXT NOT NULL,
            source_file_name TEXT NOT NULL CHECK (length(trim(source_file_name)) > 0),
            import_mode TEXT NOT NULL CHECK (import_mode IN ('Complete', 'Partial')),
            new_entity_count INTEGER NOT NULL CHECK (new_entity_count >= 0),
            changed_entity_count INTEGER NOT NULL CHECK (changed_entity_count >= 0),
            archived_entity_count INTEGER NOT NULL CHECK (archived_entity_count >= 0),
            unchanged_entity_count INTEGER NOT NULL CHECK (unchanged_entity_count >= 0),
            unresolved_entity_count INTEGER NOT NULL CHECK (unresolved_entity_count >= 0),
            FOREIGN KEY (tracker_id) REFERENCES trackers (id) ON DELETE CASCADE
        );

        INSERT INTO schema_import_summary_v12
        (
            tracker_id, applied_at_utc, source_file_name, import_mode,
            new_entity_count, changed_entity_count, archived_entity_count,
            unchanged_entity_count, unresolved_entity_count
        )
        SELECT $defaultTrackerId, applied_at_utc, source_file_name, import_mode,
               new_entity_count, changed_entity_count, archived_entity_count,
               unchanged_entity_count, unresolved_entity_count
        FROM schema_import_summary;

        DROP TABLE schema_import_summary;
        ALTER TABLE schema_import_summary_v12 RENAME TO schema_import_summary;
        """;

    private const string UnresolvedDependencySchemaSql = """
        CREATE TABLE unresolved_schema_dependencies
        (
            dependent_entity_id TEXT NOT NULL,
            dependency_source_key TEXT NOT NULL,
            dependency_source_name TEXT NOT NULL,
            dependency_kind TEXT NOT NULL
                CHECK (dependency_kind IN ('Mandatory', 'Optional')),
            created_at_utc TEXT NOT NULL,
            updated_at_utc TEXT NOT NULL,
            PRIMARY KEY (dependent_entity_id, dependency_source_key),
            CHECK (length(trim(dependency_source_key)) > 0),
            CHECK (length(trim(dependency_source_name)) > 0),
            FOREIGN KEY (dependent_entity_id) REFERENCES tracked_entities (id) ON DELETE CASCADE
        );
        """;

    private const string LifecycleSchemaSql = """
        ALTER TABLE tracked_entities
            ADD COLUMN lifecycle_state TEXT NOT NULL DEFAULT 'Active'
                CHECK (lifecycle_state IN ('Active', 'Archived'));
        """;

    private const string ProvenanceSchemaSql = """
        ALTER TABLE tracked_entities
            ADD COLUMN provenance TEXT NOT NULL DEFAULT 'Imported'
                CHECK (provenance IN ('Imported', 'ManualOnly', 'ManualAndImported'));
        """;

    private const string ManualDependencyOverrideSchemaSql = """
        CREATE TABLE IF NOT EXISTS schema_dependencies
        (
            dependent_entity_id TEXT NOT NULL,
            dependency_entity_id TEXT NOT NULL,
            dependency_kind TEXT NOT NULL
                CHECK (dependency_kind IN ('Mandatory', 'Optional')),
            created_at_utc TEXT NOT NULL,
            updated_at_utc TEXT NOT NULL,
            PRIMARY KEY (dependent_entity_id, dependency_entity_id),
            CHECK (dependent_entity_id <> dependency_entity_id),
            FOREIGN KEY (dependent_entity_id) REFERENCES tracked_entities (id) ON DELETE CASCADE,
            FOREIGN KEY (dependency_entity_id) REFERENCES tracked_entities (id) ON DELETE CASCADE
        );

        CREATE INDEX IF NOT EXISTS ix_schema_dependencies_dependency_entity_id
            ON schema_dependencies (dependency_entity_id);

        CREATE TABLE IF NOT EXISTS unresolved_schema_dependencies
        (
            dependent_entity_id TEXT NOT NULL,
            dependency_source_key TEXT NOT NULL,
            dependency_source_name TEXT NOT NULL,
            dependency_kind TEXT NOT NULL
                CHECK (dependency_kind IN ('Mandatory', 'Optional')),
            created_at_utc TEXT NOT NULL,
            updated_at_utc TEXT NOT NULL,
            PRIMARY KEY (dependent_entity_id, dependency_source_key),
            CHECK (length(trim(dependency_source_key)) > 0),
            CHECK (length(trim(dependency_source_name)) > 0),
            FOREIGN KEY (dependent_entity_id) REFERENCES tracked_entities (id) ON DELETE CASCADE
        );

        CREATE TABLE manual_dependency_overrides
        (
            dependent_entity_id TEXT NOT NULL,
            dependency_source_key TEXT NOT NULL,
            dependency_source_name TEXT NOT NULL,
            override_action TEXT NOT NULL
                CHECK (override_action IN ('Add', 'Suppress')),
            created_at_utc TEXT NOT NULL,
            updated_at_utc TEXT NOT NULL,
            PRIMARY KEY (dependent_entity_id, dependency_source_key),
            CHECK (length(trim(dependency_source_key)) > 0),
            CHECK (length(trim(dependency_source_name)) > 0),
            FOREIGN KEY (dependent_entity_id) REFERENCES tracked_entities (id) ON DELETE CASCADE
        );

        INSERT INTO manual_dependency_overrides
        (
            dependent_entity_id,
            dependency_source_key,
            dependency_source_name,
            override_action,
            created_at_utc,
            updated_at_utc
        )
        SELECT dependency.dependent_entity_id,
               target.source_key,
               target.source_name,
               'Add',
               dependency.created_at_utc,
               dependency.updated_at_utc
        FROM schema_dependencies dependency
        INNER JOIN tracked_entities owner
            ON owner.id = dependency.dependent_entity_id
        INNER JOIN tracked_entities target
            ON target.id = dependency.dependency_entity_id
        WHERE owner.provenance = 'ManualOnly';

        INSERT INTO manual_dependency_overrides
        (
            dependent_entity_id,
            dependency_source_key,
            dependency_source_name,
            override_action,
            created_at_utc,
            updated_at_utc
        )
        SELECT dependency.dependent_entity_id,
               dependency.dependency_source_key,
               dependency.dependency_source_name,
               'Add',
               dependency.created_at_utc,
               dependency.updated_at_utc
        FROM unresolved_schema_dependencies dependency
        INNER JOIN tracked_entities owner
            ON owner.id = dependency.dependent_entity_id
        WHERE owner.provenance = 'ManualOnly'
        ON CONFLICT (dependent_entity_id, dependency_source_key)
        DO UPDATE SET
            dependency_source_name = excluded.dependency_source_name,
            override_action = 'Add',
            updated_at_utc = excluded.updated_at_utc;

        DELETE FROM schema_dependencies
        WHERE dependent_entity_id IN
        (
            SELECT id FROM tracked_entities WHERE provenance = 'ManualOnly'
        );

        DELETE FROM unresolved_schema_dependencies
        WHERE dependent_entity_id IN
        (
            SELECT id FROM tracked_entities WHERE provenance = 'ManualOnly'
        );
        """;

    private readonly string _connectionString;

    /// <summary>
    /// Gets or sets whether a database created by <see cref="InitializeAsync"/> starts without any
    /// Project, instead of with the empty "Default project" the Project/Tracker migration creates. The
    /// app sets it so a first start is empty; existing databases are never affected.
    /// </summary>
    public bool StartNewDatabaseWithoutProjects { get; init; }

    public SqliteDatabase(string databasePath, TimeProvider? timeProvider = null)
    {
        ArgumentNullException.ThrowIfNull(databasePath);

        if (string.IsNullOrWhiteSpace(databasePath))
        {
            throw new ArgumentException(
                "A SQLite database path cannot be empty or whitespace.",
                nameof(databasePath));
        }

        DatabasePath = Path.GetFullPath(databasePath);
        TimeProvider = timeProvider ?? TimeProvider.System;

        SqliteConnectionStringBuilder connectionStringBuilder = new()
        {
            DataSource = DatabasePath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            ForeignKeys = true
        };
        _connectionString = connectionStringBuilder.ToString();
    }

    public string DatabasePath { get; }

    internal TimeProvider TimeProvider { get; }

    internal async Task<int> GetStoredSchemaVersionAsync(
        CancellationToken cancellationToken = default)
    {
        await using SqliteConnection connection = await OpenConnectionAsync(cancellationToken);
        return await ReadSchemaVersionAsync(connection, cancellationToken);
    }

    public async Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        string? directoryPath = Path.GetDirectoryName(DatabasePath);
        if (!string.IsNullOrEmpty(directoryPath))
        {
            Directory.CreateDirectory(directoryPath);
        }

        await using SqliteConnection connection = await OpenConnectionAsync(cancellationToken);
        await ExecuteAsync(connection, "PRAGMA journal_mode = WAL;", cancellationToken);
        int schemaVersion = await ReadSchemaVersionAsync(connection, cancellationToken);

        if (schemaVersion > CurrentSchemaVersion)
        {
            throw new InvalidOperationException(
                $"The database schema version {schemaVersion} is newer than the supported version " +
                $"{CurrentSchemaVersion}.");
        }

        if (schemaVersion == CurrentSchemaVersion)
        {
            return;
        }

        // Versions 16, 21, 22 and 24 rebuild tables that other tables reference.
        bool requiresForeignKeyRebuild = schemaVersion < 24;
        bool rebuildWorkflowTrackedEntities = schemaVersion is > 0 and < 7;
        if (requiresForeignKeyRebuild)
        {
            await ExecuteAsync(connection, "PRAGMA foreign_keys = OFF;", cancellationToken);
        }

        try
        {
            await using SqliteTransaction transaction =
                (SqliteTransaction)await connection.BeginTransactionAsync(cancellationToken);
            bool catalogExisted = await TableExistsAsync(
                connection,
                transaction,
                "projects",
                cancellationToken);
            bool trackerOwnershipExisted = await ColumnExistsAsync(
                connection,
                transaction,
                "tracked_entities",
                "tracker_id",
                cancellationToken);
            // A database created by this start has nothing to migrate into a default Project.
            bool newDatabase = schemaVersion == 0 && !await TableExistsAsync(
                connection,
                transaction,
                "tracked_entities",
                cancellationToken);
            if (schemaVersion < 18)
                await ExecuteAsync(connection, transaction, """
                    DROP TRIGGER IF EXISTS rev_responsibility_insert;
                    DROP TRIGGER IF EXISTS rev_responsibility_update;
                    DROP TRIGGER IF EXISTS validate_responsibility_insert;
                    DROP TRIGGER IF EXISTS validate_responsibility_update;
                    """, cancellationToken);

            if (schemaVersion < 1)
            {
                await ExecuteAsync(
                    connection,
                    transaction,
                    InitialSchemaSql,
                    cancellationToken);
            }

            if (schemaVersion < 2)
            {
                await ExecuteAsync(
                    connection,
                    transaction,
                    UnresolvedDependencySchemaSql,
                    cancellationToken);
            }

            if (schemaVersion < 3)
            {
                await ExecuteAsync(
                    connection,
                    transaction,
                    LifecycleSchemaSql,
                    cancellationToken);
            }

            if (schemaVersion < 4)
            {
                await ExecuteAsync(
                    connection,
                    transaction,
                    ProvenanceSchemaSql,
                    cancellationToken);
            }

            if (schemaVersion < 5)
            {
                await ExecuteAsync(
                    connection,
                    transaction,
                    ManualDependencyOverrideSchemaSql,
                    cancellationToken);
            }

            if (rebuildWorkflowTrackedEntities && !trackerOwnershipExisted)
            {
                await ExecuteAsync(
                    connection,
                    transaction,
                    WorkflowStatusSchemaSql,
                    cancellationToken);
                await EnsureNoForeignKeyViolationsAsync(
                    connection,
                    transaction,
                    cancellationToken);
            }

            if (schemaVersion < 7)
            {
                await ExecuteAsync(
                    connection,
                    transaction,
                    ProgressHistorySchemaSql,
                    cancellationToken);
            }

            if (schemaVersion < 8)
            {
                await ExecuteAsync(
                    connection,
                    transaction,
                    catalogExisted
                        ? TrackerSchemaImportSummarySql
                        : SchemaImportSummarySql,
                    cancellationToken);
            }

            if (schemaVersion < 9 && !await ColumnExistsAsync(
                    connection,
                    transaction,
                    "tracked_entities",
                    "requested_priority",
                    cancellationToken))
            {
                await ExecuteAsync(
                    connection,
                    transaction,
                    RequestedPrioritySchemaSql,
                    cancellationToken);
            }

            if (schemaVersion < 10 && !await ColumnExistsAsync(
                    connection,
                    transaction,
                    "tracked_entities",
                    "responsible_developer",
                    cancellationToken))
            {
                await ExecuteAsync(
                    connection,
                    transaction,
                    ResponsibleDeveloperSchemaSql,
                    cancellationToken);
            }
            if (schemaVersion is >= 10 and < 18 && !await ColumnExistsAsync(
                    connection, transaction, "tracked_entities", "responsible_developer",
                    cancellationToken))
                await ExecuteAsync(connection, transaction, ResponsibleDeveloperSchemaSql,
                    cancellationToken);

            if (schemaVersion < 11 && !await ColumnExistsAsync(
                    connection,
                    transaction,
                    "tracked_entities",
                    "group_name",
                    cancellationToken))
            {
                await ExecuteAsync(
                    connection,
                    transaction,
                    GroupNameSchemaSql,
                    cancellationToken);
            }

            if (schemaVersion < 12 && catalogExisted != trackerOwnershipExisted)
            {
                throw new InvalidDataException(
                    "The Project/Tracker catalog migration is incomplete or inconsistent.");
            }

            if (schemaVersion < 12 && !catalogExisted)
            {
                using SqliteCommand command = connection.CreateCommand();
                command.Transaction = transaction;
                command.CommandText = ProjectTrackerSchemaSql;
                DateTimeOffset migrationTime = TimeProvider.GetUtcNow().ToUniversalTime();
                ProjectId defaultProjectId = ProjectId.New();
                TrackerId defaultTrackerId = TrackerId.New();
                command.Parameters.AddWithValue(
                    "$defaultProjectId",
                    SqlitePersistenceValues.Format(defaultProjectId));
                command.Parameters.AddWithValue(
                    "$defaultTrackerId",
                    SqlitePersistenceValues.Format(defaultTrackerId));
                command.Parameters.AddWithValue("$defaultProjectName", "Default project");
                command.Parameters.AddWithValue("$defaultProjectNameKey", "DEFAULT PROJECT");
                command.Parameters.AddWithValue("$defaultTrackerName", "Default tracker");
                command.Parameters.AddWithValue("$defaultTrackerNameKey", "DEFAULT TRACKER");
                command.Parameters.AddWithValue(
                    "$migrationTimestamp",
                    SqlitePersistenceValues.FormatTimestamp(migrationTime));
                await command.ExecuteNonQueryAsync(cancellationToken);
                await EnsureNoForeignKeyViolationsAsync(
                    connection,
                    transaction,
                    cancellationToken);
            }

            if (schemaVersion < 13)
            {
                await SqliteSnapshotMigration.MigrateAsync(
                    connection, transaction, cancellationToken);
                await EnsureNoForeignKeyViolationsAsync(
                    connection, transaction, cancellationToken);
            }

            if (schemaVersion < 14)
            {
                await ExecuteAsync(connection, transaction, """
                    CREATE TABLE IF NOT EXISTS project_snapshot_names
                    (
                        project_id TEXT NOT NULL PRIMARY KEY,
                        canonical_name TEXT NOT NULL,
                        FOREIGN KEY (project_id) REFERENCES projects (id) ON DELETE CASCADE
                    );
                    """, cancellationToken);
            }

            if (schemaVersion < 15)
            {
                await ExecuteAsync(connection, transaction, """
                    CREATE TABLE IF NOT EXISTS tracker_sync_baselines
                    (
                        tracker_id TEXT NOT NULL PRIMARY KEY,
                        baseline_json TEXT NOT NULL,
                        FOREIGN KEY (tracker_id) REFERENCES trackers (id) ON DELETE CASCADE
                    );
                    """, cancellationToken);
            }

            if (schemaVersion < 16)
            {
                foreach (string table in new[] { "trackers", "tracked_entities",
                             "schema_dependencies", "unresolved_schema_dependencies",
                             "manual_dependency_overrides", "entity_status_history",
                             "progress_snapshots", "schema_import_summary" })
                foreach (string operation in new[] { "insert", "update", "delete" })
                    await ExecuteAsync(connection, transaction,
                        $"DROP TRIGGER IF EXISTS rev_{table}_{operation};", cancellationToken);
                await ExecuteAsync(connection, transaction, """
                    CREATE TABLE tracked_entities_v16
                    (
                        id TEXT NOT NULL PRIMARY KEY,
                        tracker_id TEXT NOT NULL,
                        source_key TEXT NOT NULL,
                        source_name TEXT NOT NULL,
                        development_status TEXT NOT NULL CHECK (development_status IN
                            ('NotStarted', 'InProgress', 'ReworkNeeded', 'DevelopmentCompleted',
                             'Reconciled', 'Blocked', 'Reworking')),
                        notes TEXT NOT NULL,
                        created_at_utc TEXT NOT NULL,
                        schema_updated_at_utc TEXT NOT NULL,
                        progress_updated_at_utc TEXT NOT NULL,
                        lifecycle_state TEXT NOT NULL CHECK (lifecycle_state IN ('Active', 'Archived')),
                        provenance TEXT NOT NULL CHECK (provenance IN
                            ('Imported', 'ManualOnly', 'ManualAndImported', 'Copied', 'CopiedAndImported')),
                        requested_priority INTEGER NULL CHECK
                            (requested_priority IS NULL OR requested_priority BETWEEN 1 AND 5),
                        responsible_developer TEXT NOT NULL,
                        group_name TEXT NOT NULL,
                        UNIQUE (tracker_id, source_key),
                        FOREIGN KEY (tracker_id) REFERENCES trackers (id) ON DELETE RESTRICT
                    );
                    INSERT INTO tracked_entities_v16
                    (id, tracker_id, source_key, source_name, development_status, notes,
                     created_at_utc, schema_updated_at_utc, progress_updated_at_utc,
                     lifecycle_state, provenance, requested_priority, responsible_developer, group_name)
                    SELECT id, tracker_id, source_key, source_name, development_status, notes,
                           created_at_utc, schema_updated_at_utc, progress_updated_at_utc,
                           lifecycle_state, provenance, requested_priority,
                           COALESCE(responsible_developer, ''), COALESCE(group_name, '')
                    FROM tracked_entities;
                    DROP TABLE tracked_entities;
                    ALTER TABLE tracked_entities_v16 RENAME TO tracked_entities;
                    CREATE INDEX ix_tracked_entities_tracker_lifecycle
                        ON tracked_entities (tracker_id, lifecycle_state, source_key);

                    CREATE TABLE entity_status_history_v16
                    (
                        id INTEGER NOT NULL PRIMARY KEY AUTOINCREMENT,
                        entity_id TEXT NOT NULL,
                        previous_status TEXT NULL CHECK (previous_status IS NULL OR previous_status IN
                            ('NotStarted', 'InProgress', 'ReworkNeeded', 'DevelopmentCompleted',
                             'Reconciled', 'Blocked', 'Reworking')),
                        new_status TEXT NOT NULL CHECK (new_status IN
                            ('NotStarted', 'InProgress', 'ReworkNeeded', 'DevelopmentCompleted',
                             'Reconciled', 'Blocked', 'Reworking')),
                        entry_kind TEXT NOT NULL CHECK (entry_kind IN ('Baseline', 'Created', 'Transition')),
                        occurred_at_utc TEXT NOT NULL,
                        event_id TEXT NOT NULL,
                        previous_event_id TEXT NULL,
                        CHECK ((entry_kind = 'Transition' AND previous_status IS NOT NULL) OR
                               (entry_kind IN ('Baseline', 'Created') AND previous_status IS NULL)),
                        FOREIGN KEY (entity_id) REFERENCES tracked_entities (id) ON DELETE RESTRICT
                    );
                    INSERT INTO entity_status_history_v16 SELECT * FROM entity_status_history;
                    DROP TABLE entity_status_history;
                    ALTER TABLE entity_status_history_v16 RENAME TO entity_status_history;
                    CREATE INDEX ix_entity_status_history_entity_time
                        ON entity_status_history (entity_id, occurred_at_utc, id);
                    CREATE INDEX ix_entity_status_history_time
                        ON entity_status_history (occurred_at_utc, id);
                    CREATE UNIQUE INDEX ux_entity_status_history_event_id
                        ON entity_status_history (event_id);
                    CREATE TRIGGER require_status_event_id BEFORE INSERT ON entity_status_history
                    WHEN NEW.event_id IS NULL OR length(NEW.event_id) <> 36
                    BEGIN SELECT RAISE(ABORT, 'A status event ID is required.'); END;

                    """, cancellationToken);
                if (!await ColumnExistsAsync(connection, transaction, "progress_snapshots",
                        "manually_blocked_count", cancellationToken))
                    await ExecuteAsync(connection, transaction,
                        "ALTER TABLE progress_snapshots ADD COLUMN manually_blocked_count INTEGER NOT NULL DEFAULT 0 CHECK (manually_blocked_count >= 0);",
                        cancellationToken);
                if (!await ColumnExistsAsync(connection, transaction, "progress_snapshots",
                        "reworking_count", cancellationToken))
                    await ExecuteAsync(connection, transaction,
                        "ALTER TABLE progress_snapshots ADD COLUMN reworking_count INTEGER NOT NULL DEFAULT 0 CHECK (reworking_count >= 0);",
                        cancellationToken);
                await SqliteSnapshotMigration.CreateRevisionTriggersAsync(
                    connection, transaction, cancellationToken);
                await EnsureNoForeignKeyViolationsAsync(connection, transaction, cancellationToken);
            }

            if (schemaVersion < 17)
            {
                await ExecuteAsync(connection, transaction, """
                    CREATE TABLE IF NOT EXISTS project_developers
                    (
                        id TEXT NOT NULL PRIMARY KEY,
                        project_id TEXT NOT NULL,
                        initials_key TEXT NOT NULL,
                        initials TEXT NOT NULL CHECK (length(trim(initials)) > 0),
                        display_name TEXT NOT NULL DEFAULT '',
                        is_retired INTEGER NOT NULL DEFAULT 0 CHECK (is_retired IN (0, 1)),
                        FOREIGN KEY (project_id) REFERENCES projects (id) ON DELETE CASCADE
                    );
                    CREATE INDEX IF NOT EXISTS ix_project_developers_project
                        ON project_developers (project_id, is_retired, initials_key, id);
                    CREATE UNIQUE INDEX IF NOT EXISTS ux_project_developers_available_initials
                        ON project_developers (project_id, initials_key)
                        WHERE is_retired = 0;
                    CREATE TRIGGER IF NOT EXISTS rev_project_developers_insert AFTER INSERT ON project_developers BEGIN
                        UPDATE project_revisions SET revision = revision + 1 WHERE project_id = NEW.project_id;
                    END;
                    CREATE TRIGGER IF NOT EXISTS rev_project_developers_update AFTER UPDATE ON project_developers BEGIN
                        UPDATE project_revisions SET revision = revision + 1 WHERE project_id = NEW.project_id;
                    END;
                    CREATE TRIGGER IF NOT EXISTS rev_project_developers_delete AFTER DELETE ON project_developers BEGIN
                        UPDATE project_revisions SET revision = revision + 1 WHERE project_id = OLD.project_id;
                    END;
                    """, cancellationToken);
            }

            if (schemaVersion < 18)
            {
                await ExecuteAsync(connection, transaction, """
                    CREATE TABLE IF NOT EXISTS responsibility_periods
                    (
                        id TEXT NOT NULL PRIMARY KEY,
                        entity_id TEXT NOT NULL,
                        developer_id TEXT NOT NULL,
                        started_at_utc TEXT NOT NULL,
                        ended_at_utc TEXT NULL,
                        CHECK (ended_at_utc IS NULL OR ended_at_utc >= started_at_utc),
                        FOREIGN KEY (entity_id) REFERENCES tracked_entities (id) ON DELETE CASCADE,
                        FOREIGN KEY (developer_id) REFERENCES project_developers (id) ON DELETE CASCADE
                    );
                    CREATE INDEX IF NOT EXISTS ix_responsibility_entity_start
                        ON responsibility_periods (entity_id, started_at_utc, id);
                    CREATE INDEX IF NOT EXISTS ix_responsibility_developer
                        ON responsibility_periods (developer_id, ended_at_utc);
                    CREATE UNIQUE INDEX IF NOT EXISTS ux_responsibility_open
                        ON responsibility_periods (entity_id, developer_id)
                        WHERE ended_at_utc IS NULL;
                    CREATE TRIGGER IF NOT EXISTS validate_responsibility_insert
                    BEFORE INSERT ON responsibility_periods BEGIN
                        SELECT RAISE(ABORT, 'responsibility Project or developer is invalid')
                        WHERE NOT EXISTS (
                            SELECT 1 FROM tracked_entities entity
                            JOIN trackers tracker ON tracker.id = entity.tracker_id
                            JOIN project_developers developer
                                ON developer.project_id = tracker.project_id
                            WHERE entity.id = NEW.entity_id AND developer.id = NEW.developer_id
                              AND (NEW.ended_at_utc IS NOT NULL OR developer.is_retired = 0));
                        SELECT RAISE(ABORT, 'responsibility periods overlap')
                        WHERE EXISTS (SELECT 1 FROM responsibility_periods prior
                            WHERE prior.entity_id = NEW.entity_id
                              AND prior.developer_id = NEW.developer_id
                              AND prior.started_at_utc < COALESCE(NEW.ended_at_utc, '9999-12-31')
                              AND NEW.started_at_utc < COALESCE(prior.ended_at_utc, '9999-12-31'));
                    END;
                    CREATE TRIGGER IF NOT EXISTS validate_responsibility_update
                    BEFORE UPDATE ON responsibility_periods BEGIN
                        SELECT RAISE(ABORT, 'responsibility period identity cannot change')
                        WHERE NEW.id <> OLD.id OR NEW.entity_id <> OLD.entity_id
                            OR NEW.developer_id <> OLD.developer_id
                            OR NEW.started_at_utc <> OLD.started_at_utc;
                        SELECT RAISE(ABORT, 'retired developer cannot hold an open assignment')
                        WHERE NEW.ended_at_utc IS NULL AND EXISTS (
                            SELECT 1 FROM project_developers developer
                            WHERE developer.id = NEW.developer_id AND developer.is_retired = 1);
                        SELECT RAISE(ABORT, 'responsibility periods overlap')
                        WHERE EXISTS (SELECT 1 FROM responsibility_periods prior
                            WHERE prior.id <> OLD.id AND prior.entity_id = NEW.entity_id
                              AND prior.developer_id = NEW.developer_id
                              AND prior.started_at_utc < COALESCE(NEW.ended_at_utc, '9999-12-31')
                              AND NEW.started_at_utc < COALESCE(prior.ended_at_utc, '9999-12-31'));
                    END;
                    CREATE TRIGGER IF NOT EXISTS rev_responsibility_insert AFTER INSERT ON responsibility_periods BEGIN
                        UPDATE project_revisions SET revision = revision + 1
                        WHERE project_id = (SELECT tracker.project_id FROM tracked_entities entity
                            JOIN trackers tracker ON tracker.id = entity.tracker_id
                            WHERE entity.id = NEW.entity_id);
                    END;
                    CREATE TRIGGER IF NOT EXISTS rev_responsibility_update AFTER UPDATE ON responsibility_periods BEGIN
                        UPDATE project_revisions SET revision = revision + 1
                        WHERE project_id = (SELECT tracker.project_id FROM tracked_entities entity
                            JOIN trackers tracker ON tracker.id = entity.tracker_id
                            WHERE entity.id = NEW.entity_id);
                    END;
                    """, cancellationToken);
                await MigrateResponsibilityAsync(connection, transaction, cancellationToken);
            }

            if (schemaVersion < 19 &&
                !await ColumnExistsAsync(connection, transaction, "tracked_entities",
                    "filter_active", cancellationToken))
                await ExecuteAsync(connection, transaction,
                    "ALTER TABLE tracked_entities ADD COLUMN filter_active TEXT NOT NULL DEFAULT '';",
                    cancellationToken);

            if (schemaVersion < 20 &&
                !await ColumnExistsAsync(connection, transaction, "tracked_entities",
                    "shared_notes", cancellationToken))
                await ExecuteAsync(connection, transaction,
                    "ALTER TABLE tracked_entities ADD COLUMN shared_notes TEXT NOT NULL DEFAULT '';",
                    cancellationToken);

            if (schemaVersion < 21)
                await MigrateToOneDependencyListAsync(connection, transaction, cancellationToken);

            if (schemaVersion < 22)
                await SqliteNormalFormMigration.MigrateAsync(connection, transaction, cancellationToken);

            // A development build of version 22 still kept entity provenance, which the released
            // version 22 doesn't have. Its NOT NULL column made every new or imported entity fail.
            if (schemaVersion < 23 &&
                await ColumnExistsAsync(connection, transaction, "tracked_entities",
                    "provenance", cancellationToken))
                await ExecuteAsync(connection, transaction,
                    "ALTER TABLE tracked_entities DROP COLUMN provenance;", cancellationToken);

            if (schemaVersion < 24)
                await AllowNotRelevantStatusAsync(connection, transaction, cancellationToken);

            // Version 25: an optional due date (yyyy-MM-dd), on entities and in Sync from source baselines.
            if (schemaVersion < 25)
            {
                if (!await ColumnExistsAsync(connection, transaction, "tracked_entities",
                        "due_date", cancellationToken))
                    await ExecuteAsync(connection, transaction,
                        "ALTER TABLE tracked_entities ADD COLUMN due_date TEXT NULL;", cancellationToken);
                if (!await ColumnExistsAsync(connection, transaction, "tracker_sync_baseline_entities",
                        "due_date", cancellationToken))
                    await ExecuteAsync(connection, transaction,
                        "ALTER TABLE tracker_sync_baseline_entities ADD COLUMN due_date TEXT NULL;",
                        cancellationToken);
            }

            // Version 26: Sync from source baselines keep each entity's ID, so a rename is recognised, and
            // the source name a copy's entity was paired with when it kept another name. Baselines already
            // saved get the IDs of the entities that have their names now.
            if (schemaVersion < 26)
            {
                if (!await ColumnExistsAsync(connection, transaction, "tracker_sync_baseline_entities",
                        "entity_id", cancellationToken))
                    await ExecuteAsync(connection, transaction,
                        "ALTER TABLE tracker_sync_baseline_entities ADD COLUMN entity_id TEXT NULL;",
                        cancellationToken);
                if (!await ColumnExistsAsync(connection, transaction, "tracker_sync_baseline_entities",
                        "source_name", cancellationToken))
                    await ExecuteAsync(connection, transaction,
                        "ALTER TABLE tracker_sync_baseline_entities ADD COLUMN source_name TEXT NULL;",
                        cancellationToken);
                await ExecuteAsync(connection, transaction, """
                    UPDATE tracker_sync_baseline_entities
                    SET entity_id = (
                        SELECT entity.id FROM tracked_entities entity
                        WHERE entity.source_name = tracker_sync_baseline_entities.name
                          AND entity.lifecycle_state <> 'Placeholder'
                          AND entity.tracker_id = CASE tracker_sync_baseline_entities.side
                              WHEN 'Destination' THEN tracker_sync_baseline_entities.tracker_id
                              ELSE (SELECT tracker.copied_from_tracker_id FROM trackers tracker
                                    WHERE tracker.id = tracker_sync_baseline_entities.tracker_id)
                          END)
                    WHERE entity_id IS NULL;
                    """, cancellationToken);
            }

            // Version 27: a Project's schemas, their entities and dependencies.
            if (schemaVersion < 27)
                await SqliteSchemaMigration.MigrateAsync(connection, transaction, cancellationToken);

            // Version 28: Trackers created from a schema keep a link to it and a baseline.
            if (schemaVersion < 28)
                await SqliteSchemaLinkMigration.MigrateAsync(connection, transaction, cancellationToken);

            // Version 29: the dependency history, with a baseline of every Tracker's dependencies now.
            if (schemaVersion < 29)
                await SqliteDependencyHistory.MigrateAsync(connection, transaction,
                    TimeProvider.GetUtcNow().ToUniversalTime(), cancellationToken);

            // Version 30: each schema's naming style; existing schemas keep their names as written.
            if (schemaVersion < 30 &&
                !await ColumnExistsAsync(connection, transaction, "schemas", "naming_style", cancellationToken))
                await ExecuteAsync(connection, transaction, SqliteSchemaMigration.NamingStyleSql, cancellationToken);

            if (newDatabase && StartNewDatabaseWithoutProjects)
            {
                // The Project/Tracker migration (version 12) moves entities from before Projects
                // existed into a "Default project". A new database has no such entities, so the empty
                // default Project and Tracker it created are removed again.
                await ExecuteAsync(connection, transaction, """
                    DELETE FROM trackers;
                    DELETE FROM projects;
                    """, cancellationToken);
                await EnsureNoForeignKeyViolationsAsync(connection, transaction, cancellationToken);
            }

            await ExecuteAsync(
                connection,
                transaction,
                $"PRAGMA user_version = {CurrentSchemaVersion};",
                cancellationToken);

            await transaction.CommitAsync(cancellationToken);
        }
        finally
        {
            if (requiresForeignKeyRebuild)
            {
                await ExecuteAsync(connection, "PRAGMA foreign_keys = ON;", CancellationToken.None);
            }
        }
    }

    /// <summary>
    /// Version 24: the development status NotRelevant. SQLite can't change a CHECK constraint in place, so
    /// each table with a list of statuses is rebuilt from its own current definition, with NotRelevant
    /// added to every such list. Its rows, indexes and triggers stay as they are.
    /// </summary>
    private static async Task AllowNotRelevantStatusAsync(SqliteConnection connection,
        SqliteTransaction transaction, CancellationToken cancellationToken)
    {
        foreach (string table in new[] { "tracked_entities", "entity_status_history" })
        {
            List<string> dependents = [];
            string? definition = null;
            await using (SqliteCommand read = connection.CreateCommand())
            {
                read.Transaction = transaction;
                read.CommandText = "SELECT type, sql FROM sqlite_schema WHERE tbl_name = $table AND sql IS NOT NULL;";
                read.Parameters.AddWithValue("$table", table);
                await using SqliteDataReader reader = await read.ExecuteReaderAsync(cancellationToken);
                while (await reader.ReadAsync(cancellationToken))
                {
                    if (reader.GetString(0) == "table") definition = reader.GetString(1);
                    else dependents.Add(reader.GetString(1));
                }
            }
            if (definition is null) continue;

            string widened = WithNotRelevantStatus(definition);
            string rebuilt = Regex.Replace(widened, $@"^\s*CREATE\s+TABLE\s+(""?){table}\1",
                $"CREATE TABLE {table}_v24", RegexOptions.IgnoreCase);
            await ExecuteAsync(connection, transaction, $"""
                {rebuilt};
                INSERT INTO {table}_v24 SELECT * FROM {table};
                PRAGMA legacy_alter_table = ON;
                DROP TABLE {table};
                ALTER TABLE {table}_v24 RENAME TO {table};
                PRAGMA legacy_alter_table = OFF;
                """, cancellationToken);
            foreach (string dependent in dependents)
                await ExecuteAsync(connection, transaction, dependent + ";", cancellationToken);
        }
        await EnsureNoForeignKeyViolationsAsync(connection, transaction, cancellationToken);
    }

    /// <summary>Adds 'NotRelevant' to every list of development statuses in a table definition.</summary>
    internal static string WithNotRelevantStatus(string definition) =>
        Regex.Replace(definition, @"\(\s*'NotStarted'[^)]*\)", list =>
            list.Value.Contains("'NotRelevant'", StringComparison.Ordinal)
                ? list.Value
                : list.Value[..^1].TrimEnd() + ", 'NotRelevant')");

    /// <summary>
    /// Version 21: the schema import is gone, so dependencies are no longer split into imported ones
    /// (schema_dependencies, unresolved_schema_dependencies) and manual Add/Suppress corrections
    /// (manual_dependency_overrides). Every entity keeps the dependencies that were in effect, as one
    /// list in entity_dependencies; Optional dependencies become ordinary ones. A dependency always
    /// refers to an entity by ID: a name no entity of the Tracker has becomes a placeholder entity
    /// (lifecycle 'Placeholder'), with the same ID the shared snapshot upgrade gives it. The import
    /// summaries go, and entity provenance keeps only Manual and Copied.
    /// </summary>
    private static async Task MigrateToOneDependencyListAsync(SqliteConnection connection,
        SqliteTransaction transaction, CancellationToken cancellationToken)
    {
        Dictionary<string, string> names = new(StringComparer.Ordinal);
        Dictionary<string, string> trackers = new(StringComparer.Ordinal);
        Dictionary<(string Tracker, string Key), string> idsByKey = [];
        await ReadAsync("SELECT id, tracker_id, source_name FROM tracked_entities;", reader =>
        {
            names[reader.GetString(0)] = reader.GetString(2);
            trackers[reader.GetString(0)] = reader.GetString(1);
            idsByKey[(reader.GetString(1), EntitySourceKey.From(reader.GetString(2)).Value)] = reader.GetString(0);
        });
        // Per owner, by name key: (name, created, updated). Built in the order the old resolver used.
        Dictionary<string, Dictionary<string, (string Name, string Created, string Updated)>> lists =
            new(StringComparer.Ordinal);
        void Put(string owner, string name, string created, string updated)
        {
            if (!lists.TryGetValue(owner, out var list))
                lists[owner] = list = new(StringComparer.Ordinal);
            list[EntitySourceKey.From(name).Value] = (name.Trim(), created, updated);
        }
        if (await TableExistsAsync(connection, transaction, "schema_dependencies", cancellationToken))
            await ReadAsync("""
                SELECT dependent_entity_id, dependency_entity_id, created_at_utc, updated_at_utc
                FROM schema_dependencies;
                """, reader =>
            {
                if (names.TryGetValue(reader.GetString(1), out string? target))
                    Put(reader.GetString(0), target, reader.GetString(2), reader.GetString(3));
            });
        if (await TableExistsAsync(connection, transaction, "unresolved_schema_dependencies", cancellationToken))
            await ReadAsync("""
                SELECT dependent_entity_id, dependency_source_name, created_at_utc, updated_at_utc
                FROM unresolved_schema_dependencies;
                """, reader => Put(reader.GetString(0), reader.GetString(1), reader.GetString(2), reader.GetString(3)));
        List<(string Owner, string Name, string Action, string Created, string Updated)> overrides = [];
        if (await TableExistsAsync(connection, transaction, "manual_dependency_overrides", cancellationToken))
            await ReadAsync("""
                SELECT dependent_entity_id, dependency_source_name, override_action, created_at_utc, updated_at_utc
                FROM manual_dependency_overrides;
                """, reader => overrides.Add((reader.GetString(0), reader.GetString(1), reader.GetString(2),
                reader.GetString(3), reader.GetString(4))));
        foreach (var item in overrides.Where(static item => item.Action == "Suppress"))
            if (lists.TryGetValue(item.Owner, out var list))
                list.Remove(EntitySourceKey.From(item.Name).Value);
        foreach (var item in overrides.Where(static item => item.Action == "Add"))
            Put(item.Owner, item.Name, item.Created, item.Updated);

        // Each dependency as (owner, target ID); a name no entity has gets a placeholder.
        List<(string Owner, string Target, string Created, string Updated)> dependencies = [];
        Dictionary<string, (string Tracker, string Name, string Created)> placeholders = new(StringComparer.Ordinal);
        foreach ((string owner, var list) in lists)
        foreach ((string key, var dependency) in list)
        {
            if (!trackers.TryGetValue(owner, out string? tracker) ||
                EntitySourceKey.From(names[owner]).Value == key) continue;
            if (!idsByKey.TryGetValue((tracker, key), out string? target))
            {
                target = SqlitePersistenceValues.Format(TrackedEntity.PlaceholderId(
                    SqlitePersistenceValues.ParseTrackerId(tracker), dependency.Name));
                idsByKey[(tracker, key)] = target;
                placeholders[target] = (tracker, dependency.Name, dependency.Created);
            }
            dependencies.Add((owner, target, dependency.Created, dependency.Updated));
        }

        await ExecuteAsync(connection, transaction, """
            DROP TABLE IF EXISTS schema_dependencies;
            DROP TABLE IF EXISTS unresolved_schema_dependencies;
            DROP TABLE IF EXISTS manual_dependency_overrides;
            DROP TABLE IF EXISTS schema_import_summary;
            DROP TABLE IF EXISTS entity_dependencies;

            CREATE TABLE tracked_entities_v21
            (
                id TEXT NOT NULL PRIMARY KEY,
                tracker_id TEXT NOT NULL,
                source_key TEXT NOT NULL,
                source_name TEXT NOT NULL,
                development_status TEXT NOT NULL CHECK (development_status IN
                    ('NotStarted', 'InProgress', 'ReworkNeeded', 'DevelopmentCompleted',
                     'Reconciled', 'Blocked', 'Reworking')),
                notes TEXT NOT NULL,
                created_at_utc TEXT NOT NULL,
                schema_updated_at_utc TEXT NOT NULL,
                progress_updated_at_utc TEXT NOT NULL,
                lifecycle_state TEXT NOT NULL CHECK (lifecycle_state IN ('Active', 'Archived', 'Placeholder')),
                provenance TEXT NOT NULL CHECK (provenance IN ('Manual', 'Copied')),
                requested_priority INTEGER NULL CHECK
                    (requested_priority IS NULL OR requested_priority BETWEEN 1 AND 5),
                group_name TEXT NOT NULL,
                filter_active TEXT NOT NULL DEFAULT '',
                shared_notes TEXT NOT NULL DEFAULT '',
                UNIQUE (tracker_id, source_key),
                FOREIGN KEY (tracker_id) REFERENCES trackers (id) ON DELETE RESTRICT
            );
            INSERT INTO tracked_entities_v21
            (id, tracker_id, source_key, source_name, development_status, notes,
             created_at_utc, schema_updated_at_utc, progress_updated_at_utc,
             lifecycle_state, provenance, requested_priority, group_name,
             filter_active, shared_notes)
            SELECT id, tracker_id, source_key, source_name, development_status, notes,
                   created_at_utc, schema_updated_at_utc, progress_updated_at_utc, lifecycle_state,
                   CASE WHEN provenance IN ('Copied', 'CopiedAndImported') THEN 'Copied' ELSE 'Manual' END,
                   requested_priority, group_name, filter_active, shared_notes
            FROM tracked_entities;
            -- Triggers on other tables refer to tracked_entities by name. The legacy rename leaves them
            -- alone; they are valid again once the new table has the name.
            PRAGMA legacy_alter_table = ON;
            DROP TABLE tracked_entities;
            ALTER TABLE tracked_entities_v21 RENAME TO tracked_entities;
            PRAGMA legacy_alter_table = OFF;
            CREATE INDEX ix_tracked_entities_tracker_lifecycle
                ON tracked_entities (tracker_id, lifecycle_state, source_key);

            -- A dependency always refers to an entity by ID. An unresolved reference is a dependency
            -- on a placeholder entity.
            CREATE TABLE entity_dependencies
            (
                dependent_entity_id TEXT NOT NULL,
                dependency_entity_id TEXT NOT NULL,
                created_at_utc TEXT NOT NULL,
                updated_at_utc TEXT NOT NULL,
                PRIMARY KEY (dependent_entity_id, dependency_entity_id),
                CHECK (dependency_entity_id <> dependent_entity_id),
                FOREIGN KEY (dependent_entity_id) REFERENCES tracked_entities (id) ON DELETE CASCADE,
                FOREIGN KEY (dependency_entity_id) REFERENCES tracked_entities (id)
            );
            CREATE INDEX ix_entity_dependencies_target
                ON entity_dependencies (dependency_entity_id);
            """, cancellationToken);

        foreach ((string id, var placeholder) in placeholders)
            await InsertAsync("""
                INSERT INTO tracked_entities
                (id, tracker_id, source_key, source_name, development_status, notes,
                 created_at_utc, schema_updated_at_utc, progress_updated_at_utc,
                 lifecycle_state, provenance, requested_priority, group_name, filter_active, shared_notes)
                VALUES ($id, $tracker, $key, $name, 'NotStarted', '', $created, $created, $created,
                        'Placeholder', 'Manual', NULL, '', '', '');
                """, ("$id", id), ("$tracker", placeholder.Tracker),
                ("$key", EntitySourceKey.From(placeholder.Name).Value), ("$name", placeholder.Name),
                ("$created", placeholder.Created));
        foreach (var dependency in dependencies)
            await InsertAsync("""
                INSERT OR IGNORE INTO entity_dependencies
                (dependent_entity_id, dependency_entity_id, created_at_utc, updated_at_utc)
                VALUES ($owner, $target, $created, $updated);
                """, ("$owner", dependency.Owner), ("$target", dependency.Target),
                ("$created", dependency.Created), ("$updated", dependency.Updated));

        foreach ((string table, string project) in new[]
        {
            ("tracked_entities", "(SELECT project_id FROM trackers WHERE id = {0}.tracker_id)"),
            ("entity_dependencies", "(SELECT tracker.project_id FROM tracked_entities entity JOIN trackers tracker ON tracker.id = entity.tracker_id WHERE entity.id = {0}.dependent_entity_id)")
        })
        foreach (string operation in new[] { "INSERT", "UPDATE", "DELETE" })
        {
            string row = operation == "DELETE" ? "OLD" : "NEW";
            await ExecuteAsync(connection, transaction,
                $"DROP TRIGGER IF EXISTS rev_{table}_{operation.ToLowerInvariant()}; " +
                $"CREATE TRIGGER rev_{table}_{operation.ToLowerInvariant()} AFTER {operation} ON {table} BEGIN " +
                $"UPDATE project_revisions SET revision = revision + 1 WHERE project_id = {string.Format(project, row)}; END;",
                cancellationToken);
        }
        await EnsureNoForeignKeyViolationsAsync(connection, transaction, cancellationToken);

        async Task InsertAsync(string sql, params (string Name, string Value)[] values)
        {
            using SqliteCommand insert = connection.CreateCommand();
            insert.Transaction = transaction;
            insert.CommandText = sql;
            foreach ((string name, string value) in values) insert.Parameters.AddWithValue(name, value);
            await insert.ExecuteNonQueryAsync(cancellationToken);
        }

        async Task ReadAsync(string sql, Action<SqliteDataReader> row)
        {
            using SqliteCommand command = connection.CreateCommand();
            command.Transaction = transaction;
            command.CommandText = sql;
            await using SqliteDataReader reader = await command.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken)) row(reader);
        }
    }

    private async Task MigrateResponsibilityAsync(SqliteConnection connection,
        SqliteTransaction transaction, CancellationToken cancellationToken)
    {
        List<(string EntityId, string ProjectId, string Text)> legacy = [];
        using (SqliteCommand read = connection.CreateCommand())
        {
            read.Transaction = transaction;
            read.CommandText = """
                SELECT entity.id, tracker.project_id, entity.responsible_developer
                FROM tracked_entities entity JOIN trackers tracker ON tracker.id = entity.tracker_id
                WHERE trim(entity.responsible_developer) <> '' ORDER BY entity.id;
                """;
            await using SqliteDataReader reader = await read.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
                legacy.Add((reader.GetString(0), reader.GetString(1), reader.GetString(2)));
        }
        string migrationTime = SqlitePersistenceValues.FormatTimestamp(
            TimeProvider.GetUtcNow().ToUniversalTime());
        foreach ((string entityId, string projectId, string value) in legacy)
        {
            HashSet<string> seen = new(StringComparer.OrdinalIgnoreCase);
            foreach (string component in value.Split(','))
            {
                string initials = component.Trim();
                if (initials.Length == 0 || !seen.Add(initials)) continue;
                string? developerId;
                using (SqliteCommand lookup = connection.CreateCommand())
                {
                    lookup.Transaction = transaction;
                    lookup.CommandText = """
                        SELECT id FROM project_developers
                        WHERE project_id = $project AND initials_key = $key AND is_retired = 0;
                        """;
                    lookup.Parameters.AddWithValue("$project", projectId);
                    lookup.Parameters.AddWithValue("$key", initials.ToUpperInvariant());
                    developerId = (string?)await lookup.ExecuteScalarAsync(cancellationToken);
                }
                if (developerId is null)
                {
                    developerId = Guid.NewGuid().ToString("D");
                    using SqliteCommand create = connection.CreateCommand();
                    create.Transaction = transaction;
                    create.CommandText = """
                        INSERT INTO project_developers
                            (id, project_id, initials_key, initials, display_name, is_retired)
                        VALUES ($id, $project, $key, $initials, '', 0);
                        """;
                    create.Parameters.AddWithValue("$id", developerId);
                    create.Parameters.AddWithValue("$project", projectId);
                    create.Parameters.AddWithValue("$key", initials.ToUpperInvariant());
                    create.Parameters.AddWithValue("$initials", initials);
                    await create.ExecuteNonQueryAsync(cancellationToken);
                }
                using SqliteCommand insert = connection.CreateCommand();
                insert.Transaction = transaction;
                insert.CommandText = """
                    INSERT OR IGNORE INTO responsibility_periods
                        (id, entity_id, developer_id, started_at_utc)
                    VALUES ($id, $entity, $developer, $started);
                    """;
                insert.Parameters.AddWithValue("$id", Guid.NewGuid().ToString("D"));
                insert.Parameters.AddWithValue("$entity", entityId);
                insert.Parameters.AddWithValue("$developer", developerId);
                insert.Parameters.AddWithValue("$started", migrationTime);
                await insert.ExecuteNonQueryAsync(cancellationToken);
            }
        }
        await ExecuteAsync(connection, transaction,
            "ALTER TABLE tracked_entities DROP COLUMN responsible_developer;", cancellationToken);
    }

    private static async Task<bool> ColumnExistsAsync(
        SqliteConnection connection,
        SqliteTransaction transaction,
        string tableName,
        string columnName,
        CancellationToken cancellationToken)
    {
        using SqliteCommand command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = $"PRAGMA table_info({tableName});";
        await using SqliteDataReader reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            if (string.Equals(reader.GetString(1), columnName, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private static async Task<bool> TableExistsAsync(
        SqliteConnection connection,
        SqliteTransaction transaction,
        string tableName,
        CancellationToken cancellationToken)
    {
        using SqliteCommand command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            SELECT COUNT(*)
            FROM sqlite_master
            WHERE type = 'table' AND name = $tableName;
            """;
        command.Parameters.AddWithValue("$tableName", tableName);
        object? value = await command.ExecuteScalarAsync(cancellationToken);
        return Convert.ToInt64(value, System.Globalization.CultureInfo.InvariantCulture) > 0;
    }

    internal async Task<SqliteConnection> OpenConnectionAsync(
        CancellationToken cancellationToken)
    {
        SqliteConnection connection = new(_connectionString);

        try
        {
            await connection.OpenAsync(cancellationToken);
            EntityNameCollation.Register(connection);
            using SqliteCommand busy = connection.CreateCommand();
            busy.CommandText = "PRAGMA busy_timeout = 5000;";
            await busy.ExecuteNonQueryAsync(cancellationToken);
            return connection;
        }
        catch
        {
            await connection.DisposeAsync();
            throw;
        }
    }

    private static async Task<int> ReadSchemaVersionAsync(
        SqliteConnection connection,
        CancellationToken cancellationToken)
    {
        using SqliteCommand command = connection.CreateCommand();
        command.CommandText = "PRAGMA user_version;";
        object? value = await command.ExecuteScalarAsync(cancellationToken);
        return Convert.ToInt32(value, System.Globalization.CultureInfo.InvariantCulture);
    }

    private static async Task ExecuteAsync(
        SqliteConnection connection,
        SqliteTransaction transaction,
        string commandText,
        CancellationToken cancellationToken)
    {
        using SqliteCommand command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = commandText;
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private static async Task ExecuteAsync(
        SqliteConnection connection,
        string commandText,
        CancellationToken cancellationToken)
    {
        using SqliteCommand command = connection.CreateCommand();
        command.CommandText = commandText;
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private static async Task EnsureNoForeignKeyViolationsAsync(
        SqliteConnection connection,
        SqliteTransaction transaction,
        CancellationToken cancellationToken)
    {
        using SqliteCommand command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "PRAGMA foreign_key_check;";
        await using SqliteDataReader reader = await command.ExecuteReaderAsync(cancellationToken);
        if (await reader.ReadAsync(cancellationToken))
        {
            throw new InvalidOperationException(
                "The database migration found invalid dependency references and was rolled back.");
        }
    }
}
