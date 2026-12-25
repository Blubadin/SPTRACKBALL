using Microsoft.Data.Sqlite;
using SQLitePCL;
using Sptb.Domain;
using Sptb.Storage.Sqlite;

namespace Sptb.Storage;

/// <summary>Where a filled location came from.</summary>
public enum EventLocationMethod
{
    /// <summary>The ball position.</summary>
    Ball = 1,

    /// <summary>The foot position of the tagged player.</summary>
    Player = 2,
}

/// <summary>A location to write.</summary>
/// <param name="Method">Ball or player.</param>
/// <param name="Location">Pitch position.</param>
/// <param name="TrackAsRead">The track as it was when planning (compared only, never written).</param>
/// <param name="TrackPosition">Pitch position of the track point at <paramref name="Frame"/> as it was when planning (compared only, never written).</param>
/// <param name="Frame">Frame the position came from.</param>
/// <param name="Confidence">Lower of the source confidences.</param>
public sealed record EventLocationFill(EventLocationMethod Method, PitchPoint Location, Track TrackAsRead, PitchPoint TrackPosition, long Frame, double Confidence);

/// <summary>One event of <see cref="ApplyEventLocationsCommand"/>: either <see cref="Fill"/> or <see cref="UnknownReason"/>. Nothing here can carry a player to write.</summary>
public sealed record EventLocationItem
{
    /// <summary>The event as it was when planning. It is only COMPARED with the stored row; no value of it is ever written.</summary>
    public required Event EventAsRead { get; init; }

    /// <summary>A person asked for this event (needed for buttons with RequiresLocation).</summary>
    public bool RequestedByPerson { get; init; }

    /// <summary>
    /// For an <see cref="UnknownReason"/> item that would clear an Inferred location: the track that location points at, as it was when planning; null when it was not there (absent or deleted).
    /// Compared only. A ball position that changed since planning is NOT detected for UNKNOWN items: plan and apply back to back.
    /// </summary>
    public Track? LocationTrackAsRead { get; init; }

    /// <summary>The location to write.</summary>
    public EventLocationFill? Fill { get; init; }

    /// <summary>Or: the reason why the location is unknown.</summary>
    public UnknownReason? UnknownReason { get; init; }
}

/// <summary>
/// Writes planned locations of one video. Only Location, LocationSource, LocationTrackId, LocationFrame and LocationConfidence can change.
/// <see cref="ProjectStore.GetTrackDataRevision"/> is an in-memory counter: it does not move on EditTrackIdentity or UpdateBallPitchPositions and cannot be compared after the file is reopened,
/// which is why every item is re-checked against the rows. The caller (T19b) must itself check that the calibration and pitch projection are still current before it plans.
/// </summary>
/// <param name="CommandId">Command id.</param>
/// <param name="UndoGroupId">Undo group.</param>
/// <param name="Actor">Who.</param>
/// <param name="VideoId">The video.</param>
/// <param name="ExpectedTrackDataRevision">Revision read before planning.</param>
/// <param name="ExpectedPitchFingerprint">Fingerprint of the pitch projection read before planning.</param>
/// <param name="Recompute">Allow replacing an Inferred location.</param>
/// <param name="Items">One per event.</param>
public sealed record ApplyEventLocationsCommand(
    Guid CommandId,
    Guid UndoGroupId,
    string Actor,
    VideoId VideoId,
    long ExpectedTrackDataRevision,
    string ExpectedPitchFingerprint,
    bool Recompute,
    IReadOnlyList<EventLocationItem> Items) : EventCommand(CommandId, UndoGroupId, Actor);

/// <summary>What happened to the whole command.</summary>
public enum EventLocationApplyOutcome
{
    /// <summary>The items were checked; see each item.</summary>
    Applied = 1,

    /// <summary>A command with this id already changed events.</summary>
    Duplicate = 2,

    /// <summary>The data is older than the project; nothing was written.</summary>
    Stale = 3,
}

/// <summary>Why a command is stale.</summary>
public enum EventLocationStale
{
    /// <summary>Track data changed.</summary>
    TrackDataRevision = 1,

    /// <summary>The pitch positions were computed again from other inputs.</summary>
    PitchFingerprint = 2,

    /// <summary>The video has no complete pitch projection.</summary>
    NoPitchProjection = 3,
}

/// <summary>What happened to one item.</summary>
public enum EventLocationItemStatus
{
    /// <summary>The five location fields were written.</summary>
    Written = 1,

    /// <summary>Already as requested.</summary>
    NoChange = 2,

    /// <summary>Not written: see the reason.</summary>
    Skipped = 3,
}

/// <summary>Why an item was not written.</summary>
public enum EventLocationSkipReason
{
    /// <summary>No such event.</summary>
    EventNotFound = 1,

    /// <summary>The event is deleted.</summary>
    EventDeleted = 2,

    /// <summary>The event is on another video.</summary>
    OtherVideo = 3,

    /// <summary>The event changed since planning.</summary>
    EventChanged = 4,

    /// <summary>A person set the location.</summary>
    HumanLocation = 5,

    /// <summary>There is a location of unknown source.</summary>
    LocationOfUnknownSource = 6,

    /// <summary>Inferred already and recompute is off.</summary>
    AlreadyInferred = 7,

    /// <summary>No button definition.</summary>
    ButtonNotFound = 8,

    /// <summary>The button needs a tap and nobody asked.</summary>
    RequiresLocation = 9,

    /// <summary>No such track.</summary>
    TrackNotFound = 10,

    /// <summary>The track is deleted.</summary>
    TrackDeleted = 11,

    /// <summary>The track is of another video.</summary>
    TrackOtherVideo = 12,

    /// <summary>The track has no player confirmed by a person.</summary>
    TrackIdentityNotConfirmed = 13,

    /// <summary>Player, team or role of the track changed.</summary>
    TrackChanged = 14,

    /// <summary>The track has no point in the frame.</summary>
    NoTrackPoint = 15,

    /// <summary>The ball in the frame changed.</summary>
    BallChanged = 16,

    /// <summary>The track point position changed.</summary>
    TrackPointChanged = 17,

    /// <summary>The player of the event is not the player of the track.</summary>
    PlayerMismatch = 18,

    /// <summary>The confidence of the rows is not the planned one.</summary>
    ConfidenceChanged = 19,
}

/// <summary>Result of one item.</summary>
/// <param name="EventId">The event.</param>
/// <param name="Status">Written, no change or skipped.</param>
/// <param name="Skip">Reason of a skip.</param>
public sealed record EventLocationItemResult(Guid EventId, EventLocationItemStatus Status, EventLocationSkipReason? Skip = null);

/// <summary>Result of <see cref="ProjectStore.ApplyEventLocations"/>.</summary>
/// <param name="Outcome">Applied, duplicate or stale.</param>
/// <param name="Stale">Why, when stale.</param>
/// <param name="Items">Per item, when applied.</param>
public sealed record ApplyEventLocationsResult(EventLocationApplyOutcome Outcome, EventLocationStale? Stale, IReadOnlyList<EventLocationItemResult> Items)
{
    /// <summary>Events changed.</summary>
    public int Written => Items.Count(i => i.Status == EventLocationItemStatus.Written);
}

/// <summary>A person confirms the player of one event (F-11).</summary>
/// <param name="CommandId">Command id.</param>
/// <param name="UndoGroupId">Undo group.</param>
/// <param name="Actor">Who.</param>
/// <param name="EventId">The event.</param>
/// <param name="PlayerId">The player.</param>
/// <param name="ConfirmedTeamId">The team of the player, when the person confirms it too (needed for an event without a team).</param>
public sealed record ConfirmEventPlayerCommand(Guid CommandId, Guid UndoGroupId, string Actor, Guid EventId, Guid PlayerId, Guid? ConfirmedTeamId = null)
    : EventCommand(CommandId, UndoGroupId, Actor);

/// <summary>Locations filled from CV data and the confirmation of a player (T19a).</summary>
public sealed partial class ProjectStore
{
    private const string FillFromBallName = "FillEventLocationFromBall";
    private const string FillFromPlayerName = "FillEventLocationFromPlayer";
    private const string SetUnknownName = "SetEventLocationUnknown";

    /// <summary>
    /// Writes planned locations in one transaction: all or nothing on an error. Each item is checked again against the current rows and is skipped, with its reason, when something no longer matches.
    /// Only the five location fields change, one audit row per changed event, undone and redone by <see cref="Undo"/> / <see cref="Redo"/>. A command that changes no row writes no audit row, keeps the redo
    /// stack and can be sent again; <see cref="EventLocationApplyOutcome.Duplicate"/> is only for a command that changed something.
    /// </summary>
    /// <param name="command">The command.</param>
    /// <returns>What happened. Old data is returned as <see cref="EventLocationApplyOutcome.Stale"/>, not thrown.</returns>
    public ApplyEventLocationsResult ApplyEventLocations(ApplyEventLocationsCommand command)
    {
        ArgumentNullException.ThrowIfNull(command);
        RequireActor(command.Actor);
        Validate(command);
        return _db.Write((c, t) =>
        {
            var previous = Sql.Query(c, t, "select command from audit_entries where command_id = $p0", Sql.Id(command.CommandId));
            if (previous.Count > 0)
            {
                if (previous.Any(r => r.Str("command") is not (FillFromBallName or FillFromPlayerName or SetUnknownName)))
                    throw new StorageException(StorageErrorCodes.InvalidValue, $"Command id {Sql.Id(command.CommandId)} was already used by another command.");
                return new ApplyEventLocationsResult(EventLocationApplyOutcome.Duplicate, null, []);
            }

            // Read inside the write lock, as CompletePitchProjection does: nothing can change between these checks and the commit.
            if (GetTrackDataRevision(command.VideoId) != command.ExpectedTrackDataRevision) return Stale(EventLocationStale.TrackDataRevision);
            var fingerprint = Sql.Scalar(c, t, "select fingerprint from pitch_projection where video_id = $p0", command.VideoId.Hex) as string;
            if (fingerprint is null) return Stale(EventLocationStale.NoPitchProjection);
            if (!string.Equals(fingerprint, command.ExpectedPitchFingerprint, StringComparison.Ordinal)) return Stale(EventLocationStale.PitchFingerprint);

            var results = new List<EventLocationItemResult>(command.Items.Count);
            var changed = false;
            foreach (var item in command.Items)
            {
                var eventId = item.EventAsRead.Id;
                var current = ReadEvent(c, t, eventId);
                if (Check(c, t, command, item, current) is { } skip)
                {
                    results.Add(new EventLocationItemResult(eventId, EventLocationItemStatus.Skipped, skip));
                    continue;
                }

                if (AlreadyThere(current!, item))
                {
                    results.Add(new EventLocationItemResult(eventId, EventLocationItemStatus.NoChange));
                    continue;
                }

                // A new undoable change clears the redo stack, as in RunEventCommand.
                if (!changed) Sql.Exec(c, t, "update audit_entries set undo_state = 'Discarded' where undo_state = 'Undone' and entity_kind <> 'Track'");
                changed = true;
                var id = Sql.Id(eventId);
                var before = Snapshot(c, t, EventsTable, "id", id);
                WriteLocation(c, t, id, item);
                var name = item.Fill is null ? SetUnknownName : item.Fill.Method == EventLocationMethod.Ball ? FillFromBallName : FillFromPlayerName;
                Audit(c, t, command.Actor, name, command.CommandId, command.UndoGroupId, id, before, Snapshot(c, t, EventsTable, "id", id), "Done");
                results.Add(new EventLocationItemResult(eventId, EventLocationItemStatus.Written));
            }

            return new ApplyEventLocationsResult(EventLocationApplyOutcome.Applied, null, results);
        });

        static ApplyEventLocationsResult Stale(EventLocationStale why) => new(EventLocationApplyOutcome.Stale, why, []);
    }

    /// <summary>
    /// A person confirms the player of one event that has none. The player's team must be the event's; an event without a team is refused unless the command also carries the player's team
    /// (home or away of the match), which is then written too. Location and track fields never change.
    /// </summary>
    /// <param name="command">The command.</param>
    /// <returns>Applied, or Duplicate for a resent command id.</returns>
    public CommandOutcome ConfirmEventPlayer(ConfirmEventPlayerCommand command)
    {
        ArgumentNullException.ThrowIfNull(command);
        return RunEventCommand(command, "ConfirmEventPlayer", command.EventId, (c, t) =>
        {
            var current = ReadEvent(c, t, command.EventId) ?? throw new StorageException(StorageErrorCodes.NotFound, "No event with that id.");
            if (current.IsDeleted) throw new StorageException(StorageErrorCodes.EventDeleted, "The event is deleted; undo the delete before editing it.");
            if (current.PlayerId.IsKnown) throw new StorageException(StorageErrorCodes.InvalidValue, "The event already has a player; edit the event to change it.");
            var playerTeam = Sql.Scalar(c, t, "select team_id from players where id = $p0", Sql.Id(command.PlayerId)) as string
                             ?? throw new StorageException(StorageErrorCodes.NotFound, "No player with that id.");

            static StorageException Mismatch() => new(StorageErrorCodes.TrackPlayerTeamMismatch, "The player belongs to another team than the event, the confirmed team or the match.");
            if (current.TeamId.IsKnown && Sql.Id(current.TeamId.Value) != playerTeam) throw Mismatch();
            if (command.ConfirmedTeamId is { } confirmed && Sql.Id(confirmed) != playerTeam) throw Mismatch();
            if (!current.TeamId.IsKnown)
            {
                if (command.ConfirmedTeamId is null)
                    throw new StorageException(StorageErrorCodes.TrackPlayerNeedsTeam, "The event has no team: the person must confirm the team of the player too.");
                if (Sql.ScalarLong(c, t, "select count(*) from matches where id = $p0 and (home_team_id = $p1 or away_team_id = $p1)", Sql.Id(current.MatchId), playerTeam) == 0) throw Mismatch();
                Sql.Exec(c, t, "update events set team_id = $p1, team_id_unk = null where id = $p0", Sql.Id(command.EventId), playerTeam);
            }

            Sql.Exec(c, t, "update events set player_id = $p1, player_id_unk = null where id = $p0", Sql.Id(command.EventId), Sql.Id(command.PlayerId));
        });
    }

    /// <summary>
    /// The ball rows and the points of <paramref name="trackIds"/> in several frame windows of one video (ascending, not overlapping), read in one snapshot over one
    /// connection: a connection per window, as <see cref="ListTrackPointsInRange"/> opens, costs more than the rows when there is a window for each of hundreds of events
    /// (T19b). Points come out track by track, each track in frame order.
    /// </summary>
    public (IReadOnlyList<BallPoint> Ball, IReadOnlyList<TrackPoint> Points) ReadEventWindows(VideoId videoId, IReadOnlyList<Guid> trackIds, IReadOnlyList<(long Start, long End)> windows,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(trackIds);
        ArgumentNullException.ThrowIfNull(windows);
        if (windows.Count == 0) return ([], []);
        return _db.Read((c, t) =>
        {
            var ball = new List<BallPoint>();
            foreach (var (start, end) in windows)
            {
                cancellationToken.ThrowIfCancellationRequested();
                ball.AddRange(Sql.Query(c, t, "select * from ball_points where video_id = $p0 and frame between $p1 and $p2 order by frame", videoId.Hex, start, end).Select(ToBallPoint));
            }

            // The window bounds are longs of this process, so they can stand in the SQL text; "cross join" keeps the windows as the outer loop of the primary key seeks.
            var sql = "with w(a, b) as (values " + string.Join(',', windows.Select(w => string.Create(System.Globalization.CultureInfo.InvariantCulture, $"({w.Start},{w.End})"))) + ") "
                + "select p.frame, p.x1, p.y1, p.x2, p.y2, p.foot_x, p.foot_y, p.pitch_x, p.pitch_y, p.pitch_unk, p.in_pitch, p.in_pitch_unk, p.source, p.confidence, p.confidence_unk "
                + "from w cross join track_points p where p.track_id = $p0 and p.frame between w.a and w.b";
            var db = c.Handle ?? throw new StorageException(StorageErrorCodes.Disposed, "The connection is closed.");
            SqliteException.ThrowExceptionForRC(raw.sqlite3_prepare_v2(db, sql, out var statement), db);
            var points = new List<TrackPoint>();
            using (statement)
            {
                foreach (var trackId in trackIds)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    SqliteException.ThrowExceptionForRC(raw.sqlite3_reset(statement), db);
                    SqliteException.ThrowExceptionForRC(raw.sqlite3_bind_text(statement, 1, Sql.Id(trackId)), db);
                    points.AddRange(ReadTrackPointsFromStatement(db, statement, trackId, cancellationToken));
                }
            }

            return ((IReadOnlyList<BallPoint>)ball, (IReadOnlyList<TrackPoint>)points);
        });
    }

    // ------------------------------------------------------------------ internals

    /// <summary>Everything that can be refused without the database, before anything is written.</summary>
    private static void Validate(ApplyEventLocationsCommand command)
    {
        ArgumentNullException.ThrowIfNull(command.Items);
        var seen = new HashSet<Guid>();
        foreach (var item in command.Items)
        {
            if (item?.EventAsRead is null) throw Bad("Every item needs the event as read.");
            if (!seen.Add(item.EventAsRead.Id)) throw Bad("A command holds one item per event.");
            if ((item.Fill is null) == (item.UnknownReason is null)) throw Bad("An item is either a fill or an UNKNOWN reason.");
            if (item.UnknownReason is { } reason && !System.Enum.IsDefined(reason)) throw Bad("Unknown reason out of range.");
            if (item.Fill is not { } fill) continue;
            if (!System.Enum.IsDefined(fill.Method) || fill.TrackAsRead is null || fill.Frame < 0
                || !double.IsFinite(fill.Location.X) || !double.IsFinite(fill.Location.Y) || !double.IsFinite(fill.TrackPosition.X) || !double.IsFinite(fill.TrackPosition.Y)
                || !(fill.Confidence is >= 0 and <= 1))
            {
                throw Bad("A fill needs a known method, a track, a frame from 0 on, a finite position and a confidence between 0 and 1.");
            }
        }

        static StorageException Bad(string message) => new(StorageErrorCodes.InvalidValue, message);
    }

    /// <summary>Why the item must not be written, judged on the rows as they are now; null when it may.</summary>
    private static EventLocationSkipReason? Check(SqliteConnection c, SqliteTransaction t, ApplyEventLocationsCommand command, EventLocationItem item, Event? current)
    {
        if (current is null) return EventLocationSkipReason.EventNotFound;
        if (current.IsDeleted) return EventLocationSkipReason.EventDeleted;
        if (current.VideoId != command.VideoId) return EventLocationSkipReason.OtherVideo;
        if (current.LocationSource is { IsKnown: true, Value: Source.Human }) return EventLocationSkipReason.HumanLocation;

        var read = item.EventAsRead;
        if (current.Code != read.Code || current.Span != read.Span || current.TemplateId != read.TemplateId || current.TemplateVersion != read.TemplateVersion
            || current.TeamId != read.TeamId || current.PlayerId != read.PlayerId || current.Location != read.Location || current.LocationSource != read.LocationSource
            || current.LocationTrackId != read.LocationTrackId || current.LocationFrame != read.LocationFrame || current.LocationConfidence != read.LocationConfidence)
        {
            return EventLocationSkipReason.EventChanged;
        }

        var inferred = current.LocationSource is { IsKnown: true, Value: Source.Inferred };
        if (current.Location.IsKnown && !inferred) return EventLocationSkipReason.LocationOfUnknownSource;
        if (inferred && !command.Recompute) return EventLocationSkipReason.AlreadyInferred;

        var button = Sql.Query(c, t, "select * from code_button_versions where template_id = $p0 and template_version = $p1 and code = $p2",
            Sql.Id(current.TemplateId), current.TemplateVersion, current.Code).Select(ToButton).SingleOrDefault();
        if (button is null) return EventLocationSkipReason.ButtonNotFound;
        if (button.RequiresLocation && !item.RequestedByPerson) return EventLocationSkipReason.RequiresLocation;

        if (item.Fill is { } fill) return CheckFill(c, t, command.VideoId, current, fill);
        return inferred && !TrackStillAsRead(c, t, current, item.LocationTrackAsRead) ? EventLocationSkipReason.TrackChanged : null;
    }

    /// <summary>
    /// Before an UNKNOWN clears an Inferred location: the track it points at must be what the planner saw. A plan made while that track was unconfirmed must not clear the location
    /// after a person's identity is back (undo of a track edit). A deleted track counts as not there.
    /// </summary>
    private static bool TrackStillAsRead(SqliteConnection c, SqliteTransaction t, Event current, Track? asRead)
    {
        var now = current.LocationTrackId.TryGetValue(out var id) ? ReadTrack(c, t, id) : null;
        if (now is { IsDeleted: true }) now = null;
        if (asRead is { IsDeleted: true }) asRead = null;
        if (now is null || asRead is null) return now is null && asRead is null;
        return now.Id == asRead.Id && now.IdentitySource == asRead.IdentitySource && now.PlayerId == asRead.PlayerId && now.TeamId == asRead.TeamId && now.Role == asRead.Role;
    }

    private static EventLocationSkipReason? CheckFill(SqliteConnection c, SqliteTransaction t, VideoId videoId, Event current, EventLocationFill fill)
    {
        var asRead = fill.TrackAsRead;
        var track = ReadTrack(c, t, asRead.Id);
        if (track is null) return EventLocationSkipReason.TrackNotFound;
        if (track.IsDeleted) return EventLocationSkipReason.TrackDeleted;
        if (track.VideoId != videoId) return EventLocationSkipReason.TrackOtherVideo;
        if (track.IdentitySource != Source.Human || !track.PlayerId.IsKnown) return EventLocationSkipReason.TrackIdentityNotConfirmed;
        if (track.PlayerId != asRead.PlayerId || track.TeamId != asRead.TeamId || track.Role != asRead.Role) return EventLocationSkipReason.TrackChanged;

        var point = Sql.Query(c, t, "select * from track_points where track_id = $p0 and frame = $p1", Sql.Id(track.Id), fill.Frame).Select(ToTrackPoint).SingleOrDefault();
        if (point is null) return EventLocationSkipReason.NoTrackPoint;

        // The point's position decided who had the ball; the claim and the revision do not notice every way it can move.
        if (point.Pitch != Known.Of(fill.TrackPosition)) return EventLocationSkipReason.TrackPointChanged;

        static double? ConfidenceOf(Source source, Known<double> confidence) => source == Source.Human ? 1.0 : confidence.IsKnown ? confidence.Value : null;
        var confidence = ConfidenceOf(point.Source, point.Confidence);
        if (fill.Method == EventLocationMethod.Ball)
        {
            var ball = Sql.Query(c, t, "select * from ball_points where video_id = $p0 and frame = $p1", videoId.Hex, fill.Frame).Select(ToBallPoint).SingleOrDefault();
            if (ball is not { State: { IsKnown: true, Value: BallState.Visible } } || ball.Pitch != Known.Of(fill.Location)) return EventLocationSkipReason.BallChanged;
            confidence = confidence is { } p && ConfidenceOf(ball.Source, ball.Confidence) is { } b ? Math.Min(p, b) : null;
        }
        else
        {
            if (point.Pitch != Known.Of(fill.Location)) return EventLocationSkipReason.TrackPointChanged;
            if (current.PlayerId != track.PlayerId) return EventLocationSkipReason.PlayerMismatch;
        }

        return confidence == fill.Confidence ? null : EventLocationSkipReason.ConfidenceChanged;
    }

    /// <summary>True when the row already says exactly this; for UNKNOWN, the same reason and nothing left to clear.</summary>
    private static bool AlreadyThere(Event current, EventLocationItem item) =>
        item.Fill is { } fill
            ? current.Location == Known.Of(fill.Location) && current.LocationSource == Known.Of(Source.Inferred) && current.LocationTrackId == Known.Of(fill.TrackAsRead.Id)
              && current.LocationFrame == Known.Of(fill.Frame) && current.LocationConfidence == Known.Of(fill.Confidence)
            : current.Location.Reason == item.UnknownReason && !current.LocationSource.IsKnown && !current.LocationTrackId.IsKnown && !current.LocationFrame.IsKnown && !current.LocationConfidence.IsKnown;

    /// <summary>Writes the five location fields (value and reason columns) and nothing else.</summary>
    private static void WriteLocation(SqliteConnection c, SqliteTransaction t, string eventId, EventLocationItem item)
    {
        var fill = item.Fill;
        var location = fill is null ? Known.Unknown<PitchPoint>(item.UnknownReason!.Value) : Known.Of(fill.Location);
        var source = fill is null ? Known.Unknown<Source>(item.UnknownReason!.Value) : Known.Of(Source.Inferred);
        var track = fill is null ? Known.Unknown<Guid>(UnknownReason.NotApplicable) : Known.Of(fill.TrackAsRead.Id);
        var frame = fill is null ? Known.Unknown<long>(UnknownReason.NotApplicable) : Known.Of(fill.Frame);
        var confidence = fill is null ? Known.Unknown<double>(UnknownReason.NotApplicable) : Known.Of(fill.Confidence);
        Sql.Exec(c, t,
            "update events set loc_x = $p1, loc_y = $p2, loc_unk = $p3, location_source = $p4, location_source_unk = $p5, location_track_id = $p6, location_track_id_unk = $p7, "
            + "location_frame = $p8, location_frame_unk = $p9, location_confidence = $p10, location_confidence_unk = $p11 where id = $p0",
            eventId, Sql.Value(location, p => p.X), Sql.Value(location, p => p.Y), Sql.Unk(location), Sql.Value(source), Sql.Unk(source),
            Sql.Value(track), Sql.Unk(track), Sql.Value(frame), Sql.Unk(frame), Sql.Value(confidence), Sql.Unk(confidence));
    }
}
