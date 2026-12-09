using System.Windows;
using System.Windows.Input;
using Sptb.Desktop.Localization;
using Sptb.Desktop.MatchSetup;
using Sptb.Desktop.Mvvm;
using Sptb.Desktop.Pages;
using Sptb.Desktop.Resources;
using Sptb.Desktop.Review;
using Sptb.Desktop.Shell;
using Sptb.Desktop.Theming;
using Sptb.Desktop.Timeline;
using Sptb.Desktop.Video;
using Sptb.Domain;
using Sptb.Media.Playback;
using Sptb.Storage;
using Xunit;
using DomainMatch = Sptb.Domain.Match;

namespace Sptb.Desktop.Tests;

/// <summary>T32: fixes from the retro R1 review of wave 3 (S1-1, S1-2, S2-1, S2-5, S2-6 and the tick nit). Each test was written to fail on main first.</summary>
public sealed class Wave3FixTests
{
    private const string PlaceholderTitle = "__sptb_default_match__";

    private static void Press(TagPageViewModelTests.TagRig rig, Key key)
    {
        Assert.True(rig.Vm.HandlePreviewKeyDown(key, ModifierKeys.None, false, false, false));
        rig.Vm.HandleKeyUp(key);
    }

    private static DomainMatch NewMatch(string title, Guid home, Guid away) => new()
    {
        Id = Guid.NewGuid(),
        Title = title,
        Date = Known.Unknown<DateOnly>(UnknownReason.NotTagged),
        Competition = Known.Unknown<string>(UnknownReason.NotTagged),
        Venue = Known.Unknown<string>(UnknownReason.NotTagged),
        PitchLength = Known.Unknown<double>(UnknownReason.NotTagged),
        PitchWidth = Known.Unknown<double>(UnknownReason.NotTagged),
        HomeTeamId = home,
        AwayTeamId = away,
    };

    private static Team NewTeam(string name) => new()
    {
        Id = Guid.NewGuid(),
        Name = name,
        ShortName = name[..3].ToUpperInvariant(),
        KitPrimary = Known.Of(new Rgb(10, 20, 30)),
        KitSecondary = Known.Unknown<Rgb>(UnknownReason.NotTagged),
        GoalkeeperKit = Known.Unknown<Rgb>(UnknownReason.NotTagged),
        IsSavedForReuse = false,
    };

    private static string ProjectPathOf(TagPageViewModelTests.TagRig rig) => rig.Project.ProjectPath!;

    // ------------------------------------------------------------------ S1-1 one active match

    [Fact]
    public Task Tag_before_match_setup_then_save_keeps_one_match_and_the_same_ids_on_every_page() => Sta.RunAsync(async () =>
    {
        using var rig = await TagPageViewModelTests.TagRig.CreateAsync(seedMatch: false);
        var teamsFile = Path.Combine(Path.GetDirectoryName(rig.VideoFilePath)!, "teams.json");
        using var setup = new MatchSetupViewModel(rig.Project, rig.Video, new SavedTeamsStore(teamsFile));
        if (setup.PendingLoad is { } load)
        {
            await load;
        }

        // 1. Tag first (no match yet): the app makes the placeholder match.
        await rig.Video.GoToFrameAsync(10);
        await Sta.DrainAsync();
        Press(rig, Key.D6); // BALL_WON
        await rig.Vm.FlushPendingWritesAsync();
        var store = rig.Project.Store!;
        var placeholder = Assert.Single(store.ListMatches());
        var ev = Assert.Single(store.ListEvents(placeholder.Id));

        // 2. Match Setup (already loaded before the tag) is filled in and saved.
        setup.MatchTitle = "Real match";
        setup.HomeTeam.Name = "Home Team";
        setup.HomeTeam.ShortName = "HOM";
        setup.AwayTeam.Name = "Away Team";
        setup.AwayTeam.ShortName = "AWY";
        await setup.SaveCommand.ExecuteAsync();
        Assert.False(setup.HasError);

        // 3. Still one match, same id, same team ids, renamed; the tagged event is still on it.
        var match = Assert.Single(store.ListMatches());
        Assert.Equal(placeholder.Id, match.Id);
        Assert.Equal("Real match", match.Title);
        Assert.Equal(placeholder.HomeTeamId, match.HomeTeamId);
        Assert.Equal(placeholder.AwayTeamId, match.AwayTeamId);
        Assert.Equal("Home Team", store.GetTeam(match.HomeTeamId)!.Name);
        Assert.Equal(ev.Id, Assert.Single(store.ListEvents(match.Id)).Id);

        // 4. TagPage, Timeline and Review Tracks all see the same match and teams.
        await rig.Vm.ActivateAsync();
        Assert.Equal(match.Id, rig.Vm.ActiveMatchId);
        Assert.Equal("Real match", rig.Vm.MatchStatusText);
        Assert.Contains(rig.Vm.Timeline.AllItems, i => i.Event.Id == ev.Id);
        var context = ReviewTracksConfigFactory.ReadMatchContext(store);
        Assert.Equal(match.Id, context.Match!.Id);
        Assert.Equal(match.HomeTeamId, context.HomeTeam!.Id);
        Assert.Equal(match.AwayTeamId, context.AwayTeam!.Id);
        Assert.True(context.HasConfiguredMatch);
    });

    [Fact]
    public Task Match_setup_opened_after_tagging_shows_a_blank_title_not_the_placeholder_name() => Sta.RunAsync(async () =>
    {
        using var rig = await TagPageViewModelTests.TagRig.CreateAsync(seedMatch: false);
        await rig.Video.GoToFrameAsync(10);
        await Sta.DrainAsync();
        Press(rig, Key.D6);
        await rig.Vm.FlushPendingWritesAsync();
        Assert.Equal(PlaceholderTitle, Assert.Single(rig.Project.Store!.ListMatches()).Title);

        var teamsFile = Path.Combine(Path.GetDirectoryName(rig.VideoFilePath)!, "teams.json");
        using var setup = new MatchSetupViewModel(rig.Project, rig.Video, new SavedTeamsStore(teamsFile));
        if (setup.PendingLoad is { } load)
        {
            await load;
        }

        Assert.Equal(string.Empty, setup.MatchTitle);
    });

    [Fact]
    public Task Match_setup_reload_picks_up_a_placeholder_made_after_it_loaded_and_keeps_typed_text() => Sta.RunAsync(async () =>
    {
        using var rig = await TagPageViewModelTests.TagRig.CreateAsync(seedMatch: false);
        var teamsFile = Path.Combine(Path.GetDirectoryName(rig.VideoFilePath)!, "teams.json");
        using var setup = new MatchSetupViewModel(rig.Project, rig.Video, new SavedTeamsStore(teamsFile));
        if (setup.PendingLoad is { } load)
        {
            await load;
        }

        setup.MatchTitle = "Typed before tagging";
        await rig.Video.GoToFrameAsync(10);
        await Sta.DrainAsync();
        Press(rig, Key.D6);
        await rig.Vm.FlushPendingWritesAsync();
        var placeholder = Assert.Single(rig.Project.Store!.ListMatches());

        await setup.RefreshAsync();

        Assert.Equal("Typed before tagging", setup.MatchTitle);
        Assert.Equal(placeholder.HomeTeamId, setup.HomeTeam.TeamId);
        Assert.Equal(placeholder.AwayTeamId, setup.AwayTeam.TeamId);
    });

    [Fact]
    public Task Project_with_a_placeholder_and_a_real_match_uses_the_real_match_everywhere_whatever_the_name_order() => Sta.RunAsync(async () =>
    {
        using var rig = await TagPageViewModelTests.TagRig.CreateAsync(seedMatch: false);
        var store = rig.Project.Store!;
        var home = NewTeam("Alpha");
        var away = NewTeam("Beta");
        store.SaveTeam(home, "test");
        store.SaveTeam(away, "test");
        var phHome = NewTeam("Team A");
        var phAway = NewTeam("Team B");
        store.SaveTeam(phHome, "test");
        store.SaveTeam(phAway, "test");

        // Lower-case title sorts AFTER "__sptb..." in the storage order, so matches[0] is the placeholder.
        var real = NewMatch("zz real match", home.Id, away.Id);
        var placeholder = NewMatch(PlaceholderTitle, phHome.Id, phAway.Id);
        store.SaveMatch(real, "test");
        store.SaveMatch(placeholder, "test");
        Assert.Equal(PlaceholderTitle, store.ListMatches()[0].Title);

        await rig.Vm.ActivateAsync();
        Assert.Equal(real.Id, rig.Vm.ActiveMatchId);
        Assert.Equal("zz real match", rig.Vm.MatchStatusText);
        Assert.Equal(real.Id, ReviewTracksConfigFactory.ReadMatchContext(store).Match!.Id);

        // A new tag goes to the real match, not to the placeholder.
        await rig.Video.GoToFrameAsync(20);
        await Sta.DrainAsync();
        Press(rig, Key.D6);
        await rig.Vm.FlushPendingWritesAsync();
        Assert.Single(store.ListEvents(real.Id));
        Assert.Empty(store.ListEvents(placeholder.Id));
    });

    [Fact]
    public void ActiveMatchResolver_prefers_a_real_match_and_does_not_depend_on_list_order()
    {
        var home = Guid.NewGuid();
        var away = Guid.NewGuid();
        var placeholder = NewMatch(PlaceholderTitle, home, away);
        var realB = NewMatch("b match", home, away);
        var realA = NewMatch("a match", home, away);

        Assert.Equal(PlaceholderTitle, ActiveMatchResolver.PlaceholderTitle);
        Assert.True(ActiveMatchResolver.IsPlaceholder(placeholder));
        Assert.False(ActiveMatchResolver.IsPlaceholder(realA));
        Assert.True(ActiveMatchResolver.IsPlaceholder(null));

        Assert.Null(ActiveMatchResolver.Resolve([]));
        Assert.Equal(placeholder.Id, ActiveMatchResolver.Resolve([placeholder])!.Id);
        var first = ActiveMatchResolver.Resolve([placeholder, realB, realA])!.Id;
        var second = ActiveMatchResolver.Resolve([realA, realB, placeholder])!.Id;
        var third = ActiveMatchResolver.Resolve([realB, placeholder, realA])!.Id;
        Assert.Equal(realA.Id, first);
        Assert.Equal(first, second);
        Assert.Equal(first, third);
    }

    // ------------------------------------------------------------------ S1-2 timeline edits use the newest data

    [Fact]
    public Task Dragging_a_pin_right_after_choosing_an_outcome_keeps_the_outcome_and_the_new_span() => Sta.RunAsync(async () =>
    {
        using var rig = await TagPageViewModelTests.TagRig.CreateAsync();
        await rig.Video.GoToFrameAsync(100);
        await Sta.DrainAsync();
        Press(rig, Key.D1); // SHOT: mini-pitch first
        Press(rig, Key.Escape); // skip location -> outcome picker
        await rig.Vm.FlushPendingWritesAsync();
        var tl = rig.Vm.Timeline;
        var item = tl.AllItems.Single();
        Assert.False(item.Event.Outcome.IsKnown);

        // Choose "goal" and drag the pin BEFORE the queued write has refreshed the timeline snapshot.
        Press(rig, Key.E);
        Press(rig, Key.Enter);
        tl.BeginDrag(item.Event.Id, TimelineDragKind.Move);
        tl.UpdateDrag(12);
        tl.CommitDrag();
        await rig.Vm.FlushPendingWritesAsync();

        var stored = rig.Project.Store!.GetEvent(item.Event.Id)!;
        Assert.Equal("goal", stored.Outcome.Value);
        Assert.Equal(new FrameSpan(item.Event.Span.Start + 12, item.Event.Span.End + 12), stored.Span);
    });

    [Fact]
    public Task Dragging_a_pin_right_after_confirming_a_mini_pitch_location_keeps_the_location() => Sta.RunAsync(async () =>
    {
        using var rig = await TagPageViewModelTests.TagRig.CreateAsync();
        await rig.Video.GoToFrameAsync(100);
        await Sta.DrainAsync();
        Press(rig, Key.D1); // SHOT: mini-pitch opens
        await rig.Vm.FlushPendingWritesAsync();
        var tl = rig.Vm.Timeline;
        var item = tl.AllItems.Single();
        Assert.False(item.Event.Location.IsKnown);
        Assert.True(rig.Vm.IsMiniPitchOpen);

        Press(rig, Key.Enter); // confirm location (queued write)
        tl.BeginDrag(item.Event.Id, TimelineDragKind.TrimEnd);
        tl.UpdateDrag(9);
        tl.CommitDrag();
        await rig.Vm.FlushPendingWritesAsync();

        var stored = rig.Project.Store!.GetEvent(item.Event.Id)!;
        Assert.True(stored.Location.IsKnown);
        Assert.Equal(item.Event.Span.End + 9, stored.Span.End);
    });

    [Fact]
    public Task Detail_edits_apply_to_the_newest_stored_event_not_the_snapshot() => Sta.RunAsync(async () =>
    {
        using var rig = await TagPageViewModelTests.TagRig.CreateAsync();
        await rig.Video.GoToFrameAsync(100);
        await Sta.DrainAsync();
        Press(rig, Key.D1);
        Press(rig, Key.Escape);
        await rig.Vm.FlushPendingWritesAsync();
        var tl = rig.Vm.Timeline;
        var item = tl.AllItems.Single();
        tl.SelectEvent(item.Event.Id);

        // Outcome chosen (queued), then a detail edit of a different field from the stale selection.
        Press(rig, Key.E);
        Press(rig, Key.Enter);
        var teamId = rig.Vm.TeamOptions.First(t => t.IsHome).TeamId!.Value;
        tl.SetSelectedEventTeam(teamId);
        await rig.Vm.FlushPendingWritesAsync();

        var stored = rig.Project.Store!.GetEvent(item.Event.Id)!;
        Assert.Equal("goal", stored.Outcome.Value);
        Assert.Equal(teamId, stored.TeamId.Value);
    });

    // ------------------------------------------------------------------ S2-1 no frame range

    [Fact]
    public Task Review_tracks_cannot_run_a_frame_range_and_says_so_in_thai_and_english() => Sta.RunAsync(async () =>
    {
        using var rig = await TagPageViewModelTests.TagRig.CreateAsync();
        using var vm = new ReviewTracksViewModel(rig.Video, rig.Project);
        Assert.True(vm.IsFullRange);
        Assert.False(vm.CanSelectCustomRange);

        vm.IsCustomRange = true;
        Assert.True(vm.IsFullRange);
        Assert.False(vm.IsCustomRange);
        vm.IsFullRange = false;
        Assert.True(vm.IsFullRange);

        var before = Loc.Instance.Language;
        try
        {
            Loc.Instance.Language = AppLanguage.English;
            var en = vm.RangeUnavailableText;
            Loc.Instance.Language = AppLanguage.Thai;
            var th = vm.RangeUnavailableText;
            Assert.False(string.IsNullOrWhiteSpace(en));
            Assert.False(string.IsNullOrWhiteSpace(th));
            Assert.NotEqual(en, th);
        }
        finally
        {
            Loc.Instance.Language = before;
        }

        await Task.CompletedTask;
    });

    // ------------------------------------------------------------------ S2-5 missing / recent are per video

    [Fact]
    public Task Missing_and_recent_lists_only_show_events_of_the_open_video() => Sta.RunAsync(async () =>
    {
        using var rig = await TagPageViewModelTests.TagRig.CreateAsync();
        await rig.Video.GoToFrameAsync(100);
        await Sta.DrainAsync();
        Press(rig, Key.D1); // SHOT on the open video (no location -> in Missing)
        Press(rig, Key.Escape); // skip location -> outcome picker
        rig.Vm.CancelOutcomeCommand.Execute(null); // leave the outcome unknown
        await rig.Vm.FlushPendingWritesAsync();
        var store = rig.Project.Store!;
        var matchId = rig.Vm.ActiveMatchId!.Value;
        var mine = Assert.Single(store.ListEvents(matchId));

        // A second video is bound and has its own event on the same match.
        var otherVideoId = VideoId.Parse(new string('e', 64));
        var video = store.GetVideo(mine.VideoId)!;
        var ctor = typeof(VerifiedVideo).GetConstructors(System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public)
            .Single(c => c.GetParameters().Length == 12);
        var otherVerified = (VerifiedVideo)ctor.Invoke(
        [
            otherVideoId, video.Width, video.Height, video.FrameCount, new string('c', 64), video.TimeBaseNum, video.TimeBaseDen,
            video.FrameRateNum, video.FrameRateDen, video.IsConstantFrameRate, video.DurationTicks, Known.Of(video.FrameCount),
        ]);
        store.BindVideo(otherVerified, Path.Combine(Path.GetDirectoryName(rig.VideoFilePath)!, "other.mp4"), "test");
        var commandId = Guid.NewGuid();
        var theirs = mine with { Id = Guid.NewGuid(), CommandId = commandId, VideoId = otherVideoId };
        store.CreateEvent(new CreateEventCommand(commandId, Guid.NewGuid(), "test", theirs));

        await rig.Vm.ActivateAsync();

        Assert.Equal(mine.Id, Assert.Single(rig.Vm.MissingEvents).Event.Id);
        Assert.Equal(mine.Id, Assert.Single(rig.Vm.RecentEvents).Event.Id);
        Assert.Equal(mine.Id, Assert.Single(rig.Vm.Timeline.AllItems).Event.Id);
    });

    // ------------------------------------------------------------------ S2-6 nothing lost on close

    [Fact]
    public Task Closing_right_after_tagging_with_the_outcome_picker_open_keeps_the_event_and_the_chosen_outcome() => Sta.RunAsync(async () =>
    {
        using var rig = await TagPageViewModelTests.TagRig.CreateAsync();
        await rig.Video.GoToFrameAsync(100);
        await Sta.DrainAsync();
        Press(rig, Key.D1);
        Press(rig, Key.Escape); // skip location -> picker
        Press(rig, Key.E); // highlight "goal" (not confirmed)
        Assert.True(rig.Vm.IsOutcomePickerOpen);
        Assert.True(rig.Vm.HasPendingWork);

        var error = await rig.Vm.PrepareForShutdownAsync();

        Assert.Null(error);
        Assert.False(rig.Vm.IsOutcomePickerOpen);
        Assert.False(rig.Vm.HasPendingWork);

        var path = ProjectPathOf(rig);
        await rig.Project.CloseAsync();
        await rig.Project.OpenAsync(path);
        var store = rig.Project.Store!;
        var ev = Assert.Single(store.ListEvents(Assert.Single(store.ListMatches()).Id));
        Assert.Equal("SHOT", ev.Code);
        Assert.Equal("goal", ev.Outcome.Value);
    });

    [Fact]
    public Task Closing_the_window_flushes_the_tag_page_before_the_project_is_disposed() => Sta.RunAsync(async () =>
    {
        using var rig = await TagPageViewModelTests.TagRig.CreateAsync();
        var import = new ImportPageViewModel(rig.Player, new TagPageViewModelTests.NoVideoPicker(), rig.Video, simulatedPlayer: true, project: rig.Project);
        var shell = new ShellViewModel(rig.Video, import, new ApplicationThemeService(Application.Current.Resources, ThemeKind.Dark), simulatedPlayer: true);
        var window = new MainWindow
        {
            DataContext = shell,
            WindowStartupLocation = WindowStartupLocation.Manual,
            Left = -20000,
            Top = -20000,
            Width = 1024,
            Height = 640,
            ShowActivated = false,
            ShowInTaskbar = false,
        };
        window.Show();
        try
        {
            shell.Select(WorkspaceId.Tag);
            await Sta.DrainAsync();
            var tag = (TagPageViewModel)shell.CurrentPage;
            await tag.FlushPendingWritesAsync();
            await rig.Video.GoToFrameAsync(100);
            await Sta.DrainAsync();
            Assert.True(tag.HandlePreviewKeyDown(Key.D1, ModifierKeys.None, false, false, false));
            tag.HandleKeyUp(Key.D1);
            Assert.True(tag.HandlePreviewKeyDown(Key.Escape, ModifierKeys.None, false, false, false));
            tag.HandleKeyUp(Key.Escape);
            Assert.True(tag.HandlePreviewKeyDown(Key.E, ModifierKeys.None, false, false, false));
            tag.HandleKeyUp(Key.E);
            Assert.True(tag.IsOutcomePickerOpen);

            var closed = new TaskCompletionSource();
            window.Closed += (_, _) => closed.TrySetResult();
            window.Close();
            while (!closed.Task.IsCompleted)
            {
                await Sta.DrainAsync();
                await Task.Delay(20);
            }

            var path = ProjectPathOf(rig);
            await rig.Project.CloseAsync();
            await rig.Project.OpenAsync(path);
            var store = rig.Project.Store!;
            var ev = Assert.Single(store.ListEvents(Assert.Single(store.ListMatches()).Id));
            Assert.Equal("goal", ev.Outcome.Value);
        }
        finally
        {
            if (window.IsVisible)
            {
                window.Close();
            }
        }
    });

    [Fact]
    public Task Closing_the_window_with_the_outcome_picker_open_and_nothing_highlighted_still_closes_and_keeps_the_event() => Sta.RunAsync(async () =>
    {
        using var rig = await TagPageViewModelTests.TagRig.CreateAsync();
        var import = new ImportPageViewModel(rig.Player, new TagPageViewModelTests.NoVideoPicker(), rig.Video, simulatedPlayer: true, project: rig.Project);
        var shell = new ShellViewModel(rig.Video, import, new ApplicationThemeService(Application.Current.Resources, ThemeKind.Dark), simulatedPlayer: true);
        var window = new MainWindow
        {
            DataContext = shell,
            WindowStartupLocation = WindowStartupLocation.Manual,
            Left = -20000,
            Top = -20000,
            Width = 1024,
            Height = 640,
            ShowActivated = false,
            ShowInTaskbar = false,
        };
        window.Show();
        try
        {
            shell.Select(WorkspaceId.Tag);
            await Sta.DrainAsync();
            var tag = (TagPageViewModel)shell.CurrentPage;
            await tag.FlushPendingWritesAsync();
            await rig.Video.GoToFrameAsync(100);
            await Sta.DrainAsync();
            Assert.True(tag.HandlePreviewKeyDown(Key.D1, ModifierKeys.None, false, false, false));
            tag.HandleKeyUp(Key.D1);
            Assert.True(tag.HandlePreviewKeyDown(Key.Escape, ModifierKeys.None, false, false, false)); // skip location -> picker
            tag.HandleKeyUp(Key.Escape);
            await tag.FlushPendingWritesAsync();
            Assert.True(tag.IsOutcomePickerOpen);
            Assert.Equal(-1, tag.HighlightedOutcomeIndex); // nothing chosen: closing queues no write at all

            var closed = new TaskCompletionSource();
            window.Closed += (_, _) => closed.TrySetResult();
            window.Close();
            for (var i = 0; i < 100 && !closed.Task.IsCompleted; i++)
            {
                await Sta.DrainAsync();
                await Task.Delay(50);
            }

            Assert.True(closed.Task.IsCompleted, "the window must close even when closing has nothing to write");

            var path = ProjectPathOf(rig);
            await rig.Project.CloseAsync();
            await rig.Project.OpenAsync(path);
            var store = rig.Project.Store!;
            var ev = Assert.Single(store.ListEvents(Assert.Single(store.ListMatches()).Id));
            Assert.Equal("SHOT", ev.Code);
            Assert.False(ev.Outcome.IsKnown);
        }
        finally
        {
            if (window.IsVisible)
            {
                window.Close();
            }
        }
    });

    [Fact]
    public Task Closing_while_a_template_save_is_still_running_does_not_hang_the_ui_thread() => Sta.RunAsync(async () =>
    {
        using var rig = await TagPageViewModelTests.TagRig.CreateAsync();
        rig.Vm.OpenTemplateEditorCommand.Execute(null);
        var editor = rig.Vm.TemplateEditor!;
        if (editor.IsCreatingCustomCopy)
        {
            editor.CustomName = "My buttons";
        }

        // The save is queued but has not finished (it runs on a worker thread); closing must wait for it without spinning the UI thread.
        var save = editor.SaveCommand.ExecuteAsync();
        Assert.True(rig.Vm.HasPendingWork);
        var prepare = rig.Vm.PrepareForShutdownAsync();
        var finished = await Task.WhenAny(prepare, Task.Delay(TimeSpan.FromSeconds(8)));
        Assert.True(finished == prepare, "PrepareForShutdownAsync must finish once the template save has");
        Assert.Null(await prepare);
        await save;
        Assert.False(rig.Vm.HasPendingWork);
    });

    // ------------------------------------------------------------------ nit: tick frame uses ceil

    [Fact]
    public void Timeline_tick_frame_never_lies_before_the_labelled_second()
    {
        // 29.97 fps: second 1 is at frame 29.97 -> the first frame at or after it is 30, not 29.
        var mapper = new TimelineCoordinateMapper(frameCount: 3000, viewportWidth: 1200);
        mapper.SetZoom(4.0);
        mapper.SetScrollOffset(0);
        var info = new VideoInfo(
            VideoId: new string('a', 64),
            Width: 1920,
            Height: 1080,
            FrameCount: 3000,
            TimeBaseNumerator: 1001,
            TimeBaseDenominator: 30000,
            FrameRateNumerator: 30000,
            FrameRateDenominator: 1001,
            IsConstantFrameRate: true,
            Duration: TimeSpan.FromSeconds(100),
            PtsSha256: new string('b', 64));

        var ticks = TimelineTimeAxis.BuildTicks(mapper, info, minLabelSpacingPx: 20);
        var oneSecond = ticks.Single(t => t.Label == "00:01");
        Assert.Equal(30, oneSecond.Frame);
        Assert.All(ticks.Where(t => t.Label != "00:00"), t =>
        {
            var parts = t.Label.Split(':');
            var seconds = (int.Parse(parts[0], System.Globalization.CultureInfo.InvariantCulture) * 60) + int.Parse(parts[1], System.Globalization.CultureInfo.InvariantCulture);
            Assert.True(t.Frame * 1001.0 / 30000.0 >= seconds - 1e-9, $"{t.Label} is at frame {t.Frame}");
        });
    }
}
