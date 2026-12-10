using Sptb.Analytics.Calibration;
using Sptb.Desktop.Localization;
using Sptb.Desktop.Pages;
using Sptb.Desktop.Projection;
using Sptb.Desktop.Resources;
using Sptb.Desktop.Review;
using Sptb.Domain;
using Sptb.Desktop.Video;
using Xunit;

namespace Sptb.Desktop.Tests;

/// <summary>T16m acceptance 7: the mini map's view model, and that it is fed only from the frame-window cache (never from Storage per frame).</summary>
public sealed class MiniMapTests
{
    private static readonly VideoId Video = VideoId.Parse(new string('e', 64));
    private static readonly Guid Run = Guid.NewGuid();
    private static readonly Guid TeamHome = Guid.NewGuid();
    private static readonly Guid TeamAway = Guid.NewGuid();
    private static readonly Guid Unlisted = Guid.NewGuid();

    private static MiniMapContext Size(double? length = 105, double? width = 68) => new(
        length is { } l ? Known.Of(l) : Known.Unknown<double>(UnknownReason.NotTagged),
        width is { } w ? Known.Of(w) : Known.Unknown<double>(UnknownReason.NotTagged));

    private static MiniMapDot Dot(Known<PitchPoint> pitch, Known<Rgb>? kit = null, TrackRole role = TrackRole.Player, Known<bool>? inPitch = null) =>
        new(Guid.NewGuid(), "#1", Known.Of(role), kit ?? Known.Of(new Rgb(200, 10, 10)), pitch,
            inPitch ?? (pitch.TryGetValue(out var p) ? Known.Of(p.X >= 0 && p.X <= 105 && p.Y >= 0 && p.Y <= 68) : Known.Unknown<bool>(UnknownReason.NoCalibration)));

    private static Known<PitchPoint> At(double x, double y) => Known.Of(new PitchPoint(x, y));

    private static Known<PitchPoint> NoPosition { get; } = Known.Unknown<PitchPoint>(UnknownReason.NoCalibration);

    [Fact]
    public void A_dot_with_a_known_position_is_drawn_and_one_without_is_only_counted_never_put_at_a_guessed_place()
    {
        var vm = new MiniMapViewModel();

        vm.ShowFrame(new FrameOverlay([], [Dot(At(10, 20)), Dot(NoPosition), Dot(Known.Unknown<PitchPoint>(UnknownReason.Ambiguous))], Size()));

        Assert.Equal(MiniMapState.Ready, vm.State);
        var mark = Assert.Single(vm.Marks);
        Assert.Equal(new PitchPoint(10, 20), mark.Position);
        Assert.Equal(2, vm.UnknownCount);
        Assert.True(vm.HasModel);
        Assert.Equal("1 dots on the pitch · 2 tracks with unknown position", WithLanguage(AppLanguage.English, () => vm.StatusText));
    }

    [Fact]
    public void A_position_outside_the_lines_is_kept_where_it_is_and_marked_as_outside()
    {
        var vm = new MiniMapViewModel();

        vm.ShowFrame(new FrameOverlay([], [Dot(At(-3.5, 70)), Dot(At(0, 0)), Dot(At(105, 68)), Dot(At(52.5, 34))], Size()));

        Assert.Equal(4, vm.Marks.Count);
        var outside = vm.Marks.Single(m => !m.InPitch);
        Assert.Equal(new PitchPoint(-3.5, 70), outside.Position); // real data, not clamped
        Assert.Equal(3, vm.Marks.Count(m => m.InPitch)); // a point on a line is inside
    }

    [Fact]
    public void The_team_kit_colour_is_used_and_grey_when_it_is_not_known_and_a_referee_is_marked()
    {
        var vm = new MiniMapViewModel();
        var kit = Known.Of(new Rgb(10, 20, 30));

        vm.ShowFrame(new FrameOverlay([], [Dot(At(1, 1), kit), Dot(At(2, 2), Known.Unknown<Rgb>(UnknownReason.NotTagged)), Dot(At(3, 3), kit, TrackRole.Referee)], Size()));

        Assert.Equal(kit, vm.Marks[0].Kit);
        Assert.False(vm.Marks[1].Kit.IsKnown);
        Assert.Equal(new Rgb(140, 140, 140), MiniMapViewModel.NeutralGrey);
        Assert.False(vm.Marks[0].IsReferee);
        Assert.True(vm.Marks[2].IsReferee);
    }

    [Fact]
    public void The_hollow_mark_follows_the_InPitch_answer_that_is_stored_not_a_new_calculation()
    {
        var vm = new MiniMapViewModel();

        vm.ShowFrame(new FrameOverlay([], [Dot(At(10, 20), inPitch: Known.Of(false)), Dot(At(-3, 70), inPitch: Known.Of(true))], Size()));

        Assert.False(vm.Marks[0].InPitch); // stored "outside": drawn hollow although the point lies inside the lines of this size
        Assert.True(vm.Marks[1].InPitch);
    }

    [Fact]
    public void The_grey_of_an_unknown_team_colour_is_the_one_of_the_timeline_rows()
    {
        Assert.Equal(Sptb.Desktop.Timeline.TimelineViewModel.NeutralRowGrey, MiniMapViewModel.NeutralGrey);
    }

    [Fact]
    public void When_no_track_has_a_position_the_status_names_the_reason_that_is_really_the_main_one()
    {
        var vm = new MiniMapViewModel();
        var ambiguous = Known.Unknown<PitchPoint>(UnknownReason.Ambiguous);
        vm.ShowFrame(new FrameOverlay([], [Dot(ambiguous), Dot(ambiguous), Dot(NoPosition)], Size()));
        var ambiguousText = WithLanguage(AppLanguage.English, () => vm.StatusText);
        Assert.Contains("ambiguous", ambiguousText, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("no usable calibration", ambiguousText, StringComparison.OrdinalIgnoreCase);

        vm.ShowFrame(new FrameOverlay([], [Dot(NoPosition), Dot(NoPosition), Dot(ambiguous)], Size()));
        Assert.Contains("no usable calibration", WithLanguage(AppLanguage.English, () => vm.StatusText), StringComparison.OrdinalIgnoreCase);

        vm.ShowFrame(new FrameOverlay([], [Dot(Known.Unknown<PitchPoint>(UnknownReason.NotTagged))], Size()));
        var other = WithLanguage(AppLanguage.English, () => vm.StatusText);
        Assert.DoesNotContain("no usable calibration", other, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("ambiguous", other, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void The_status_says_when_the_calculation_is_running_stopped_or_failed_instead_of_blaming_the_calibration()
    {
        var vm = new MiniMapViewModel();
        vm.ShowFrame(new FrameOverlay([], [Dot(NoPosition), Dot(NoPosition)], Size()));

        vm.SetProjection(PitchProjectionPhase.Computing, 37);
        Assert.Equal("2 tracks have no pitch position yet · calculating 37%", WithLanguage(AppLanguage.English, () => vm.StatusText));
        Assert.Contains("37", WithLanguage(AppLanguage.Thai, () => vm.StatusText), StringComparison.Ordinal);

        vm.SetProjection(PitchProjectionPhase.Cancelled, null);
        Assert.Contains("stopped", WithLanguage(AppLanguage.English, () => vm.StatusText), StringComparison.OrdinalIgnoreCase);

        vm.SetProjection(PitchProjectionPhase.Failed, null);
        Assert.Contains("failed", WithLanguage(AppLanguage.English, () => vm.StatusText), StringComparison.OrdinalIgnoreCase);

        vm.SetProjection(PitchProjectionPhase.UpToDate, null);
        Assert.Contains("no usable calibration", WithLanguage(AppLanguage.English, () => vm.StatusText), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task A_track_whose_team_the_boxes_cannot_resolve_gets_the_neutral_dot_not_the_kit_of_its_team_id()
    {
        var stranger = Guid.NewGuid(); // a team that is neither in the CV run mapping nor home or away of the active match: its box is drawn UNKNOWN
        var source = NewSource();
        var strangerTrack = source.Tracks[0] with { Id = Unlisted, TeamId = Known.Of(stranger) };
        var withStranger = new CountingSource
        {
            Tracks = [source.Tracks[0], strangerTrack],
            Teams = [.. source.Teams, new Team { Id = stranger, Name = "S", ShortName = "STR", KitPrimary = Known.Of(new Rgb(1, 200, 1)), KitSecondary = Known.Unknown<Rgb>(UnknownReason.NotTagged), GoalkeeperKit = Known.Unknown<Rgb>(UnknownReason.NotTagged), IsSavedForReuse = false }],
            Matches = source.Matches,
        };

        var frame = await new TrackOverlayCache().GetFrameAsync(withStranger, Video, 10);

        Assert.Equal(Known.Of(new Rgb(200, 10, 10)), frame.Dots.Single(d => d.TrackId == HomeTrack).Kit);
        Assert.False(frame.Dots.Single(d => d.TrackId == Unlisted).Kit.IsKnown);
        Assert.Equal(OverlayKind.Unknown, frame.Boxes[frame.Dots.ToList().FindIndex(d => d.TrackId == Unlisted)].Kind);
    }

    [Fact]
    public void A_referee_is_a_diamond_another_role_a_square_and_a_player_or_unknown_role_a_circle()
    {
        var vm = new MiniMapViewModel();
        var unknownRole = new MiniMapDot(Guid.NewGuid(), "?", Known.Unknown<TrackRole>(UnknownReason.NotTagged), Known.Of(new Rgb(1, 2, 3)), At(4, 4), Known.Of(true));

        vm.ShowFrame(new FrameOverlay([], [Dot(At(1, 1)), Dot(At(2, 2), role: TrackRole.Goalkeeper), Dot(At(3, 3), role: TrackRole.Referee), Dot(At(5, 5), role: TrackRole.Other), unknownRole], Size()));

        Assert.Equal([MiniMapShape.Circle, MiniMapShape.Circle, MiniMapShape.Diamond, MiniMapShape.Square, MiniMapShape.Circle], vm.Marks.Select(m => m.Shape).ToArray());
    }

    [Fact]
    public void A_click_on_a_dot_selects_that_track_a_click_on_empty_ground_selects_nothing_and_the_selection_follows_the_track_to_the_next_frame()
    {
        var vm = new MiniMapViewModel();
        var near = Dot(At(10, 20));
        var far = Dot(At(80, 50));
        vm.ShowFrame(new FrameOverlay([], [near, far], Size()));
        var mapper = new PitchDiagramMapper(105, 68, MiniMapViewModel.DiagramSide, 400, 260, MiniMapViewModel.DiagramMargin);
        var at = mapper.ToDiagram(new PitchPoint(10, 20));

        vm.SelectAt(at.X + 3, at.Y - 2, 400, 260); // inside the hit radius
        Assert.Equal(near.TrackId, vm.SelectedTrackId);
        Assert.True(vm.HasSelection);

        vm.SelectAt(at.X + 60, at.Y + 60, 400, 260); // empty ground
        Assert.Null(vm.SelectedTrackId);
        Assert.False(vm.HasSelection);

        vm.SelectTrack(far.TrackId);
        vm.ShowFrame(new FrameOverlay([], [near with { Pitch = At(11, 21) }, far with { Pitch = At(81, 51) }], Size()));
        Assert.Equal(far.TrackId, vm.SelectedTrackId); // still the same track after the frame moved
        Assert.Contains("81.0", WithLanguage(AppLanguage.English, () => vm.SelectedText), StringComparison.Ordinal);
        Assert.Contains("51.0", WithLanguage(AppLanguage.English, () => vm.SelectedText), StringComparison.Ordinal);

        vm.ShowFrame(new FrameOverlay([], [near], Size())); // the selected track is not in this frame
        Assert.Equal(far.TrackId, vm.SelectedTrackId);
        Assert.Contains("not in this frame", WithLanguage(AppLanguage.English, () => vm.SelectedText), StringComparison.Ordinal);
    }

    [Fact]
    public void A_selected_track_with_no_position_says_so_and_a_click_never_selects_a_track_that_is_not_drawn()
    {
        var vm = new MiniMapViewModel();
        var known = Dot(At(10, 20));
        var unknown = Dot(NoPosition);
        vm.ShowFrame(new FrameOverlay([], [known, unknown], Size()));

        vm.SelectTrack(unknown.TrackId);

        Assert.Contains("unknown", WithLanguage(AppLanguage.English, () => vm.SelectedText), StringComparison.Ordinal);
        Assert.NotEqual(unknown.TrackId, vm.TrackAt(0, 0, 400, 260));
        var mapper = new PitchDiagramMapper(105, 68, MiniMapViewModel.DiagramSide, 400, 260, MiniMapViewModel.DiagramMargin);
        var at = mapper.ToDiagram(new PitchPoint(10, 20));
        Assert.Equal(known.TrackId, vm.TrackAt(at.X, at.Y, 400, 260));
    }

    [Fact]
    public void Without_a_confirmed_pitch_size_nothing_is_drawn_and_the_text_says_why()
    {
        var vm = new MiniMapViewModel();

        vm.ShowFrame(new FrameOverlay([], [Dot(At(10, 20))], Size(null, null)));

        Assert.Equal(MiniMapState.NoPitchSize, vm.State);
        Assert.Empty(vm.Marks);
        Assert.False(vm.HasModel);
        Assert.Equal(Loc.Instance.Get(Strings.MiniMapStatusNoSize), vm.StatusText);
        vm.ShowFrame(new FrameOverlay([], [], Size(105, null))); // half a size is no size
        Assert.Equal(MiniMapState.NoPitchSize, vm.State);
    }

    [Fact]
    public void Every_state_has_its_own_thai_and_english_text()
    {
        var vm = new MiniMapViewModel();
        var texts = new Dictionary<string, (string En, string Th)>();
        void Capture(string name, Action show)
        {
            show();
            texts[name] = (WithLanguage(AppLanguage.English, () => vm.StatusText), WithLanguage(AppLanguage.Thai, () => vm.StatusText));
        }

        Capture("novideo", vm.ShowNoVideo);
        Capture("hidden", vm.ShowHidden);
        Capture("loading", vm.ShowLoading);
        Capture("failed", vm.ShowFailed);
        Capture("nosize", () => vm.ShowFrame(new FrameOverlay([], [], Size(null, null))));
        Capture("notracks", () => vm.ShowFrame(new FrameOverlay([], [], Size())));
        Capture("allunknown", () => vm.ShowFrame(new FrameOverlay([], [Dot(NoPosition)], Size())));
        Capture("count", () => vm.ShowFrame(new FrameOverlay([], [Dot(At(1, 1))], Size())));

        Assert.Equal(texts.Count, texts.Values.Select(t => t.En).Distinct().Count());
        Assert.Equal(texts.Count, texts.Values.Select(t => t.Th).Distinct().Count());
        Assert.All(texts.Values, t =>
        {
            Assert.DoesNotContain("[", t.En, StringComparison.Ordinal);
            Assert.DoesNotContain("[", t.Th, StringComparison.Ordinal);
            Assert.Contains(t.Th, c => c is >= '\u0E00' and <= '\u0E7F');
        });
    }

    [Fact]
    public void Loading_and_failed_clear_the_dots_so_the_map_never_shows_the_previous_frame_as_this_one()
    {
        var vm = new MiniMapViewModel();
        vm.ShowFrame(new FrameOverlay([], [Dot(At(10, 20))], Size()));
        Assert.Single(vm.Marks);

        vm.ShowLoading();
        Assert.Empty(vm.Marks);
        Assert.Equal(MiniMapState.Loading, vm.State);

        vm.ShowFrame(new FrameOverlay([], [Dot(At(10, 20))], Size()));
        vm.ShowFailed();
        Assert.Empty(vm.Marks);
        Assert.Equal(MiniMapState.Failed, vm.State);
    }

    [Fact]
    public void G1_is_always_on_the_left_of_the_map()
    {
        Assert.Equal(ImageSide.Left, MiniMapViewModel.DiagramSide);
        var mapper = new PitchDiagramMapper(105, 68, MiniMapViewModel.DiagramSide, 300, 190, 8);
        var g1 = mapper.ToDiagram(new PitchPoint(0, 34));
        var g2 = mapper.ToDiagram(new PitchPoint(105, 34));
        Assert.True(g1.X < g2.X);
        Assert.True(mapper.ToDiagram(new PitchPoint(52.5, 0)).Y < mapper.ToDiagram(new PitchPoint(52.5, 68)).Y); // T1 on top
    }

    [Fact]
    public async Task The_dots_of_every_frame_of_a_window_come_from_the_one_read_of_that_window_and_scrubbing_reads_nothing_more()
    {
        var source = NewSource();
        var cache = new TrackOverlayCache();

        var frame10 = await cache.GetFrameAsync(source, Video, 10);
        var reads = source.RangeCalls;
        var teamsRead = source.TeamCalls;
        var tracksRead = source.TrackCalls;

        Assert.Equal(1, cache.StoreReadCount);
        Assert.Equal(2, frame10.Dots.Count);
        Assert.Equal(frame10.Boxes.Count, frame10.Dots.Count);
        var home = frame10.Dots.Single(d => d.TrackId == HomeTrack);
        Assert.Equal(Known.Of(new Rgb(200, 10, 10)), home.Kit);
        Assert.Equal(At(10, 20), home.Pitch);
        var other = frame10.Dots.Single(d => d.TrackId == Unlisted);
        Assert.False(other.Kit.IsKnown);
        Assert.False(other.Role.IsKnown);
        Assert.Equal(Known.Of(105.0), frame10.Context.PitchLength);
        Assert.Equal(Known.Of(68.0), frame10.Context.PitchWidth);

        for (long frame = 0; frame < 250; frame += 7)
        {
            Assert.True(cache.TryGetCachedFrame(Video, frame, out var cached)); // no await, no store
            Assert.Equal(cached.Boxes.Count, cached.Dots.Count);
        }

        Assert.Equal(reads, source.RangeCalls);
        Assert.Equal(teamsRead, source.TeamCalls);
        Assert.Equal(tracksRead, source.TrackCalls);
        Assert.Equal(1, cache.StoreReadCount);
        Assert.Equal(At(11, 20), (await cache.GetFrameAsync(source, Video, 11)).Dots.Single(d => d.TrackId == HomeTrack).Pitch);
    }

    [Fact]
    public async Task Forgetting_the_frames_of_a_write_drops_only_their_windows_and_a_read_that_began_before_it_is_never_stored()
    {
        var source = NewSource();
        var cache = new TrackOverlayCache();
        await cache.GetFrameAsync(source, Video, 10); // window 0
        await cache.GetFrameAsync(source, Video, 300); // window 1
        Assert.Equal(2, cache.StoreReadCount);

        cache.InvalidateFrames(Video, 260, 270); // positions of window 1 were rewritten

        Assert.True(cache.TryGetCachedFrame(Video, 10, out _));
        Assert.False(cache.TryGetCachedFrame(Video, 300, out _));
        Assert.Equal(1, source.TrackCalls); // the track list is kept: only the frames changed
        source.Positions[(HomeTrack, 300)] = At(99, 1);
        var again = await cache.GetFrameAsync(source, Video, 300);
        Assert.Equal(At(99, 1), again.Dots.Single(d => d.TrackId == HomeTrack).Pitch);
        Assert.Equal(3, cache.StoreReadCount);

        // A read of window 0 that is running when its frames are rewritten: what it read is the old data and must not be kept.
        var gate = new ManualResetEventSlim(false);
        source.Hold = gate;
        cache.InvalidateFrames(Video, 0, 0);
        var running = cache.GetFrameAsync(source, Video, 5);
        await WaitUntilAsync(() => source.Waiting);
        cache.InvalidateFrames(Video, 0, 249); // rewritten again while the read waits
        source.Hold = null;
        gate.Set();
        var result = await running;

        Assert.NotNull(result); // the caller still gets a frame (a second read, at the new stamp)
        Assert.True(cache.TryGetCachedFrame(Video, 5, out var kept));
        Assert.Equal(At(5, 20), kept.Dots.Single(d => d.TrackId == HomeTrack).Pitch);
    }

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        var timer = System.Diagnostics.Stopwatch.StartNew();
        while (!condition())
        {
            Assert.True(timer.Elapsed < TimeSpan.FromSeconds(10), "timed out");
            await Task.Delay(5);
        }
    }

    private static readonly Guid HomeTrack = Guid.NewGuid();

    private static CountingSource NewSource()
    {
        var source = new CountingSource
        {
            Tracks =
            [
                new Track
                {
                    Id = HomeTrack, VideoId = Video, CvRunId = Run, CvTrackId = 1, IsPinned = false, NeedsReview = false, Role = Known.Of(TrackRole.Player), TeamId = Known.Of(TeamHome),
                    TeamConfidence = Known.Of(0.9), KitColourLab = Known.Unknown<LabColour>(UnknownReason.NotTagged), PlayerId = Known.Unknown<Guid>(UnknownReason.NotTagged),
                    IdentitySource = Source.Cv, Source = Source.Cv, Confidence = Known.Of(0.9),
                },
            ],
            Teams = [new Team { Id = TeamHome, Name = "Home", ShortName = "HOM", KitPrimary = Known.Of(new Rgb(200, 10, 10)), KitSecondary = Known.Unknown<Rgb>(UnknownReason.NotTagged), GoalkeeperKit = Known.Unknown<Rgb>(UnknownReason.NotTagged), IsSavedForReuse = false }],
            Matches =
            [
                new Sptb.Domain.Match
                {
                    Id = Guid.NewGuid(), Title = "M", Date = Known.Unknown<DateOnly>(UnknownReason.NotTagged), Competition = Known.Unknown<string>(UnknownReason.NotTagged), Venue = Known.Unknown<string>(UnknownReason.NotTagged),
                    PitchLength = Known.Of(105.0), PitchWidth = Known.Of(68.0), HomeTeamId = TeamHome, AwayTeamId = TeamAway,
                },
            ],
        };
        return source;
    }

    // The language is global and a window of another test may still listen to it, so it is only changed on the shared UI thread.
    private static string WithLanguage(AppLanguage language, Func<string> read) => Sta.Run(() =>
    {
        var before = Loc.Instance.Language;
        try
        {
            Loc.Instance.Language = language;
            return read();
        }
        finally
        {
            Loc.Instance.Language = before;
        }
    });

    /// <summary>Two tracks (one in the track list, one not), a point per frame 0..519; the listed track's position is (frame mod 250 + something): easy to tell frames apart.</summary>
    private sealed class CountingSource : ITrackOverlaySource
    {
        private int _range;
        private int _teams;
        private int _tracks;
        private volatile bool _waiting;

        public IReadOnlyList<Track> Tracks { get; init; } = [];

        public IReadOnlyList<Team> Teams { get; init; } = [];

        public IReadOnlyList<Sptb.Domain.Match> Matches { get; init; } = [];

        public Dictionary<(Guid Track, long Frame), Known<PitchPoint>> Positions { get; } = [];

        public ManualResetEventSlim? Hold { get; set; }

        public bool Waiting => _waiting;

        public int RangeCalls => Volatile.Read(ref _range);

        public int TeamCalls => Volatile.Read(ref _teams);

        public int TrackCalls => Volatile.Read(ref _tracks);

        public IReadOnlyList<Track> ListTracks(VideoId videoId)
        {
            Interlocked.Increment(ref _tracks);
            return Tracks;
        }

        public IReadOnlyList<Sptb.Domain.CvRun> ListCvRuns(VideoId videoId) => [];

        public IReadOnlyList<Sptb.Domain.Match> ListMatches() => Matches;

        public IReadOnlyList<Team> ListTeams()
        {
            Interlocked.Increment(ref _teams);
            return Teams;
        }

        public IReadOnlyList<TrackPoint> ListTrackPointsInRange(VideoId videoId, long startFrame, long endFrame)
        {
            Interlocked.Increment(ref _range);
            var snapshot = Hold;
            if (snapshot is not null)
            {
                _waiting = true;
                snapshot.Wait();
                _waiting = false;
            }

            var points = new List<TrackPoint>();
            for (var frame = startFrame; frame <= Math.Min(endFrame, 519); frame++)
            {
                foreach (var id in new[] { HomeTrack, Unlisted })
                {
                    var position = Positions.TryGetValue((id, frame), out var set) ? set : id == HomeTrack ? At(frame % 250, 20) : NoPosition;
                    points.Add(new TrackPoint
                    {
                        TrackId = id, Frame = frame, BBox = new ImageBox(1, 2, 3, 4), Foot = new ImagePoint(2, 4), Pitch = position,
                        InPitch = position.IsKnown ? Known.Of(true) : Known.Unknown<bool>(UnknownReason.NoCalibration), Source = Source.Cv, Confidence = Known.Of(0.8),
                    });
                }
            }

            return points;
        }
    }
}
