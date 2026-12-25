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

/// <summary>EditEvent: code, template, team, player, outcome, location(s), descriptors, time, confidence. Identity fields (id, match, video, creation) are kept.</summary>
/// <param name="CommandId">Command id.</param>
/// <param name="UndoGroupId">Undo group.</param>
/// <param name="Actor">Who.</param>
/// <param name="Event">The event with the new values.</param>
public sealed record EditEventCommand(Guid CommandId, Guid UndoGroupId, string Actor, Event Event) : EventCommand(CommandId, UndoGroupId, Actor);

/// <summary>View-only query filter for <see cref="ProjectStore.ListEvents(Guid, EventQueryFilter, bool)"/> (T10).</summary>
public sealed record EventQueryFilter
{
    /// <summary>Optional bound video filter.</summary>
    public VideoId? VideoId { get; init; }

    /// <summary>Optional exact event code filter.</summary>
    public string? Code { get; init; }

    /// <summary>Optional team id filter.</summary>
    public Guid? TeamId { get; init; }

    /// <summary>When true, matches only events with unknown team.</summary>
    public bool UnassignedTeamOnly { get; init; }

    /// <summary>Optional player id filter.</summary>
    public Guid? PlayerId { get; init; }

    /// <summary>Optional exact outcome filter.</summary>
    public string? Outcome { get; init; }

    /// <summary>When true, matches only events with unknown outcome.</summary>
    public bool UnknownOutcomeOnly { get; init; }

    /// <summary>Optional period index filter (matched against the match's <see cref="Period"/> video and frame span).</summary>
    public int? PeriodIndex { get; init; }

    /// <summary>When true, matches only events missing required location (✔) and/or button outcomes.</summary>
    public bool MissingOnly { get; init; }
}

/// <summary>DeleteEvent (soft delete, domain-v1 §5).</summary>
/// <param name="CommandId">Command id.</param>
/// <param name="UndoGroupId">Undo group.</param>
/// <param name="Actor">Who.</param>
/// <param name="EventId">The event.</param>
public sealed record DeleteEventCommand(Guid CommandId, Guid UndoGroupId, string Actor, Guid EventId) : EventCommand(CommandId, UndoGroupId, Actor);

/// <summary>Result of <see cref="ProjectStore.Undo"/> / <see cref="ProjectStore.Redo"/>.</summary>
/// <param name="Outcome">Applied, or Duplicate when this command id was already applied (nothing changed).</param>
/// <param name="UndoGroupId">The group that was undone or redone.</param>
/// <param name="EventIds">Events it changed.</param>
public sealed record UndoResult(CommandOutcome Outcome, Guid UndoGroupId, IReadOnlyList<Guid> EventIds);

/// <summary>Event CRUD with command ids, audit rows and command-level undo/redo (domain-v1 §5).</summary>
public sealed partial class ProjectStore
{
    private const string EventsTable = "events";

    /// <summary>Key in <see cref="Exception.Data"/> of an <see cref="StorageErrorCodes.UndoConflict"/> caused by a track or track point that is gone (T19b).</summary>
    public const string UndoTrackGone = "TrackGone";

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
                TemplateId = command.Event.TemplateId == Guid.Empty ? current.TemplateId : command.Event.TemplateId,
                TemplateVersion = command.Event.TemplateVersion <= 0 ? current.TemplateVersion : command.Event.TemplateVersion,
                Code = command.Event.Code,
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

    /// <summary>View-only filtered query for events of a match in frame order; never mutates data (T10).</summary>
    public IReadOnlyList<Event> ListEvents(Guid matchId, EventQueryFilter filter, bool includeDeleted = false)
    {
        ArgumentNullException.ThrowIfNull(filter);
        return _db.Read((c, t) =>
        {
            var sql = new System.Text.StringBuilder("select * from events where match_id = $p0");
            var args = new List<object?> { Sql.Id(matchId) };
            void AddParam(string clause, object? val)
            {
                sql.Append(" and ").Append(clause.Replace("$p", "$p" + args.Count, StringComparison.Ordinal));
                args.Add(val);
            }

            if (!includeDeleted) sql.Append(" and is_deleted = 0");
            if (filter.VideoId is { } vid) AddParam("video_id = $p", vid.Hex);
            if (!string.IsNullOrEmpty(filter.Code)) AddParam("code = $p", filter.Code);
            if (filter.UnassignedTeamOnly) sql.Append(" and team_id is null");
            else if (filter.TeamId is { } tid) AddParam("team_id = $p", Sql.Id(tid));
            if (filter.PlayerId is { } pid) AddParam("player_id = $p", Sql.Id(pid));
            if (filter.UnknownOutcomeOnly) sql.Append(" and outcome is null");
            else if (!string.IsNullOrEmpty(filter.Outcome)) AddParam("outcome = $p", filter.Outcome);

            Period? period = null;
            if (filter.PeriodIndex is { } pidx)
            {
                period = Sql.Query(c, t, "select * from periods where match_id = $p0 and idx = $p1", Sql.Id(matchId), pidx)
                    .Select(r => new Period
                    {
                        MatchId = r.Guid("match_id"),
                        Index = (int)r.Long("idx"),
                        VideoId = VideoId.Parse(r.Str("video_id")),
                        Span = new KnownFrameSpan(r.Known("span_start", r.Long), r.Known("span_end", r.Long)),
                    }).SingleOrDefault();
                if (period is null) return [];
                AddParam("video_id = $p", period.VideoId.Hex);
                if (period.Span.Start.IsKnown) AddParam("span_end >= $p", period.Span.Start.Value);
                if (period.Span.End.IsKnown) AddParam("span_start <= $p", period.Span.End.Value);
            }

            sql.Append(" order by span_start, created_at, id");
            var rows = Sql.Query(c, t, sql.ToString(), [.. args]).Select(ToEvent).ToList();
            if (!filter.MissingOnly) return (IReadOnlyList<Event>)rows;

            var buttons = new Dictionary<(Guid TemplateId, int Version, string Code), CodeButton?>();
            var missing = new List<Event>(rows.Count);
            foreach (var ev in rows)
            {
                var key = (ev.TemplateId, ev.TemplateVersion, ev.Code);
                if (!buttons.TryGetValue(key, out var btn))
                {
                    btn = Sql.Query(c, t,
                        "select * from code_button_versions where template_id = $p0 and template_version = $p1 and code = $p2",
                        Sql.Id(ev.TemplateId), ev.TemplateVersion, ev.Code).Select(ToButton).SingleOrDefault();
                    buttons[key] = btn;
                }

                if (IsEventMissingData(ev, btn))
                {
                    missing.Add(ev);
                }
            }

            return missing;
        });
    }

    /// <summary>Returns true when an event lacks required location (✔) and/or button outcomes.</summary>
    public static bool IsEventMissingData(Event ev, CodeButton? button)
    {
        ArgumentNullException.ThrowIfNull(ev);
        if (button is null) return false;
        var missingLocation = button.RequiresLocation && !ev.Location.IsKnown;
        var missingOutcome = button.Outcomes.Count > 0 && !ev.Outcome.IsKnown;
        return missingLocation || missingOutcome;
    }

    /// <summary>
    /// Undoes the most recent undo group that is still done. Idempotent by <paramref name="commandId"/>: a resend after
    /// <see cref="StorageErrorCodes.OutcomeUnknown"/> returns <see cref="CommandOutcome.Duplicate"/> and never undoes a second group.
    /// Each event must still look exactly like the audit entry's "after" state; otherwise <see cref="StorageErrorCodes.UndoConflict"/> and nothing changes.
    /// Throws <see cref="StorageErrorCodes.NothingToUndo"/> when there is nothing to undo.
    /// </summary>
    public UndoResult Undo(Guid commandId, string actor) => UndoRedo(commandId, actor, undo: true);

    /// <summary>
    /// Redoes the most recently undone group. Same rules as <see cref="Undo"/>: idempotent by <paramref name="commandId"/>, and each event must still look
    /// exactly like it did right after the undo (otherwise <see cref="StorageErrorCodes.UndoConflict"/>).
    /// </summary>
    public UndoResult Redo(Guid commandId, string actor) => UndoRedo(commandId, actor, undo: false);

    private UndoResult UndoRedo(Guid commandId, string actor, bool undo)
    {
        RequireActor(actor);
        var name = undo ? "Undo" : "Redo";
        return _db.Write((c, t) =>
        {
            var previous = Sql.Query(c, t, "select command, undo_group_id from audit_entries where command_id = $p0", Sql.Id(commandId));
            if (previous.Count > 0)
            {
                if (previous[0].Str("command") != name)
                    throw new StorageException(StorageErrorCodes.InvalidValue, $"Command id {Sql.Id(commandId)} was already used by {previous[0].Str("command")}.");
                return new UndoResult(CommandOutcome.Duplicate, previous[0].Guid("undo_group_id"), []);
            }

            var group = (undo
                            ? Sql.Scalar(c, t, "select undo_group_id from audit_entries where undo_state = 'Done' and entity_kind <> 'Track' order by seq desc limit 1")
                            : Sql.Scalar(c, t, "select undo_group_id from audit_entries where undo_state = 'Undone' and entity_kind <> 'Track' order by undone_by_seq desc, seq desc limit 1")) as string
                        ?? throw new StorageException(StorageErrorCodes.NothingToUndo, undo ? "There is nothing to undo." : "There is nothing to redo.");
            var entries = Sql.Query(c, t,
                undo
                    ? "select seq, entity_id, entity_kind, before_json, after_json from audit_entries where undo_group_id = $p0 and undo_state = 'Done' and entity_kind <> 'Track' order by seq desc"
                    : "select seq, entity_id, entity_kind, before_json, after_json from audit_entries where undo_group_id = $p0 and undo_state = 'Undone' and entity_kind <> 'Track' order by seq",
                group);
            foreach (var entry in entries)
            {
                var eventId = entry.Str("entity_id");
                var before = entry.StrOrNull("before_json");
                var after = entry.StrOrNull("after_json");
                var kind = entry.Str("entity_kind");
                if (kind == AuditKindPlaylist)
                {
                    UndoRedoPlaylistStep(c, t, eventId, before, after, undo, name);
                    continue;
                }

                if (kind != AuditKindEvent)
                    throw new StorageException(StorageErrorCodes.Corrupt, $"{name} refused: audit entry {entry.Long("seq")} has an unknown entity kind. Nothing was changed.");

                // The state this step expects to find. After undoing a CreateEvent the row is the created row, soft-deleted.
                var expected = undo ? after : before ?? DeletedVersionOf(after);
                var current = Snapshot(c, t, EventsTable, "id", eventId);
                var target = undo ? before : after;
                if (!SameRow(current, expected))
                {
                    // A track that was deleted after the command cleared the location: say what to undo first.
                    if (TrackGone(c, t, expected)) throw TrackGoneConflict(name, eventId);
                    throw new StorageException(StorageErrorCodes.UndoConflict,
                        $"{name} refused: event {eventId} was changed after this command (for example by a CV import), so restoring it would overwrite the later change. Nothing was changed.");
                }

                if (WritesLocation(current, target) && TrackGone(c, t, target)) throw TrackGoneConflict(name, eventId);
                ApplyEventSnapshot(c, t, eventId, target);
            }

            var seq = Audit(c, t, actor, name, commandId, Guid.Parse(group), group, null, null);
            if (undo) Sql.Exec(c, t, "update audit_entries set undo_state = 'Undone', undone_by_seq = $p1 where undo_group_id = $p0 and undo_state = 'Done' and entity_kind <> 'Track'", group, seq);
            else Sql.Exec(c, t, "update audit_entries set undo_state = 'Done', undone_by_seq = null where undo_group_id = $p0 and undo_state = 'Undone' and entity_kind <> 'Track'", group);
            // EventIds also lists playlist ids when the group touched a playlist (the ids are unique GUIDs across kinds).
            return new UndoResult(CommandOutcome.Applied, Guid.Parse(group), entries.Select(e => Guid.Parse(e.Str("entity_id"))).Distinct().ToList());
        });
    }

    private static readonly string[] LocationColumns = ["loc_x", "loc_y", "location_source", "location_track_id", "location_frame", "location_confidence"];

    /// <summary>True when writing <paramref name="target"/> over <paramref name="current"/> changes where the location comes from.</summary>
    private static bool WritesLocation(string? current, string? target)
    {
        if (current is null || target is null) return false;
        var now = FromSnapshot(current);
        var then = FromSnapshot(target);
        return LocationColumns.Any(column => !Equals(now[column], then[column]));
    }

    /// <summary>True when <paramref name="snapshot"/> holds an Inferred location whose track is missing or deleted, or has no point in that frame.</summary>
    private static bool TrackGone(SqliteConnection c, SqliteTransaction t, string? snapshot)
    {
        if (snapshot is null) return false;
        var cols = FromSnapshot(snapshot);
        if (cols["location_source"] as string != nameof(Source.Inferred)) return false;
        return Sql.ScalarLong(c, t,
            "select count(*) from tracks k join track_points p on p.track_id = k.id where k.id = $p0 and k.is_deleted = 0 and p.frame = $p1",
            cols["location_track_id"], cols["location_frame"]) == 0;
    }

    private static StorageException TrackGoneConflict(string name, string eventId)
    {
        var error = new StorageException(StorageErrorCodes.UndoConflict,
            $"{name} refused: the location of event {eventId} points at a track that was deleted, merged or split since. Undo that track edit first. Nothing was changed.");
        error.Data[UndoTrackGone] = UndoTrackGone;
        return error;
    }

    private static string? DeletedVersionOf(string? snapshot)
    {
        if (snapshot is null) return null;
        var cols = FromSnapshot(snapshot);
        cols["is_deleted"] = 1L;
        return Json(new SortedDictionary<string, object?>(cols, StringComparer.Ordinal));
    }

    /// <summary>Column-by-column equality of two snapshots (numbers compared by value, so 90 and 90.0 are equal).</summary>
    private static bool SameRow(string? current, string? expected)
    {
        if (current is null || expected is null) return current is null && expected is null;
        var a = FromSnapshot(current);
        var b = FromSnapshot(expected);
        if (a.Count != b.Count) return false;
        foreach (var (key, value) in a)
        {
            if (!b.TryGetValue(key, out var other)) return false;
            var same = (value, other) switch
            {
                (null, null) => true,
                (long x, long y) => x == y,
                (long or double, long or double) => Convert.ToDouble(value, System.Globalization.CultureInfo.InvariantCulture) == Convert.ToDouble(other, System.Globalization.CultureInfo.InvariantCulture),
                _ => Equals(value, other),
            };
            if (!same) return false;
        }

        return true;
    }

    /// <summary>
    /// Called by the CV import once the old tracks are gone, after it discarded the history of track edits (domain-v1 §6.4). Undo history ends for every event in
    /// <paramref name="changed"/> (those the import itself cleared) and for every event whose history holds a location from CV on a track point that no longer exists
    /// (for example cleared by an earlier delete of the track): nobody can restore that track, so the step could only be refused, with every step below it stuck behind it.
    /// A group is discarded whole, and with it the other groups of every event in it, so that no older step expects a row that a discarded one would have led to.
    /// </summary>
    private static void DiscardUndoHistory(SqliteConnection c, SqliteTransaction t, IEnumerable<string> changed)
    {
        static string Gone(string json) =>
            $"(json_extract({json}, '$.location_source') = 'Inferred' and not exists (select 1 from tracks k join track_points p on p.track_id = k.id "
            + $"where k.id = json_extract({json}, '$.location_track_id') and k.is_deleted = 0 and p.frame = json_extract({json}, '$.location_frame')))";

        var events = new HashSet<string>(changed, StringComparer.Ordinal);
        foreach (var row in Sql.Query(c, t,
                     "select distinct entity_id from audit_entries where undo_state in ('Done', 'Undone') and entity_kind = 'Event' and (" + Gone("before_json") + " or " + Gone("after_json") + ")"))
        {
            events.Add(row.Str("entity_id"));
        }

        if (events.Count == 0) return;

        var groupsOfEvent = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        var eventsOfGroup = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        foreach (var row in Sql.Query(c, t, "select distinct undo_group_id, entity_id from audit_entries where undo_state in ('Done', 'Undone') and entity_kind = 'Event'"))
        {
            var (group, id) = (row.Str("undo_group_id"), row.Str("entity_id"));
            if (!groupsOfEvent.TryGetValue(id, out var groups)) groupsOfEvent[id] = groups = [];
            groups.Add(group);
            if (!eventsOfGroup.TryGetValue(group, out var members)) eventsOfGroup[group] = members = [];
            members.Add(id);
        }

        var discarded = new HashSet<string>(StringComparer.Ordinal);
        var queue = new Queue<string>(events);
        while (queue.TryDequeue(out var id))
        {
            foreach (var group in groupsOfEvent.GetValueOrDefault(id) ?? [])
            {
                if (!discarded.Add(group)) continue;
                foreach (var other in eventsOfGroup[group])
                {
                    if (events.Add(other)) queue.Enqueue(other);
                }
            }
        }

        Sql.Exec(c, t,
            "update audit_entries set undo_state = 'Discarded' where undo_state in ('Done', 'Undone') and entity_kind <> 'Track' and undo_group_id in (select value from json_each($p0))",
            System.Text.Json.JsonSerializer.Serialize(discarded));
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
            Sql.Exec(c, t, "update audit_entries set undo_state = 'Discarded' where undo_state = 'Undone' and entity_kind <> 'Track'");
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
