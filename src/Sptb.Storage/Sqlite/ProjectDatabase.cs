// Adapted from SportScout v2 src/SportScout.Storage/Sqlite/ProjectDatabase.cs, ProjectIntegrity.cs and Migrations/SchemaMigrationRunner.cs plus
// Backup/ProjectBackupService.cs (read-only reference, F-01). Kept: location and lock before anything is created, SQLite version check on an in-memory
// probe, identity/schema/integrity checked on a READ-ONLY connection before the first pragma that changes the file, WAL + synchronous=FULL +
// foreign_keys, BEGIN IMMEDIATE, three write outcomes (committed / rolled back / unknown), one transaction per schema step, backup before migrating.
// Dropped for T06: the SQL statement authorizer (no SQL session leaves this assembly; the public API is ProjectStore), multi-generation backups.
using System.Globalization;
using Microsoft.Data.Sqlite;
using SQLitePCL;
using Sptb.Storage.Schema;

namespace Sptb.Storage.Sqlite;

/// <summary>Integrity check result. Messages are SQLite's own (page numbers, index names); no row values.</summary>
/// <param name="Problems">Lines of <c>integrity_check</c> other than "ok".</param>
/// <param name="ForeignKeyViolations">Count of <c>foreign_key_check</c> rows.</param>
public sealed record IntegrityReport(IReadOnlyList<string> Problems, int ForeignKeyViolations)
{
    /// <summary>True when both checks are clean.</summary>
    public bool IsOk => Problems.Count == 0 && ForeignKeyViolations == 0;
}

/// <summary>What SQLite the process loaded.</summary>
/// <param name="Version"><c>sqlite_version()</c>.</param>
/// <param name="SourceId"><c>sqlite_source_id()</c>.</param>
public sealed record SqliteRuntimeInfo(string Version, string SourceId);

/// <summary>
/// The single writer of one <c>.sptb</c> file (MASTER §3 invariant 3). One writer connection for the life of the store; every read opens a short-lived
/// read-only connection (WAL lets reads run while the writer commits).
/// </summary>
internal sealed class ProjectDatabase : IDisposable
{
    /// <summary>"SPTB" in the SQLite header: tells an SPTRACKBALL project from any other SQLite file.</summary>
    public const int ApplicationId = 0x53505442;

    private readonly object _gate = new();
    private readonly string _path;
    private readonly ProjectStoreOptions _options;
    private SqliteConnection? _writer;
    private ProjectLock? _lock;
    private bool _inWrite;

    private ProjectDatabase(string path, ProjectStoreOptions options, SqliteConnection writer, ProjectLock projectLock, SqliteRuntimeInfo runtime, StorageLocation location)
    {
        _path = path;
        _options = options;
        _writer = writer;
        _lock = projectLock;
        Runtime = runtime;
        Location = location;
    }

    public SqliteRuntimeInfo Runtime { get; }

    public StorageLocation Location { get; }

    public string FilePath => _path;

    /// <summary>Backup written before the migration of this open, or null when none was needed.</summary>
    public string? MigrationBackupPath { get; private set; }

    /// <summary>Tests only (fault helper): runs inside the write transaction right before COMMIT.</summary>
    internal Action? BeforeCommit { get; set; }

    /// <summary>Tests only (fault helper): runs right after COMMIT returned.</summary>
    internal Action? AfterCommit { get; set; }

    public static ProjectDatabase Open(string path, bool create, ProjectStoreOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        if (options.BusyTimeoutSeconds is < 1 or > 300) throw new ArgumentOutOfRangeException(nameof(options), "The busy timeout must be 1-300 seconds.");
        SchemaSteps.Validate(options.Plan);
        if (string.IsNullOrWhiteSpace(path) || !Path.IsPathFullyQualified(path))
            throw new StorageException(StorageErrorCodes.InvalidPath, "The project path must be an absolute file path.");
        var full = Path.GetFullPath(path);
        var directory = Path.GetDirectoryName(full);
        if (directory is null || !Directory.Exists(directory) || Directory.Exists(full))
            throw new StorageException(StorageErrorCodes.InvalidPath, "The project file must be in an existing folder.");
        var existing = new FileInfo(full);
        if (create && existing.Exists) throw new StorageException(StorageErrorCodes.AlreadyExists, "A file already exists at the new project path. Nothing was changed.");
        if (!create && !existing.Exists) throw new StorageException(StorageErrorCodes.Missing, "The project file does not exist.");
        if (!create && existing.Length == 0) throw new StorageException(StorageErrorCodes.NotAProject, "The project file is empty, so it is not an SPTRACKBALL project. Nothing was changed.");
        if (existing.Exists && existing.Attributes.HasFlag(FileAttributes.ReadOnly))
            throw new StorageException(StorageErrorCodes.ReadOnly, "The project file is read-only. Nothing was changed.");

        // T06: never a live project on a cloud-sync folder or a network path; refused before anything (even the lock file) is created next to it.
        var location = StorageLocationPolicy.Classify(full, options.LocationEnvironment ?? SystemStorageLocationEnvironment.Instance);
        if (location.Kind == StorageLocationKind.CloudSync)
            throw new StorageException(StorageErrorCodes.SyncFolder, $"The project is in a cloud-sync folder ({location.Provider}); a live project database must not be synced.");
        if (location.Kind == StorageLocationKind.Network)
            throw new StorageException(StorageErrorCodes.NetworkPath, "The project is on a network path or network drive; a live project database must be on a local drive.");

        var runtime = ReadRuntime(options);
        ProjectLock? projectLock = null;
        SqliteConnection? writer = null;
        var createdFile = false;
        try
        {
            projectLock = ProjectLock.Acquire(full);
            if (!create) PrecheckReadOnly(full, options);
            createdFile = create;
            writer = new SqliteConnection(ConnectionString(full, create ? SqliteOpenMode.ReadWriteCreate : SqliteOpenMode.ReadWrite, options));
            Wrap(writer.Open);
            if (raw.sqlite3_db_readonly(writer.Handle, "main") == 1)
                throw new StorageException(StorageErrorCodes.ReadOnly, "The project file or its folder is read-only for this user. Nothing was changed.");
            Prepare(writer, options);
            var database = new ProjectDatabase(full, options, writer, projectLock, runtime, location);
            writer = null;
            projectLock = null;
            try
            {
                if (create) database.CreateSchema();
                else database.MigrateIfNeeded();
            }
            catch
            {
                database.Dispose();
                throw;
            }

            createdFile = false;
            return database;
        }
        catch
        {
            writer?.Dispose();
            projectLock?.Dispose();
            if (createdFile) AtomicFile.TryDelete(full); // a half-made new project is not left behind
            throw;
        }
    }

    // ------------------------------------------------------------------ write / read

    /// <summary>
    /// Runs <paramref name="work"/> in ONE write transaction (BEGIN IMMEDIATE) and returns after COMMIT reached the disk (WAL + synchronous=FULL).
    /// <list type="bullet">
    /// <item>work throws → rolled back, the same exception is rethrown: nothing was saved.</item>
    /// <item>COMMIT fails or the rollback does not complete → <see cref="StorageErrorCodes.OutcomeUnknown"/>: the change MAY be on disk. The caller
    /// resends the same command id (commands are idempotent by command id) or reopens and checks.</item>
    /// </list>
    /// </summary>
    public T Write<T>(Func<SqliteConnection, SqliteTransaction, T> work, Action? afterCommit = null)
    {
        ArgumentNullException.ThrowIfNull(work);
        lock (_gate)
        {
            var writer = _writer ?? throw new StorageException(StorageErrorCodes.Disposed, "The project is closed.");
            if (_inWrite) throw new StorageException(StorageErrorCodes.NestedWrite, "Write was called from inside another Write.");
            _inWrite = true;
            SqliteTransaction? transaction = null;
            try
            {
                transaction = Wrap(() => writer.BeginTransaction(deferred: false));
                T result;
                try
                {
                    result = Wrap(() => work(writer, transaction));
                    if (raw.sqlite3_get_autocommit(writer.Handle) != 0)
                        throw new StorageException(StorageErrorCodes.OutcomeUnknown, "SQLite ended the write transaction before the work finished. Reopen and check before retrying.");
                    BeforeCommit?.Invoke();
                }
                catch (Exception workError)
                {
                    var rollbackError = TryRollback(writer, transaction);
                    if (rollbackError is null) throw;
                    throw new StorageException(StorageErrorCodes.OutcomeUnknown, "The write failed and its rollback did not complete; the change may or may not be on disk.",
                        new AggregateException(workError, rollbackError));
                }

                try
                {
                    transaction.Commit();
                }
                catch (Exception commitError) when (commitError is SqliteException or InvalidOperationException)
                {
                    var rollbackError = TryRollback(writer, transaction);
                    throw new StorageException(StorageErrorCodes.OutcomeUnknown, "The commit failed; the change may or may not be on disk. Resend the same command id or reopen and check.",
                        rollbackError is null ? commitError : new AggregateException(commitError, rollbackError), (commitError as SqliteException)?.SqliteErrorCode);
                }

                afterCommit?.Invoke(); // still inside the write lock: no other writer can slip in between the commit and this
                AfterCommit?.Invoke();
                return result;
            }
            finally
            {
                _inWrite = false;
                transaction?.Dispose();
            }
        }
    }

    /// <summary>Runs <paramref name="work"/> on a fresh read-only connection in one read transaction (one consistent snapshot).</summary>
    public T Read<T>(Func<SqliteConnection, SqliteTransaction, T> work)
    {
        ArgumentNullException.ThrowIfNull(work);
        if (_writer is null) throw new StorageException(StorageErrorCodes.Disposed, "The project is closed.");
        using var reader = new SqliteConnection(ConnectionString(_path, SqliteOpenMode.ReadOnly, _options));
        Wrap(reader.Open);
        Wrap(() => Sql.Exec(reader, null, "pragma query_only = 1"));
        using var transaction = Wrap(() => reader.BeginTransaction(deferred: true));
        Wrap(() => Sql.Scalar(reader, transaction, "select count(*) from sqlite_master")); // takes the WAL snapshot now
        return Wrap(() => work(reader, transaction));
    }

    /// <summary><c>integrity_check</c> + <c>foreign_key_check</c> on a read-only connection. Never throws for damage: it is in the report.</summary>
    public IntegrityReport CheckIntegrity() => Read((connection, transaction) => RunIntegrity(connection, transaction, "pragma integrity_check"));

    public void Dispose()
    {
        lock (_gate)
        {
            if (_writer is null) return;
            if (_inWrite) throw new StorageException(StorageErrorCodes.NestedWrite, "Dispose was called from inside Write.");
            try
            {
                _writer.Dispose();
            }
            finally
            {
                _writer = null;
                _lock?.Dispose(); // last: the lock outlives the connection
                _lock = null;
            }
        }
    }

    // ------------------------------------------------------------------ schema: create, migrate, backup

    private void CreateSchema()
    {
        var plan = _options.Plan;
        var now = _options.Time.GetUtcNow();
        // A new project is all-or-nothing: identity, every schema step and the project row in ONE transaction.
        Write((connection, transaction) =>
        {
            Sql.Exec(connection, transaction, "pragma application_id = " + ApplicationId.ToString(CultureInfo.InvariantCulture));
            foreach (var step in plan) Sql.ExecScript(connection, transaction, step.Sql);
            Sql.Exec(connection, transaction, "pragma user_version = " + _options.TargetVersion.ToString(CultureInfo.InvariantCulture));
            Sql.Exec(connection, transaction, "insert into project(singleton, id, created_at, app_version) values (1, $p0, $p1, $p2)",
                Sql.Id(Guid.NewGuid()), Sql.Time(now), _options.AppVersion);
            return 0;
        });
    }

    private void MigrateIfNeeded()
    {
        var current = (int)Read((c, t) => Sql.ScalarLong(c, t, "pragma user_version"));
        var target = _options.TargetVersion;
        if (current >= target) return;
        if (current < 1) throw new StorageException(StorageErrorCodes.NotAProject, "The project file has no schema version.");

        // T06 item 3: back up before every migration: <name>.sptb.bak-<version before>. A failed backup stops here; nothing is migrated.
        MigrationBackupPath = Backup(_path + ".bak-" + current.ToString(CultureInfo.InvariantCulture));

        foreach (var step in _options.Plan.Where(s => s.ToVersion > current))
        {
            try
            {
                Write((connection, transaction) =>
                {
                    Sql.ExecScript(connection, transaction, step.Sql);
                    Sql.Exec(connection, transaction, "pragma user_version = " + step.ToVersion.ToString(CultureInfo.InvariantCulture));
                    if (Sql.Query(connection, transaction, "pragma foreign_key_check").Count > 0)
                        throw new StorageException(StorageErrorCodes.MigrationFailed, $"Schema step {step.StepId} left foreign-key violations.");
                    return 0;
                });
            }
            catch (Exception error) when (error is not StorageException { Code: StorageErrorCodes.OutcomeUnknown or StorageErrorCodes.MigrationFailed })
            {
                throw new StorageException(StorageErrorCodes.MigrationFailed, $"Schema step {step.StepId} failed and was rolled back; the backup is next to the project.", error);
            }
        }

        var report = CheckIntegrity();
        if (!report.IsOk)
            throw new StorageException(StorageErrorCodes.MigrationFailed, "The migrated project failed the integrity check; the backup is next to the project.");
    }

    /// <summary>
    /// Consistent copy through the SQLite online backup API into a temp file, switched to a single file (journal_mode=delete), checked with
    /// <c>integrity_check</c>, flushed, then moved over <paramref name="destination"/> in one step (an older backup is replaced only by a verified one).
    /// </summary>
    private string Backup(string destination)
    {
        var temp = AtomicFile.TempPathFor(destination);
        try
        {
            lock (_gate)
            {
                var writer = _writer ?? throw new StorageException(StorageErrorCodes.Disposed, "The project is closed.");
                using var copy = new SqliteConnection(ConnectionString(temp, SqliteOpenMode.ReadWriteCreate, _options));
                Wrap(copy.Open);
                Wrap(() => writer.BackupDatabase(copy));
                var mode = Convert.ToString(Wrap(() => Sql.Scalar(copy, null, "pragma journal_mode = delete")), CultureInfo.InvariantCulture);
                if (!string.Equals(mode, "delete", StringComparison.OrdinalIgnoreCase))
                    throw new StorageException(StorageErrorCodes.BackupFailed, "The backup copy could not be switched to a single file.");
                var report = Wrap(() => RunIntegrity(copy, null, "pragma integrity_check"));
                if (!report.IsOk) throw new StorageException(StorageErrorCodes.BackupFailed, "The backup copy failed the integrity check.");
            }

            AtomicFile.Publish(temp, destination);
            return destination;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or StorageException { Code: not StorageErrorCodes.BackupFailed })
        {
            AtomicFile.TryDelete(temp);
            throw new StorageException(StorageErrorCodes.BackupFailed, "The backup before the migration could not be written; nothing was migrated.", error);
        }
        catch
        {
            AtomicFile.TryDelete(temp);
            throw;
        }
    }

    // ------------------------------------------------------------------ open helpers

    private static string ConnectionString(string full, SqliteOpenMode mode, ProjectStoreOptions options) => new SqliteConnectionStringBuilder
    {
        DataSource = full,
        Mode = mode,
        Pooling = false, // the file handle is released at Dispose
        Cache = SqliteCacheMode.Private,
        DefaultTimeout = options.BusyTimeoutSeconds,
    }.ToString();

    internal static SqliteRuntimeInfo ReadRuntime(ProjectStoreOptions options)
    {
        using var probe = new SqliteConnection("Data Source=:memory:");
        Wrap(probe.Open);
        var version = Convert.ToString(Wrap(() => Sql.Scalar(probe, null, "select sqlite_version()")), CultureInfo.InvariantCulture) ?? string.Empty;
        var sourceId = Convert.ToString(Wrap(() => Sql.Scalar(probe, null, "select sqlite_source_id()")), CultureInfo.InvariantCulture) ?? string.Empty;
        if (!SqliteVersionPolicy.IsAcceptable(version, sourceId, options.ApprovedBackportSourceIds))
            throw new StorageException(StorageErrorCodes.SqliteVersion, SqliteVersionPolicy.Describe(version));
        return new SqliteRuntimeInfo(version, sourceId);
    }

    /// <summary>
    /// Identity, schema version and quick_check + foreign_key_check of an existing file on a READ-ONLY connection: a read-only connection never
    /// checkpoints, so a refused file keeps its bytes and its pending -wal.
    /// </summary>
    private static void PrecheckReadOnly(string full, ProjectStoreOptions options)
    {
        using var probe = new SqliteConnection(ConnectionString(full, SqliteOpenMode.ReadOnly, options));
        Wrap(probe.Open);
        var applicationId = Wrap(() => Sql.ScalarLong(probe, null, "pragma application_id"));
        var schemaVersion = Wrap(() => Sql.ScalarLong(probe, null, "pragma user_version"));
        if (applicationId != ApplicationId)
            throw new StorageException(StorageErrorCodes.NotAProject, "The file is a SQLite database but not an SPTRACKBALL project. Nothing was changed.");
        if (schemaVersion > options.TargetVersion)
            throw new StorageException(StorageErrorCodes.SchemaNewer,
                string.Create(CultureInfo.InvariantCulture, $"The project was written by a newer SPTRACKBALL (schema {schemaVersion}, this build reads up to {options.TargetVersion}). Nothing was changed."));
        IntegrityReport report;
        try
        {
            report = RunIntegrity(probe, null, "pragma quick_check");
        }
        catch (SqliteException error) when (error.SqliteErrorCode is 11 or 26)
        {
            throw new StorageException(StorageErrorCodes.Corrupt, "The project file is damaged: SQLite could not read it to the end. Nothing was changed.", error, error.SqliteErrorCode);
        }

        if (report.Problems.Count > 0)
            throw new StorageException(StorageErrorCodes.Corrupt, $"The project file failed the integrity check (first problem: {report.Problems[0]}). Nothing was changed.");
        if (report.ForeignKeyViolations > 0)
            throw new StorageException(StorageErrorCodes.ForeignKeyViolation, "The project file has foreign-key violations. Nothing was changed.");
    }

    private static void Prepare(SqliteConnection connection, ProjectStoreOptions options)
    {
        Pragma(connection, "busy_timeout", options.BusyTimeoutSeconds * 1000L);
        var mode = Convert.ToString(Wrap(() => Sql.Scalar(connection, null, "pragma journal_mode = wal")), CultureInfo.InvariantCulture);
        if (!string.Equals(mode, "wal", StringComparison.OrdinalIgnoreCase))
            throw new StorageException(StorageErrorCodes.WalNotEnabled, $"The project could not be switched to WAL mode (got '{mode}').");
        Pragma(connection, "synchronous", 2); // FULL
        Pragma(connection, "foreign_keys", 1);
    }

    private static IntegrityReport RunIntegrity(SqliteConnection connection, SqliteTransaction? transaction, string pragma)
    {
        var problems = Sql.Query(connection, transaction, pragma)
            .Select(r => Convert.ToString(r[r.Columns.First()], CultureInfo.InvariantCulture) ?? string.Empty)
            .Where(text => !string.Equals(text, "ok", StringComparison.OrdinalIgnoreCase))
            .Take(100)
            .ToList();
        var violations = problems.Count == 0 ? Sql.Query(connection, transaction, "pragma foreign_key_check").Count : 0;
        return new IntegrityReport(problems, violations);
    }

    private static Exception? TryRollback(SqliteConnection writer, SqliteTransaction transaction)
    {
        try
        {
            if (raw.sqlite3_get_autocommit(writer.Handle) != 0) return null; // SQLite already rolled back (checked, not assumed)
            transaction.Rollback();
            return null;
        }
        catch (Exception error) when (error is SqliteException or InvalidOperationException)
        {
            return error;
        }
    }

    private static void Pragma(SqliteConnection connection, string pragma, long expected)
    {
        Wrap(() => Sql.Scalar(connection, null, $"pragma {pragma} = {expected.ToString(CultureInfo.InvariantCulture)}"));
        var actual = Wrap(() => Sql.ScalarLong(connection, null, $"pragma {pragma}"));
        if (actual != expected)
            throw new StorageException(StorageErrorCodes.PragmaNotApplied, string.Create(CultureInfo.InvariantCulture, $"Pragma {pragma} is {actual}, expected {expected}."));
    }

    /// <summary>SQLite failure to a stable code.</summary>
    internal static StorageException MapSqlite(SqliteException error)
    {
        var (code, message) = error.SqliteErrorCode switch
        {
            5 or 6 => (StorageErrorCodes.Busy, "The project is locked by another connection."),
            13 => (StorageErrorCodes.DiskFull, "The disk is full."),
            10 => (StorageErrorCodes.IoError, "The file system reported an I/O error."),
            14 => (StorageErrorCodes.CantOpen, "SQLite could not open the project file."),
            8 => (StorageErrorCodes.ReadOnly, "The project file is read-only for this connection."),
            11 or 26 => (StorageErrorCodes.Corrupt, "The project file is damaged or is not a SQLite database."),
            19 => (StorageErrorCodes.Constraint, string.Create(CultureInfo.InvariantCulture, $"A constraint failed (extended code {error.SqliteExtendedErrorCode}).")),
            _ => (StorageErrorCodes.Sqlite, string.Create(CultureInfo.InvariantCulture, $"SQLite failed with result code {error.SqliteErrorCode}.")),
        };
        return new StorageException(code, message, error, error.SqliteErrorCode);
    }

    private static T Wrap<T>(Func<T> action)
    {
        try
        {
            return action();
        }
        catch (SqliteException error)
        {
            throw MapSqlite(error);
        }
    }

    private static void Wrap(Action action) => Wrap<object?>(() =>
    {
        action();
        return null;
    });
}
