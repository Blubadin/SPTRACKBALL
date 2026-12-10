using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Data.Sqlite;
using Sptb.Domain;
using Sptb.Storage.Sqlite;

namespace Sptb.Storage;

/// <summary>
/// Human edits of tracks (T18b, domain-v1.7): merge, split, delete, identity, review flag, identity proposals and the CV colour-group mapping, each with a command id, an audit row
/// that holds the rows before and after, and an undo/redo history of its own (audit rows of kind <c>Track</c>), separate from the history of tagging.
/// Every command runs in ONE transaction: it is done whole or not at all, and a refusal changes nothing. A person's edit pins the tracks it touches (domain-v1 §6.2) so that a later CV import keeps it.
/// </summary>
public sealed partial class ProjectStore
{
    /// <summary>audit_entries.entity_kind of an entry about a track edit (schema v6).</summary>
    internal const string AuditKindTrack = "Track";

    /// <summary>The tables a track edit can change and their key columns.</summary>
    private static readonly Dictionary<string, string[]> EditTables = new(StringComparer.Ordinal)
    {
        ["tracks"] = ["id"],
        ["cv_runs"] = ["id"],
        ["events"] = ["id"],
        ["relocation_queue"] = ["event_id"],
        ["track_identity_proposals"] = ["pinned_track_id", "new_track_id"],
    };

    // ------------------------------------------------------------------ public commands

    /// <summary>
    /// Merges two tracks: the points of <see cref="MergeTracksCommand.AbsorbTrackId"/> move to <see cref="MergeTracksCommand.KeepTrackId"/>, the absorbed track is deleted (soft) and both are pinned.
    /// Refused (<see cref="StorageErrorCodes.TrackOverlap"/>) when the tracks both have a point in one frame: a merge never chooses one point over another. Refused
    /// (<see cref="StorageErrorCodes.TrackIdentityConflict"/>) when role, team or player that people set on the two tracks differ. What a person set wins over what the CV said. Inferred event locations that
    /// pointed at the absorbed track point at the kept track.
    /// </summary>
    /// <param name="command">The command.</param>
    /// <returns>What changed.</returns>
    public TrackEditResult MergeTracks(MergeTracksCommand command)
    {
        ArgumentNullException.ThrowIfNull(command);
        return RunTrackEdit(command, "MergeTracks", command.KeepTrackId.ToString("D"), s =>
        {
            if (command.KeepTrackId == command.AbsorbTrackId) throw new StorageException(StorageErrorCodes.TrackMergeSame, "A track cannot be merged with itself.");
            var keep = NeedTrack(s.C, s.T, command.KeepTrackId);
            var absorb = NeedTrack(s.C, s.T, command.AbsorbTrackId);
            if (keep.IsDeleted || absorb.IsDeleted) throw new StorageException(StorageErrorCodes.TrackDeleted, "A deleted track cannot be merged (undo the delete first).");
            if (keep.VideoId != absorb.VideoId) throw new StorageException(StorageErrorCodes.TrackVideoMismatch, "The tracks belong to different videos.");
            if (FindOverlap(s.C, s.T, keep.Id, absorb.Id) is { } overlap)
            {
                throw new StorageException(StorageErrorCodes.TrackOverlap,
                    string.Create(CultureInfo.InvariantCulture, $"The tracks both have points in frames {overlap.Start} to {overlap.End}; a merge never chooses one point over another."));
            }

            var identity = MergeIdentity(keep, absorb);
            var keepId = Sql.Id(keep.Id);
            var absorbId = Sql.Id(absorb.Id);
            s.TouchTrack(keepId);
            s.TouchTrack(absorbId);
            s.Positions = true;

            // Proposals that involve the absorbed track are void (its points are gone); the pinned track they belonged to is flagged so that a person looks again (never guessed).
            foreach (var row in Sql.Query(s.C, s.T, "select pinned_track_id, new_track_id from track_identity_proposals where pinned_track_id = $p0 or new_track_id = $p0", absorbId))
            {
                var pinned = row.Str("pinned_track_id");
                var created = row.Str("new_track_id");
                s.Touch("track_identity_proposals", pinned + "|" + created);
                Sql.Exec(s.C, s.T, "delete from track_identity_proposals where pinned_track_id = $p0 and new_track_id = $p1", pinned, created);
                var flagged = pinned == absorbId ? keepId : pinned;
                s.TouchTrack(flagged);
                Sql.Exec(s.C, s.T, "update tracks set needs_review = 1 where id = $p0 and is_deleted = 0", flagged);
            }

            foreach (var row in Sql.Query(s.C, s.T, "select id from events where location_track_id = $p0", absorbId))
            {
                s.Touch("events", row.Str("id"));
                Sql.Exec(s.C, s.T, "update events set location_track_id = $p1 where id = $p0", row.Str("id"), keepId);
            }

            s.MovePoints(absorbId, keepId, null);
            Sql.Exec(s.C, s.T,
                "update tracks set is_pinned = 1, needs_review = case when needs_review = 1 or $p1 = 1 then 1 else 0 end, role = $p2, role_unk = $p3, team_id = $p4, team_id_unk = $p5, player_id = $p6, player_id_unk = $p7, identity_source = $p8 where id = $p0",
                keepId, absorb.NeedsReview ? 1L : 0L, Sql.Value(identity.Role), Sql.Unk(identity.Role), Sql.Value(identity.Team), Sql.Unk(identity.Team), Sql.Value(identity.Player), Sql.Unk(identity.Player), identity.Source.ToString());
            Sql.Exec(s.C, s.T, "update tracks set is_deleted = 1, is_pinned = 1 where id = $p0", absorbId);
        });
    }

    /// <summary>
    /// Splits a track: the points from <see cref="SplitTrackCommand.AtFrame"/> on move into a new track (<c>Source=Human</c>, no CV run, role / team / player <c>Unknown(NotTagged)</c>; the points keep their own source).
    /// Both tracks are pinned. Refused (<see cref="StorageErrorCodes.TrackSplitRange"/>) when a side would have no point. Inferred event locations taken from a moved point follow it to the new track.
    /// </summary>
    /// <param name="command">The command.</param>
    /// <returns>What changed.</returns>
    public TrackEditResult SplitTrack(SplitTrackCommand command)
    {
        ArgumentNullException.ThrowIfNull(command);
        return RunTrackEdit(command, "SplitTrack", command.TrackId.ToString("D"), s =>
        {
            var track = NeedTrack(s.C, s.T, command.TrackId);
            if (track.IsDeleted) throw new StorageException(StorageErrorCodes.TrackDeleted, "A deleted track cannot be split (undo the delete first).");
            if (ReadTrack(s.C, s.T, command.NewTrackId) is not null) throw new StorageException(StorageErrorCodes.TrackNewIdInUse, "A track with the id of the new track already exists.");
            var id = Sql.Id(track.Id);
            var span = Sql.Query(s.C, s.T, "select min(frame) as lo, max(frame) as hi from track_points where track_id = $p0", id).Single();
            if (span["lo"] is null || command.AtFrame <= span.Long("lo") || command.AtFrame > span.Long("hi"))
                throw new StorageException(StorageErrorCodes.TrackSplitRange, "A split needs at least one point before the frame and one from the frame on.");

            var newId = Sql.Id(command.NewTrackId);
            s.TouchTrack(id);
            s.TouchTrack(newId); // did not exist before
            s.Positions = true;
            Sql.Exec(s.C, s.T,
                "insert into tracks(id, video_id, cv_run_id, cv_track_id, is_pinned, needs_review, role, role_unk, team_id, team_id_unk, team_confidence, team_confidence_unk, kit_l, kit_a, kit_b, kit_unk, "
                + "player_id, player_id_unk, identity_source, source, confidence, confidence_unk, is_deleted, cv_team_label) "
                + "values ($p0, $p1, null, null, 1, 0, null, 'NotTagged', null, 'NotTagged', null, 'NotApplicable', null, null, null, 'MissingData', null, 'NotTagged', 'Human', 'Human', null, 'NotApplicable', 0, null)",
                newId, track.VideoId.Hex);
            foreach (var row in Sql.Query(s.C, s.T, "select id from events where location_track_id = $p0 and location_frame >= $p1", id, command.AtFrame))
            {
                s.Touch("events", row.Str("id"));
                Sql.Exec(s.C, s.T, "update events set location_track_id = $p1 where id = $p0", row.Str("id"), newId);
            }

            s.MovePoints(id, newId, command.AtFrame);
            Sql.Exec(s.C, s.T, "update tracks set is_pinned = 1 where id = $p0", id);
        });
    }

    /// <summary>
    /// Deletes a track (soft: its rows stay, so undo works) and pins it so that a later CV import cannot bring it back silently (a new track that matches it is only a proposal for a person to decide).
    /// It leaves the track list, the frame windows, the mini map and statistics. Inferred event locations taken from it become <c>Unknown(MissingData)</c> and are queued for T19.
    /// </summary>
    /// <param name="command">The command.</param>
    /// <returns>What changed.</returns>
    public TrackEditResult DeleteTrack(DeleteTrackCommand command)
    {
        ArgumentNullException.ThrowIfNull(command);
        return RunTrackEdit(command, "DeleteTrack", command.TrackId.ToString("D"), s =>
        {
            var track = NeedTrack(s.C, s.T, command.TrackId);
            if (track.IsDeleted) throw new StorageException(StorageErrorCodes.TrackDeleted, "The track is already deleted.");
            var id = Sql.Id(track.Id);
            s.TouchTrack(id);
            s.Positions = true;
            foreach (var row in Sql.Query(s.C, s.T, "select id from events where location_source = 'Inferred' and location_track_id = $p0", id))
            {
                var eventId = row.Str("id");
                s.Touch("events", eventId);
                s.Touch("relocation_queue", eventId);
                InvalidateEventLocation(s.C, s.T, eventId);
                Sql.Exec(s.C, s.T, "insert into relocation_queue(event_id, reason, queued_at) values ($p0, $p1, $p2) on conflict(event_id) do nothing", eventId, "track " + id + " deleted by a person", Sql.Time(Now));
            }

            Sql.Exec(s.C, s.T, "update tracks set is_deleted = 1, is_pinned = 1 where id = $p0", id);
        });
    }

    /// <summary>
    /// A person sets role / team / player of a track. The identity becomes <c>Source=Human</c> and the track is pinned. A known player must belong to the known team (a player is never guessed from a team, or the other way round).
    /// This is <see cref="SetTrackIdentity"/> with a command id, an audit entry with the rows before and after, and undo/redo.
    /// </summary>
    /// <param name="command">The command.</param>
    /// <returns>What changed.</returns>
    public TrackEditResult EditTrackIdentity(EditTrackIdentityCommand command)
    {
        ArgumentNullException.ThrowIfNull(command);
        return RunTrackEdit(command, "EditTrackIdentity", command.TrackId.ToString("D"), s =>
        {
            var track = NeedTrack(s.C, s.T, command.TrackId);
            if (track.IsDeleted) throw new StorageException(StorageErrorCodes.TrackDeleted, "A deleted track cannot be edited (undo the delete first).");
            if (command.PlayerId.TryGetValue(out var playerId))
            {
                if (!command.TeamId.TryGetValue(out var teamId)) throw new StorageException(StorageErrorCodes.TrackPlayerNeedsTeam, "A player can only be set when the team is known.");
                var playerTeam = Sql.Scalar(s.C, s.T, "select team_id from players where id = $p0", Sql.Id(playerId)) as string;
                if (playerTeam is null || !string.Equals(playerTeam, Sql.Id(teamId), StringComparison.Ordinal))
                    throw new StorageException(StorageErrorCodes.TrackPlayerTeamMismatch, "The player does not exist or belongs to another team than the track's team.");
            }

            var id = Sql.Id(track.Id);
            s.TouchTrack(id);
            Sql.Exec(s.C, s.T,
                "update tracks set role = $p1, role_unk = $p2, team_id = $p3, team_id_unk = $p4, player_id = $p5, player_id_unk = $p6, identity_source = 'Human', is_pinned = 1 where id = $p0",
                id, Sql.Value(command.Role), Sql.Unk(command.Role), Sql.Value(command.TeamId), Sql.Unk(command.TeamId), Sql.Value(command.PlayerId), Sql.Unk(command.PlayerId));
        });
    }

    /// <summary>
    /// A person accepts or rejects the proposal to move the identity of a pinned track to a track of a newer run (domain-v1 §6.3). Accepting moves a person's identity and the pin to the new track, hides the old track
    /// (when the old track was deleted, the new one is deleted too) and closes the proposal; rejecting only closes it.
    /// </summary>
    /// <param name="command">The command.</param>
    /// <returns>What changed.</returns>
    public TrackEditResult ResolveIdentityProposal(ResolveIdentityProposalCommand command)
    {
        ArgumentNullException.ThrowIfNull(command);
        return RunTrackEdit(command, "ResolveIdentityProposal", command.PinnedTrackId.ToString("D"), s =>
        {
            var pinnedId = Sql.Id(command.PinnedTrackId);
            var newId = Sql.Id(command.NewTrackId);
            if (Sql.Query(s.C, s.T, "select 1 as x from track_identity_proposals where pinned_track_id = $p0 and new_track_id = $p1 and status = 'Proposed'", pinnedId, newId).Count == 0)
                throw new StorageException(StorageErrorCodes.ProposalNotFound, "There is no open proposal for these two tracks.");
            var pinned = NeedTrack(s.C, s.T, command.PinnedTrackId);
            var created = NeedTrack(s.C, s.T, command.NewTrackId);
            var key = pinnedId + "|" + newId;
            if (!command.Accept)
            {
                s.Touch("track_identity_proposals", key);
                Sql.Exec(s.C, s.T, "update track_identity_proposals set status = 'Rejected' where pinned_track_id = $p0 and new_track_id = $p1", pinnedId, newId);
                return;
            }

            if (created.IsDeleted) throw new StorageException(StorageErrorCodes.TrackDeleted, "The new track was deleted; the proposal cannot be accepted.");
            // The old track stays as it is (hidden) after an accept; a person's boxes in frames the new track covers would be hidden with it and the new track would show the CV's boxes instead: refuse, change nothing.
            if (Sql.ScalarLong(s.C, s.T, "select count(*) from track_points h join track_points n on n.frame = h.frame and n.track_id = $p1 where h.track_id = $p0 and h.source = 'Human'", pinnedId, newId) > 0)
                throw new StorageException(StorageErrorCodes.ProposalHumanPoints, "The old track holds boxes a person drew in frames the new track also covers; accepting would hide them.");
            s.TouchTrack(pinnedId);
            s.TouchTrack(newId);
            s.Touch("track_identity_proposals", key);
            s.Positions = true;
            if (pinned.IdentitySource == Source.Human)
            {
                Sql.Exec(s.C, s.T, "update tracks set role = $p1, role_unk = $p2, team_id = $p3, team_id_unk = $p4, player_id = $p5, player_id_unk = $p6, identity_source = 'Human' where id = $p0",
                    newId, Sql.Value(pinned.Role), Sql.Unk(pinned.Role), Sql.Value(pinned.TeamId), Sql.Unk(pinned.TeamId), Sql.Value(pinned.PlayerId), Sql.Unk(pinned.PlayerId));
            }

            Sql.Exec(s.C, s.T, "update tracks set is_pinned = 1, needs_review = 0, is_deleted = $p1 where id = $p0", newId, pinned.IsDeleted ? 1L : 0L);
            // The old track holds a person's boxes: it stays pinned (never removed by an import). A track of CV points only is released, so the next import replaces it.
            var keepPin = Sql.ScalarLong(s.C, s.T, "select count(*) from track_points where track_id = $p0 and source = 'Human'", pinnedId) > 0;
            Sql.Exec(s.C, s.T, "update tracks set is_deleted = 1, needs_review = 0, is_pinned = $p1 where id = $p0", pinnedId, keepPin ? 1L : 0L);
            Sql.Exec(s.C, s.T, "update track_identity_proposals set status = 'Accepted' where pinned_track_id = $p0 and new_track_id = $p1", pinnedId, newId);
        });
    }

    /// <summary>A person has looked at a track flagged "needs review" and decided: the flag is cleared. Refused when the track is not flagged.</summary>
    /// <param name="command">The command.</param>
    /// <returns>What changed.</returns>
    public TrackEditResult DismissTrackReview(DismissTrackReviewCommand command)
    {
        ArgumentNullException.ThrowIfNull(command);
        return RunTrackEdit(command, "DismissTrackReview", command.TrackId.ToString("D"), s =>
        {
            var track = NeedTrack(s.C, s.T, command.TrackId);
            if (!track.NeedsReview) throw new StorageException(StorageErrorCodes.TrackNotFlagged, "The track is not flagged for review.");
            var id = Sql.Id(track.Id);
            s.TouchTrack(id);
            Sql.Exec(s.C, s.T, "update tracks set needs_review = 0 where id = $p0", id);
        });
    }

    /// <summary>
    /// Says which team the CV colour groups a and b of a run stand for (domain-v1.7) and updates the team of the tracks of that run whose identity is still <c>Source=Cv</c> from the colour group each track
    /// was given at import (a track without one, imported before this field existed, gets <c>Unknown(MissingData)</c>: it is never guessed from its old team). Tracks a person set are not touched.
    /// </summary>
    /// <param name="command">The command.</param>
    /// <returns>What changed.</returns>
    public TrackEditResult SetCvRunTeamMapping(SetCvRunTeamMappingCommand command)
    {
        ArgumentNullException.ThrowIfNull(command);
        return RunTrackEdit(command, "SetCvRunTeamMapping", command.CvRunId.ToString("D"), s =>
        {
            var runId = Sql.Id(command.CvRunId);
            if (Sql.Query(s.C, s.T, "select 1 as x from cv_runs where id = $p0", runId).Count == 0) throw new StorageException(StorageErrorCodes.NotFound, "No CV run with that id.");
            if (command.TeamA.TryGetValue(out var a) && command.TeamB.TryGetValue(out var b) && a == b)
                throw new StorageException(StorageErrorCodes.GroupsSameTeam, "Colour groups a and b cannot be the same team.");
            s.Touch("cv_runs", runId);
            Sql.Exec(s.C, s.T, "update cv_runs set team_a = $p1, team_a_unk = $p2, team_b = $p3, team_b_unk = $p4 where id = $p0",
                runId, Sql.Value(command.TeamA), Sql.Unk(command.TeamA), Sql.Value(command.TeamB), Sql.Unk(command.TeamB));
            var mapping = new CvTeamMapping(command.TeamA, command.TeamB);
            foreach (var row in Sql.Query(s.C, s.T, "select id, cv_team_label, team_id, team_id_unk from tracks where cv_run_id = $p0 and identity_source = 'Cv'", runId))
            {
                var team = TeamFor(row.StrOrNull("cv_team_label"), mapping);
                if (string.Equals(row.StrOrNull("team_id"), Sql.Value(team) as string, StringComparison.Ordinal) && string.Equals(row.StrOrNull("team_id_unk"), Sql.Unk(team), StringComparison.Ordinal)) continue;
                var id = row.Str("id");
                s.TouchTrack(id);
                Sql.Exec(s.C, s.T, "update tracks set team_id = $p1, team_id_unk = $p2 where id = $p0", id, Sql.Value(team), Sql.Unk(team));
            }
        });
    }

    /// <summary>
    /// Undoes the most recent group of track edits that is still done. Idempotent by <paramref name="commandId"/>. Every row the group touched must still look as the command left it (a person's later edit of the same
    /// track, for example) or <see cref="StorageErrorCodes.UndoConflict"/> is raised and nothing changes. Throws <see cref="StorageErrorCodes.NothingToUndo"/> when there is nothing to undo.
    /// This history is separate from <see cref="Undo"/> (tagging).
    /// </summary>
    /// <param name="commandId">Unique id of this undo.</param>
    /// <param name="actor">Who.</param>
    /// <returns>What changed.</returns>
    public TrackEditResult UndoTrackEdit(Guid commandId, string actor) => UndoRedoTrackEdit(commandId, actor, undo: true);

    /// <summary>Redoes the most recently undone group of track edits (same rules as <see cref="UndoTrackEdit"/>).</summary>
    /// <param name="commandId">Unique id of this redo.</param>
    /// <param name="actor">Who.</param>
    /// <returns>What changed.</returns>
    public TrackEditResult RedoTrackEdit(Guid commandId, string actor) => UndoRedoTrackEdit(commandId, actor, undo: false);

    /// <summary>True when a track edit can be undone.</summary>
    /// <returns>Whether <see cref="UndoTrackEdit"/> has something to undo.</returns>
    public bool CanUndoTrackEdit() => _db.Read((c, t) => Sql.ScalarLong(c, t, "select count(*) from audit_entries where entity_kind = 'Track' and undo_state = 'Done'") > 0);

    /// <summary>True when an undone track edit can be redone.</summary>
    /// <returns>Whether <see cref="RedoTrackEdit"/> has something to redo.</returns>
    public bool CanRedoTrackEdit() => _db.Read((c, t) => Sql.ScalarLong(c, t, "select count(*) from audit_entries where entity_kind = 'Track' and undo_state = 'Undone'") > 0);

    // ------------------------------------------------------------------ queries

    /// <summary>The frames in which both tracks have a point, as the first and the last of them; null when they never share a frame.</summary>
    /// <param name="trackA">One track.</param>
    /// <param name="trackB">The other track.</param>
    /// <returns>The span, or null.</returns>
    public FrameSpan? GetTrackOverlap(Guid trackA, Guid trackB) => _db.Read((c, t) => FindOverlap(c, t, trackA, trackB));

    /// <summary>First frame, last frame and number of points of every track of a video (deleted ones included); a track without points is not in the answer.</summary>
    /// <param name="videoId">The video.</param>
    /// <returns>The spans by track id.</returns>
    public IReadOnlyDictionary<Guid, TrackSpanInfo> ListTrackSpans(VideoId videoId) => _db.Read((c, t) =>
        Sql.Query(c, t,
                "select k.id as id, min(p.frame) as lo, max(p.frame) as hi, count(*) as n from tracks k join track_points p on p.track_id = k.id where k.video_id = $p0 group by k.id", videoId.Hex)
            .ToDictionary(r => r.Guid("id"), r => new TrackSpanInfo(r.Long("lo"), r.Long("hi"), r.Long("n"))));

    /// <summary>First frame, last frame and number of points of one track (a cheap primary-key range read, unlike <see cref="ListTrackSpans"/> which reads a whole video); null when the track has no points or does not exist.</summary>
    /// <param name="trackId">The track.</param>
    /// <returns>The span, or null.</returns>
    public TrackSpanInfo? GetTrackSpan(Guid trackId) => _db.Read((c, t) =>
    {
        var row = Sql.Query(c, t, "select min(frame) as lo, max(frame) as hi, count(*) as n from track_points where track_id = $p0", Sql.Id(trackId)).Single();
        return row["lo"] is null ? null : new TrackSpanInfo(row.Long("lo"), row.Long("hi"), row.Long("n"));
    });

    /// <summary>Open identity proposals of a video, including those whose pinned track a person deleted (a deleted track that a newer run found again is a question for a person, never an automatic return).</summary>
    /// <param name="videoId">The video.</param>
    /// <returns>The proposals.</returns>
    public IReadOnlyList<TrackIdentityProposal> ListAllIdentityProposals(VideoId videoId) => ListIdentityProposals(videoId);

    /// <summary>
    /// Looks a shirt number up in the roster of the track's team. A player is found only when the track's team is known and exactly one player of that team has the number; a number that nobody has, a team that is
    /// UNKNOWN, or two players with the same number are told apart, and no player is ever created or guessed.
    /// </summary>
    /// <param name="trackId">The track.</param>
    /// <param name="shirtNumber">The number a person typed.</param>
    /// <returns>What was found.</returns>
    public ShirtNumberLookup ResolveShirtNumber(Guid trackId, int shirtNumber) => _db.Read((c, t) =>
    {
        var track = NeedTrack(c, t, trackId);
        if (!track.TeamId.TryGetValue(out var teamId)) return new ShirtNumberLookup(ShirtNumberLookupStatus.TeamUnknown, null, null);
        var matches = Sql.Query(c, t, "select id from players where team_id = $p0 and shirt_number = $p1 order by id", Sql.Id(teamId), (long)shirtNumber).Select(r => r.Guid("id")).ToList();
        return matches.Count switch
        {
            0 => new ShirtNumberLookup(ShirtNumberLookupStatus.NotFound, null, teamId),
            1 => new ShirtNumberLookup(ShirtNumberLookupStatus.Found, matches[0], teamId),
            _ => new ShirtNumberLookup(ShirtNumberLookupStatus.Ambiguous, null, teamId),
        };
    });

    // ------------------------------------------------------------------ the command runner

    private static Track NeedTrack(SqliteConnection c, SqliteTransaction t, Guid id) =>
        ReadTrack(c, t, id) ?? throw new StorageException(StorageErrorCodes.NotFound, "No track with that id.");

    private TrackEditResult RunTrackEdit(TrackEditCommand command, string name, string entityId, Action<EditScope> body)
    {
        RequireActor(command.Actor);
        List<string> bump = [];
        return _db.Write((c, t) =>
        {
            if (Sql.Scalar(c, t, "select undo_group_id from audit_entries where command_id = $p0 limit 1", Sql.Id(command.CommandId)) is string storedGroup)
                return new TrackEditResult(CommandOutcome.Duplicate, Guid.Parse(storedGroup), [], 0); // the group the first run used, not the one this repeat brought
            if (Sql.ScalarLong(c, t, "select count(*) from audit_entries where command_id = $p0", Sql.Id(command.CommandId)) > 0)
                return new TrackEditResult(CommandOutcome.Duplicate, command.UndoGroupId, [], 0);
            var scope = new EditScope(c, t);
            body(scope);
            var (before, after, trackIds) = scope.Finish();
            if (scope.Positions)
            {
                foreach (var video in scope.Videos)
                {
                    Sql.Exec(c, t, "delete from pitch_projection where video_id = $p0", video); // the positions of the video are worked out again (T16m)
                    bump.Add(video);
                }
            }

            // A new undoable command clears the redo stack of the track edits (and only of them).
            Sql.Exec(c, t, "update audit_entries set undo_state = 'Discarded' where undo_state = 'Undone' and entity_kind = 'Track'");
            Audit(c, t, command.Actor, name, command.CommandId, command.UndoGroupId, entityId, before, after, "Done", AuditKindTrack);
            return new TrackEditResult(CommandOutcome.Applied, command.UndoGroupId, trackIds, scope.PointsMoved);
        }, afterCommit: () =>
        {
            foreach (var video in bump) BumpTrackDataRevision(video);
        });
    }

    private TrackEditResult UndoRedoTrackEdit(Guid commandId, string actor, bool undo)
    {
        RequireActor(actor);
        var name = undo ? "UndoTrackEdit" : "RedoTrackEdit";
        List<string> bump = [];
        return _db.Write((c, t) =>
        {
            var previous = Sql.Query(c, t, "select command, undo_group_id from audit_entries where command_id = $p0", Sql.Id(commandId));
            if (previous.Count > 0)
            {
                if (previous[0].Str("command") != name)
                    throw new StorageException(StorageErrorCodes.InvalidValue, $"Command id {Sql.Id(commandId)} was already used by {previous[0].Str("command")}.");
                return new TrackEditResult(CommandOutcome.Duplicate, previous[0].Guid("undo_group_id"), [], 0);
            }

            var group = (undo
                            ? Sql.Scalar(c, t, "select undo_group_id from audit_entries where entity_kind = 'Track' and undo_state = 'Done' order by seq desc limit 1")
                            : Sql.Scalar(c, t, "select undo_group_id from audit_entries where entity_kind = 'Track' and undo_state = 'Undone' order by undone_by_seq desc, seq desc limit 1")) as string
                        ?? throw new StorageException(StorageErrorCodes.NothingToUndo, undo ? "There is nothing to undo." : "There is nothing to redo.");
            var entries = Sql.Query(c, t,
                undo
                    ? "select seq, before_json, after_json from audit_entries where undo_group_id = $p0 and entity_kind = 'Track' and undo_state = 'Done' order by seq desc"
                    : "select seq, before_json, after_json from audit_entries where undo_group_id = $p0 and entity_kind = 'Track' and undo_state = 'Undone' order by seq",
                group);
            var tracks = new SortedSet<Guid>();
            long moved = 0;
            foreach (var entry in entries)
            {
                var before = TrackEditState.Parse(entry.StrOrNull("before_json") ?? throw new StorageException(StorageErrorCodes.Corrupt, $"{name} refused: audit entry {entry.Long("seq")} has no before state."));
                var after = TrackEditState.Parse(entry.StrOrNull("after_json") ?? throw new StorageException(StorageErrorCodes.Corrupt, $"{name} refused: audit entry {entry.Long("seq")} has no after state."));
                moved += ApplyTrackEntry(c, t, undo ? after : before, undo ? before : after, after.Moves, undo, name, tracks);
                if (after.Positions)
                {
                    foreach (var video in after.Videos)
                    {
                        Sql.Exec(c, t, "delete from pitch_projection where video_id = $p0", video);
                        bump.Add(video);
                    }
                }
            }

            var seq = Audit(c, t, actor, name, commandId, Guid.Parse(group), group, null, null, "None", AuditKindTrack);
            if (undo) Sql.Exec(c, t, "update audit_entries set undo_state = 'Undone', undone_by_seq = $p1 where undo_group_id = $p0 and entity_kind = 'Track' and undo_state = 'Done'", group, seq);
            else Sql.Exec(c, t, "update audit_entries set undo_state = 'Done', undone_by_seq = null where undo_group_id = $p0 and entity_kind = 'Track' and undo_state = 'Undone'", group);
            return new TrackEditResult(CommandOutcome.Applied, Guid.Parse(group), [.. tracks], moved);
        }, afterCommit: () =>
        {
            foreach (var video in bump) BumpTrackDataRevision(video);
        });
    }

    /// <summary>Checks that the rows still are what the command left (<paramref name="expected"/>), then writes <paramref name="target"/>. Returns the points moved.</summary>
    private static long ApplyTrackEntry(SqliteConnection c, SqliteTransaction t, TrackEditState expected, TrackEditState target, List<PointMove> moves, bool undo, string name, SortedSet<Guid> tracks)
    {
        StorageException Conflict(string what) => new(StorageErrorCodes.UndoConflict, $"{name} refused: {what} was changed after this command, so restoring it would overwrite the later change. Nothing was changed.");

        foreach (var ((table, key), row) in expected.Rows)
        {
            if (!SameCols(ReadRowCols(c, t, table, key), row)) throw Conflict(table + " " + key);
        }

        foreach (var (trackId, count) in expected.Counts)
        {
            if (Sql.ScalarLong(c, t, "select count(*) from track_points where track_id = $p0", trackId) != count) throw Conflict("the points of track " + trackId);
        }

        foreach (var ((table, key), row) in target.Rows)
        {
            // A track that the command made is removed again only while nothing refers to it.
            if (row is null && table == "tracks" && Sql.ScalarLong(c, t, "select count(*) from track_identity_proposals where pinned_track_id = $p0 or new_track_id = $p0", key) > 0)
                throw Conflict("track " + key);
        }

        foreach (var ((table, key), row) in target.Rows.Where(r => r.Value is not null).OrderBy(r => r.Key.Table == "tracks" ? 0 : 1))
        {
            Upsert(c, t, table, EditTables[table], row!);
            if (table == "tracks") tracks.Add(Guid.Parse(key));
        }

        long moved = 0;
        foreach (var move in moves)
        {
            var (from, to) = undo ? (move.To, move.From) : (move.From, move.To);
            long done = 0;
            foreach (var (start, end) in move.Ranges)
            {
                done += Sql.Exec(c, t, "update track_points set track_id = $p0 where track_id = $p1 and frame between $p2 and $p3", to, from, start, end);
            }

            if (done != move.Count) throw Conflict("the points of track " + from);
            moved += done;
        }

        foreach (var ((table, key), row) in target.Rows.Where(r => r.Value is null).OrderBy(r => r.Key.Table == "tracks" ? 1 : 0))
        {
            var parts = key.Split('|');
            var where = string.Join(" and ", EditTables[table].Select((k, i) => $"{k} = $p{i.ToString(CultureInfo.InvariantCulture)}"));
            Sql.Exec(c, t, $"delete from {table} where {where}", [.. parts.Cast<object?>()]);
            if (table == "tracks") tracks.Add(Guid.Parse(key));
        }

        return moved;
    }

    // ------------------------------------------------------------------ helpers

    private static FrameSpan? FindOverlap(SqliteConnection c, SqliteTransaction t, Guid a, Guid b)
    {
        // Two tracks whose frame spans do not meet cannot share a frame (the usual merge: one track ends, the next begins). Only tracks that interleave need the join.
        var spans = Sql.Query(c, t,
            "select (select min(frame) from track_points where track_id = $p0) as lo_a, (select max(frame) from track_points where track_id = $p0) as hi_a, "
            + "(select min(frame) from track_points where track_id = $p1) as lo_b, (select max(frame) from track_points where track_id = $p1) as hi_b", Sql.Id(a), Sql.Id(b)).Single();
        if (spans["lo_a"] is null || spans["lo_b"] is null || spans.Long("hi_a") < spans.Long("lo_b") || spans.Long("hi_b") < spans.Long("lo_a")) return null;
        var row = Sql.Query(c, t,
            "select min(x.frame) as lo, max(x.frame) as hi, count(*) as n from track_points x join track_points y on y.track_id = $p1 and y.frame = x.frame where x.track_id = $p0",
            Sql.Id(a), Sql.Id(b)).Single();
        return row.Long("n") == 0 ? null : new FrameSpan(row.Long("lo"), row.Long("hi"));
    }

    /// <summary>
    /// The identity the kept track has after a merge: a person's answer wins over the CV's; when both were set by people, an answer one of them left UNKNOWN is taken from the other and two different answers are a conflict.
    /// </summary>
    private static (Known<TrackRole> Role, Known<Guid> Team, Known<Guid> Player, Source Source) MergeIdentity(Track keep, Track absorb)
    {
        var keepHuman = keep.IdentitySource == Source.Human;
        var absorbHuman = absorb.IdentitySource == Source.Human;
        if (!absorbHuman) return (keep.Role, keep.TeamId, keep.PlayerId, keep.IdentitySource);
        if (!keepHuman) return (absorb.Role, absorb.TeamId, absorb.PlayerId, Source.Human);
        return (Pick(keep.Role, absorb.Role), Pick(keep.TeamId, absorb.TeamId), Pick(keep.PlayerId, absorb.PlayerId), Source.Human);

        static Known<T> Pick<T>(Known<T> mine, Known<T> theirs)
            where T : notnull
        {
            if (mine.IsKnown && theirs.IsKnown)
            {
                return EqualityComparer<T>.Default.Equals(mine.Value, theirs.Value)
                    ? mine
                    : throw new StorageException(StorageErrorCodes.TrackIdentityConflict, "People set different roles, teams or players on the two tracks; a merge never chooses between them.");
            }

            return mine.IsKnown ? mine : theirs.IsKnown ? theirs : mine;
        }
    }

    private static void InvalidateEventLocation(SqliteConnection c, SqliteTransaction t, string eventId) =>
        Sql.Exec(c, t,
            "update events set loc_x = null, loc_y = null, loc_unk = 'MissingData', location_source = null, location_source_unk = 'MissingData', "
            + "location_track_id = null, location_track_id_unk = 'MissingData', location_frame = null, location_frame_unk = 'MissingData', "
            + "location_confidence = null, location_confidence_unk = 'MissingData' where id = $p0", eventId);

    private static Cols? ReadRowCols(SqliteConnection c, SqliteTransaction t, string table, string key)
    {
        var parts = key.Split('|');
        var where = string.Join(" and ", EditTables[table].Select((k, i) => $"{k} = $p{i.ToString(CultureInfo.InvariantCulture)}"));
        var rows = Sql.Query(c, t, $"select * from {table} where {where}", [.. parts.Cast<object?>()]);
        if (rows.Count == 0) return null;
        var cols = new Cols();
        foreach (var column in rows[0].Columns) cols[column] = rows[0][column];
        return cols;
    }

    private static bool SameCols(Cols? current, Cols? expected)
    {
        if (current is null || expected is null) return current is null && expected is null;
        return SameRow(Json(new SortedDictionary<string, object?>(current, StringComparer.Ordinal)), Json(new SortedDictionary<string, object?>(expected, StringComparer.Ordinal)));
    }

    /// <summary>Points moved from one track to another by a command: whole frame ranges, so that even a track of 81000 points is a few numbers in the audit log.</summary>
    internal sealed class PointMove(string from, string to, List<(long Start, long End)> ranges, long count)
    {
        public string From { get; } = from;

        public string To { get; } = to;

        public List<(long Start, long End)> Ranges { get; } = ranges;

        public long Count { get; } = count;
    }

    /// <summary>Records the rows a command touches (before and after), the points it moves and the video it concerns; <see cref="Finish"/> turns that into the audit entry that makes undo/redo possible.</summary>
    private sealed class EditScope(SqliteConnection c, SqliteTransaction t)
    {
        private readonly SortedDictionary<(string Table, string Key), Cols?> _before = [];
        private readonly SortedDictionary<string, long> _countsBefore = new(StringComparer.Ordinal);
        private readonly List<PointMove> _moves = [];

        public SqliteConnection C { get; } = c;

        public SqliteTransaction T { get; } = t;

        /// <summary>The positions of the video are out of date after this command (points moved, or a track hidden or shown).</summary>
        public bool Positions { get; set; }

        public SortedSet<string> Videos { get; } = new(StringComparer.Ordinal);

        public long PointsMoved { get; private set; }

        /// <summary>Remembers the row as it is now (once). Call it BEFORE the command changes the row.</summary>
        public void Touch(string table, string key)
        {
            if (!_before.ContainsKey((table, key))) _before[(table, key)] = ReadRowCols(C, T, table, key);
        }

        /// <summary>Touches a track row.</summary>
        /// <param name="id">The track id.</param>
        public void TouchTrack(string id) => Touch("tracks", id);

        /// <summary>Moves the points of one track (from <paramref name="fromFrame"/> on; all when null) to another and remembers the frame ranges moved.</summary>
        public void MovePoints(string from, string to, long? fromFrame)
        {
            // The point counts of the two tracks before the move (the undo of this command refuses to run when a person changed them since).
            foreach (var id in new[] { from, to })
            {
                if (!_countsBefore.ContainsKey(id)) _countsBefore[id] = Sql.ScalarLong(C, T, "select count(*) from track_points where track_id = $p0", id);
            }

            var ranges = new List<(long Start, long End)>();
            using (var command = Sql.Command(C, T, "select frame from track_points where track_id = $p0 and frame >= $p1 order by frame", from, fromFrame ?? 0))
            using (var reader = command.ExecuteReader())
            {
                long start = -1, last = -1;
                while (reader.Read())
                {
                    var frame = reader.GetInt64(0);
                    if (last >= 0 && frame == last + 1)
                    {
                        last = frame;
                        continue;
                    }

                    if (last >= 0) ranges.Add((start, last));
                    start = last = frame;
                }

                if (last >= 0) ranges.Add((start, last));
            }

            long moved = 0;
            foreach (var (start, end) in ranges) moved += Sql.Exec(C, T, "update track_points set track_id = $p0 where track_id = $p1 and frame between $p2 and $p3", to, from, start, end);
            _moves.Add(new PointMove(from, to, ranges, moved));
            PointsMoved += moved;
        }

        /// <summary>Reads the rows again and builds the before and after states of the audit entry; returns the tracks whose row changed.</summary>
        public (string Before, string After, List<Guid> TrackIds) Finish()
        {
            var after = new SortedDictionary<(string Table, string Key), Cols?>();
            var changedTracks = new List<Guid>();
            foreach (var ((table, key), old) in _before)
            {
                var now = ReadRowCols(C, T, table, key);
                after[(table, key)] = now;
                if (table == "tracks")
                {
                    if (!SameCols(old, now)) changedTracks.Add(Guid.Parse(key));
                    if ((now ?? old)?["video_id"] is string video) Videos.Add(video);
                }
            }

            var countsAfter = new Dictionary<string, long>(_countsBefore, StringComparer.Ordinal);
            foreach (var move in _moves)
            {
                countsAfter[move.From] -= move.Count;
                countsAfter[move.To] += move.Count;
            }

            return (TrackEditState.ToJson(_before, _countsBefore, [], Positions, Videos), TrackEditState.ToJson(after, countsAfter, _moves, Positions, Videos), changedTracks);
        }
    }

    /// <summary>The audit entry of a track edit: the rows and point counts of a state, and (in the "after" state) what moved.</summary>
    internal sealed class TrackEditState
    {
        public SortedDictionary<(string Table, string Key), Cols?> Rows { get; } = [];

        public SortedDictionary<string, long> Counts { get; } = new(StringComparer.Ordinal);

        public List<PointMove> Moves { get; } = [];

        public bool Positions { get; private set; }

        public List<string> Videos { get; } = [];

        public static string ToJson(SortedDictionary<(string Table, string Key), Cols?> rows, IReadOnlyDictionary<string, long> counts, List<PointMove> moves, bool positions, IEnumerable<string> videos)
        {
            var rowsNode = new JsonObject();
            foreach (var group in rows.GroupBy(r => r.Key.Table))
            {
                var table = new JsonObject();
                foreach (var ((_, key), cols) in group)
                {
                    JsonNode? node = null;
                    if (cols is not null)
                    {
                        var obj = new JsonObject();
                        foreach (var name in cols.Keys.Order(StringComparer.Ordinal))
                        {
                            obj[name] = cols[name] switch
                            {
                                null => null,
                                string text => JsonValue.Create(text),
                                long number => JsonValue.Create(number),
                                double real => JsonValue.Create(real),
                                var other => JsonValue.Create(Convert.ToString(other, CultureInfo.InvariantCulture)),
                            };
                        }

                        node = obj;
                    }

                    table[key] = node;
                }

                rowsNode[group.Key] = table;
            }

            var countsNode = new JsonObject();
            foreach (var (id, count) in counts.OrderBy(kv => kv.Key, StringComparer.Ordinal)) countsNode[id] = count;
            var movesNode = new JsonArray();
            foreach (var move in moves)
            {
                var ranges = new JsonArray();
                foreach (var (start, end) in move.Ranges) ranges.Add(new JsonArray(start, end));
                movesNode.Add(new JsonObject { ["from"] = move.From, ["to"] = move.To, ["count"] = move.Count, ["ranges"] = ranges });
            }

            var videosNode = new JsonArray();
            foreach (var video in videos) videosNode.Add(video);
            return new JsonObject { ["rows"] = rowsNode, ["counts"] = countsNode, ["moves"] = movesNode, ["positions"] = positions, ["videos"] = videosNode }.ToJsonString();
        }

        public static TrackEditState Parse(string json)
        {
            var state = new TrackEditState();
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;
            foreach (var table in root.GetProperty("rows").EnumerateObject())
            {
                foreach (var row in table.Value.EnumerateObject())
                {
                    state.Rows[(table.Name, row.Name)] = row.Value.ValueKind == JsonValueKind.Null ? null : FromSnapshot(row.Value.GetRawText());
                }
            }

            foreach (var count in root.GetProperty("counts").EnumerateObject()) state.Counts[count.Name] = count.Value.GetInt64();
            foreach (var move in root.GetProperty("moves").EnumerateArray())
            {
                var ranges = move.GetProperty("ranges").EnumerateArray().Select(r => (r[0].GetInt64(), r[1].GetInt64())).ToList();
                state.Moves.Add(new PointMove(move.GetProperty("from").GetString()!, move.GetProperty("to").GetString()!, ranges, move.GetProperty("count").GetInt64()));
            }

            state.Positions = root.GetProperty("positions").GetBoolean();
            foreach (var video in root.GetProperty("videos").EnumerateArray()) state.Videos.Add(video.GetString()!);
            return state;
        }
    }
}
