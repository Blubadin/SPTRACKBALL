// Error codes and exception adapted from SportScout v2 src/SportScout.Storage/Sqlite/StorageErrorCodes*.cs and StorageException.cs
// (read-only reference, F-01; namespace changed, codes trimmed to what SPTRACKBALL T06 uses, CV import codes added).
using System.Diagnostics.CodeAnalysis;

namespace Sptb.Storage;

/// <summary>
/// Stable error codes of the store. The UI maps a code to its own TH/EN resource text (MASTER §3 invariant 9); exception messages are English diagnostics
/// for logs and never contain the project's folder or file name (a file name can be an athlete's name).
/// </summary>
public static class StorageErrorCodes
{
    /// <summary>Not an absolute file path in an existing folder.</summary>
    public const string InvalidPath = "ST-PATH";

    /// <summary>Open: the file is not there.</summary>
    public const string Missing = "ST-MISSING";

    /// <summary>Create: a file already exists at that path.</summary>
    public const string AlreadyExists = "ST-EXISTS";

    /// <summary>The loaded SQLite is older than the required version (WAL-reset fix).</summary>
    public const string SqliteVersion = "ST-SQLITE-VERSION";

    /// <summary>WAL could not be enabled.</summary>
    public const string WalNotEnabled = "ST-WAL";

    /// <summary>A pragma did not take the required value.</summary>
    public const string PragmaNotApplied = "ST-PRAGMA";

    /// <summary>Locked by another connection longer than the busy timeout.</summary>
    public const string Busy = "ST-BUSY";

    /// <summary>Disk full.</summary>
    public const string DiskFull = "ST-DISK-FULL";

    /// <summary>Other I/O error.</summary>
    public const string IoError = "ST-IO";

    /// <summary>SQLite could not open the file.</summary>
    public const string CantOpen = "ST-CANT-OPEN";

    /// <summary>The file or folder is read-only.</summary>
    public const string ReadOnly = "ST-READ-ONLY";

    /// <summary>COMMIT failed or the rollback did not complete: the change MAY be on disk. Never report it as "not saved".</summary>
    public const string OutcomeUnknown = "ST-OUTCOME-UNKNOWN";

    /// <summary>Undo/redo refused: the event no longer looks like the state the audit entry recorded (something changed it since).</summary>
    public const string UndoConflict = "ST-UNDO-CONFLICT";

    /// <summary>A completed CV run whose frames_done does not cover the whole video.</summary>
    public const string CvIncompleteRun = "ST-CV-COVERAGE";

    /// <summary>A constraint failed (nothing was saved).</summary>
    public const string Constraint = "ST-CONSTRAINT";

    /// <summary>Write called from inside another write.</summary>
    public const string NestedWrite = "ST-NESTED-WRITE";

    /// <summary>The file is damaged or not SQLite.</summary>
    public const string Corrupt = "ST-CORRUPT";

    /// <summary>A SQLite file that is not an SPTRACKBALL project.</summary>
    public const string NotAProject = "ST-NOT-A-PROJECT";

    /// <summary>Written by a newer SPTRACKBALL; left untouched.</summary>
    public const string SchemaNewer = "ST-SCHEMA-NEWER";

    /// <summary>Foreign-key violations found when opening.</summary>
    public const string ForeignKeyViolation = "ST-FK-VIOLATION";

    /// <summary>Another SQLite failure.</summary>
    public const string Sqlite = "ST-SQLITE";

    /// <summary>Used after Dispose.</summary>
    public const string Disposed = "ST-DISPOSED";

    /// <summary>Another process (or another store in this process) has the project open.</summary>
    public const string Locked = "ST-LOCKED";

    /// <summary>The lock file could not be created.</summary>
    public const string LockFailed = "ST-LOCK-FAILED";

    /// <summary>The project is in a cloud-sync folder (OneDrive, Dropbox, Google Drive, iCloud).</summary>
    public const string SyncFolder = "ST-SYNC-FOLDER";

    /// <summary>The project is on a network path or network drive.</summary>
    public const string NetworkPath = "ST-NETWORK-PATH";

    /// <summary>The backup before a migration failed; nothing was migrated.</summary>
    public const string BackupFailed = "ST-BACKUP-FAILED";

    /// <summary>A migration step failed and was rolled back.</summary>
    public const string MigrationFailed = "ST-MIGRATION-FAILED";

    /// <summary>A video with this id is bound with different frame-index facts.</summary>
    public const string VideoMismatch = "ST-VIDEO-MISMATCH";

    /// <summary>The referenced video is not bound to the project.</summary>
    public const string VideoNotBound = "ST-VIDEO-NOT-BOUND";

    /// <summary>RelocateVideo: the video id is not bound to the project (relocating only changes the path of a bound video, it never binds).</summary>
    public const string RelocateUnboundVideo = "ST-RELOCATE-UNBOUND";

    /// <summary>The entity does not exist.</summary>
    public const string NotFound = "ST-NOT-FOUND";

    /// <summary>The event is deleted (undo the delete first).</summary>
    public const string EventDeleted = "ST-EVENT-DELETED";

    /// <summary>A value breaks a domain-v1 rule (for example an inferred location without track/frame/confidence).</summary>
    public const string InvalidValue = "ST-INVALID-VALUE";

    /// <summary>Nothing to undo / redo.</summary>
    public const string NothingToUndo = "ST-NOTHING-TO-UNDO";

    /// <summary>Merge refused: the two tracks both have a point in the same frame (a person's merge never chooses one point over another).</summary>
    public const string TrackOverlap = "ST-TRACK-OVERLAP";

    /// <summary>Merge refused: role, team or player that a person set on the two tracks are not the same.</summary>
    public const string TrackIdentityConflict = "ST-TRACK-IDENTITY-CONFLICT";

    /// <summary>The track is deleted (undo the delete first), or a proposal points at a deleted track.</summary>
    public const string TrackDeleted = "ST-TRACK-DELETED";

    /// <summary>Split refused: the frame does not leave at least one point on each side.</summary>
    public const string TrackSplitRange = "ST-TRACK-SPLIT-RANGE";

    /// <summary>Merge refused: the tracks are of different videos.</summary>
    public const string TrackVideoMismatch = "ST-TRACK-VIDEO-MISMATCH";

    /// <summary>The identity proposal does not exist (any more) or was already decided.</summary>
    public const string ProposalNotFound = "ST-PROPOSAL-NOT-FOUND";

    /// <summary>Merge refused: a track cannot be merged with itself.</summary>
    public const string TrackMergeSame = "ST-TRACK-MERGE-SAME";

    /// <summary>Identity edit refused: a player can only be set when the team is known.</summary>
    public const string TrackPlayerNeedsTeam = "ST-TRACK-PLAYER-NEEDS-TEAM";

    /// <summary>Identity edit refused: the player does not exist or belongs to another team than the track's team.</summary>
    public const string TrackPlayerTeamMismatch = "ST-TRACK-PLAYER-TEAM";

    /// <summary>Dismiss refused: the track is not flagged for review.</summary>
    public const string TrackNotFlagged = "ST-TRACK-NOT-FLAGGED";

    /// <summary>Split refused: a track with the id given for the new track already exists.</summary>
    public const string TrackNewIdInUse = "ST-TRACK-NEW-ID-IN-USE";

    /// <summary>Colour group mapping refused: group a and group b cannot be the same team.</summary>
    public const string GroupsSameTeam = "ST-GROUPS-SAME-TEAM";

    /// <summary>Accepting a proposal refused: the old track holds a person's boxes in frames the new track also covers, so moving the identity would hide them (nothing was changed).</summary>
    public const string ProposalHumanPoints = "ST-PROPOSAL-HUMAN-POINTS";

    /// <summary>CV result folder or manifest missing or unreadable.</summary>
    public const string CvManifestUnreadable = "ST-CV-MANIFEST";

    /// <summary>CV contract major version is not 1.</summary>
    public const string CvContract = "ST-CV-CONTRACT";

    /// <summary>CV run status is failed/running (not importable).</summary>
    public const string CvStatus = "ST-CV-STATUS";

    /// <summary>video_id, width/height, index_frame_count or pts_sha256 do not match the app (cv-io-v1 §9): the whole run is refused.</summary>
    public const string CvVideoMismatch = "ST-CV-VIDEO-MISMATCH";

    /// <summary>Neither the app nor the CV run decoded the whole file, or the decoded count differs from the index (T06 item 5).</summary>
    public const string CvFrameCountUnverified = "ST-CV-FRAMECOUNT";

    /// <summary>A part file is missing, has the wrong column types, or has values outside the contract.</summary>
    public const string CvPartInvalid = "ST-CV-PART";
}

/// <summary>
/// Thai and English text for the refusals the user must understand to fix them himself (T06: project in OneDrive / on a network drive, project already open).
/// These are plain constants for the Desktop resource files (T05 copies them into <c>Strings.resx</c>/<c>Strings.th.resx</c>); Storage itself only throws codes.
/// </summary>
public static class StorageErrorText
{
    /// <summary>Thai text for <paramref name="code"/>, or null when the code has no user text here.</summary>
    public static string? Thai(string code) => code switch
    {
        StorageErrorCodes.SyncFolder => "ไม่สามารถเก็บไฟล์โปรเจกต์ไว้ในโฟลเดอร์ที่ซิงก์กับคลาวด์ (เช่น OneDrive, Dropbox, Google Drive) เพราะการซิงก์ระหว่างเขียนอาจทำให้ไฟล์เสียและงานแท็กหาย กรุณาย้ายโปรเจกต์ไปโฟลเดอร์ในเครื่องที่ไม่ซิงก์ เช่น C:\\SPTRACKBALL\\projects",
        StorageErrorCodes.NetworkPath => "ไม่สามารถเก็บไฟล์โปรเจกต์ไว้บนไดรฟ์เครือข่าย เพราะถ้าเครือข่ายหลุดระหว่างเขียน ไฟล์อาจเสียและงานแท็กหาย กรุณาย้ายโปรเจกต์ไปไว้ในไดรฟ์ของเครื่องนี้",
        StorageErrorCodes.Locked => "โปรเจกต์นี้เปิดอยู่ในโปรแกรม SPTRACKBALL อีกหน้าต่างหนึ่ง กรุณาปิดหน้าต่างนั้นก่อน แล้วค่อยเปิดอีกครั้ง",
        StorageErrorCodes.RelocateUnboundVideo => "เปลี่ยนที่ตั้งของวิดีโอนี้ไม่ได้ เพราะวิดีโอนี้ยังไม่ได้ถูกเพิ่มเข้าโปรเจกต์ กรุณาเพิ่มวิดีโอเข้าโปรเจกต์ก่อน",
        _ => null,
    };

    /// <summary>English text for <paramref name="code"/>, or null when the code has no user text here.</summary>
    public static string? English(string code) => code switch
    {
        StorageErrorCodes.SyncFolder => "The project file cannot be kept in a cloud-sync folder (OneDrive, Dropbox, Google Drive). Syncing while the app writes can corrupt the file and lose tagging work. Move the project to a local folder that is not synced, for example C:\\SPTRACKBALL\\projects.",
        StorageErrorCodes.NetworkPath => "The project file cannot be kept on a network drive. If the network drops while the app writes, the file can be corrupted and tagging work lost. Move the project to a drive of this computer.",
        StorageErrorCodes.Locked => "This project is already open in another SPTRACKBALL window. Close it there first, then open it again.",
        StorageErrorCodes.RelocateUnboundVideo => "The location of this video cannot be changed because the video has not been added to the project. Add the video to the project first.",
        _ => null,
    };
}

/// <summary>A store failure with a stable <see cref="Code"/> (<see cref="StorageErrorCodes"/>).</summary>
[SuppressMessage("Design", "CA1032:Implement standard exception constructors", Justification = "Every store exception must carry a code; a code-less constructor would defeat that.")]
public sealed class StorageException : Exception
{
    /// <summary>Creates the exception.</summary>
    public StorageException(string code, string message, Exception? inner = null, int? sqliteCode = null)
        : base($"{code}: {message}", inner)
    {
        Code = code;
        SqliteCode = sqliteCode;
    }

    /// <summary>Stable error code.</summary>
    public string Code { get; }

    /// <summary>SQLite primary result code, when SQLite reported the failure.</summary>
    public int? SqliteCode { get; }
}
