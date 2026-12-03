using Sptb.Domain;
using Sptb.Storage.Sqlite;

namespace Sptb.Storage;

/// <summary>
/// One open <c>.sptb</c> project (T06). The ONLY writer of project data (MASTER §3 invariant 3): there is no SQL access from outside this assembly.
/// <list type="bullet">
/// <item><see cref="Create"/> / <see cref="Open"/> refuse cloud-sync folders and network paths (<see cref="StorageErrorCodes.SyncFolder"/> /
/// <see cref="StorageErrorCodes.NetworkPath"/>) and a project that another process has open (<see cref="StorageErrorCodes.Locked"/>, immediately).</item>
/// <item>Every change is one transaction that is on disk when the method returns (WAL + synchronous=FULL). A
/// <see cref="StorageErrorCodes.OutcomeUnknown"/> failure means "maybe saved": resend the same command (commands are idempotent by command id).</item>
/// <item>Opening an older project migrates it after writing <c>&lt;name&gt;.sptb.bak-&lt;old version&gt;</c> (<see cref="MigrationBackupPath"/>).</item>
/// <item>Binding a video and importing CV results require a <see cref="VerifiedVideo"/>: the caller (app layer) must have hashed the whole file
/// (<c>VerifyVideoIdAsync</c>) and built the frame index (T05m); Storage compares it with the stored video and the CV manifest.</item>
/// </list>
/// Synchronous on purpose except the CV import (Parquet reading): call it off the UI thread.
/// </summary>
public sealed partial class ProjectStore : IDisposable
{
    /// <summary>File extension of a project.</summary>
    public const string FileExtension = ".sptb";

    private readonly ProjectDatabase _db;
    private readonly ProjectStoreOptions _options;

    private ProjectStore(ProjectDatabase db, ProjectStoreOptions options)
    {
        _db = db;
        _options = options;
    }

    /// <summary>The SQLite library in use (for logs and the licence/SBOM record).</summary>
    public SqliteRuntimeInfo Runtime => _db.Runtime;

    /// <summary>Where the location policy placed the file: Local, or Unknown (allowed, but the UI must tell the user <see cref="StorageLocation.Reason"/>).</summary>
    public StorageLocation Location => _db.Location;

    /// <summary>The backup written before this open migrated the file; null when no migration ran.</summary>
    public string? MigrationBackupPath => _db.MigrationBackupPath;

    internal ProjectDatabase Database => _db;

    /// <summary>Creates a new project file (the file must not exist; its folder must).</summary>
    public static ProjectStore Create(string path, ProjectStoreOptions? options = null)
    {
        var o = options ?? ProjectStoreOptions.Default;
        return new ProjectStore(ProjectDatabase.Open(path, create: true, o), o);
    }

    /// <summary>Opens an existing project; migrates it (after a backup) when it is older than this build.</summary>
    public static ProjectStore Open(string path, ProjectStoreOptions? options = null)
    {
        var o = options ?? ProjectStoreOptions.Default;
        return new ProjectStore(ProjectDatabase.Open(path, create: false, o), o);
    }

    /// <summary>The project row and schema version.</summary>
    public ProjectInfo GetProjectInfo() => _db.Read((c, t) =>
    {
        var row = Sql.Query(c, t, "select id, created_at, app_version from project where singleton = 1").Single();
        return new ProjectInfo
        {
            Id = row.Guid("id"),
            CreatedAt = row.Time("created_at"),
            AppVersion = row.Str("app_version"),
            SchemaVersion = (int)Sql.ScalarLong(c, t, "pragma user_version"),
        };
    });

    /// <summary><c>PRAGMA integrity_check</c> + <c>foreign_key_check</c>; read-only, never throws for damage.</summary>
    public IntegrityReport CheckIntegrity() => _db.CheckIntegrity();

    /// <summary>Closes the writer and releases the project lock.</summary>
    public void Dispose() => _db.Dispose();

    private DateTimeOffset Now => _options.Time.GetUtcNow();

    private static void RequireActor(string actor) => ArgumentException.ThrowIfNullOrWhiteSpace(actor);
}
