using System.Globalization;
using System.Text;
using Microsoft.Data.Sqlite;
using Sptb.Domain;
using Sptb.Storage.Schema;
using Xunit;

namespace Sptb.Storage.Tests;

/// <summary>
/// T18b: people edit the tracks of a CV run (merge, split, delete, identity, review flag, proposals, colour-group mapping) and every edit survives a later CV import
/// (domain-v1 §6, v1.7). Each command is checked for its result, for the refusal that changes nothing, for its command id, its audit rows and its undo/redo.
/// </summary>
public sealed class TrackEditTests
{
    private const string Actor = "test";
    private static readonly CvTeamMapping Mapping = new(Known.Of(Kit.Home), Known.Of(Kit.Away));

    /// <summary>
    /// cv track 1: frames 0-99, team a · 2: 100-199, a · 3: 50-150, b (overlaps 1 and 2) · 4: 300-399, referee, none · 5: 200-299, a, directly after 2 · 6: 400-499, group "unknown".
    /// </summary>
    private sealed class Rig : IDisposable
    {
        private readonly TempFolder _temp = new();

        public string Path => _temp.File("edit.sptb");

        public ProjectStore Store { get; private set; } = null!;

        public Dictionary<long, Guid> Ids { get; private set; } = [];

        public Guid Id(long cvTrack) => Ids[cvTrack];

        public static async Task<Rig> CreateAsync()
        {
            var rig = new Rig();
            rig.Store = ProjectStore.Create(rig.Path);
            Kit.Seed(rig.Store);
            await rig.ImportAsync("run1", 0);
            return rig;
        }

        public async Task<CvImportResult> ImportAsync(string name, float shift)
        {
            var run = new CvRunBuilder
            {
                Tracks =
                [
                    .. CvRunBuilder.Walk(1, 0, 99, 100 + shift, 200), .. CvRunBuilder.Walk(2, 100, 199, 200 + shift, 200), .. CvRunBuilder.Walk(3, 50, 150, 600 + shift, 500, dx: -1),
                    .. CvRunBuilder.Walk(4, 300, 399, 900 + shift, 100), .. CvRunBuilder.Walk(5, 200, 299, 300 + shift, 200), .. CvRunBuilder.Walk(6, 400, 499, 1200 + shift, 700),
                ],
                Teams =
                [
                    new TeamRow(1, "player", "a"), new TeamRow(2, "player", "a"), new TeamRow(3, "player", "b"), new TeamRow(4, "referee", "none"),
                    new TeamRow(5, "player", "a"), new TeamRow(6, "player", "unknown"),
                ],
                RowsPerPart = 200,
            };
            var result = await Store.ImportCvRunAsync(Kit.Verified(), await run.WriteAsync(_temp.File(name)), Mapping, Actor);
            Ids = Store.ListTracks(Kit.VideoId, includeDeleted: true).Where(t => t.CvRunId == result.CvRunId).ToDictionary(t => t.CvTrackId!.Value, t => t.Id);
            return result;
        }

        public void Dispose()
        {
            Store.Dispose();
            _temp.Dispose();
        }
    }

    private static Guid Group() => Guid.NewGuid();

    private static MergeTracksCommand Merge(Guid keep, Guid absorb, Guid? command = null) => new(command ?? Guid.NewGuid(), Group(), Actor, keep, absorb);

    private static SplitTrackCommand Split(Guid track, long at, Guid? newId = null, Guid? command = null) => new(command ?? Guid.NewGuid(), Group(), Actor, track, at, newId ?? Guid.NewGuid());

    private static DeleteTrackCommand Delete(Guid track, Guid? command = null) => new(command ?? Guid.NewGuid(), Group(), Actor, track);

    private static EditTrackIdentityCommand Identity(Guid track, Known<TrackRole> role, Known<Guid> team, Known<Guid>? player = null) =>
        new(Guid.NewGuid(), Group(), Actor, track, role, team, player ?? Known.Unknown<Guid>(UnknownReason.NotTagged));

    private static DismissTrackReviewCommand Dismiss(Guid track) => new(Guid.NewGuid(), Group(), Actor, track);

    private static ResolveIdentityProposalCommand Resolve(Guid pinned, Guid created, bool accept) => new(Guid.NewGuid(), Group(), Actor, pinned, created, accept);

    private static SetCvRunTeamMappingCommand MapGroups(Guid run, Guid a, Guid b) => new(Guid.NewGuid(), Group(), Actor, run, Known.Of(a), Known.Of(b));

    private static Player PlayerOf(Guid team, string name, int number, Guid? id = null) =>
        new() { Id = id ?? Guid.NewGuid(), TeamId = team, DisplayName = name, ShirtNumber = Known.Of(number), Position = Known.Unknown<string>(UnknownReason.NotTagged) };

    /// <summary>Every row of the tables a track edit can change, in a stable order, as text (the audit log and the pitch claim are left out: undo adds audit rows by design).</summary>
    private static string Dump(string path)
    {
        using var raw = new SqliteConnection($"Data Source={path};Mode=ReadOnly;Pooling=False");
        raw.Open();
        var text = new StringBuilder();
        foreach (var (table, sql) in new[]
                 {
                     ("tracks", "select * from tracks order by id"), ("track_points", "select * from track_points order by track_id, frame"),
                     ("track_identity_proposals", "select * from track_identity_proposals order by pinned_track_id, new_track_id"), ("cv_runs", "select * from cv_runs order by id"),
                     ("events", "select * from events order by id"), ("relocation_queue", "select * from relocation_queue order by event_id"),
                 })
        {
            using var command = raw.CreateCommand();
#pragma warning disable CA2100 // the SQL texts are the constants of the table above
            command.CommandText = sql;
#pragma warning restore CA2100
            using var reader = command.ExecuteReader();
            text.Append('#').Append(table).Append('\n');
            while (reader.Read())
            {
                for (var i = 0; i < reader.FieldCount; i++) text.Append(reader.IsDBNull(i) ? "~" : Convert.ToString(reader.GetValue(i), CultureInfo.InvariantCulture)).Append('|');
                text.Append('\n');
            }
        }

        return text.ToString();
    }

    private static StorageException Refused(Action action) => Assert.Throws<StorageException>(action);

    // ---------------------------------------------------------------- merge

    [Fact]
    public async Task Merge_moves_the_points_pins_both_tracks_and_hides_the_absorbed_one()
    {
        using var rig = await Rig.CreateAsync();
        var store = rig.Store;
        var (keep, absorb) = (rig.Id(2), rig.Id(5));
        var before = store.GetTrackDataRevision(Kit.VideoId);
        Assert.True(store.CompletePitchProjection(Kit.VideoId, new string('a', 64), 1, before, Actor));

        var result = store.MergeTracks(Merge(keep, absorb));

        Assert.Equal(CommandOutcome.Applied, result.Outcome);
        Assert.Equal(100, result.PointsMoved);
        Assert.Equal(Enumerable.Range(100, 200).Select(f => (long)f), store.ListTrackPoints(keep).Select(p => p.Frame));
        Assert.Empty(store.ListTrackPoints(absorb));
        Assert.True(store.GetTrack(keep)!.IsPinned);
        var hidden = store.GetTrack(absorb)!;
        Assert.True(hidden.IsDeleted);
        Assert.True(hidden.IsPinned);
        Assert.DoesNotContain(store.ListTracks(Kit.VideoId), t => t.Id == absorb);
        Assert.Contains(store.ListTracks(Kit.VideoId, includeDeleted: true), t => t.Id == absorb);
        Assert.NotEqual(before, store.GetTrackDataRevision(Kit.VideoId)); // T16m: a calculation that began before cannot claim to be complete
        Assert.Null(store.GetPitchProjection(Kit.VideoId)); // the claim is withdrawn: the positions are worked out again
        Assert.True(store.CheckIntegrity().IsOk);

        var audit = store.ListAudit().Last(a => a.Command == "MergeTracks");
        Assert.Equal(keep.ToString("D"), audit.EntityId);
        Assert.NotNull(audit.Before);
        Assert.NotNull(audit.After);
        Assert.NotEqual(audit.Before, audit.After);
    }

    [Fact]
    public async Task Merge_of_tracks_that_share_a_frame_is_refused_with_the_overlap_and_changes_nothing()
    {
        using var rig = await Rig.CreateAsync();
        var store = rig.Store;
        var dump = Dump(rig.Path);
        var audit = store.ListAudit().Count;

        var error = Refused(() => store.MergeTracks(Merge(rig.Id(1), rig.Id(3))));

        Assert.Equal(StorageErrorCodes.TrackOverlap, error.Code);
        Assert.Contains("50", error.Message, StringComparison.Ordinal);
        Assert.Contains("99", error.Message, StringComparison.Ordinal);
        Assert.Equal(new FrameSpan(50, 99), store.GetTrackOverlap(rig.Id(1), rig.Id(3)));
        Assert.Null(store.GetTrackOverlap(rig.Id(1), rig.Id(2)));
        Assert.Equal(dump, Dump(rig.Path));
        Assert.Equal(audit, store.ListAudit().Count);
        Assert.False(store.CanUndoTrackEdit());
    }

    [Fact]
    public async Task Merge_where_two_people_set_different_identities_is_refused_and_changes_nothing()
    {
        using var rig = await Rig.CreateAsync();
        var store = rig.Store;
        store.EditTrackIdentity(Identity(rig.Id(1), Known.Of(TrackRole.Player), Known.Of(Kit.Home)));
        store.EditTrackIdentity(Identity(rig.Id(2), Known.Of(TrackRole.Player), Known.Of(Kit.Away)));
        var dump = Dump(rig.Path);

        var error = Refused(() => store.MergeTracks(Merge(rig.Id(1), rig.Id(2))));

        Assert.Equal(StorageErrorCodes.TrackIdentityConflict, error.Code);
        Assert.Equal(dump, Dump(rig.Path));
    }

    [Fact]
    public async Task Merge_keeps_what_a_person_set_over_what_the_CV_said_and_fills_a_missing_answer_from_the_other_person_edit()
    {
        using var rig = await Rig.CreateAsync();
        var store = rig.Store;
        var player = Guid.NewGuid();
        store.SavePlayer(PlayerOf(Kit.Home, "No 9", 9, player), Actor);

        // 2 is the CV's (team a = Home); 1 is a person's: referee of the Away team. Merging keeps the person's answer even though 2 is the track that stays.
        store.EditTrackIdentity(Identity(rig.Id(1), Known.Of(TrackRole.Referee), Known.Of(Kit.Away)));
        store.MergeTracks(Merge(rig.Id(2), rig.Id(1)));
        var merged = store.GetTrack(rig.Id(2))!;
        Assert.Equal(Source.Human, merged.IdentitySource);
        Assert.Equal(TrackRole.Referee, merged.Role.Value);
        Assert.Equal(Kit.Away, merged.TeamId.Value);

        // 5 (a person set the team only) and 4 (a person set the same team, a role and a player): what each knows is kept.
        store.EditTrackIdentity(Identity(rig.Id(5), Known.Unknown<TrackRole>(UnknownReason.NotTagged), Known.Of(Kit.Home)));
        store.EditTrackIdentity(Identity(rig.Id(4), Known.Of(TrackRole.Player), Known.Of(Kit.Home), Known.Of(player)));
        store.MergeTracks(Merge(rig.Id(5), rig.Id(4)));
        var union = store.GetTrack(rig.Id(5))!;
        Assert.Equal(TrackRole.Player, union.Role.Value);
        Assert.Equal(Kit.Home, union.TeamId.Value);
        Assert.Equal(player, union.PlayerId.Value);
    }

    [Fact]
    public async Task Merge_refuses_a_deleted_track_the_same_track_and_tracks_that_do_not_exist()
    {
        using var rig = await Rig.CreateAsync();
        var store = rig.Store;
        store.DeleteTrack(Delete(rig.Id(5)));
        var dump = Dump(rig.Path);

        Assert.Equal(StorageErrorCodes.TrackDeleted, Refused(() => store.MergeTracks(Merge(rig.Id(2), rig.Id(5)))).Code);
        Assert.Equal(StorageErrorCodes.TrackMergeSame, Refused(() => store.MergeTracks(Merge(rig.Id(2), rig.Id(2)))).Code);
        Assert.Equal(StorageErrorCodes.NotFound, Refused(() => store.MergeTracks(Merge(rig.Id(2), Guid.NewGuid()))).Code);
        Assert.Equal(dump, Dump(rig.Path));
    }

    [Fact]
    public async Task A_repeated_command_id_does_nothing_the_second_time()
    {
        using var rig = await Rig.CreateAsync();
        var store = rig.Store;
        var command = Merge(rig.Id(2), rig.Id(5));
        Assert.Equal(CommandOutcome.Applied, store.MergeTracks(command).Outcome);
        var dump = Dump(rig.Path);
        var audit = store.ListAudit().Count;

        Assert.Equal(CommandOutcome.Duplicate, store.MergeTracks(command).Outcome);

        Assert.Equal(dump, Dump(rig.Path));
        Assert.Equal(audit, store.ListAudit().Count);
        var split = Split(rig.Id(1), 50);
        Assert.Equal(CommandOutcome.Applied, store.SplitTrack(split).Outcome);
        Assert.Equal(CommandOutcome.Duplicate, store.SplitTrack(split).Outcome);
        Assert.Single(store.ListTracks(Kit.VideoId), t => t.CvTrackId is null);
    }

    // ---------------------------------------------------------------- split

    [Fact]
    public async Task Split_moves_the_points_from_the_frame_on_into_a_new_human_track_with_an_unknown_identity()
    {
        using var rig = await Rig.CreateAsync();
        var store = rig.Store;
        var newId = Guid.NewGuid();
        var originalPoints = store.ListTrackPoints(rig.Id(1));

        var result = store.SplitTrack(Split(rig.Id(1), 60, newId));

        Assert.Equal(40, result.PointsMoved);
        Assert.Equal(60, store.ListTrackPoints(rig.Id(1)).Count);
        var moved = store.ListTrackPoints(newId);
        Assert.Equal(Enumerable.Range(60, 40).Select(f => (long)f), moved.Select(p => p.Frame));
        Assert.All(moved, p => Assert.Equal(Source.Cv, p.Source)); // the points keep their source
        Assert.Equal(originalPoints.Skip(60).ToList(), moved.Select(p => p with { TrackId = rig.Id(1) }).ToList());
        var track = store.GetTrack(newId)!;
        Assert.Equal(Source.Human, track.Source);
        Assert.Null(track.CvRunId);
        Assert.Null(track.CvTrackId);
        Assert.True(track.IsPinned);
        Assert.False(track.IsDeleted);
        Assert.Equal(UnknownReason.NotTagged, track.Role.Reason);
        Assert.Equal(UnknownReason.NotTagged, track.TeamId.Reason);
        Assert.Equal(UnknownReason.NotTagged, track.PlayerId.Reason);
        Assert.Equal(UnknownReason.MissingData, track.CvTeamLabel.Reason);
        Assert.True(store.GetTrack(rig.Id(1))!.IsPinned);
        Assert.True(store.CheckIntegrity().IsOk);
    }

    [Theory]
    [InlineData(0L)]
    [InlineData(100L)]
    [InlineData(5000L)]
    public async Task Split_that_would_leave_a_side_without_points_is_refused_and_changes_nothing(long atFrame)
    {
        using var rig = await Rig.CreateAsync();
        var dump = Dump(rig.Path);

        var error = Refused(() => rig.Store.SplitTrack(Split(rig.Id(1), atFrame)));

        Assert.Equal(StorageErrorCodes.TrackSplitRange, error.Code);
        Assert.Equal(dump, Dump(rig.Path));
    }

    // ---------------------------------------------------------------- delete

    [Fact]
    public async Task Delete_hides_the_track_from_the_lists_and_the_frame_windows_and_keeps_its_rows()
    {
        using var rig = await Rig.CreateAsync();
        var store = rig.Store;
        var points = store.ListTrackPoints(rig.Id(4));

        store.DeleteTrack(Delete(rig.Id(4)));

        var track = store.GetTrack(rig.Id(4))!;
        Assert.True(track.IsDeleted);
        Assert.True(track.IsPinned);
        Assert.DoesNotContain(store.ListTracks(Kit.VideoId), t => t.Id == rig.Id(4));
        Assert.DoesNotContain(store.ListTrackPointsInRange(Kit.VideoId, 300, 399), p => p.TrackId == rig.Id(4));
        Assert.Equal(points, store.ListTrackPoints(rig.Id(4))); // the rows are still there
        Assert.Equal(StorageErrorCodes.TrackDeleted, Refused(() => store.DeleteTrack(Delete(rig.Id(4)))).Code);
    }

    // ---------------------------------------------------------------- identity, shirt number, review flag

    [Fact]
    public async Task Identity_edit_sets_the_three_fields_as_Human_and_pins_and_checks_the_player_belongs_to_the_team()
    {
        using var rig = await Rig.CreateAsync();
        var store = rig.Store;
        var home = Guid.NewGuid();
        var away = Guid.NewGuid();
        store.SavePlayer(PlayerOf(Kit.Home, "H7", 7, home), Actor);
        store.SavePlayer(PlayerOf(Kit.Away, "A7", 7, away), Actor);

        store.EditTrackIdentity(Identity(rig.Id(1), Known.Of(TrackRole.Goalkeeper), Known.Of(Kit.Home), Known.Of(home)));
        var track = store.GetTrack(rig.Id(1))!;
        Assert.Equal((TrackRole.Goalkeeper, Kit.Home, home, Source.Human, true), (track.Role.Value, track.TeamId.Value, track.PlayerId.Value, track.IdentitySource, track.IsPinned));

        var dump = Dump(rig.Path);
        Assert.Equal(StorageErrorCodes.TrackPlayerTeamMismatch, Refused(() => store.EditTrackIdentity(Identity(rig.Id(2), Known.Of(TrackRole.Player), Known.Of(Kit.Home), Known.Of(away)))).Code);
        Assert.Equal(StorageErrorCodes.TrackPlayerNeedsTeam, Refused(() => store.EditTrackIdentity(Identity(rig.Id(2), Known.Of(TrackRole.Player), Known.Unknown<Guid>(UnknownReason.NotTagged), Known.Of(home)))).Code);
        Assert.Equal(dump, Dump(rig.Path));
    }

    [Fact]
    public async Task A_shirt_number_finds_the_player_of_the_tracks_team_and_never_makes_or_guesses_one()
    {
        using var rig = await Rig.CreateAsync();
        var store = rig.Store;
        var h7 = Guid.NewGuid();
        store.SavePlayer(PlayerOf(Kit.Home, "H7", 7, h7), Actor);
        store.SavePlayer(PlayerOf(Kit.Away, "A8", 8), Actor);
        store.SavePlayer(PlayerOf(Kit.Home, "H10", 10), Actor);
        store.SavePlayer(PlayerOf(Kit.Home, "H10b", 10), Actor);
        var players = store.ListPlayers(Kit.Home).Count + store.ListPlayers(Kit.Away).Count;

        var found = store.ResolveShirtNumber(rig.Id(1), 7); // track 1 is group a = Home
        Assert.Equal((ShirtNumberLookupStatus.Found, h7, Kit.Home), (found.Status, found.PlayerId, found.TeamId));
        Assert.Equal(ShirtNumberLookupStatus.NotFound, store.ResolveShirtNumber(rig.Id(1), 8).Status); // 8 is a number of the other team
        Assert.Equal(ShirtNumberLookupStatus.NotFound, store.ResolveShirtNumber(rig.Id(1), 99).Status);
        Assert.Equal(ShirtNumberLookupStatus.Ambiguous, store.ResolveShirtNumber(rig.Id(1), 10).Status);
        var unknownTeam = store.ResolveShirtNumber(rig.Id(6), 7); // the CV could not tell the group: the team is UNKNOWN
        Assert.Equal(ShirtNumberLookupStatus.TeamUnknown, unknownTeam.Status);
        Assert.Null(unknownTeam.PlayerId);
        Assert.Equal(players, store.ListPlayers(Kit.Home).Count + store.ListPlayers(Kit.Away).Count); // nobody was created
    }

    [Fact]
    public async Task Dismissing_a_review_flag_clears_it_and_a_track_that_is_not_flagged_is_refused()
    {
        using var rig = await Rig.CreateAsync();
        var store = rig.Store;
        var old = rig.Id(1);
        store.PinTrack(old, Actor);
        await rig.ImportAsync("run2", 3000); // no overlap with the old boxes: the pinned track is flagged
        Assert.True(store.GetTrack(old)!.NeedsReview);

        store.DismissTrackReview(Dismiss(old));
        Assert.False(store.GetTrack(old)!.NeedsReview);
        Assert.Equal(StorageErrorCodes.TrackNotFlagged, Refused(() => store.DismissTrackReview(Dismiss(old))).Code);
    }

    // ---------------------------------------------------------------- the person wins over a later CV import (acceptance 3)

    [Fact]
    public async Task Every_edit_of_a_person_survives_a_new_CV_import_and_a_deleted_track_does_not_come_back_silently()
    {
        using var rig = await Rig.CreateAsync();
        var store = rig.Store;
        var (merged, absorbed, deleted, splitSource) = (rig.Id(2), rig.Id(5), rig.Id(4), rig.Id(1));
        var splitId = Guid.NewGuid();
        var player = Guid.NewGuid();
        store.SavePlayer(PlayerOf(Kit.Home, "H7", 7, player), Actor);
        store.MergeTracks(Merge(merged, absorbed));
        store.SplitTrack(Split(splitSource, 60, splitId));
        store.DeleteTrack(Delete(deleted));
        store.EditTrackIdentity(Identity(splitSource, Known.Of(TrackRole.Player), Known.Of(Kit.Home), Known.Of(player)));
        store.SetTrackPoint(merged, 150, new ImageBox(1, 2, 3, 4), new ImagePoint(2, 4), Actor);
        var pinnedIds = new[] { merged, absorbed, deleted, splitSource, splitId };
        Dictionary<Guid, IReadOnlyList<TrackPoint>> PointsNow() => pinnedIds.ToDictionary(id => id, id => store.ListTrackPoints(id));
        var pointsBefore = PointsNow();
        var tracksBefore = pinnedIds.ToDictionary(id => id, id => store.GetTrack(id)!);

        var result = await rig.ImportAsync("run2", 2);

        Assert.Equal(pointsBefore, PointsNow()); // every point of every edited track, the CV ones and the person's one
        foreach (var id in pinnedIds)
        {
            Assert.Equal(tracksBefore[id] with { NeedsReview = false }, store.GetTrack(id)! with { NeedsReview = false }); // only the review flag may differ (it is the import's to set)
        }

        Assert.Single(pointsBefore[merged], p => p.Source == Source.Human);
        Assert.True(store.GetTrack(deleted)!.IsDeleted);
        Assert.DoesNotContain(store.ListTracks(Kit.VideoId), t => t.Id == deleted);
        // The new run saw the deleted person again: the new track is a PROPOSAL for a person to decide, the deletion was not replaced by itself.
        var proposals = store.ListAllIdentityProposals(Kit.VideoId);
        var again = proposals.Single(p => p.PinnedTrackId == deleted);
        Assert.Equal(rig.Id(4), again.NewTrackId);
        Assert.False(store.GetTrack(again.NewTrackId)!.IsDeleted);
        // The merged track (100-299) fits two tracks of the new run (100-199 and 200-299): no unique match, so no guess: a person is asked to look at it.
        Assert.DoesNotContain(proposals, p => p.PinnedTrackId == merged);
        Assert.True(store.GetTrack(merged)!.NeedsReview);
        Assert.Contains(store.ListAudit(), a => a.Command == "ImportCvRun");
        Assert.True(store.CheckIntegrity().IsOk);
        Assert.Equal(6, result.TracksAdded);
        // The absorbed track holds no points: it is neither proposed nor flagged.
        Assert.DoesNotContain(proposals, p => p.PinnedTrackId == absorbed);
        Assert.False(store.GetTrack(absorbed)!.NeedsReview);
    }

    [Fact]
    public async Task The_edit_history_ends_at_a_CV_import_and_undo_after_it_is_refused_cleanly()
    {
        using var rig = await Rig.CreateAsync();
        var store = rig.Store;
        store.MergeTracks(Merge(rig.Id(2), rig.Id(5)));
        Assert.True(store.CanUndoTrackEdit());

        await rig.ImportAsync("run2", 1);

        Assert.False(store.CanUndoTrackEdit());
        Assert.Equal(StorageErrorCodes.NothingToUndo, Refused(() => store.UndoTrackEdit(Guid.NewGuid(), Actor)).Code);
    }

    // ---------------------------------------------------------------- identity proposals

    [Fact]
    public async Task Accepting_a_proposal_moves_the_identity_and_the_pin_to_the_new_track_and_hides_the_old_one()
    {
        using var rig = await Rig.CreateAsync();
        var store = rig.Store;
        var old = rig.Id(1);
        store.EditTrackIdentity(Identity(old, Known.Of(TrackRole.Goalkeeper), Known.Of(Kit.Away)));
        await rig.ImportAsync("run2", 2);
        var proposal = Assert.Single(store.ListIdentityProposals(Kit.VideoId), p => p.PinnedTrackId == old);

        var result = store.ResolveIdentityProposal(Resolve(old, proposal.NewTrackId, accept: true));

        Assert.Contains(proposal.NewTrackId, result.TrackIds);
        var created = store.GetTrack(proposal.NewTrackId)!;
        Assert.Equal((TrackRole.Goalkeeper, Kit.Away, Source.Human, true, false), (created.Role.Value, created.TeamId.Value, created.IdentitySource, created.IsPinned, created.IsDeleted));
        var replaced = store.GetTrack(old)!;
        Assert.True(replaced.IsDeleted);
        Assert.False(replaced.IsPinned); // it holds only CV points: the next import may replace it
        Assert.DoesNotContain(store.ListIdentityProposals(Kit.VideoId), p => p.PinnedTrackId == old);
        Assert.DoesNotContain(store.ListTracks(Kit.VideoId), t => t.Id == old);
        Assert.True(store.CheckIntegrity().IsOk);
        await rig.ImportAsync("run3", 4); // the replaced track goes with the next import without a foreign-key error
        Assert.True(store.CheckIntegrity().IsOk);
    }

    [Fact]
    public async Task Accepting_a_proposal_for_a_deleted_track_deletes_the_new_track_too()
    {
        using var rig = await Rig.CreateAsync();
        var store = rig.Store;
        var deleted = rig.Id(4);
        store.DeleteTrack(Delete(deleted));
        await rig.ImportAsync("run2", 2);
        var proposal = Assert.Single(store.ListAllIdentityProposals(Kit.VideoId), p => p.PinnedTrackId == deleted);
        Assert.Contains(store.ListTracks(Kit.VideoId), t => t.Id == proposal.NewTrackId);

        store.ResolveIdentityProposal(Resolve(proposal.PinnedTrackId, proposal.NewTrackId, accept: true));

        Assert.True(store.GetTrack(proposal.NewTrackId)!.IsDeleted);
        Assert.DoesNotContain(store.ListTracks(Kit.VideoId), t => t.Id == proposal.NewTrackId);
    }

    [Fact]
    public async Task Rejecting_a_proposal_closes_it_and_changes_no_track_and_a_closed_proposal_cannot_be_decided_again()
    {
        using var rig = await Rig.CreateAsync();
        var store = rig.Store;
        var old = rig.Id(1);
        store.EditTrackIdentity(Identity(old, Known.Of(TrackRole.Player), Known.Of(Kit.Home)));
        await rig.ImportAsync("run2", 2);
        var proposal = Assert.Single(store.ListIdentityProposals(Kit.VideoId), p => p.PinnedTrackId == old);
        var tracksBefore = store.ListTracks(Kit.VideoId, includeDeleted: true);

        store.ResolveIdentityProposal(Resolve(old, proposal.NewTrackId, accept: false));

        Assert.Equal(tracksBefore, store.ListTracks(Kit.VideoId, includeDeleted: true));
        Assert.DoesNotContain(store.ListIdentityProposals(Kit.VideoId), p => p.PinnedTrackId == old);
        Assert.Equal(StorageErrorCodes.ProposalNotFound, Refused(() => store.ResolveIdentityProposal(Resolve(old, proposal.NewTrackId, accept: true))).Code);
    }

    // ---------------------------------------------------------------- colour-group mapping (acceptance 4)

    [Fact]
    public async Task The_import_stores_the_colour_group_of_every_track()
    {
        using var rig = await Rig.CreateAsync();
        var store = rig.Store;

        Assert.Equal(CvTeamLabel.A, store.GetTrack(rig.Id(1))!.CvTeamLabel.Value);
        Assert.Equal(CvTeamLabel.B, store.GetTrack(rig.Id(3))!.CvTeamLabel.Value);
        Assert.Equal(CvTeamLabel.None, store.GetTrack(rig.Id(4))!.CvTeamLabel.Value);
        Assert.Equal(CvTeamLabel.Unclear, store.GetTrack(rig.Id(6))!.CvTeamLabel.Value);
        Assert.Equal(UnknownReason.NotApplicable, store.GetTrack(rig.Id(4))!.TeamId.Reason);
        Assert.Equal(UnknownReason.Ambiguous, store.GetTrack(rig.Id(6))!.TeamId.Reason);
    }

    [Fact]
    public async Task Mapping_group_a_to_another_team_changes_the_CV_tracks_only_and_swapping_back_restores_them()
    {
        using var rig = await Rig.CreateAsync();
        var store = rig.Store;
        var runId = Assert.Single(store.ListCvRuns(Kit.VideoId)).Id;
        store.EditTrackIdentity(Identity(rig.Id(2), Known.Of(TrackRole.Player), Known.Of(Kit.Home))); // a person chose Home for a track of group a
        var teamsBefore = store.ListTracks(Kit.VideoId).ToDictionary(t => t.Id, t => t.TeamId);
        var dump = Dump(rig.Path);

        var swap = store.SetCvRunTeamMapping(MapGroups(runId, Kit.Away, Kit.Home));

        Assert.DoesNotContain(rig.Id(2), swap.TrackIds);
        var after = store.ListTracks(Kit.VideoId).ToDictionary(t => t.Id);
        Assert.Equal(Kit.Away, after[rig.Id(1)].TeamId.Value); // group a is now Away
        Assert.Equal(Kit.Away, after[rig.Id(5)].TeamId.Value);
        Assert.Equal(Kit.Home, after[rig.Id(3)].TeamId.Value); // group b is now Home
        Assert.Equal(Kit.Home, after[rig.Id(2)].TeamId.Value); // the person's choice did not move
        Assert.Equal(Source.Human, after[rig.Id(2)].IdentitySource);
        Assert.Equal(teamsBefore[rig.Id(4)], after[rig.Id(4)].TeamId); // "none" and "unknown" do not depend on the mapping
        Assert.Equal(teamsBefore[rig.Id(6)], after[rig.Id(6)].TeamId);
        var run = Assert.Single(store.ListCvRuns(Kit.VideoId));
        Assert.Equal((Kit.Away, Kit.Home), (run.TeamA.Value, run.TeamB.Value));

        store.SetCvRunTeamMapping(MapGroups(runId, Kit.Home, Kit.Away));
        Assert.Equal(dump, Dump(rig.Path)); // swapped back: every row is as it was
    }

    [Fact]
    public async Task Mapping_a_run_whose_tracks_have_no_colour_group_gives_UNKNOWN_and_both_groups_cannot_be_one_team()
    {
        using var rig = await Rig.CreateAsync();
        var store = rig.Store;
        var runId = Assert.Single(store.ListCvRuns(Kit.VideoId)).Id;
        using (var raw = new SqliteConnection($"Data Source={rig.Path};Pooling=False"))
        {
            raw.Open();
            using var command = raw.CreateCommand();
            command.CommandText = "update tracks set cv_team_label = null"; // a project made before T18b
            command.ExecuteNonQuery();
        }

        Assert.Equal(UnknownReason.MissingData, store.GetTrack(rig.Id(1))!.CvTeamLabel.Reason);
        Assert.Equal(StorageErrorCodes.GroupsSameTeam, Refused(() => store.SetCvRunTeamMapping(MapGroups(runId, Kit.Home, Kit.Home))).Code);

        store.SetCvRunTeamMapping(MapGroups(runId, Kit.Away, Kit.Home));

        var track = store.GetTrack(rig.Id(1))!;
        Assert.Equal(UnknownReason.MissingData, track.TeamId.Reason); // not guessed from the old team
        Assert.Equal(UnknownReason.MissingData, track.CvTeamLabel.Reason);
    }

    // ---------------------------------------------------------------- undo / redo (acceptance 5)

    public static TheoryData<string> EveryCommand => ["merge", "split", "delete", "identity", "dismiss", "mapping", "accept", "reject"];

    [Theory]
    [MemberData(nameof(EveryCommand))]
    public async Task Undo_restores_every_row_as_it_was_before_the_command_and_redo_does_it_again(string which)
    {
        using var rig = await Rig.CreateAsync();
        var store = rig.Store;
        var old = rig.Id(1);
        var proposalNew = Guid.Empty;
        if (which is "accept" or "reject")
        {
            store.EditTrackIdentity(Identity(old, Known.Of(TrackRole.Player), Known.Of(Kit.Home)));
            await rig.ImportAsync("run2", 2);
            proposalNew = store.ListIdentityProposals(Kit.VideoId).Single(p => p.PinnedTrackId == old).NewTrackId;
        }
        else if (which == "dismiss")
        {
            store.PinTrack(old, Actor);
            await rig.ImportAsync("run2", 3000);
        }

        var runs = store.ListCvRuns(Kit.VideoId);
        var runId = runs[^1].Id;
        var before = Dump(rig.Path);
        var applied = which switch
        {
            "merge" => store.MergeTracks(Merge(rig.Id(2), rig.Id(5))),
            "split" => store.SplitTrack(Split(old, 40)),
            "delete" => store.DeleteTrack(Delete(rig.Id(4))),
            "identity" => store.EditTrackIdentity(Identity(old, Known.Of(TrackRole.Referee), Known.Of(Kit.Away))),
            "dismiss" => store.DismissTrackReview(Dismiss(old)),
            "mapping" => store.SetCvRunTeamMapping(MapGroups(runId, Kit.Away, Kit.Home)),
            "accept" => store.ResolveIdentityProposal(Resolve(old, proposalNew, true)),
            _ => store.ResolveIdentityProposal(Resolve(old, proposalNew, false)),
        };
        var done = Dump(rig.Path);
        Assert.NotEqual(before, done);
        Assert.True(store.CanUndoTrackEdit());
        Assert.False(store.CanRedoTrackEdit());

        var undo = store.UndoTrackEdit(Guid.NewGuid(), Actor);

        Assert.Equal(CommandOutcome.Applied, undo.Outcome);
        Assert.Equal(applied.UndoGroupId, undo.UndoGroupId);
        Assert.Equal(before, Dump(rig.Path));
        Assert.True(store.CanRedoTrackEdit());
        Assert.True(store.CheckIntegrity().IsOk);

        store.RedoTrackEdit(Guid.NewGuid(), Actor);
        Assert.Equal(done, Dump(rig.Path));
        store.UndoTrackEdit(Guid.NewGuid(), Actor);
        Assert.Equal(before, Dump(rig.Path));
    }

    [Fact]
    public async Task Undo_goes_back_through_several_commands_one_by_one_and_a_new_command_clears_redo()
    {
        using var rig = await Rig.CreateAsync();
        var store = rig.Store;
        var start = Dump(rig.Path);
        store.MergeTracks(Merge(rig.Id(2), rig.Id(5)));
        var afterMerge = Dump(rig.Path);
        store.DeleteTrack(Delete(rig.Id(4)));

        store.UndoTrackEdit(Guid.NewGuid(), Actor);
        Assert.Equal(afterMerge, Dump(rig.Path));
        store.UndoTrackEdit(Guid.NewGuid(), Actor);
        Assert.Equal(start, Dump(rig.Path));
        Assert.False(store.CanUndoTrackEdit());
        Assert.Equal(StorageErrorCodes.NothingToUndo, Refused(() => store.UndoTrackEdit(Guid.NewGuid(), Actor)).Code);

        store.RedoTrackEdit(Guid.NewGuid(), Actor);
        Assert.True(store.CanRedoTrackEdit());
        store.DeleteTrack(Delete(rig.Id(6))); // a new command: what could be redone is gone
        Assert.False(store.CanRedoTrackEdit());
    }

    [Fact]
    public async Task Undo_is_refused_when_something_else_changed_the_track_after_the_command_and_nothing_changes()
    {
        using var rig = await Rig.CreateAsync();
        var store = rig.Store;
        store.MergeTracks(Merge(rig.Id(2), rig.Id(5)));
        store.SetTrackPoint(rig.Id(2), 900, new ImageBox(1, 2, 3, 4), new ImagePoint(2, 4), Actor); // a person adds a point to the merged track (not a track edit)
        var dump = Dump(rig.Path);

        var error = Refused(() => store.UndoTrackEdit(Guid.NewGuid(), Actor));

        Assert.Equal(StorageErrorCodes.UndoConflict, error.Code);
        Assert.Equal(dump, Dump(rig.Path));
    }

    [Fact]
    public async Task A_repeated_undo_command_id_does_not_undo_a_second_group()
    {
        using var rig = await Rig.CreateAsync();
        var store = rig.Store;
        store.MergeTracks(Merge(rig.Id(2), rig.Id(5)));
        store.DeleteTrack(Delete(rig.Id(4)));
        var undoId = Guid.NewGuid();

        Assert.Equal(CommandOutcome.Applied, store.UndoTrackEdit(undoId, Actor).Outcome);
        Assert.Equal(CommandOutcome.Duplicate, store.UndoTrackEdit(undoId, Actor).Outcome);

        Assert.False(store.GetTrack(rig.Id(4))!.IsDeleted);
        Assert.True(store.GetTrack(rig.Id(5))!.IsDeleted); // the merge is still done
    }

    [Fact]
    public async Task Track_undo_and_event_undo_are_two_separate_histories()
    {
        using var rig = await Rig.CreateAsync();
        var store = rig.Store;
        var ev = Kit.Event(frame: 120);
        store.CreateEvent(Kit.Create(ev));
        store.MergeTracks(Merge(rig.Id(2), rig.Id(5)));

        var undone = store.Undo(Guid.NewGuid(), Actor); // the tagging undo takes the event, not the merge
        Assert.Contains(ev.Id, undone.EventIds);
        Assert.True(store.GetTrack(rig.Id(5))!.IsDeleted);
        Assert.True(store.GetEvent(ev.Id)!.IsDeleted);

        store.UndoTrackEdit(Guid.NewGuid(), Actor);
        Assert.False(store.GetTrack(rig.Id(5))!.IsDeleted);
        Assert.True(store.GetEvent(ev.Id)!.IsDeleted); // still undone
        store.Redo(Guid.NewGuid(), Actor); // the tagging redo brings the event back; the undone merge stays undone and can still be redone
        Assert.False(store.GetEvent(ev.Id)!.IsDeleted);
        Assert.True(store.CanRedoTrackEdit());
        store.RedoTrackEdit(Guid.NewGuid(), Actor);
        Assert.True(store.GetTrack(rig.Id(5))!.IsDeleted);
    }

    // ---------------------------------------------------------------- events that point at an edited track

    private static Event LocatedEvent(Guid track, long frame) => Kit.Event(frame: frame) with
    {
        Location = Known.Of(new PitchPoint(10, 20)),
        LocationSource = Known.Of(Source.Inferred),
        LocationTrackId = Known.Of(track),
        LocationFrame = Known.Of(frame),
        LocationConfidence = Known.Of(0.8),
    };

    [Fact]
    public async Task An_inferred_event_location_follows_its_point_when_tracks_are_merged_or_split()
    {
        using var rig = await Rig.CreateAsync();
        var store = rig.Store;
        var onAbsorbed = LocatedEvent(rig.Id(5), 250);
        var early = LocatedEvent(rig.Id(1), 20);
        var late = LocatedEvent(rig.Id(1), 80);
        foreach (var ev in new[] { onAbsorbed, early, late }) store.CreateEvent(Kit.Create(ev));

        store.MergeTracks(Merge(rig.Id(2), rig.Id(5)));
        Assert.Equal(rig.Id(2), store.GetEvent(onAbsorbed.Id)!.LocationTrackId.Value);

        var newId = Guid.NewGuid();
        store.SplitTrack(Split(rig.Id(1), 60, newId));
        Assert.Equal(rig.Id(1), store.GetEvent(early.Id)!.LocationTrackId.Value);
        Assert.Equal(newId, store.GetEvent(late.Id)!.LocationTrackId.Value);
        Assert.Equal(new PitchPoint(10, 20), store.GetEvent(late.Id)!.Location.Value); // the position itself is not touched
    }

    [Fact]
    public async Task Deleting_a_track_invalidates_the_inferred_locations_that_came_from_it_and_queues_them()
    {
        using var rig = await Rig.CreateAsync();
        var store = rig.Store;
        var ev = LocatedEvent(rig.Id(4), 350);
        store.CreateEvent(Kit.Create(ev));
        var before = Dump(rig.Path);

        store.DeleteTrack(Delete(rig.Id(4)));

        var changed = store.GetEvent(ev.Id)!;
        Assert.Equal(UnknownReason.MissingData, changed.Location.Reason);
        Assert.Equal(UnknownReason.MissingData, changed.LocationTrackId.Reason);
        Assert.Contains(ev.Id, store.ListRelocationQueue());

        store.UndoTrackEdit(Guid.NewGuid(), Actor);
        Assert.Equal(before, Dump(rig.Path));
        Assert.DoesNotContain(ev.Id, store.ListRelocationQueue());
    }


    // ---------------------------------------------------------------- R1 review: three imports, refusal on a person's boxes, deleted tracks, shared undo groups

    private static void PersonBox(ProjectStore store, Guid track, long frame) => store.SetTrackPoint(track, frame, new ImageBox(1, 2, 30, 40), new ImagePoint(15, 40), Actor);

    [Fact]
    public async Task A_named_track_that_keeps_a_persons_box_is_still_one_identity_after_the_second_proposal_was_accepted_and_a_third_run_is_imported()
    {
        using var rig = await Rig.CreateAsync();
        var store = rig.Store;
        var first = rig.Id(1);
        store.EditTrackIdentity(Identity(first, Known.Of(TrackRole.Player), Known.Of(Kit.Home)));
        PersonBox(store, first, 120); // frame 120 is not covered by cv track 1 (0-99) of the next runs

        await rig.ImportAsync("run2", 2);
        var proposal2 = Assert.Single(store.ListIdentityProposals(Kit.VideoId), p => p.PinnedTrackId == first);
        store.ResolveIdentityProposal(Resolve(first, proposal2.NewTrackId, accept: true));
        var second = proposal2.NewTrackId;
        Assert.True(store.GetTrack(first)!.IsPinned); // it holds the person's box: no import may remove it
        Assert.True(store.GetTrack(first)!.IsDeleted);

        await rig.ImportAsync("run3", 4);

        // The replaced track is out of the matching: the third run's track is a clear proposal for the accepted one, and nothing is flagged for ever.
        var proposals = store.ListIdentityProposals(Kit.VideoId);
        var proposal3 = Assert.Single(proposals, p => p.PinnedTrackId == second);
        Assert.Equal(rig.Id(1), proposal3.NewTrackId);
        Assert.DoesNotContain(proposals, p => p.PinnedTrackId == first);
        Assert.False(store.GetTrack(second)!.NeedsReview);
        Assert.False(store.GetTrack(first)!.NeedsReview);
        Assert.Contains(Source.Human, store.ListTrackPoints(first).Select(p => p.Source)); // the person's box is still there
    }

    [Fact]
    public async Task A_deleted_track_that_keeps_a_persons_box_does_not_come_back_silently_after_the_second_proposal_was_accepted_and_a_third_run_is_imported()
    {
        using var rig = await Rig.CreateAsync();
        var store = rig.Store;
        var first = rig.Id(4);
        PersonBox(store, first, 450); // not covered by cv track 4 (300-399)
        store.DeleteTrack(Delete(first));

        await rig.ImportAsync("run2", 2);
        var proposal2 = Assert.Single(store.ListAllIdentityProposals(Kit.VideoId), p => p.PinnedTrackId == first);
        store.ResolveIdentityProposal(Resolve(first, proposal2.NewTrackId, accept: true));
        var second = proposal2.NewTrackId;
        Assert.True(store.GetTrack(second)!.IsDeleted);
        Assert.True(store.GetTrack(first)!.IsPinned);

        await rig.ImportAsync("run3", 4);

        var proposal3 = Assert.Single(store.ListAllIdentityProposals(Kit.VideoId), p => p.PinnedTrackId == second);
        Assert.Equal(rig.Id(4), proposal3.NewTrackId); // the person who was deleted is offered again as a proposal to decide, never as a plain visible track
        Assert.DoesNotContain(store.ListAllIdentityProposals(Kit.VideoId), p => p.PinnedTrackId == first);
    }

    [Fact]
    public async Task Accepting_is_refused_when_the_old_track_holds_a_persons_box_in_a_frame_the_new_track_covers_and_nothing_changes()
    {
        using var rig = await Rig.CreateAsync();
        var store = rig.Store;
        var old = rig.Id(1);
        store.EditTrackIdentity(Identity(old, Known.Of(TrackRole.Player), Known.Of(Kit.Home)));
        PersonBox(store, old, 50); // cv track 1 of the next run covers frames 0-99
        await rig.ImportAsync("run2", 2);
        var proposal = Assert.Single(store.ListIdentityProposals(Kit.VideoId), p => p.PinnedTrackId == old);
        var before = Dump(rig.Path);
        var auditBefore = store.ListAudit().Count;

        var refusal = Refused(() => store.ResolveIdentityProposal(Resolve(old, proposal.NewTrackId, accept: true)));

        Assert.Equal(StorageErrorCodes.ProposalHumanPoints, refusal.Code);
        Assert.Equal(before, Dump(rig.Path));
        Assert.Equal(auditBefore, store.ListAudit().Count);
        Assert.Single(store.ListIdentityProposals(Kit.VideoId), p => p.PinnedTrackId == old); // still open: it can be rejected
        store.ResolveIdentityProposal(Resolve(old, proposal.NewTrackId, accept: false));
        Assert.DoesNotContain(store.ListIdentityProposals(Kit.VideoId), p => p.PinnedTrackId == old);
    }

    [Fact]
    public async Task A_deleted_track_that_fits_two_new_tracks_is_flagged_for_review_but_one_that_is_not_seen_again_is_not()
    {
        using var rig = await Rig.CreateAsync();
        var store = rig.Store;
        var merged = rig.Id(2);
        store.MergeTracks(Merge(merged, rig.Id(5)));
        store.DeleteTrack(Delete(merged)); // 100-299: the next run has two tracks there (100-199 and 200-299)
        var gone = rig.Id(6);
        store.DeleteTrack(Delete(gone));

        await rig.ImportAsync("run2", 2);

        Assert.DoesNotContain(store.ListAllIdentityProposals(Kit.VideoId), p => p.PinnedTrackId == merged);
        Assert.True(store.GetTrack(merged)!.NeedsReview); // domain-v1 section 6.3: no clear match is not a deletion that holds
        Assert.True(store.GetTrack(merged)!.IsDeleted);
        Assert.Contains(store.ListAllIdentityProposals(Kit.VideoId), p => p.PinnedTrackId == gone); // seen once: a proposal to decide
        Assert.False(store.GetTrack(gone)!.NeedsReview);

        // Nothing of the run is near it any more: a deleted track that is not seen again is not flagged (there is nothing that came back).
        await rig.ImportAsync("run3", 900);
        Assert.False(store.GetTrack(gone)!.NeedsReview);
    }

    [Fact]
    public async Task A_repeated_command_id_answers_with_the_undo_group_stored_the_first_time()
    {
        using var rig = await Rig.CreateAsync();
        var store = rig.Store;
        var command = Guid.NewGuid();
        var group = Guid.NewGuid();
        store.DeleteTrack(new DeleteTrackCommand(command, group, Actor, rig.Id(4)));

        var again = store.DeleteTrack(new DeleteTrackCommand(command, Guid.NewGuid(), Actor, rig.Id(4)));

        Assert.Equal(CommandOutcome.Duplicate, again.Outcome);
        Assert.Equal(group, again.UndoGroupId);
    }

    [Fact]
    public async Task A_track_edit_and_a_tagging_command_that_share_an_undo_group_id_never_make_either_undo_fail()
    {
        using var rig = await Rig.CreateAsync();
        var store = rig.Store;
        var shared = Guid.NewGuid();
        var ev = Kit.Event(frame: 5);
        store.CreateEvent(Kit.Create(ev, shared));
        store.DeleteTrack(new DeleteTrackCommand(Guid.NewGuid(), shared, Actor, rig.Id(4)));

        var undone = store.Undo(Guid.NewGuid(), Actor); // tagging takes the event only; the track entry is not its business and is not "corrupt"

        Assert.Contains(ev.Id, undone.EventIds);
        Assert.True(store.GetTrack(rig.Id(4))!.IsDeleted);
        Assert.True(store.CanUndoTrackEdit());
        store.UndoTrackEdit(Guid.NewGuid(), Actor);
        Assert.False(store.GetTrack(rig.Id(4))!.IsDeleted);
        Assert.True(store.GetEvent(ev.Id)!.IsDeleted); // the event is still undone
        store.Redo(Guid.NewGuid(), Actor);
        Assert.False(store.GetEvent(ev.Id)!.IsDeleted);
        Assert.True(store.CanRedoTrackEdit()); // the undone track edit is still redoable
    }

    // ---------------------------------------------------------------- schema v6 (acceptance 9)

    private static string RawRows(string path, string sql)
    {
        using var raw = new SqliteConnection($"Data Source={path};Mode=ReadOnly;Pooling=False");
        raw.Open();
        using var command = raw.CreateCommand();
#pragma warning disable CA2100 // the SQL texts are constants of the tests below
        command.CommandText = sql;
#pragma warning restore CA2100
        using var reader = command.ExecuteReader();
        var text = new StringBuilder();
        while (reader.Read())
        {
            for (var i = 0; i < reader.FieldCount; i++) text.Append(reader.IsDBNull(i) ? "~" : Convert.ToString(reader.GetValue(i), CultureInfo.InvariantCulture)).Append('|');
            text.Append('\n');
        }

        return text.ToString();
    }

    /// <summary>
    /// A project written by the previous build: a REAL file of schema v5 (the first five embedded steps, no later column or table), with tagging (events, a playlist, an undone command) and the old track commands
    /// in its audit log. It opens with the normal plan: every audit row and the sequence are kept, and the new track commands and both undo histories work on it.
    /// </summary>
    [Fact]
    public async Task A_real_v5_project_opens_with_every_audit_row_and_its_sequence_and_the_new_track_commands_work()
    {
        await Task.CompletedTask;
        using var temp = new TempFolder();
        var path = temp.File("v5.sptb");
        var v5 = new ProjectStoreOptions { SchemaPlan = [.. SchemaSteps.Embedded.Take(5)] };
        var trackId = Guid.NewGuid();
        using (var created = ProjectStore.Create(path, v5))
        {
            Assert.Equal(5, created.GetProjectInfo().SchemaVersion);
            Kit.Seed(created);
        }

        // One run and one track written as the v5 import wrote them (test code only: a v5 file has no column the current import writes).
#pragma warning disable CA2100 // test code: the SQL is built from ids made in this test
        using (var raw = new SqliteConnection($"Data Source={path};Pooling=False"))
        {
            raw.Open();
            using var command = raw.CreateCommand();
            var runId = Guid.NewGuid();
            const string emptyManifest = "{}";
            command.CommandText = $"""
                insert into cv_runs(id, video_id, manifest_json, contract_version, imported_at, imported_by, status, frames_start, frames_end, team_a, team_a_unk, team_b, team_b_unk)
                    values ('{runId:D}', '{Kit.VideoId.Hex}', '{emptyManifest}', 'cv-io-v1', '2026-12-01T00:00:00.0000000+00:00', 'test', 'Completed', 0, 99, '{Kit.Home:D}', null, '{Kit.Away:D}', null);
                insert into tracks(id, video_id, cv_run_id, cv_track_id, is_pinned, needs_review, role, role_unk, team_id, team_id_unk, team_confidence, team_confidence_unk, kit_l, kit_a, kit_b, kit_unk,
                                   player_id, player_id_unk, identity_source, source, confidence, confidence_unk)
                    values ('{trackId:D}', '{Kit.VideoId.Hex}', '{runId:D}', 1, 0, 0, 'Player', null, '{Kit.Home:D}', null, 0.9, null, null, null, null, 'NotTagged', null, 'NotTagged', 'Cv', 'Cv', null, 'NotApplicable');
                """;
            command.ExecuteNonQuery();
            // The track commands of that build wrote audit rows of kind 'Event' without an undo group (the current build cannot run them on a v5 file, so the rows are written as they were).
            var snapshotBefore = "{\"id\":\"" + trackId.ToString("D") + "\"}";
            var snapshotAfter = "{\"id\":\"" + trackId.ToString("D") + "\",\"x\":1}";
            foreach (var name in new[] { "SetTrackIdentity", "SetTrackPoint" })
            {
                command.CommandText = $"""
                    insert into audit_entries(at, actor, command, command_id, undo_group_id, entity_id, before_json, after_json, undo_state, undone_by_seq, entity_kind)
                        values ('2026-12-01T00:00:01.0000000+00:00', 'test', '{name}', '{Guid.NewGuid():D}', null, '{trackId:D}', '{snapshotBefore}', '{snapshotAfter}', 'None', null, 'Event');
                    """;
                command.ExecuteNonQuery();
            }

            for (var frame = 0; frame < 100; frame++)
            {
                command.CommandText = $"""
                    insert into track_points(track_id, frame, x1, y1, x2, y2, foot_x, foot_y, pitch_x, pitch_y, pitch_unk, in_pitch, in_pitch_unk, source, confidence, confidence_unk)
                        values ('{trackId:D}', {frame}, {100 + frame}, 200, {150 + frame}, 280, {125 + frame}, 280, null, null, 'NoCalibration', null, 'NotApplicable', 'Cv', 0.9, null);
                    """;
                command.ExecuteNonQuery();
            }
        }

#pragma warning restore CA2100
        var firstEvent = Kit.Event(frame: 5);
        var secondEvent = Kit.Event(frame: 25);
        var playlist = Guid.NewGuid();
        using (var old = ProjectStore.Open(path, v5))
        {
            old.CreateEvent(Kit.Create(firstEvent));
            old.CreateEvent(Kit.Create(secondEvent));
            old.CreatePlaylist(new CreatePlaylistCommand(Guid.NewGuid(), Guid.NewGuid(), Actor, playlist, "Goals"));
            old.AddPlaylistItems(new AddPlaylistItemsCommand(Guid.NewGuid(), Guid.NewGuid(), Actor, playlist, [firstEvent.Id]));
            old.Undo(Guid.NewGuid(), Actor); // the playlist item is undone: a row with undo_state 'Undone' and undone_by_seq
        }

        const string AuditSql = "select * from audit_entries order by seq";
        var auditBefore = RawRows(path, AuditSql);
        var sequenceBefore = RawRows(path, "select name, seq from sqlite_sequence where name = 'audit_entries'");
        var rowCount = auditBefore.Count(ch => ch == '\n');
        Assert.True(rowCount >= 8);
        Assert.Contains("|Playlist|", auditBefore, StringComparison.Ordinal);
        Assert.Contains("|Undone|", auditBefore, StringComparison.Ordinal);
        Assert.Contains("SetTrackPoint", auditBefore, StringComparison.Ordinal);

        using var migrated = ProjectStore.Open(path); // the normal plan: step 6 runs
        Assert.Equal(6, migrated.GetProjectInfo().SchemaVersion);
        Assert.Equal(path + ".bak-5", migrated.MigrationBackupPath);
        Assert.True(migrated.CheckIntegrity().IsOk);
        Assert.Equal(0, migrated.CheckIntegrity().ForeignKeyViolations);
        Assert.Equal("", RawRows(path, "pragma foreign_key_check"));
        Assert.Equal(auditBefore, RawRows(path, AuditSql)); // every column of every row, the undo state and undone_by_seq included
        Assert.Equal(sequenceBefore, RawRows(path, "select name, seq from sqlite_sequence where name = 'audit_entries'"));

        var track = migrated.GetTrack(trackId)!;
        Assert.False(track.IsDeleted);
        Assert.Equal(UnknownReason.MissingData, track.CvTeamLabel.Reason);
        Assert.Equal(100, migrated.ListTrackPoints(trackId).Count);
        Assert.Equal(2, migrated.ListEvents(Kit.MatchId).Count);

        // The history written by the old build still works (redo of the undone playlist item), and the new commands continue the sequence.
        migrated.Redo(Guid.NewGuid(), Actor);
        Assert.Single(migrated.GetPlaylist(playlist)!.Entries);
        var lastSeq = migrated.ListAudit().Max(a => a.Seq);
        var deleted = migrated.DeleteTrack(Delete(trackId));
        Assert.Equal(CommandOutcome.Applied, deleted.Outcome);
        Assert.True(migrated.GetTrack(trackId)!.IsDeleted);
        Assert.Equal(lastSeq + 1, migrated.ListAudit().Max(a => a.Seq));
        Assert.Contains(migrated.ListAudit(), a => a.Command == "DeleteTrack");
        migrated.UndoTrackEdit(Guid.NewGuid(), Actor);
        Assert.False(migrated.GetTrack(trackId)!.IsDeleted);
        Assert.True(migrated.CheckIntegrity().IsOk);
    }
}
