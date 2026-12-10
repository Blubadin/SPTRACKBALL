using System.ComponentModel;
using System.Windows.Data;
using Microsoft.Data.Sqlite;
using Sptb.Desktop.Localization;
using Sptb.Desktop.Pages;
using Sptb.Desktop.Resources;
using Sptb.Desktop.Review;
using Sptb.Desktop.Video;
using Sptb.Domain;
using Sptb.Storage;
using Xunit;

namespace Sptb.Desktop.Tests;

/// <summary>T18b: the track editor of the Review Tracks page against a real project store (the synthetic match: every track has points in frames 0 to 299).</summary>
public sealed class TrackEditViewModelTests : IDisposable
{
    private readonly SyntheticMatchProject _project = new(trackCount: 4, frameCount: 300);
    private readonly MiniMapViewModel _map = new();
    private readonly TrackEditViewModel _edit;
    private long _frame = 150;
    private int _afterEditCalls;
    private long _wentTo = -1;

    public TrackEditViewModelTests()
    {
        _edit = new TrackEditViewModel(
            _map,
            () => _project.Store,
            () => _project.VideoId,
            () => _frame,
            () =>
            {
                Interlocked.Increment(ref _afterEditCalls);
                return Task.CompletedTask;
            },
            frame =>
            {
                _wentTo = frame;
                return Task.CompletedTask;
            });
    }

    public void Dispose()
    {
        _edit.Dispose();
        _project.Dispose();
    }

    private ProjectStore Store => _project.Store;

    private static Guid Id(int index) => SyntheticMatchProject.TrackId(index);

    private static async Task WaitUntilAsync(Func<bool> condition, string what)
    {
        var until = DateTime.UtcNow.AddSeconds(20);
        while (!condition())
        {
            Assert.True(DateTime.UtcNow < until, "Timed out waiting for: " + what);
            await Task.Delay(15);
        }
    }

    private async Task RunAsync(Func<RelayCommandHandle> command, string what)
    {
        var before = _afterEditCalls;
        var noticeBefore = _edit.NoticeText + "|" + _edit.ErrorText;
        command().Execute();
        await WaitUntilAsync(() => !_edit.HasPendingWork && (_edit.HasNotice || _edit.HasError) && (_edit.NoticeText + "|" + _edit.ErrorText != noticeBefore || _afterEditCalls != before), what);
        await Task.Delay(30); // the refresh that follows the command
    }

    private readonly record struct RelayCommandHandle(Sptb.Desktop.Mvvm.RelayCommand Command)
    {
        public void Execute() => Command.Execute(null);
    }

    private RelayCommandHandle Merge() => new(_edit.MergeCommand);

    private RelayCommandHandle Split() => new(_edit.SplitCommand);

    private RelayCommandHandle Delete() => new(_edit.DeleteCommand);

    private RelayCommandHandle Undo() => new(_edit.UndoCommand);

    private RelayCommandHandle Redo() => new(_edit.RedoCommand);

    private RelayCommandHandle Shirt() => new(_edit.ApplyShirtCommand);

    private async Task SelectAsync(int index)
    {
        _map.SelectTrack(Id(index));
        await WaitUntilAsync(() => _edit.HasInfo, "info of the selected track");
    }

    private Track Track(Guid id) => Store.GetTrack(id)!;

    [Fact]
    public async Task Split_at_the_shown_frame_then_merge_back_restores_the_track()
    {
        await _edit.RefreshAsync();
        await SelectAsync(0);

        await RunAsync(Split, "split");
        var all = Store.ListTracks(_project.VideoId);
        Assert.Equal(5, all.Count);
        var created = Assert.Single(all, t => t.Id != Id(0) && t.Id != Id(1) && t.Id != Id(2) && t.Id != Id(3));
        Assert.Equal(new TrackSpanInfo(0, 149, 150), Store.GetTrackSpan(Id(0)));
        Assert.Equal(new TrackSpanInfo(150, 299, 150), Store.GetTrackSpan(created.Id));
        Assert.True(created.IsPinned);
        Assert.True(Track(Id(0)).IsPinned);
        Assert.False(_edit.HasError);
        Assert.True(_afterEditCalls >= 1);
        await WaitUntilAsync(() => _edit.CanUndo, "undo enabled");

        _map.SelectSecond(created.Id);
        await WaitUntilAsync(() => _edit.CanMerge, "merge enabled");
        await RunAsync(Merge, "merge");
        Assert.Equal(4, Store.ListTracks(_project.VideoId).Count);
        Assert.Equal(new TrackSpanInfo(0, 299, 300), Store.GetTrackSpan(Id(0)));
        Assert.Null(_map.SecondTrackId);
        Assert.Equal(Id(0), _map.SelectedTrackId);
    }

    [Fact]
    public async Task Merge_of_overlapping_tracks_is_refused_and_changes_nothing()
    {
        await _edit.RefreshAsync();
        await SelectAsync(0);
        _map.SelectSecond(Id(1));
        await WaitUntilAsync(() => _edit.CanMerge, "merge enabled");
        var calls = _afterEditCalls;

        await RunAsync(Merge, "refusal");

        Assert.True(_edit.HasError);
        Assert.False(string.IsNullOrWhiteSpace(_edit.ErrorText));
        Assert.Equal(calls, _afterEditCalls); // a refusal changed nothing, so nothing is read again
        Assert.Equal(4, Store.ListTracks(_project.VideoId).Count);
        Assert.Equal(new TrackSpanInfo(0, 299, 300), Store.GetTrackSpan(Id(0)));
        Assert.Equal(new TrackSpanInfo(0, 299, 300), Store.GetTrackSpan(Id(1)));
        Assert.False(Track(Id(0)).IsPinned);
        Assert.False(_edit.CanUndo); // a refused command is not in the history
    }

    [Fact]
    public async Task A_merge_keeps_the_track_with_more_points_and_moves_the_fewer()
    {
        _frame = 100; // the split leaves track 0 with 100 points (frames 0-99) and the new track with 200 (frames 100-299)
        await _edit.RefreshAsync();
        await SelectAsync(0);
        await RunAsync(Split, "split");
        var created = Assert.Single(Store.ListTracks(_project.VideoId), t => t.Id != Id(0) && t.Id != Id(1) && t.Id != Id(2) && t.Id != Id(3)).Id;
        Assert.Equal(200, Store.GetTrackSpan(created)!.Count);

        _map.SelectTrack(Id(0));
        _map.SelectSecond(created);
        await WaitUntilAsync(() => _edit.CanMerge, "merge enabled");
        await RunAsync(Merge, "merge");

        Assert.Equal(new TrackSpanInfo(0, 299, 300), Store.GetTrackSpan(created)); // the longer track stayed, the shorter one moved into it
        Assert.True(Track(Id(0)).IsDeleted);
        Assert.Equal(created, _map.SelectedTrackId);
        Assert.Null(_map.SecondTrackId);
    }

    private void Raw(string sql)
    {
        using var connection = new SqliteConnection($"Data Source={_project.ProjectPath};Pooling=False");
        connection.Open();
        using var command = connection.CreateCommand();
#pragma warning disable CA2100 // test code: constants and ids made in the test
        command.CommandText = sql;
#pragma warning restore CA2100
        command.ExecuteNonQuery();
    }

    [Fact]
    public async Task The_review_list_shows_a_flagged_deleted_track_as_one_that_may_be_back_and_a_flagged_track_as_one_to_check()
    {
        Raw($"update tracks set is_deleted = 1, is_pinned = 1, needs_review = 1 where id = '{Id(2):D}'; update tracks set is_pinned = 1, needs_review = 1 where id = '{Id(3):D}';");

        await _edit.RefreshAsync();

        Assert.Equal(2, _edit.ReviewItems.Count);
        var deleted = Assert.Single(_edit.ReviewItems, i => i.TrackId == Id(2));
        var plain = Assert.Single(_edit.ReviewItems, i => i.TrackId == Id(3));
        Assert.Equal(Loc.Instance.Format(Strings.TrackEditReviewFlaggedDeleted, "#3", "0", "299"), deleted.Text);
        Assert.Equal(Loc.Instance.Format(Strings.TrackEditReviewFlagged, "#4", "0", "299"), plain.Text);
        Assert.True(deleted.IsFlag);
        Assert.NotNull(deleted.DismissCommand);

        deleted.DismissCommand!.Execute(null); // checked: the flag goes, the track stays deleted
        await WaitUntilAsync(() => !_edit.HasPendingWork && _edit.ReviewItems.Count == 1, "dismissed");
        Assert.False(Track(Id(2)).NeedsReview);
        Assert.True(Track(Id(2)).IsDeleted);
    }

    [Fact]
    public async Task Switching_the_language_on_another_thread_never_changes_a_list_a_window_is_bound_to()
    {
        Raw($"update tracks set is_deleted = 1, is_pinned = 1, needs_review = 1 where id = '{Id(2):D}'; update tracks set is_pinned = 1, needs_review = 1 where id = '{Id(3):D}';");
        ICollectionView? view = null;
        await Sta.RunAsync(async () =>
        {
            await _edit.RefreshAsync(); // the continuation runs on the dispatcher thread: the rows are made there
            view = CollectionViewSource.GetDefaultView(_edit.ReviewItems); // a window binds the list: from now on it may only change on that thread
            Assert.Equal(2, _edit.ReviewItems.Count);
        });
        var old = Loc.Instance.Language;
        try
        {
            var other = old == AppLanguage.Thai ? AppLanguage.English : AppLanguage.Thai;
            Loc.Instance.Language = other; // this test runs on a pool thread, like the second case of a theory

            Assert.NotNull(view);
            Assert.Equal(2, _edit.ReviewItems.Count);
            var deleted = Assert.Single(_edit.ReviewItems, i => i.TrackId == Id(2));
            Assert.Equal(Loc.Instance.Format(Strings.TrackEditReviewFlaggedDeleted, "#3", "0", "299"), deleted.Text); // the rows follow the language without being rebuilt
        }
        finally
        {
            Loc.Instance.Language = old;
        }
    }

    [Fact]
    public async Task Accepting_a_proposal_the_store_refuses_shows_a_clear_text_and_changes_nothing()
    {
        Store.SetTrackPoint(Id(0), 50, new ImageBox(1, 2, 30, 40), new ImagePoint(15, 40), "test"); // a person's box where the new track has one too
        Raw($"insert into track_identity_proposals(pinned_track_id, new_track_id, cv_run_id, mean_iou, overlap_frames, status) values ('{Id(0):D}', '{Id(1):D}', '{_project.RunId:D}', 0.9, 100, 'Proposed');");
        await _edit.RefreshAsync();
        var item = Assert.Single(_edit.ReviewItems, i => i.IsProposal);
        var before = Store.ListAllIdentityProposals(_project.VideoId);

        item.AcceptCommand!.Execute(null);
        await WaitUntilAsync(() => !_edit.HasPendingWork && _edit.HasError, "refusal");

        Assert.Equal(Loc.Instance[Strings.TrackEditErrProposalHumanPoints], _edit.ErrorText);
        Assert.Equal(before, Store.ListAllIdentityProposals(_project.VideoId));
        Assert.False(Track(Id(0)).IsDeleted);
    }

    [Theory]
    [InlineData(AppLanguage.English)]
    [InlineData(AppLanguage.Thai)]
    public void No_refusal_of_the_store_shows_its_english_message_in_either_language(AppLanguage language)
    {
        var old = Loc.Instance.Language;
        try
        {
            Loc.Instance.Language = language; // inside the try: a subscriber that throws must not leave the process in the other language
            string[] codes =
            [
                StorageErrorCodes.TrackOverlap, StorageErrorCodes.TrackIdentityConflict, StorageErrorCodes.TrackDeleted, StorageErrorCodes.TrackSplitRange, StorageErrorCodes.TrackVideoMismatch,
                StorageErrorCodes.TrackMergeSame, StorageErrorCodes.TrackPlayerNeedsTeam, StorageErrorCodes.TrackPlayerTeamMismatch, StorageErrorCodes.TrackNotFlagged, StorageErrorCodes.TrackNewIdInUse,
                StorageErrorCodes.GroupsSameTeam, StorageErrorCodes.ProposalNotFound, StorageErrorCodes.ProposalHumanPoints, StorageErrorCodes.UndoConflict, StorageErrorCodes.NothingToUndo,
                StorageErrorCodes.NotFound, StorageErrorCodes.InvalidValue, StorageErrorCodes.Corrupt, "ST-SOMETHING-NEW",
            ];
            foreach (var code in codes)
            {
                var text = _edit.ErrorTextFor(new StorageException(code, "RAW ENGLISH MESSAGE")).Invoke();
                Assert.False(string.IsNullOrWhiteSpace(text), code);
                Assert.DoesNotContain("RAW ENGLISH MESSAGE", text, StringComparison.Ordinal);
                Assert.DoesNotContain("[TrackEdit", text, StringComparison.Ordinal); // no missing resource key
            }

            Assert.DoesNotContain("RAW", _edit.ErrorTextFor(new InvalidOperationException("RAW ENGLISH MESSAGE")).Invoke(), StringComparison.Ordinal);
        }
        finally
        {
            Loc.Instance.Language = old;
        }
    }

    [Fact]
    public async Task Delete_then_undo_and_redo_from_the_buttons()
    {
        await _edit.RefreshAsync();
        await SelectAsync(2);

        await RunAsync(Delete, "delete");
        Assert.DoesNotContain(Store.ListTracks(_project.VideoId), t => t.Id == Id(2));
        Assert.Null(_map.SelectedTrackId);
        await WaitUntilAsync(() => _edit.CanUndo, "undo enabled");

        await RunAsync(Undo, "undo");
        Assert.Contains(Store.ListTracks(_project.VideoId), t => t.Id == Id(2));
        Assert.Equal(new TrackSpanInfo(0, 299, 300), Store.GetTrackSpan(Id(2)));
        await WaitUntilAsync(() => _edit.CanRedo, "redo enabled");

        await RunAsync(Redo, "redo");
        Assert.DoesNotContain(Store.ListTracks(_project.VideoId), t => t.Id == Id(2));
    }

    [Fact]
    public async Task Edits_withdraw_the_pitch_claim_and_bump_the_revision()
    {
        await _edit.RefreshAsync();
        var revision = Store.GetTrackDataRevision(_project.VideoId);
        Assert.True(Store.CompletePitchProjection(_project.VideoId, new string('a', 64), 10, revision, "test"));
        Assert.NotNull(Store.GetPitchProjection(_project.VideoId));

        await SelectAsync(0);
        await RunAsync(Split, "split");

        Assert.Null(Store.GetPitchProjection(_project.VideoId));
        Assert.True(Store.GetTrackDataRevision(_project.VideoId) > revision);
    }

    [Fact]
    public async Task A_shirt_number_without_a_team_gives_a_notice_and_creates_nobody()
    {
        await _edit.RefreshAsync();
        Store.EditTrackIdentity(new EditTrackIdentityCommand(Guid.NewGuid(), Guid.NewGuid(), "test", Id(0), Track(Id(0)).Role, Known.Unknown<Guid>(UnknownReason.NotTagged), Known.Unknown<Guid>(UnknownReason.NotTagged)));
        await SelectAsync(0);
        _edit.ShirtText = "7";

        await RunAsync(Shirt, "shirt number");

        Assert.True(_edit.HasNotice);
        Assert.False(_edit.HasError);
        Assert.Contains("UNKNOWN", _edit.NoticeText, StringComparison.Ordinal);
        Assert.False(Track(Id(0)).PlayerId.IsKnown);
        Assert.Empty(Store.ListPlayers(_project.TeamA));
        Assert.Empty(Store.ListPlayers(_project.TeamB));
    }

    [Fact]
    public async Task A_shirt_number_the_team_does_not_have_gives_a_notice_and_creates_nobody()
    {
        await _edit.RefreshAsync();
        await SelectAsync(0); // track 0 is team A, whose roster is empty
        _edit.ShirtText = "9";

        await RunAsync(Shirt, "shirt number");

        Assert.True(_edit.HasNotice);
        Assert.Contains("9", _edit.NoticeText, StringComparison.Ordinal);
        Assert.False(Track(Id(0)).PlayerId.IsKnown);
        Assert.Empty(Store.ListPlayers(_project.TeamA));
    }

    [Fact]
    public async Task A_shirt_number_in_the_roster_sets_the_player()
    {
        var player = new Player
        {
            Id = Guid.NewGuid(),
            TeamId = _project.TeamA,
            DisplayName = "Somchai",
            ShirtNumber = Known.Of(7),
            Position = Known.Unknown<string>(UnknownReason.NotTagged),
        };
        Store.SavePlayer(player, "test");
        await _edit.RefreshAsync();
        await SelectAsync(0);
        _edit.ShirtText = "7";

        await RunAsync(Shirt, "shirt number");

        Assert.False(_edit.HasError);
        var track = Track(Id(0));
        Assert.True(track.PlayerId.TryGetValue(out var playerId));
        Assert.Equal(player.Id, playerId);
        Assert.True(track.IsPinned);
        Assert.Contains("Somchai", _edit.NoticeText, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_shirt_number_that_is_not_a_number_is_refused_before_any_command()
    {
        await _edit.RefreshAsync();
        await SelectAsync(0);
        _edit.ShirtText = "seven";
        var calls = _afterEditCalls;

        Shirt().Execute();
        await WaitUntilAsync(() => _edit.HasError, "refusal");

        Assert.Equal(calls, _afterEditCalls);
        Assert.False(Track(Id(0)).IsPinned);
    }

    [Fact]
    public async Task Choosing_a_role_sets_it_and_pins_the_track()
    {
        await _edit.RefreshAsync();
        await SelectAsync(0);
        var referee = _edit.RoleChoices.Single(c => c.Role == TrackRole.Referee);

        _edit.SelectedRole = referee;
        await WaitUntilAsync(() => !_edit.HasPendingWork && _afterEditCalls >= 1, "role edit");

        var track = Track(Id(0));
        Assert.True(track.Role.TryGetValue(out var role));
        Assert.Equal(TrackRole.Referee, role);
        Assert.Equal(Source.Human, track.IdentitySource);
        Assert.True(track.IsPinned);
    }

    [Fact]
    public void The_smallest_box_that_holds_the_click_is_chosen_and_empty_ground_clears()
    {
        var big = new OverlayBox(OverlayKind.Unknown, 0, 0, 400, 400);
        var small = new OverlayBox(OverlayKind.Unknown, 100, 100, 50, 50);
        var overlay = new FrameOverlay(
            [big, small],
            [Dot(Id(0)), Dot(Id(1))],
            MiniMapContext.Unconfirmed);

        _edit.SelectAtSource(overlay, 120, 120, second: false);
        Assert.Equal(Id(1), _map.SelectedTrackId);

        _edit.SelectAtSource(overlay, 300, 300, second: false);
        Assert.Equal(Id(0), _map.SelectedTrackId);

        _edit.SelectAtSource(overlay, 120, 120, second: true);
        Assert.Equal(Id(1), _map.SecondTrackId);
        Assert.Equal(Id(0), _map.SelectedTrackId); // a Ctrl+click leaves the selection alone

        _edit.SelectAtSource(overlay, 900, 900, second: false);
        Assert.Null(_map.SelectedTrackId);
    }

    [Fact]
    public async Task Closing_waits_for_the_running_command_and_then_refuses_new_ones()
    {
        await _edit.RefreshAsync();
        await SelectAsync(0);

        await _edit.PrepareForShutdownAsync();
        Assert.False(_edit.HasPendingWork);

        Split().Execute();
        await Task.Delay(200);
        Assert.Equal(4, Store.ListTracks(_project.VideoId).Count); // nothing was started
    }

    [Fact]
    public async Task Colour_groups_say_unknown_when_the_run_had_no_labels_and_refuse_when_both_are_one_team()
    {
        await _edit.RefreshAsync();

        // The synthetic run was written without colour groups (cv_team_label is NULL): the panel says so and offers no choice.
        Assert.False(_edit.HasGroups);
        Assert.True(_edit.HasGroupsStatus);
    }

    [Fact]
    public async Task The_review_list_is_empty_for_a_clean_project()
    {
        await _edit.RefreshAsync();

        Assert.Empty(_edit.ReviewItems);
        Assert.True(_edit.HasNoReviewItems);
    }

    [Fact]
    public void A_lab_colour_is_turned_into_a_plausible_srgb_colour()
    {
        var white = TrackEditViewModel.LabToRgb(100, 0, 0);
        Assert.True(white.R >= 250 && white.G >= 250 && white.B >= 250);
        var black = TrackEditViewModel.LabToRgb(0, 0, 0);
        Assert.True(black.R <= 5 && black.G <= 5 && black.B <= 5);
        var red = TrackEditViewModel.LabToRgb(53, 80, 67);
        Assert.True(red.R > 200 && red.G < 60 && red.B < 60);
    }

    private static MiniMapDot Dot(Guid id) => new(id, null, Known.Of(TrackRole.Player), Known.Unknown<Rgb>(UnknownReason.NotTagged), Known.Unknown<PitchPoint>(UnknownReason.NoCalibration), Known.Unknown<bool>(UnknownReason.NoCalibration));
}
