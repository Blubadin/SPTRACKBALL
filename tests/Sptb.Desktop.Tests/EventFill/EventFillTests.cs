using System.Globalization;
using Sptb.Analytics.EventFill;
using Sptb.Desktop.EventFill;
using Sptb.Desktop.Localization;
using Sptb.Desktop.Resources;
using Sptb.Domain;
using Sptb.Storage;
using Xunit;

namespace Sptb.Desktop.Tests.EventFill;

/// <summary>T19b part B: the fill panel without a window.</summary>
public sealed class EventFillTests
{
    /// <summary>A project with one seeded video and a panel whose writes run at once.</summary>
    private sealed class Rig : IDisposable
    {
        private readonly string _dir = Path.Combine(Path.GetTempPath(), "sptb-t19b-" + Guid.NewGuid().ToString("N"));

        public Rig(int trackCount = 2, bool pitch = true, bool ball = true, bool calibrate = true)
        {
            Directory.CreateDirectory(_dir);
            var path = Path.Combine(_dir, "p.sptb");
            var videoId = VideoId.Parse(new string('d', 64));
            Store = ProjectStore.Create(path);
            Store.BindVideo(ReviewTracksConfigAndCacheTests.MakeVerified(videoId.Hex, 600, cfr: true, decoded: 600, width: 1280, height: 720), @"C:\video\d.mp4", "test");
            Seed = EventFillSeed.Apply(Store, path, videoId, trackCount, 600, pitch, ball, calibrate);
            Vm = new EventFillViewModel(new EventFillHost(() => Store, () => CurrentVideo, Write, frame => { Sought = frame; return Task.CompletedTask; }, frame => "t" + frame.ToString(CultureInfo.InvariantCulture), "user"));
        }

        public ProjectStore Store { get; }

        public EventFillSeed Seed { get; }

        public EventFillViewModel Vm { get; }

        public bool OtherVideo { get; set; }

        public VideoId? CurrentVideo => OtherVideo ? null : Seed?.VideoId;

        public long Sought { get; private set; } = -1;

        /// <summary>Something that happens between the click and the queued write.</summary>
        public Action? BeforeWrite { get; set; }

        private Task Write(Action<ProjectStore> work)
        {
            BeforeWrite?.Invoke();
            try
            {
                work(Store);
            }
            catch (StorageException)
            {
                // the page's queue shows it in the status line
            }

            return Task.CompletedTask;
        }

        public async Task OpenAsync()
        {
            Vm.Open();
            await Vm.Running;
        }

        public async Task SaveAsync()
        {
            Vm.SaveCommand.Execute(null);
            await Vm.Running;
        }

        public void Dispose()
        {
            Vm.Dispose();
            Store.Dispose();
            try
            {
                Directory.Delete(_dir, recursive: true);
            }
            catch (IOException)
            {
            }
        }
    }

    [Fact]
    public async Task Opening_and_closing_writes_nothing()
    {
        using var rig = new Rig();
        rig.Seed.Add();
        rig.Seed.Add(200, "SHOT");
        var before = rig.Seed.Dump();

        await rig.OpenAsync();
        Assert.True(rig.Vm.CanSave);
        Assert.Equal(2, rig.Vm.Rows.Count);
        rig.Vm.Rows[0].JumpCommand.Execute(null);
        rig.Vm.CloseCommand.Execute(null);

        Assert.Equal(100, rig.Sought);
        Assert.False(rig.Vm.IsOpen);
        Assert.Equal(before, rig.Seed.Dump());
    }

    [Fact]
    public async Task One_undo_takes_the_whole_save_back_and_nothing_a_person_placed_or_must_place_is_touched()
    {
        using var rig = new Rig();
        var pass = rig.Seed.Add();
        var other = rig.Seed.Add(150);
        var shot = rig.Seed.Add(200, "SHOT");
        var human = rig.Seed.Add(250, change: e => e with { Location = Known.Of(new PitchPoint(1, 2)), LocationSource = Known.Of(Source.Human) });
        var noTrack = rig.Seed.Add(300, change: e => e with { TeamId = Known.Of(rig.Store.ListTeams().Single(t => t.Id != rig.Seed.Home).Id) });
        var before = rig.Seed.DumpEvents();

        await rig.OpenAsync();
        await rig.SaveAsync();

        Assert.Equal(Known.Of(Source.Inferred), rig.Store.GetEvent(pass.Id)!.LocationSource);
        Assert.Equal(Known.Of(new PitchPoint(10, 20)), rig.Store.GetEvent(other.Id)!.Location);
        Assert.Equal(shot.Location, rig.Store.GetEvent(shot.Id)!.Location);
        Assert.Equal(human.Location, rig.Store.GetEvent(human.Id)!.Location);
        Assert.False(rig.Store.GetEvent(noTrack.Id)!.Location.IsKnown);
        Assert.All(rig.Store.ListEvents(rig.Seed.MatchId), e => Assert.False(e.PlayerId.IsKnown)); // no name without a click
        Assert.Equal(string.Format(CultureInfo.InvariantCulture, Loc.Instance[Strings.TagFillSaved], 2, 1, 0), rig.Vm.MessageText); // UNKNOWN is not counted as filled

        rig.Store.Undo(Guid.NewGuid(), "user");
        Assert.Equal(before, rig.Seed.DumpEvents());
    }

    [Fact]
    public async Task A_location_button_is_filled_only_after_its_row_asks()
    {
        using var rig = new Rig();
        var shot = rig.Seed.Add(200, "SHOT");
        await rig.OpenAsync();
        Assert.False(rig.Vm.CanSave);
        var row = Assert.Single(rig.Vm.Rows);
        Assert.True(row.ShowAsk);

        row.AskCommand!.Execute(null);
        await rig.Vm.Running;
        Assert.False(Assert.Single(rig.Vm.Rows).ShowAsk);
        Assert.False(rig.Store.GetEvent(shot.Id)!.Location.IsKnown);

        await rig.SaveAsync();
        Assert.Equal(Known.Of(Source.Inferred), rig.Store.GetEvent(shot.Id)!.LocationSource);
    }

    [Fact]
    public async Task A_click_on_a_suggestion_names_the_player_and_says_when_it_names_the_team_too()
    {
        using var rig = new Rig();
        var withTeam = rig.Seed.Add();
        var noTeam = rig.Seed.Add(200, change: e => e with { TeamId = Known.Unknown<Guid>(UnknownReason.NotTagged) });
        await rig.OpenAsync();

        var first = Assert.Single(rig.Vm.Rows[0].Suggestions);
        var second = Assert.Single(rig.Vm.Rows[1].Suggestions);
        Assert.Contains("9 Nearman", first.Text, StringComparison.Ordinal);
        Assert.Contains("0.5", first.Text, StringComparison.Ordinal);
        Assert.DoesNotContain("Home FC", first.Text, StringComparison.Ordinal);
        Assert.Contains("Home FC", second.Text, StringComparison.Ordinal);

        second.Command.Execute(null);
        await rig.Vm.Running;
        var named = rig.Store.GetEvent(noTeam.Id)!;
        Assert.Equal((Known.Of(rig.Seed.Near.Id), Known.Of(rig.Seed.Home)), (named.PlayerId, named.TeamId));
        Assert.False(rig.Store.GetEvent(withTeam.Id)!.PlayerId.IsKnown);
        Assert.Empty(rig.Vm.Rows.Single(r => r.EventId == noTeam.Id).Suggestions);
    }

    [Theory]
    [InlineData("event")]
    [InlineData("newEvent")]
    [InlineData("track")]
    [InlineData("calibration")]
    public async Task A_change_after_the_preview_saves_nothing_and_shows_the_new_one(string change)
    {
        using var rig = new Rig();
        var e = rig.Seed.Add();
        await rig.OpenAsync();
        rig.BeforeWrite = () =>
        {
            switch (change)
            {
                case "event": rig.Store.EditEvent(new EditEventCommand(Guid.NewGuid(), Guid.NewGuid(), "user", e with { Outcome = Known.Of("ok") })); break;
                case "newEvent": rig.Seed.Add(300); break;
                case "track": rig.Store.SetTrackIdentity(rig.Seed.Tracks[0], Known.Of(TrackRole.Player), Known.Of(rig.Seed.Home), Known.Unknown<Guid>(UnknownReason.NotTagged), "user"); break;
                default: rig.Store.DeleteCalibration(rig.Store.ListCalibrations(rig.Seed.VideoId).Single().Id, "user"); break;
            }
        };

        await rig.SaveAsync();

        Assert.False(rig.Store.GetEvent(e.Id)!.Location.IsKnown);
        Assert.False(rig.Store.GetEvent(e.Id)!.LocationSource.IsKnown);
        Assert.Equal(UnknownReason.NotTagged, rig.Store.GetEvent(e.Id)!.Location.Reason);
        Assert.Equal(Loc.Instance[Strings.TagFillChanged], rig.Vm.MessageText);
        if (change == "calibration") Assert.Equal(EventFillBlock.NoCalibration, rig.Vm.Shown!.Block);

        // pressing again saves what is shown now
        rig.BeforeWrite = null;
        if (change == "calibration") return;
        await rig.SaveAsync();
        Assert.StartsWith(Loc.Instance[Strings.TagFillSaved].Split('{')[0], rig.Vm.MessageText, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_save_still_queued_when_the_video_changes_writes_nothing()
    {
        using var rig = new Rig();
        rig.Seed.Add();
        await rig.OpenAsync();
        var before = rig.Seed.Dump();
        rig.BeforeWrite = () =>
        {
            rig.OtherVideo = true;
            rig.Vm.FollowVideo();
        };

        await rig.SaveAsync();

        Assert.False(rig.Vm.IsOpen);
        Assert.Equal(before, rig.Seed.Dump());
    }

    [Theory]
    [InlineData(EventFillBlock.NoEvents)]
    [InlineData(EventFillBlock.NoCalibration)]
    [InlineData(EventFillBlock.PitchPending)]
    [InlineData(EventFillBlock.NoTracks)]
    [InlineData(EventFillBlock.NoBall)]
    public async Task Each_state_that_allows_no_plan_is_named(object expected)
    {
        var block = (EventFillBlock)expected;
        using var rig = new Rig(trackCount: block == EventFillBlock.NoTracks ? 0 : 2, ball: block != EventFillBlock.NoBall, calibrate: block != EventFillBlock.NoCalibration);
        if (block != EventFillBlock.NoEvents) rig.Seed.Add();
        if (block == EventFillBlock.PitchPending)
        {
            rig.Store.SaveCalibration(rig.Store.ListCalibrations(rig.Seed.VideoId).Single() with { ValidSpan = new FrameSpan(0, 500) }, "user");
        }

        await rig.OpenAsync();

        Assert.Equal(block, rig.Vm.Shown!.Block);
        Assert.Equal(Loc.Instance[EventFillViewModel.BlockKey(block)], rig.Vm.SummaryText);
        Assert.False(rig.Vm.CanSave);
        Assert.Empty(rig.Vm.Rows);
    }

    [Fact]
    public void Without_a_project_or_a_video_of_it_the_panel_says_so()
    {
        Assert.Equal(EventFillBlock.NoProject, EventFillService.Load(null, null, new HashSet<Guid>(), false).Block);
        using var rig = new Rig();
        Assert.Equal(EventFillBlock.NoVideo, EventFillService.Load(rig.Store, null, new HashSet<Guid>(), false).Block);
        Assert.Equal(EventFillBlock.NoVideo, EventFillService.Load(rig.Store, VideoId.Parse(new string('e', 64)), new HashSet<Guid>(), false).Block);
    }

    [Fact]
    public async Task Filled_locations_are_planned_again_only_when_asked()
    {
        using var rig = new Rig();
        var e = rig.Seed.Add();
        await rig.OpenAsync();
        await rig.SaveAsync();
        var saved = rig.Seed.Dump();

        await rig.OpenAsync();
        Assert.False(rig.Vm.Recompute);
        Assert.False(rig.Vm.CanSave);

        rig.Vm.Recompute = true;
        await rig.Vm.Running;
        Assert.Contains(rig.Vm.Shown!.Preview!.Plan.Events, r => r.Event.Id == e.Id && r.Outcome == EventFillOutcome.Filled);
        Assert.Equal(saved, rig.Seed.Dump());
    }

    [Fact]
    public void Every_cause_and_state_has_its_own_English_and_Thai_text()
    {
        var keys = Enum.GetValues<EventFillDiagnostic>().Select(EventFillViewModel.DiagnosticKey)
            .Concat(Enum.GetValues<EventSkipReason>().Select(EventFillViewModel.SkipKey))
            .Concat(Enum.GetValues<EventFillBlock>().Select(EventFillViewModel.BlockKey))
            .ToList();
        Assert.Equal(keys.Count, keys.Distinct(StringComparer.Ordinal).Count());
        var before = Loc.Instance.Language;
        try
        {
            Loc.Instance.Language = AppLanguage.English;
            var english = keys.Select(k => Loc.Instance[k]).ToList();
            Loc.Instance.Language = AppLanguage.Thai;
            for (var i = 0; i < keys.Count; i++)
            {
                Assert.NotEqual(keys[i], english[i]);
                Assert.Matches("[\u0E00-\u0E7F]", Loc.Instance[keys[i]]);
            }
        }
        finally
        {
            Loc.Instance.Language = before;
        }
    }

    [Fact]
    public async Task The_rows_follow_a_language_switch()
    {
        var before = Loc.Instance.Language;
        try
        {
            Loc.Instance.Language = AppLanguage.English;
            using var rig = new Rig();
            rig.Seed.Add();
            await rig.OpenAsync();
            Assert.Contains("Label PASS", rig.Vm.Rows[0].TitleText, StringComparison.Ordinal);
            Loc.Instance.Language = AppLanguage.Thai;
            Assert.Contains("ไทย PASS", rig.Vm.Rows[0].TitleText, StringComparison.Ordinal);
            Assert.Matches("[\u0E00-\u0E7F]", rig.Vm.SummaryText);
        }
        finally
        {
            Loc.Instance.Language = before;
        }
    }
}
