using System.ComponentModel;
using Sptb.Desktop.Localization;
using Sptb.Desktop.Present;
using Sptb.Desktop.Resources;
using Sptb.Desktop.Video;
using Sptb.Domain;
using Sptb.Media.Playback;
using Sptb.Storage;
using Xunit;

namespace Sptb.Desktop.Tests;

/// <summary>T11: the Present page (clip list, filters, playlists, playback and MP4 export) on a real project store with the test player.</summary>
public sealed class PresentPageViewModelTests
{
    private static async Task WaitUntilAsync(Func<bool> condition, int timeoutMs = 10_000)
    {
        var deadline = Environment.TickCount64 + timeoutMs;
        while (!condition())
        {
            Assert.True(Environment.TickCount64 < deadline, "Timed out waiting for the condition.");
            await Task.Delay(15);
        }
    }

    private static async Task<(PresentRig Rig, List<Event> Events)> RigWithEventsAsync()
    {
        var rig = await PresentRig.CreateAsync(activate: false);
        var events = new List<Event>
        {
            rig.AddEvent("SHOT", 100, team: rig.HomeId, outcome: "goal"),
            rig.AddEvent("PASS", 300, team: rig.AwayId),
            rig.AddEvent("SHOT", 500, team: rig.HomeId),
            rig.AddEvent("SHOT", 995, team: rig.HomeId),
        };
        await rig.Vm.ActivateAsync();
        return (rig, events);
    }

    // ------------------------------------------------------------------ clip list

    [Fact]
    public Task Activating_lists_the_events_of_the_active_match_in_frame_order_with_their_clip_ranges() => Sta.RunAsync(async () =>
    {
        var (rig, events) = await RigWithEventsAsync();
        using (rig)
        {
            Assert.Equal(events.Select(e => e.Id), rig.Vm.Clips.Select(c => c.Event.Id));
            Assert.Equal([(75L, 125L), (250L, 313L), (475L, 525L), (970L, 999L)], rig.Vm.Clips.Select(c => (c.StartFrame!.Value, c.EndFrame!.Value)));
            Assert.Equal(new FrameSpan(100, 100), rig.Store.GetEvent(events[0].Id)!.Span); // the stored span never carries the lead/lag
            Assert.Equal("00:04", rig.Vm.Clips[0].TimeText);
            Assert.Equal("00:20", rig.Vm.Clips[2].TimeText);
            Assert.False(rig.Vm.HasNoClips);
            Assert.All(rig.Vm.Clips, c => Assert.False(c.IsChecked));
        }
    });

    [Fact]
    public Task Filters_narrow_the_list_with_the_same_query_the_timeline_uses() => Sta.RunAsync(async () =>
    {
        var (rig, events) = await RigWithEventsAsync();
        using (rig)
        {
            rig.Vm.SelectedFilterCode = rig.Vm.FilterCodeOptions.Single(o => o.Code == "SHOT");
            await rig.Vm.FlushAsync();
            Assert.Equal([events[0].Id, events[2].Id, events[3].Id], rig.Vm.Clips.Select(c => c.Event.Id));

            rig.Vm.SelectedFilterTeam = rig.Vm.FilterTeamOptions.Single(o => o.TeamId == rig.AwayId);
            await rig.Vm.FlushAsync();
            Assert.Empty(rig.Vm.Clips);
            Assert.True(rig.Vm.HasNoClips);

            rig.Vm.ClearFiltersCommand.Execute(null);
            await rig.Vm.FlushAsync();
            Assert.Equal(4, rig.Vm.Clips.Count);

            rig.Vm.SelectedFilterOutcome = rig.Vm.FilterOutcomeOptions.Single(o => o.Outcome == "goal");
            await rig.Vm.FlushAsync();
            Assert.Equal([events[0].Id], rig.Vm.Clips.Select(c => c.Event.Id));
        }
    });

    [Fact]
    public Task A_deleted_event_is_not_in_the_clip_list() => Sta.RunAsync(async () =>
    {
        var (rig, events) = await RigWithEventsAsync();
        using (rig)
        {
            rig.Store.DeleteEvent(new DeleteEventCommand(Guid.NewGuid(), Guid.NewGuid(), "test", events[1].Id));
            await rig.Vm.ActivateAsync();

            Assert.DoesNotContain(rig.Vm.Clips, c => c.Event.Id == events[1].Id);
            Assert.Equal(3, rig.Vm.Clips.Count);
        }
    });

    // ------------------------------------------------------------------ playlists

    [Fact]
    public Task Checked_clips_go_into_a_new_playlist_in_list_order_and_the_order_survives_closing_and_opening_the_project() => Sta.RunAsync(async () =>
    {
        var (rig, events) = await RigWithEventsAsync();
        using (rig)
        {
            rig.Vm.PlaylistNameInput = "Goals";
            await rig.Vm.NewPlaylistCommand.ExecuteAsync();
            Assert.Equal("Goals", rig.Vm.SelectedPlaylist!.Name);
            Assert.False(rig.Vm.AddCheckedCommand.CanExecute(null)); // nothing checked yet

            rig.Vm.Clips[2].IsChecked = true;
            rig.Vm.Clips[0].IsChecked = true;
            rig.Vm.Clips[3].IsChecked = true;
            Assert.True(rig.Vm.AddCheckedCommand.CanExecute(null));
            await rig.Vm.AddCheckedCommand.ExecuteAsync();

            Assert.Equal([events[0].Id, events[2].Id, events[3].Id], rig.Vm.Items.Select(i => i.Entry.Event.Id));
            Assert.All(rig.Vm.Clips, c => Assert.False(c.IsChecked));

            await rig.ReopenProjectAsync();

            Assert.Equal("Goals", Assert.Single(rig.Vm.Playlists).Name);
            Assert.Equal("Goals", rig.Vm.SelectedPlaylist!.Name);
            Assert.Equal([events[0].Id, events[2].Id, events[3].Id], rig.Vm.Items.Select(i => i.Entry.Event.Id));
        }
    });

    [Fact]
    public Task The_same_clip_can_be_added_twice_and_an_empty_name_gets_a_numbered_name() => Sta.RunAsync(async () =>
    {
        var (rig, events) = await RigWithEventsAsync();
        using (rig)
        {
            rig.Vm.PlaylistNameInput = "   ";
            await rig.Vm.NewPlaylistCommand.ExecuteAsync();
            Assert.Contains("1", rig.Vm.SelectedPlaylist!.Name, StringComparison.Ordinal);

            rig.Vm.Clips[0].IsChecked = true;
            await rig.Vm.AddCheckedCommand.ExecuteAsync();
            rig.Vm.Clips[0].IsChecked = true;
            await rig.Vm.AddCheckedCommand.ExecuteAsync();

            Assert.Equal([events[0].Id, events[0].Id], rig.Vm.Items.Select(i => i.Entry.Event.Id));
            Assert.Equal(2, rig.Vm.Items.Select(i => i.Entry.Item.Id).Distinct().Count());
        }
    });

    [Fact]
    public Task Moving_an_item_works_on_the_newest_stored_order_not_on_the_list_on_screen() => Sta.RunAsync(async () =>
    {
        var (rig, events) = await RigWithEventsAsync();
        using (rig)
        {
            var playlist = rig.NewPlaylist("Order", events[0].Id, events[1].Id, events[2].Id);
            await rig.Vm.ActivateAsync();
            Assert.Equal(3, rig.Vm.Items.Count);

            // Someone else adds a fourth item after the page read the playlist: the page's list is now stale.
            rig.Store.AddPlaylistItems(new AddPlaylistItemsCommand(Guid.NewGuid(), Guid.NewGuid(), "test", playlist, [events[3].Id]));

            rig.Vm.SelectedItem = rig.Vm.Items[1];
            await rig.Vm.MoveUpCommand.ExecuteAsync();

            Assert.Null(rig.Vm.PlaylistErrorText);
            Assert.Equal([events[1].Id, events[0].Id, events[2].Id, events[3].Id], rig.Store.GetPlaylist(playlist)!.Entries.Select(e => e.Event.Id));
            Assert.Equal(4, rig.Vm.Items.Count);
            Assert.Equal(events[1].Id, rig.Vm.SelectedItem!.Entry.Event.Id); // the moved item stays selected
        }
    });

    [Fact]
    public Task Dragging_an_item_to_an_index_moves_it_there() => Sta.RunAsync(async () =>
    {
        var (rig, events) = await RigWithEventsAsync();
        using (rig)
        {
            var playlist = rig.NewPlaylist("Order", events[0].Id, events[1].Id, events[2].Id);
            await rig.Vm.ActivateAsync();

            await rig.Vm.MoveItemAsync(rig.Vm.Items[2].Entry.Item.Id, 0);
            Assert.Equal([events[2].Id, events[0].Id, events[1].Id], rig.Store.GetPlaylist(playlist)!.Entries.Select(e => e.Event.Id));

            await rig.Vm.MoveItemAsync(rig.Vm.Items[0].Entry.Item.Id, 99); // past the end: goes last
            Assert.Equal([events[0].Id, events[1].Id, events[2].Id], rig.Store.GetPlaylist(playlist)!.Entries.Select(e => e.Event.Id));
        }
    });

    [Fact]
    public Task Up_and_down_stop_at_the_ends() => Sta.RunAsync(async () =>
    {
        var (rig, events) = await RigWithEventsAsync();
        using (rig)
        {
            rig.NewPlaylist("Order", events[0].Id, events[1].Id);
            await rig.Vm.ActivateAsync();

            rig.Vm.SelectedItem = rig.Vm.Items[0];
            Assert.False(rig.Vm.MoveUpCommand.CanExecute(null));
            Assert.True(rig.Vm.MoveDownCommand.CanExecute(null));
            rig.Vm.SelectedItem = rig.Vm.Items[1];
            Assert.True(rig.Vm.MoveUpCommand.CanExecute(null));
            Assert.False(rig.Vm.MoveDownCommand.CanExecute(null));
        }
    });

    [Fact]
    public Task A_deleted_event_stays_in_the_playlist_and_the_row_says_so() => Sta.RunAsync(async () =>
    {
        var (rig, events) = await RigWithEventsAsync();
        using (rig)
        {
            rig.NewPlaylist("Keep", events[0].Id, events[1].Id, events[2].Id);
            rig.Store.DeleteEvent(new DeleteEventCommand(Guid.NewGuid(), Guid.NewGuid(), "test", events[1].Id));
            await rig.Vm.ActivateAsync();

            Assert.Equal(3, rig.Vm.Items.Count);
            Assert.False(rig.Vm.Items[0].IsEventDeleted);
            Assert.True(rig.Vm.Items[1].IsEventDeleted);
            Loc.Instance.Language = AppLanguage.English;
            Assert.Equal(Loc.Instance[Strings.PresentEventDeleted], rig.Vm.Items[1].Label);
            Loc.Instance.Language = AppLanguage.Thai;
            Assert.Equal(Loc.Instance[Strings.PresentEventDeleted], rig.Vm.Items[1].Label);
            Assert.Contains("Event", rig.Vm.Items[1].Label, StringComparison.Ordinal);
            Loc.Instance.Language = AppLanguage.English;
        }
    });

    [Fact]
    public Task Renaming_removing_and_deleting_work_and_are_undoable_commands_in_the_store() => Sta.RunAsync(async () =>
    {
        var (rig, events) = await RigWithEventsAsync();
        using (rig)
        {
            var playlist = rig.NewPlaylist("First", events[0].Id, events[2].Id);
            await rig.Vm.ActivateAsync();
            Assert.Equal(playlist, rig.Vm.SelectedPlaylist!.Id);

            rig.Vm.PlaylistNameInput = "Second";
            await rig.Vm.RenamePlaylistCommand.ExecuteAsync();
            Assert.Equal("Second", rig.Store.GetPlaylist(playlist)!.Playlist.Name);
            Assert.Equal("Second", rig.Vm.SelectedPlaylist!.Name);

            rig.Vm.SelectedItem = rig.Vm.Items[0];
            await rig.Vm.RemoveItemCommand.ExecuteAsync();
            Assert.Equal([events[2].Id], rig.Store.GetPlaylist(playlist)!.Entries.Select(e => e.Event.Id));

            await rig.Vm.DeletePlaylistCommand.ExecuteAsync();
            Assert.Empty(rig.Store.ListPlaylists());
            Assert.Empty(rig.Vm.Playlists);
            Assert.Null(rig.Vm.SelectedPlaylist);
            Assert.Empty(rig.Vm.Items);
            Assert.False(rig.Vm.ExportCommand.CanExecute(null));
        }
    });

    [Fact]
    public Task Without_an_open_project_the_page_is_empty_and_says_why() => Sta.RunAsync(async () =>
    {
        var (rig, _) = await RigWithEventsAsync();
        using (rig)
        {
            await rig.Project.CloseAsync();
            await rig.Vm.ActivateAsync();

            Assert.Empty(rig.Vm.Clips);
            Assert.Empty(rig.Vm.Playlists);
            Assert.True(rig.Vm.NeedsProject);
            Assert.False(rig.Vm.NewPlaylistCommand.CanExecute(null));
            Assert.False(rig.Vm.ExportCommand.CanExecute(null));
        }
    });

    // ------------------------------------------------------------------ playback

    [Fact]
    public Task Playing_a_playlist_shows_each_clip_in_order_and_stops_after_the_last() => Sta.RunAsync(async () =>
    {
        using var rig = await PresentRig.CreateAsync(activate: false);
        var a = rig.AddEvent("QUICK", 40);
        var b = rig.AddEvent("QUICK", 80);
        rig.NewPlaylist("Quick", a.Id, b.Id);
        await rig.Vm.ActivateAsync();
        var seen = new List<long>();
        void OnChanged(object? s, PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(rig.Video.PresentedFrame))
            {
                seen.Add(rig.Video.PresentedFrame);
            }
        }

        rig.Video.PropertyChanged += OnChanged;
        await rig.Vm.PlayPlaylistCommand.ExecuteAsync();
        Assert.True(rig.Vm.IsPlaylistPlaying);
        await WaitUntilAsync(() => !rig.Vm.IsPlaylistPlaying);
        rig.Video.PropertyChanged -= OnChanged;

        Assert.Equal(35, seen.First(f => f is >= 35 and <= 45)); // clip 1 starts at its lead (40 - 5 frames)
        Assert.True(seen.IndexOf(35) < seen.IndexOf(75), "clip 1 is shown before clip 2");
        Assert.DoesNotContain(seen, f => f > 90); // nothing runs on past the end of clip 2 (frames 75..85)
        Assert.Contains(seen, f => f >= 80);
        Assert.False(rig.Video.IsPlaying);
        Assert.Equal(Loc.Instance[Strings.PresentPlayFinished], rig.Vm.PlaybackText);
    });

    [Fact]
    public Task Stopping_ends_playback_and_pauses_the_video() => Sta.RunAsync(async () =>
    {
        using var rig = await PresentRig.CreateAsync(activate: false);
        var a = rig.AddEvent("SHOT", 100);
        rig.NewPlaylist("One", a.Id);
        await rig.Vm.ActivateAsync();

        await rig.Vm.PlayPlaylistCommand.ExecuteAsync();
        await WaitUntilAsync(() => rig.Video.IsPlaying);
        rig.Vm.StopPlaybackCommand.Execute(null);

        Assert.False(rig.Vm.IsPlaylistPlaying);
        await WaitUntilAsync(() => !rig.Video.IsPlaying);
        Assert.Equal(Loc.Instance[Strings.PresentPlayStopped], rig.Vm.PlaybackText);
    });

    [Fact]
    public Task Playing_a_playlist_of_deleted_events_only_says_there_is_nothing_to_play() => Sta.RunAsync(async () =>
    {
        using var rig = await PresentRig.CreateAsync(activate: false);
        var a = rig.AddEvent("SHOT", 100);
        rig.NewPlaylist("Gone", a.Id);
        rig.Store.DeleteEvent(new DeleteEventCommand(Guid.NewGuid(), Guid.NewGuid(), "test", a.Id));
        await rig.Vm.ActivateAsync();

        await rig.Vm.PlayPlaylistCommand.ExecuteAsync();

        Assert.False(rig.Vm.IsPlaylistPlaying);
        Assert.Equal(Loc.Instance[Strings.PresentPlayNothing], rig.Vm.PlaybackText);
    });

    // ------------------------------------------------------------------ export

    private static async Task<(PresentRig Rig, ExportingPlayer Player, List<Event> Events)> ExportRigAsync()
    {
        var player = new ExportingPlayer(new FakeVideoPlayer(640, 360, 1000, 25, 1));
        var rig = await PresentRig.CreateAsync(player, activate: false);
        var events = new List<Event> { rig.AddEvent("SHOT", 100), rig.AddEvent("SHOT", 500), rig.AddEvent("PASS", 300) };
        rig.NewPlaylist("Export me", events[0].Id, events[1].Id, events[2].Id);
        await rig.Vm.ActivateAsync();
        rig.Vm.ExportFolder = rig.ExportDir;
        return (rig, player, events);
    }

    [Fact]
    public Task Exporting_a_playlist_names_the_files_by_order_code_and_time_runs_off_the_ui_thread_and_shows_the_encoder_used() => Sta.RunAsync(async () =>
    {
        var (rig, player, _) = await ExportRigAsync();
        using (rig)
        {
            var uiThread = Environment.CurrentManagedThreadId;
            var calls = new List<(long Start, long End, string Path, ClipEncoder Preferred, int Thread)>();
            player.OnExport = async (start, end, path, preferred, progress, ct) =>
            {
                calls.Add((start, end, path, preferred, Environment.CurrentManagedThreadId));
                progress?.Report(0.5);
                await File.WriteAllTextAsync(path, "mp4", ct);
                return ClipEncoder.Nvenc;
            };
            rig.Vm.SelectedEncoder = rig.Vm.Encoders.Single(e => e.Encoder == ClipEncoder.MediaFoundation);

            await rig.Vm.ExportCommand.ExecuteAsync();

            Assert.Equal(["001_SHOT_00-04.mp4", "002_SHOT_00-20.mp4", "003_PASS_00-12.mp4"], Directory.GetFiles(rig.ExportDir, "*.mp4").Select(Path.GetFileName).Order(StringComparer.Ordinal));
            Assert.Equal([(75L, 125L), (475L, 525L), (250L, 313L)], calls.Select(c => (c.Start, c.End)));
            Assert.All(calls, c => Assert.Equal(ClipEncoder.MediaFoundation, c.Preferred)); // the default encoder
            Assert.All(calls, c => Assert.NotEqual(uiThread, c.Thread));
            Assert.False(rig.Vm.IsExporting);
            Assert.Equal(100, rig.Vm.ExportProgressValue);
            Assert.Contains(rig.ExportDir, rig.Vm.ExportStatusText, StringComparison.Ordinal);
            Assert.Contains("NVENC", rig.Vm.ExportResultText, StringComparison.Ordinal); // the encoder that was really used
            Assert.Equal(3, rig.Vm.ExportResultText.Split('\n', StringSplitOptions.RemoveEmptyEntries).Count(l => l.Contains("NVENC", StringComparison.Ordinal)));
            Assert.Empty(Directory.GetFiles(rig.ExportDir, "*.partial"));
        }
    });

    [Fact]
    public Task The_default_encoder_is_media_foundation_and_there_are_four_choices() => Sta.RunAsync(async () =>
    {
        var (rig, _, _) = await ExportRigAsync();
        using (rig)
        {
            Assert.Equal([ClipEncoder.MediaFoundation, ClipEncoder.Nvenc, ClipEncoder.Amf, ClipEncoder.Qsv], rig.Vm.Encoders.Select(e => e.Encoder));
            Assert.Equal(ClipEncoder.MediaFoundation, rig.Vm.SelectedEncoder.Encoder);
        }
    });

    [Fact]
    public Task Cancelling_the_export_between_clips_keeps_the_finished_clip_and_leaves_no_broken_mp4() => Sta.RunAsync(async () =>
    {
        var (rig, player, _) = await ExportRigAsync();
        using (rig)
        {
            var secondStarted = new TaskCompletionSource();
            player.OnExport = async (start, end, path, preferred, progress, ct) =>
            {
                if (start == 475)
                {
                    await File.WriteAllTextAsync(path + ".partial", "half", CancellationToken.None);
                    secondStarted.SetResult();
                    try
                    {
                        await Task.Delay(Timeout.Infinite, ct);
                    }
                    finally
                    {
                        File.Delete(path + ".partial"); // what the real player does when it is cancelled
                    }
                }

                await File.WriteAllTextAsync(path, "mp4", ct);
                return preferred;
            };

            var run = rig.Vm.ExportCommand.ExecuteAsync();
            await secondStarted.Task;
            Assert.True(rig.Vm.IsExporting);
            Assert.True(rig.Vm.CancelExportCommand.CanExecute(null));
            rig.Vm.CancelExportCommand.Execute(null);
            await run;

            Assert.False(rig.Vm.IsExporting);
            Assert.Equal(["001_SHOT_00-04.mp4"], Directory.GetFiles(rig.ExportDir).Select(Path.GetFileName));
            Assert.Equal(Loc.Instance.Format(Strings.PresentExportCancelled, "1", "3"), rig.Vm.ExportStatusText);
        }
    });

    [Fact]
    public Task When_every_encoder_fails_the_error_lists_each_encoder_and_its_message() => Sta.RunAsync(async () =>
    {
        var (rig, player, _) = await ExportRigAsync();
        using (rig)
        {
            player.OnExport = (start, end, path, preferred, progress, ct) =>
                throw new ClipExportException("No encoder could export the clip.", [(ClipEncoder.MediaFoundation, "mf says no"), (ClipEncoder.Nvenc, "nvenc says no")]);

            await rig.Vm.ExportCommand.ExecuteAsync();

            Assert.True(rig.Vm.HasExportError);
            Assert.Contains("MF", rig.Vm.ExportErrorText, StringComparison.Ordinal);
            Assert.Contains("mf says no", rig.Vm.ExportErrorText, StringComparison.Ordinal);
            Assert.Contains("NVENC", rig.Vm.ExportErrorText, StringComparison.Ordinal);
            Assert.Contains("nvenc says no", rig.Vm.ExportErrorText, StringComparison.Ordinal);
            var english = rig.Vm.ExportErrorText;
            Loc.Instance.Language = AppLanguage.Thai;
            try
            {
                Assert.NotEqual(english, rig.Vm.ExportErrorText); // the heading follows the language
                Assert.Contains("mf says no", rig.Vm.ExportErrorText, StringComparison.Ordinal);
            }
            finally
            {
                Loc.Instance.Language = AppLanguage.English;
            }

            Assert.Empty(Directory.GetFiles(rig.ExportDir));
        }
    });

    [Fact]
    public Task Deleted_events_are_skipped_and_named_in_the_result() => Sta.RunAsync(async () =>
    {
        var (rig, player, events) = await ExportRigAsync();
        using (rig)
        {
            rig.Store.DeleteEvent(new DeleteEventCommand(Guid.NewGuid(), Guid.NewGuid(), "test", events[1].Id));
            player.OnExport = async (start, end, path, preferred, progress, ct) =>
            {
                await File.WriteAllTextAsync(path, "mp4", ct);
                return preferred;
            };

            await rig.Vm.ExportCommand.ExecuteAsync();

            Assert.Equal(["001_SHOT_00-04.mp4", "002_PASS_00-12.mp4"], Directory.GetFiles(rig.ExportDir).Select(Path.GetFileName).Order(StringComparer.Ordinal));
            Assert.Contains(Loc.Instance[Strings.PresentEventDeleted], rig.Vm.ExportResultText, StringComparison.Ordinal);
        }
    });

    [Fact]
    public Task Export_cuts_the_newest_stored_event_not_the_one_the_list_showed() => Sta.RunAsync(async () =>
    {
        var (rig, player, events) = await ExportRigAsync();
        using (rig)
        {
            // The event was moved (a timeline edit on the Tag page) after the playlist was shown.
            var edited = rig.Store.GetEvent(events[0].Id)! with { Span = new FrameSpan(200, 200) };
            rig.Store.EditEvent(new EditEventCommand(Guid.NewGuid(), Guid.NewGuid(), "test", edited));
            var starts = new List<long>();
            player.OnExport = async (start, end, path, preferred, progress, ct) =>
            {
                starts.Add(start);
                await File.WriteAllTextAsync(path, "mp4", ct);
                return preferred;
            };

            await rig.Vm.ExportCommand.ExecuteAsync();

            Assert.Equal([175L, 475L, 250L], starts);
            Assert.True(File.Exists(Path.Combine(rig.ExportDir, "001_SHOT_00-08.mp4")));
        }
    });

    [Fact]
    public Task The_test_player_cannot_export_and_the_page_says_so() => Sta.RunAsync(async () =>
    {
        var (rig, _, _) = await ExportRigAsync();
        using (rig)
        {
            await rig.Vm.ExportCommand.ExecuteAsync();

            Assert.True(rig.Vm.HasExportError);
            Assert.Equal(Loc.Instance[Strings.PresentExportNeedsRealPlayer], rig.Vm.ExportErrorText);
            Assert.False(rig.Vm.IsExporting);
        }
    });

    [Fact]
    public Task The_folder_can_be_chosen_with_the_picker_and_defaults_to_the_data_folder() => Sta.RunAsync(async () =>
    {
        using var rig = await PresentRig.CreateAsync(activate: false);
        var picked = Path.Combine(Path.GetTempPath(), "sptb-t11-picked");
        var picker = new FixedFolderPicker(picked);
        using var vm = new PresentPageViewModel(rig.Video, rig.Project, rig.Player, picker, rig.ExportDir);
        rig.AddEvent("SHOT", 100);
        rig.NewPlaylist("A/B:C");
        await vm.ActivateAsync();

        Assert.StartsWith(rig.ExportDir, vm.ExportFolder, StringComparison.OrdinalIgnoreCase); // default under the export root
        Assert.False(vm.ExportFolder[2..].Contains(':', StringComparison.Ordinal)); // the playlist name was made safe for a folder name
        vm.BrowseCommand.Execute(null);
        Assert.Equal(1, picker.Calls);
        Assert.Equal(picked, vm.ExportFolder);
    });

    // ---------------------------------------------------------------- T11 review fixes

    [Fact]
    public Task Stopping_for_shutdown_never_throws_even_when_the_export_task_faulted() => Sta.RunAsync(async () =>
    {
        var (rig, _, _) = await ExportRigAsync();
        using (rig)
        {
            // The export task ended with an error (what a store failure while planning does). Closing must still go on to Tag's flush.
            var field = typeof(PresentPageViewModel).GetField("_exportTask", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
            field.SetValue(rig.Vm, Task.FromException(new IOException("export task faulted")));

            await rig.Vm.StopForShutdownAsync(TimeSpan.FromSeconds(2));

            Assert.False(rig.Vm.IsExportRunning);
        }
    });

    [Fact]
    public Task Stopping_for_shutdown_cancels_a_running_export_leaves_no_partial_file_and_returns_within_the_timeout() => Sta.RunAsync(async () =>
    {
        var (rig, player, _) = await ExportRigAsync();
        using (rig)
        {
            var started = new TaskCompletionSource();
            player.OnExport = async (start, end, path, preferred, progress, ct) =>
            {
                await File.WriteAllTextAsync(path + ".partial", "half", CancellationToken.None);
                started.SetResult();
                try
                {
                    await Task.Delay(Timeout.Infinite, ct);
                }
                finally
                {
                    File.Delete(path + ".partial"); // what the real player does when it is cancelled
                }

                return preferred;
            };

            var run = rig.Vm.ExportCommand.ExecuteAsync();
            await started.Task;
            Assert.True(rig.Vm.IsExportRunning);

            var watch = System.Diagnostics.Stopwatch.StartNew();
            await rig.Vm.StopForShutdownAsync(TimeSpan.FromSeconds(10));
            await run;

            Assert.True(watch.Elapsed < TimeSpan.FromSeconds(10), "stopping must not wait for the whole timeout");
            Assert.False(rig.Vm.IsExportRunning);
            Assert.Empty(Directory.GetFiles(rig.ExportDir));
        }
    });

    [Fact]
    public Task A_clip_is_not_cut_when_the_player_has_another_video_open_than_the_clip_needs() => Sta.RunAsync(async () =>
    {
        var (rig, player, _) = await ExportRigAsync();
        using (rig)
        {
            var calls = 0;
            player.OnExport = (start, end, path, preferred, progress, ct) =>
            {
                calls++;
                return Task.FromResult(preferred);
            };
            player.InfoOverride = rig.Info with { VideoId = new string('b', 64) }; // the player shows some other file

            await rig.Vm.ExportCommand.ExecuteAsync();

            Assert.Equal(0, calls); // nothing was cut from the wrong file
            Assert.Empty(Directory.GetFiles(rig.ExportDir));
            Assert.True(rig.Vm.HasExportError);
            Assert.Contains(Loc.Instance[Strings.PresentVideoUnavailable], rig.Vm.ExportErrorText, StringComparison.Ordinal);
            Loc.Instance.Language = AppLanguage.Thai;
            try
            {
                Assert.Contains(Loc.Instance[Strings.PresentVideoUnavailable], rig.Vm.ExportErrorText, StringComparison.Ordinal);
            }
            finally
            {
                Loc.Instance.Language = AppLanguage.English;
            }
        }
    });

    [Fact]
    public Task An_existing_file_is_never_overwritten_the_new_clip_gets_a_numeric_suffix_and_the_result_shows_its_name() => Sta.RunAsync(async () =>
    {
        var (rig, player, _) = await ExportRigAsync();
        using (rig)
        {
            Directory.CreateDirectory(rig.ExportDir);
            var old = Path.Combine(rig.ExportDir, "001_SHOT_00-04.mp4");
            var old2 = Path.Combine(rig.ExportDir, "002_SHOT_00-20 (2).mp4"); // the first free suffix of the second clip is (3)
            await File.WriteAllTextAsync(old, "old clip");
            await File.WriteAllTextAsync(Path.Combine(rig.ExportDir, "002_SHOT_00-20.mp4"), "old clip 2");
            await File.WriteAllTextAsync(old2, "old clip 2b");
            player.OnExport = async (start, end, path, preferred, progress, ct) =>
            {
                await File.WriteAllTextAsync(path, "new clip", ct);
                return preferred;
            };

            await rig.Vm.ExportCommand.ExecuteAsync();

            Assert.Equal("old clip", await File.ReadAllTextAsync(old)); // untouched
            Assert.Equal("old clip 2", await File.ReadAllTextAsync(Path.Combine(rig.ExportDir, "002_SHOT_00-20.mp4")));
            Assert.Equal("old clip 2b", await File.ReadAllTextAsync(old2));
            Assert.Equal("new clip", await File.ReadAllTextAsync(Path.Combine(rig.ExportDir, "001_SHOT_00-04 (2).mp4")));
            Assert.Equal("new clip", await File.ReadAllTextAsync(Path.Combine(rig.ExportDir, "002_SHOT_00-20 (3).mp4")));
            Assert.Equal("new clip", await File.ReadAllTextAsync(Path.Combine(rig.ExportDir, "003_PASS_00-12.mp4")));
            Assert.Contains("001_SHOT_00-04 (2).mp4", rig.Vm.ExportResultText, StringComparison.Ordinal);
            Assert.Contains("002_SHOT_00-20 (3).mp4", rig.Vm.ExportResultText, StringComparison.Ordinal);
        }
    });

    [Fact]
    public Task Every_failed_clip_shows_its_own_reason_in_the_result() => Sta.RunAsync(async () =>
    {
        var (rig, player, _) = await ExportRigAsync();
        using (rig)
        {
            player.OnExport = (start, end, path, preferred, progress, ct) =>
                throw new IOException($"reason-for-{start}");

            await rig.Vm.ExportCommand.ExecuteAsync();

            var lines = rig.Vm.ExportResultText.Split('\n', StringSplitOptions.RemoveEmptyEntries);
            Assert.Equal(3, lines.Length);
            Assert.Contains(lines, l => l.Contains("001_SHOT_00-04.mp4", StringComparison.Ordinal) && l.Contains("reason-for-75", StringComparison.Ordinal));
            Assert.Contains(lines, l => l.Contains("002_SHOT_00-20.mp4", StringComparison.Ordinal) && l.Contains("reason-for-475", StringComparison.Ordinal));
            Assert.Contains(lines, l => l.Contains("003_PASS_00-12.mp4", StringComparison.Ordinal) && l.Contains("reason-for-250", StringComparison.Ordinal));
            Assert.Contains("reason-for-475", rig.Vm.ExportErrorText, StringComparison.Ordinal); // the error box lists them all, not only the first
            Assert.Contains("reason-for-250", rig.Vm.ExportErrorText, StringComparison.Ordinal);
        }
    });

    [Fact]
    public Task The_export_stops_after_three_clips_in_a_row_fail_with_the_same_error_and_says_so_in_both_languages() => Sta.RunAsync(async () =>
    {
        using var rig = await PresentRig.CreateAsync(activate: false);
        var events = new[] { rig.AddEvent("SHOT", 100), rig.AddEvent("SHOT", 200), rig.AddEvent("SHOT", 300), rig.AddEvent("SHOT", 400), rig.AddEvent("SHOT", 500) };
        rig.NewPlaylist("Many", [.. events.Select(e => e.Id)]);
        var player = (ExportingPlayer)rig.Player;
        var calls = 0;
        player.OnExport = (start, end, path, preferred, progress, ct) =>
        {
            calls++;
            throw new IOException("The folder is not writable.");
        };
        await rig.Vm.ActivateAsync();
        rig.Vm.ExportFolder = rig.ExportDir;

        await rig.Vm.ExportCommand.ExecuteAsync();

        Assert.Equal(3, calls);
        Assert.Equal(Loc.Instance.Format(Strings.PresentExportRepeatedFailure, "0", "5"), rig.Vm.ExportStatusText);
        Assert.Equal(2, rig.Vm.ExportResultText.Split('\n', StringSplitOptions.RemoveEmptyEntries).Count(l => l.Contains("not started", StringComparison.Ordinal)));
        Loc.Instance.Language = AppLanguage.Thai;
        try
        {
            Assert.Equal(Loc.Instance.Format(Strings.PresentExportRepeatedFailure, "0", "5"), rig.Vm.ExportStatusText);
            Assert.Contains("0", rig.Vm.ExportStatusText, StringComparison.Ordinal);
        }
        finally
        {
            Loc.Instance.Language = AppLanguage.English;
        }
    });

    [Theory]
    [InlineData("CON", "_CON")]
    [InlineData("nul", "_nul")]
    [InlineData("COM1", "_COM1")]
    [InlineData("lpt9", "_lpt9")]
    [InlineData("aux.txt", "_aux.txt")]
    [InlineData("Prn.v2", "_Prn.v2")]
    [InlineData("CONSOLE", "CONSOLE")]
    [InlineData("COM10", "COM10")]
    [InlineData("Final cut", "Final cut")]
    public Task Playlist_names_that_are_windows_device_names_get_a_prefix_in_the_default_folder(string name, string expectedFolder) => Sta.RunAsync(async () =>
    {
        using var rig = await PresentRig.CreateAsync(activate: false);
        rig.NewPlaylist(name);
        await rig.Vm.ActivateAsync();

        Assert.Equal(expectedFolder, Path.GetFileName(rig.Vm.ExportFolder));
    });

    [Fact]
    public Task A_very_long_playlist_name_is_cut_to_a_folder_name_of_at_most_80_characters() => Sta.RunAsync(async () =>
    {
        using var rig = await PresentRig.CreateAsync(activate: false);
        rig.NewPlaylist(new string('x', 200));
        await rig.Vm.ActivateAsync();

        Assert.Equal(new string('x', 80), Path.GetFileName(rig.Vm.ExportFolder));
    });
}
