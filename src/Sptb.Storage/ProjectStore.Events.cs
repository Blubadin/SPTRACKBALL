// Command idempotency and undo groups follow the idea of SportScout v2 src/SportScout.Storage/Ledger/CommandLedger.cs (read-only reference, F-01):
// a command id is applied once (a resend after an unknown outcome is a no-op), and every change writes an audit row in the same transaction.
using Microsoft.Data.Sqlite;
using Sptb.Domain;
using Sptb.Storage.Sqlite;

namespace Sptb.Storage;

/// <summary>What happened to a command.</summary>
public enum CommandOutcome
{
    /// <summary>The command changed the project.</summary>
    Applied = 1,

    /// <summary>A command with this id was already applied; nothing changed (safe resend after <see cref="StorageErrorCodes.OutcomeUnknown"/>).</summary>
    Duplicate = 2,
}

/// <summary>Common fields of every event command (domain-v1 §5).</summary>
/// <param name="CommandId">Unique id; a resend with the same id is a no-op.</param>
/// <param name="UndoGroupId">Commands with the same group are undone/redone together.</param>
/// <param name="Actor">Who.</param>
public abstract record EventCommand(Guid CommandId, Guid UndoGroupId, string Actor);

/// <summary>CreateEvent: <see cref="Event.CommandId"/> must equal <see cref="EventCommand.CommandId"/>.</summary>
/// <param name="CommandId">Command id.</param>
/// <param name="UndoGroupId">Undo group.</param>
/// <param name="Actor">Who.</param>
/// <param name="Event">The new event.</param>
public sealed record CreateEventCommand(Guid CommandId, Guid UndoGroupId, string Actor, Event Event) : EventCommand(CommandId, UndoGroupId, Actor);

/// <summary>EditEvent: team, player, outcome, location(s), descriptors, time, confidence. Identity fields (id, match, video, template, creation) are kept.</summary>
/// <param name="CommandId">Command id.</param>
/// <param name="UndoGroupId">Undo group.</param>
/// <param name="Actor">Who.</param>
/// <param name="Event">The event with the new values.</param>
public sealed record EditEventCommand(Guid CommandId, Guid UndoGroupId, string Actor, Event Event) : EventCommand(CommandId, UndoGroupId, Actor);

/// <summary>DeleteEvent (soft delete, domain-v1 §5).</summary>
/// <param name="CommandId">Command id.</param>
/// <param name="UndoGroupId">Undo group.</param>
/// <param name="Actor">Who.</param>
/// <param name="EventId">The event.</param>
public sealed record DeleteEventCommand(Guid CommandId, Guid UndoGroupId, string Actor, Guid EventId) : EventCommand(CommandId, UndoGroupId, Actor);

/// <summary>Result of <see cref="ProjectStore.Undo"/> / <see cref="ProjectStore.Redo"/>.</summary>
/// <param name="UndoGroupId">The group that was undone or redone.</param>
/// <param name="EventIds">Events it changed.</param>
public sealed record UndoResult(Guid UndoGroupId, IReadOnlyList<Guid> EventIds);

/// <summary>Event CRUD with command ids, audit rows and command-level undo/redo (domain-v1 §5).</summary>
public sealed partial class ProjectStore
{
    private const string EventsTable = "events";

    /// <summary>Creates an event. Validates domain-v1 rules (inferred location carries track/frame/confidence; LocationSource is Human or Inferred).</summary>
    public CommandOutcome CreateEvent(CreateEventCommand command)
    {
        ArgumentNullException.ThrowIfNull(command);
        Validate(command.Event);
        if (command.Event.CommandId != command.CommandId)
            throw new StorageException(StorageErrorCodes.InvalidValue, "Event.CommandId must be the id of the CreateEvent command.");
        return RunEventCommand(command, "CreateEvent", command.Event.Id, (c, t) =>
        {
            if (ReadEvent(c, t, command.Event.Id) is not null)
                throw new StorageException(StorageErrorCodes.InvalidValue, "An event with this id already exists (a new command id cannot recreate it).");
            var cols = EventCols(command.Event with { IsDeleted = false });
            RequireVideo(c, t, command.Event.VideoId);
            Upsert(c, t, EventsTable, ["id"], cols);
        });
    }

    /// <summary>Edits an event's editable fields.</summary>
    public CommandOutcome EditEvent(EditEventCommand command)
    {
        ArgumentNullException.ThrowIfNull(command);
        Validate(command.Event);
        return RunEventCommand(command, "EditEvent", command.Event.Id, (c, t) =>
        {
            var current = ReadEvent(c, t, command.Event.Id) ?? throw new StorageException(StorageErrorCodes.NotFound, "No event with that id.");
            if (current.IsDeleted) throw new StorageException(StorageErrorCodes.EventDeleted, "The event is deleted; undo the delete before editing it.");
            var updated = command.Event with
            {
                CommandId = current.CommandId,
                MatchId = current.MatchId,
                VideoId = current.VideoId,
                TemplateId = current.TemplateId,
                TemplateVersion = current.TemplateVersion,
                Code = current.Code,
                CreatedBy = current.CreatedBy,
                CreatedAt = current.CreatedAt,
                IsDeleted = false,
            };
            UpdateRow(c, t, EventsTable, ["id"], EventCols(updated));
        });
    }

    /// <summary>Soft-deletes an event.</summary>
    public CommandOutcome DeleteEvent(DeleteEventCommand command)
    {
        ArgumentNullException.ThrowIfNull(command);
        return RunEventCommand(command, "DeleteEvent", command.EventId, (c, t) =>
        {
            var current = ReadEvent(c, t, command.EventId) ?? throw new StorageException(StorageErrorCodes.NotFound, "No event with that id.");
            if (current.IsDeleted) throw new StorageException(StorageErrorCodes.EventDeleted, "The event is already deleted.");
            Sql.Exec(c, t, "update events set is_deleted = 1 where id = $p0", Sql.Id(command.EventId));
        });
    }

    /// <summary>One event (including a deleted one), or null.</summary>
    public Event? GetEvent(Guid id) => _db.Read((c, t) => ReadEvent(c, t, id));

    /// <summary>Events of a match in frame order; deleted ones only on request.</summary>
    public IReadOnlyList<Event> ListEvents(Guid matchId, bool includeDeleted = false) => _db.Read((c, t) =>
        Sql.Query(c, t, "select * from events where match_id = $p0 and (is_deleted = 0 or $p1 = 1) order by span_start, created_at, id", Sql.Id(matchId), includeDeleted ? 1L : 0L)
            .Select(ToEvent).ToList());

    /// <summary>Undoes the most recent undo group that is still done. Throws <see cref="StorageErrorCodes.NothingToUndo"/> when there is none.</summary>
    public UndoResult Undo(string actor)
    {
        RequireActor(actor);
        return _db.Write((c, t) =>
        {
            var group = Sql.Scalar(c, t, "select undo_group_id from audit_entries where undo_state = 'Done' order by seq desc limit 1") as string
                        ?? throw new StorageException(StorageErrorCodes.NothingToUndo, "There is nothing to undo.");
            var entries = Sql.Query(c, t, "select seq, entity_id, before_json from audit_entries where undo_group_id = $p0 and undo_state = 'Done' order by seq desc", group);
            foreach (var entry in entries) ApplyEventSnapshot(c, t, entry.Str("entity_id"), entry.StrOrNull("before_json"));
            var seq = Audit(c, t, actor, "Undo", Guid.NewGuid(), Guid.Parse(group), group, null, null);
            Sql.Exec(c, t, "update audit_entries set undo_state = 'Undone', undone_by_seq = $p1 where undo_group_id = $p0 and undo_state = 'Done'", group, seq);
            return new UndoResult(Guid.Parse(group), entries.Select(e => Guid.Parse(e.Str("entity_id"))).Distinct().ToList());
        });
    }

    /// <summary>Redoes the most recently undone group. Throws <see cref="StorageErrorCodes.NothingToUndo"/> when there is none.</summary>
    public UndoResult Redo(string actor)
    {
        RequireActor(actor);
        return _db.Write((c, t) =>
        {
            var group = Sql.Scalar(c, t, "select undo_group_id from audit_entries where undo_state = 'Undone' order by undone_by_seq desc, seq desc limit 1") as string
                        ?? throw new StorageException(StorageErrorCodes.NothingToUndo, "There is nothing to redo.");
            var entries = Sql.Query(c, t, "select seq, entity_id, after_json from audit_entries where undo_group_id = $p0 and undo_state = 'Undone' order by seq", group);
            foreach (var entry in entries) ApplyEventSnapshot(c, t, entry.Str("entity_id"), entry.StrOrNull("after_json"));
            Audit(c, t, actor, "Redo", Guid.NewGuid(), Guid.Parse(group), group, null, null);
            Sql.Exec(c, t, "update audit_entries set undo_state = 'Done', undone_by_seq = null where undo_group_id = $p0 and undo_state = 'Undone'", group);
            return new UndoResult(Guid.Parse(group), entries.Select(e => Guid.Parse(e.Str("entity_id"))).Distinct().ToList());
        });
    }

    // ------------------------------------------------------------------ internals

    private CommandOutcome RunEventCommand(EventCommand command, string name, Guid eventId, Action<SqliteConnection, SqliteTransaction> apply)
    {
        RequireActor(command.Actor);
        return _db.Write((c, t) =>
        {
            if (Sql.ScalarLong(c, t, "select count(*) from audit_entries where command_id = $p0", Sql.Id(command.CommandId)) > 0) return CommandOutcome.Duplicate;
            var id = Sql.Id(eventId);
            var before = Snapshot(c, t, EventsTable, "id", id);
            apply(c, t);
            var after = Snapshot(c, t, EventsTable, "id", id);
            // A new undoable command clears the redo stack.
            Sql.Exec(c, t, "update audit_entries set undo_state = 'Discarded' where undo_state = 'Undone'");
            Audit(c, t, command.Actor, name, command.CommandId, command.UndoGroupId, id, before, after, "Done");
            return CommandOutcome.Applied;
        });
    }

    /// <summary>Writes a snapshot back. A null snapshot (the event did not exist before its CreateEvent) is a soft delete: events are never removed.</summary>
    private static void ApplyEventSnapshot(SqliteConnection c, SqliteTransaction t, string eventId, string? snapshot)
    {
        if (snapshot is null)
        {
            Sql.Exec(c, t, "update events set is_deleted = 1 where id = $p0", eventId);
            return;
        }

        UpdateRow(c, t, EventsTable, ["id"], FromSnapshot(snapshot));
    }

    private static void RequireVideo(SqliteConnection c, SqliteTransaction t, VideoId id)
    {
        if (Sql.ScalarLong(c, t, "select count(*) from videos where video_id = $p0", id.Hex) == 0)
            throw new StorageException(StorageErrorCodes.VideoNotBound, "The event's video is not bound to the project (BindVideo with a verified video first).");
    }

    private static void Validate(Event e)
    {
        ArgumentNullException.ThrowIfNull(e);
        ArgumentException.ThrowIfNullOrWhiteSpace(e.Code);
        if (e.LocationSource.IsKnown && e.LocationSource.Value is not (Source.Human or Source.Inferred))
            throw new StorageException(StorageErrorCodes.InvalidValue, "LocationSource is Human, Inferred or UNKNOWN (domain-v1 §4).");
        if (e.LocationSource is { IsKnown: true, Value: Source.Inferred } && !(e.LocationTrackId.IsKnown && e.LocationFrame.IsKnown && e.LocationConfidence.IsKnown))
            throw new StorageException(StorageErrorCodes.InvalidValue, "A location filled from CV must carry LocationTrackId, LocationFrame and LocationConfidence (domain-v1 §4).");
        if (e.Confidence is { IsKnown: true, Value: < 0 or > 1 } || e.LocationConfidence is { IsKnown: true, Value: < 0 or > 1 })
            throw new StorageException(StorageErrorCodes.InvalidValue, "Confidence is between 0 and 1.");
    }

    private static Cols EventCols(Event e) => new()
    {
        ["id"] = Sql.Id(e.Id),
        ["command_id"] = Sql.Id(e.CommandId),
        ["match_id"] = Sql.Id(e.MatchId),
        ["video_id"] = e.VideoId.Hex,
        ["template_id"] = Sql.Id(e.TemplateId),
        ["template_version"] = e.TemplateVersion,
        ["code"] = e.Code,
        ["span_start"] = e.Span.Start,
        ["span_end"] = e.Span.End,
        ["team_id"] = Sql.Value(e.TeamId),
        ["team_id_unk"] = Sql.Unk(e.TeamId),
        ["player_id"] = Sql.Value(e.PlayerId),
        ["player_id_unk"] = Sql.Unk(e.PlayerId),
        ["loc_x"] = Sql.Value(e.Location, p => p.X),
        ["loc_y"] = Sql.Value(e.Location, p => p.Y),
        ["loc_unk"] = Sql.Unk(e.Location),
        ["end_loc_x"] = Sql.Value(e.EndLocation, p => p.X),
        ["end_loc_y"] = Sql.Value(e.EndLocation, p => p.Y),
        ["end_loc_unk"] = Sql.Unk(e.EndLocation),
        ["outcome"] = Sql.Value(e.Outcome),
        ["outcome_unk"] = Sql.Unk(e.Outcome),
        ["descriptors_json"] = Json(new SortedDictionary<string, string>(e.Descriptors.ToDictionary(), StringComparer.Ordinal)),
        ["time_quality"] = Sql.Value(e.TimeQuality),
        ["time_quality_unk"] = Sql.Unk(e.TimeQuality),
        ["location_source"] = Sql.Value(e.LocationSource),
        ["location_source_unk"] = Sql.Unk(e.LocationSource),
        ["location_track_id"] = Sql.Value(e.LocationTrackId),
        ["location_track_id_unk"] = Sql.Unk(e.LocationTrackId),
        ["location_frame"] = Sql.Value(e.LocationFrame),
        ["location_frame_unk"] = Sql.Unk(e.LocationFrame),
        ["location_confidence"] = Sql.Value(e.LocationConfidence),
        ["location_confidence_unk"] = Sql.Unk(e.LocationConfidence),
        ["source"] = e.Source.ToString(),
        ["confidence"] = Sql.Value(e.Confidence),
        ["confidence_unk"] = Sql.Unk(e.Confidence),
        ["created_by"] = e.CreatedBy,
        ["created_at"] = Sql.Time(e.CreatedAt),
        ["is_deleted"] = e.IsDeleted ? 1L : 0L,
    };

    private static Event? ReadEvent(SqliteConnection c, SqliteTransaction t, Guid id) =>
        Sql.Query(c, t, "select * from events where id = $p0", Sql.Id(id)).Select(ToEvent).SingleOrDefault();

    private static Event ToEvent(Row r) => new()
    {
        Id = r.Guid("id"),
        CommandId = r.Guid("command_id"),
        MatchId = r.Guid("match_id"),
        VideoId = VideoId.Parse(r.Str("video_id")),
        TemplateId = r.Guid("template_id"),
        TemplateVersion = (int)r.Long("template_version"),
        Code = r.Str("code"),
        Span = new FrameSpan(r.Long("span_start"), r.Long("span_end")),
        TeamId = r.Known("team_id", r.Guid),
        PlayerId = r.Known("player_id", r.Guid),
        Location = r.Known("loc_x", _ => new PitchPoint(r.Dbl("loc_x"), r.Dbl("loc_y")), "loc_unk"),
        EndLocation = r.Known("end_loc_x", _ => new PitchPoint(r.Dbl("end_loc_x"), r.Dbl("end_loc_y")), "end_loc_unk"),
        Outcome = r.Known("outcome", r.Str),
        Descriptors = System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, string>>(r.Str("descriptors_json")) ?? [],
        TimeQuality = r.Known("time_quality", r.Enum<TimeQuality>),
        LocationSource = r.Known("location_source", r.Enum<Source>),
        LocationTrackId = r.Known("location_track_id", r.Guid),
        LocationFrame = r.Known("location_frame", r.Long),
        LocationConfidence = r.Known("location_confidence", r.Dbl),
        Source = r.Enum<Source>("source"),
        Confidence = r.Known("confidence", r.Dbl),
        CreatedBy = r.Str("created_by"),
        CreatedAt = r.Time("created_at"),
        IsDeleted = r.Bool("is_deleted"),
    };
}
