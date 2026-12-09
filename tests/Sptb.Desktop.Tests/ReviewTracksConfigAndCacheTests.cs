using System.Reflection;
using System.Text.Json;
using Sptb.CvHost;
using Sptb.Desktop.Review;
using Sptb.Desktop.Video;
using Sptb.Domain;
using Sptb.Storage;
using Xunit;
using DomainMatch = Sptb.Domain.Match;

namespace Sptb.Desktop.Tests;

public sealed class ReviewTracksConfigAndCacheTests : IDisposable
{
    private static readonly string VideoHex = new('a', 64);
    private static readonly string PtsHex = new('b', 64);
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "sptb-t15ui-cfg-" + Guid.NewGuid().ToString("N"));

    public ReviewTracksConfigAndCacheTests()
    {
        Directory.CreateDirectory(_dir);
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(_dir, recursive: true);
        }
        catch (IOException)
        {
        }
    }

    internal static VerifiedVideo MakeVerified(string? hex = null, long frames = 1500, bool cfr = true, long? decoded = 1500, int width = 1280, int height = 720)
    {
        var ctor = typeof(VerifiedVideo).GetConstructors(BindingFlags.Instance | BindingFlags.NonPublic).Single(c => c.GetParameters().Length == 12);
        return (VerifiedVideo)ctor.Invoke(
        [
            VideoId.Parse(hex ?? VideoHex),
            width,
            height,
            frames,
            PtsHex,
            1,
            12800,
            25,
            1,
            cfr,
            TimeSpan.FromSeconds(frames / 25.0).Ticks,
            decoded is { } d ? Known.Of(d) : Known.Unknown<long>(UnknownReason.NotObserved),
        ]);
    }

    private sealed class FakeTrackSource : ITrackOverlaySource
    {
        public IReadOnlyList<Track> Tracks { get; init; } = [];
        public IReadOnlyList<Sptb.Domain.CvRun> CvRuns { get; init; } = [];
        public IReadOnlyList<DomainMatch> Matches { get; init; } = [];
        public Dictionary<Guid, IReadOnlyList<TrackPoint>> PointsByTrack { get; } = [];

        public IReadOnlyList<Track> ListTracks(VideoId videoId) => Tracks;
        public IReadOnlyList<Sptb.Domain.CvRun> ListCvRuns(VideoId videoId) => CvRuns;
        public IReadOnlyList<DomainMatch> ListMatches() => Matches;
        public IReadOnlyList<TrackPoint> ListTrackPointsInRange(VideoId videoId, long startFrame, long endFrame) =>
            [.. PointsByTrack.Values.SelectMany(p => p).Where(p => p.Frame >= startFrame && p.Frame <= endFrame).OrderBy(p => p.Frame).ThenBy(p => p.TrackId)];
    }

    [Fact]
    public void Config_factory_maps_match_kit_colours_and_keeps_contract_defaults()
    {
        using var store = ProjectStore.Create(Path.Combine(_dir, "match.sptb"));
        var homeId = Guid.NewGuid();
        var awayId = Guid.NewGuid();
        var home = new Team
        {
            Id = homeId,
            Name = "Home FC",
            ShortName = "HOM",
            KitPrimary = Known.Of(new Rgb(220, 30, 40)),
            KitSecondary = Known.Unknown<Rgb>(UnknownReason.NotTagged),
            GoalkeeperKit = Known.Of(new Rgb(10, 200, 30)),
            IsSavedForReuse = false,
        };
        var away = new Team
        {
            Id = awayId,
            Name = "Away Utd",
            ShortName = "AWY",
            KitPrimary = Known.Of(new Rgb(20, 80, 230)),
            KitSecondary = Known.Unknown<Rgb>(UnknownReason.NotTagged),
            GoalkeeperKit = Known.Unknown<Rgb>(UnknownReason.NotTagged),
            IsSavedForReuse = false,
        };
        var match = new DomainMatch
        {
            Id = Guid.NewGuid(),
            Title = "League Match 1",
            Date = Known.Unknown<DateOnly>(UnknownReason.NotTagged),
            Competition = Known.Unknown<string>(UnknownReason.NotTagged),
            Venue = Known.Unknown<string>(UnknownReason.NotTagged),
            PitchLength = Known.Of(102.5),
            PitchWidth = Known.Of(66.0),
            HomeTeamId = homeId,
            AwayTeamId = awayId,
        };
        store.SaveTeam(home, "test");
        store.SaveTeam(away, "test");
        store.SaveMatch(match, "test");

        var ctx = ReviewTracksConfigFactory.ReadMatchContext(store);
        var built = ReviewTracksConfigFactory.Build(MakeVerified(frames: 1500), ctx, new CvFrameRange(100, 500));

        Assert.Equal(Known.Of(homeId), built.TeamMapping.TeamA);
        Assert.Equal(Known.Of(awayId), built.TeamMapping.TeamB);

        using var doc = JsonDocument.Parse(built.ConfigJson);
        var root = doc.RootElement;
        Assert.Equal("cv-io-v1", root.GetProperty("contract").GetString());
        Assert.Equal("yolox-m", root.GetProperty("detector").GetProperty("model").GetString());
        Assert.Equal("bytetrack", root.GetProperty("tracker").GetProperty("name").GetString());
        Assert.Equal(500, root.GetProperty("checkpoint_every").GetInt32());
        Assert.Equal(100, root.GetProperty("frames").GetProperty("start").GetInt32());
        Assert.Equal(500, root.GetProperty("frames").GetProperty("end").GetInt32());

        var team = root.GetProperty("team");
        Assert.True(team.GetProperty("enabled").GetBoolean());
        var refs = team.GetProperty("references");
        Assert.Equal([220, 30, 40], refs.GetProperty("a").GetProperty("kit").EnumerateArray().Select(e => e.GetInt32()));
        Assert.Equal([10, 200, 30], refs.GetProperty("a").GetProperty("goalkeeper").EnumerateArray().Select(e => e.GetInt32()));
        Assert.Equal([20, 80, 230], refs.GetProperty("b").GetProperty("kit").EnumerateArray().Select(e => e.GetInt32()));
        Assert.Equal(JsonValueKind.Null, refs.GetProperty("b").GetProperty("goalkeeper").ValueKind);

        var pitch = root.GetProperty("camera").GetProperty("pitch");
        Assert.Equal(102.5, pitch.GetProperty("length_m").GetDouble());
        Assert.Equal(66.0, pitch.GetProperty("width_m").GetDouble());
        Assert.Equal("confirmed", pitch.GetProperty("status").GetString());
    }

    [Fact]
    public void Config_factory_disables_team_detection_when_only_placeholder_or_no_match_exists()
    {
        using var store = ProjectStore.Create(Path.Combine(_dir, "nomatch.sptb"));
        var ctx = ReviewTracksConfigFactory.ReadMatchContext(store);
        var built = ReviewTracksConfigFactory.Build(MakeVerified(frames: 60), ctx);

        Assert.False(built.TeamMapping.TeamA.IsKnown);
        Assert.False(built.TeamMapping.TeamB.IsKnown);

        using var doc = JsonDocument.Parse(built.ConfigJson);
        Assert.False(doc.RootElement.GetProperty("team").GetProperty("enabled").GetBoolean());
        Assert.Equal(JsonValueKind.Null, doc.RootElement.GetProperty("team").GetProperty("references").ValueKind);
        Assert.Equal("assumed", doc.RootElement.GetProperty("camera").GetProperty("pitch").GetProperty("status").GetString());
    }

    // ---------------------------------------------------------------- T33 (F-33): a kit colour the user did not pick is never sent to the CV

    private static Team KitTeam(string name, Known<Rgb> primary, Known<Rgb>? goalkeeper = null) => new()
    {
        Id = Guid.NewGuid(),
        Name = name,
        ShortName = name[..3].ToUpperInvariant(),
        KitPrimary = primary,
        KitSecondary = Known.Unknown<Rgb>(UnknownReason.NotTagged),
        GoalkeeperKit = goalkeeper ?? Known.Unknown<Rgb>(UnknownReason.NotTagged),
        IsSavedForReuse = false,
    };

    private ReviewMatchContext ConfiguredMatch(Team home, Team away, string file)
    {
        using var store = ProjectStore.Create(Path.Combine(_dir, file));
        store.SaveTeam(home, "test");
        store.SaveTeam(away, "test");
        store.SaveMatch(new DomainMatch
        {
            Id = Guid.NewGuid(),
            Title = "League Match",
            Date = Known.Unknown<DateOnly>(UnknownReason.NotTagged),
            Competition = Known.Unknown<string>(UnknownReason.NotTagged),
            Venue = Known.Unknown<string>(UnknownReason.NotTagged),
            PitchLength = Known.Of(105.0),
            PitchWidth = Known.Of(68.0),
            HomeTeamId = home.Id,
            AwayTeamId = away.Id,
        }, "test");
        return ReviewTracksConfigFactory.ReadMatchContext(store);
    }

    [Fact]
    public void Teams_whose_main_colours_were_not_picked_send_no_team_references_and_let_the_cv_group_the_shirts_itself()
    {
        var unpicked = Known.Unknown<Rgb>(UnknownReason.NotTagged);
        var ctx = ConfiguredMatch(KitTeam("Home FC", unpicked), KitTeam("Away SC", unpicked), "unpicked.sptb");
        Assert.True(ctx.HasConfiguredMatch);

        var built = ReviewTracksConfigFactory.Build(MakeVerified(frames: 1500), ctx);

        using var doc = JsonDocument.Parse(built.ConfigJson);
        var team = doc.RootElement.GetProperty("team");
        Assert.True(team.GetProperty("enabled").GetBoolean()); // the CV still groups the teams (cv-io-v1: references null = it clusters the colours itself)
        Assert.Equal(JsonValueKind.Null, team.GetProperty("references").ValueKind);
        Assert.False(built.SendsTeamReferences);

        // a/b are the CV's own clusters, so they are NOT tied to the home/away team ids.
        Assert.False(built.TeamMapping.TeamA.IsKnown);
        Assert.False(built.TeamMapping.TeamB.IsKnown);
        Assert.Equal(JsonValueKind.Object, doc.RootElement.GetProperty("camera").GetProperty("pitch").ValueKind);
    }

    [Fact]
    public void One_team_with_a_picked_colour_and_one_without_still_sends_no_references_and_not_even_the_known_colour()
    {
        var ctx = ConfiguredMatch(
            KitTeam("Home FC", Known.Of(new Rgb(220, 30, 40)), Known.Of(new Rgb(10, 200, 30))),
            KitTeam("Away SC", Known.Unknown<Rgb>(UnknownReason.NotTagged)),
            "half.sptb");

        var built = ReviewTracksConfigFactory.Build(MakeVerified(frames: 1500), ctx);

        using var doc = JsonDocument.Parse(built.ConfigJson);
        var team = doc.RootElement.GetProperty("team");
        Assert.True(team.GetProperty("enabled").GetBoolean());
        Assert.Equal(JsonValueKind.Null, team.GetProperty("references").ValueKind);
        Assert.False(built.SendsTeamReferences);
        Assert.False(built.TeamMapping.TeamA.IsKnown);
        Assert.False(built.TeamMapping.TeamB.IsKnown);
        Assert.DoesNotContain("220", built.ConfigJson, StringComparison.Ordinal);
    }

    [Fact]
    public void Both_teams_with_picked_colours_send_references_that_match_the_picked_colours_and_remember_which_team_is_a_and_b()
    {
        var home = KitTeam("Home FC", Known.Of(new Rgb(220, 30, 40)), Known.Of(new Rgb(10, 200, 30)));
        var away = KitTeam("Away SC", Known.Of(new Rgb(20, 80, 230)));
        var ctx = ConfiguredMatch(home, away, "picked.sptb");

        var built = ReviewTracksConfigFactory.Build(MakeVerified(frames: 1500), ctx);

        Assert.True(built.SendsTeamReferences);
        Assert.Equal(Known.Of(home.Id), built.TeamMapping.TeamA);
        Assert.Equal(Known.Of(away.Id), built.TeamMapping.TeamB);
        using var doc = JsonDocument.Parse(built.ConfigJson);
        var refs = doc.RootElement.GetProperty("team").GetProperty("references");
        Assert.Equal([220, 30, 40], refs.GetProperty("a").GetProperty("kit").EnumerateArray().Select(e => e.GetInt32()));
        Assert.Equal([10, 200, 30], refs.GetProperty("a").GetProperty("goalkeeper").EnumerateArray().Select(e => e.GetInt32()));
        Assert.Equal([20, 80, 230], refs.GetProperty("b").GetProperty("kit").EnumerateArray().Select(e => e.GetInt32()));
    }

    [Fact]
    public void The_cv_kit_mapping_of_a_team_without_a_picked_main_colour_is_null_never_black()
    {
        Assert.Null(Sptb.Desktop.MatchSetup.MatchCvMapping.ToCvTeamKit(KitTeam("Home FC", Known.Unknown<Rgb>(UnknownReason.NotTagged), Known.Of(new Rgb(1, 2, 3)))));
        var kit = Sptb.Desktop.MatchSetup.MatchCvMapping.ToCvTeamKit(KitTeam("Away SC", Known.Of(new Rgb(9, 8, 7))));
        Assert.Equal(new CvRgb(9, 8, 7), kit!.Kit);
    }

    [Fact]
    public void Config_factory_refuses_vfr_video_with_cv_vfr_code()
    {
        using var store = ProjectStore.Create(Path.Combine(_dir, "vfr.sptb"));
        var ctx = ReviewTracksConfigFactory.ReadMatchContext(store);
        var ex = Assert.Throws<CvHostException>(() => ReviewTracksConfigFactory.Build(MakeVerified(frames: 60, cfr: false), ctx));
        Assert.Equal(CvHostErrorCodes.VfrNotSupported, ex.Code);
    }

    [Fact]
    public async Task Track_overlay_cache_reads_off_calling_thread_maps_team_colours_and_evicts_lru_windows()
    {
        var videoId = VideoId.Parse(VideoHex);
        var runId = Guid.NewGuid();
        var teamAId = Guid.NewGuid();
        var teamBId = Guid.NewGuid();
        var trackAId = Guid.NewGuid();
        var trackBId = Guid.NewGuid();
        var trackUnkId = Guid.NewGuid();

        var source = new FakeTrackSource
        {
            CvRuns =
            [
                new Sptb.Domain.CvRun
                {
                    Id = runId,
                    VideoId = videoId,
                    ManifestJson = "{}",
                    ContractVersion = "cv-io-v1",
                    ImportedAt = DateTimeOffset.UtcNow,
                    Status = CvRunStatus.Completed,
                    FramesDone = new FrameSpan(0, 99),
                    TeamA = Known.Of(teamAId),
                    TeamB = Known.Of(teamBId),
                },
            ],
            Tracks =
            [
                new Track
                {
                    Id = trackAId,
                    VideoId = videoId,
                    CvRunId = runId,
                    CvTrackId = 7,
                    IsPinned = false,
                    NeedsReview = false,
                    Role = Known.Of(TrackRole.Player),
                    TeamId = Known.Of(teamAId),
                    TeamConfidence = Known.Of(0.9),
                    KitColourLab = Known.Unknown<LabColour>(UnknownReason.NotTagged),
                    PlayerId = Known.Unknown<Guid>(UnknownReason.NotTagged),
                    IdentitySource = Source.Cv,
                    Source = Source.Cv,
                    Confidence = Known.Of(0.9),
                },
                new Track
                {
                    Id = trackBId,
                    VideoId = videoId,
                    CvRunId = runId,
                    CvTrackId = 12,
                    IsPinned = false,
                    NeedsReview = false,
                    Role = Known.Of(TrackRole.Player),
                    TeamId = Known.Of(teamBId),
                    TeamConfidence = Known.Of(0.9),
                    KitColourLab = Known.Unknown<LabColour>(UnknownReason.NotTagged),
                    PlayerId = Known.Unknown<Guid>(UnknownReason.NotTagged),
                    IdentitySource = Source.Cv,
                    Source = Source.Cv,
                    Confidence = Known.Of(0.9),
                },
                new Track
                {
                    Id = trackUnkId,
                    VideoId = videoId,
                    CvRunId = runId,
                    CvTrackId = 99,
                    IsPinned = false,
                    NeedsReview = false,
                    Role = Known.Of(TrackRole.Referee),
                    TeamId = Known.Unknown<Guid>(UnknownReason.NotApplicable),
                    TeamConfidence = Known.Unknown<double>(UnknownReason.NotApplicable),
                    KitColourLab = Known.Unknown<LabColour>(UnknownReason.NotTagged),
                    PlayerId = Known.Unknown<Guid>(UnknownReason.NotTagged),
                    IdentitySource = Source.Cv,
                    Source = Source.Cv,
                    Confidence = Known.Of(0.9),
                },
            ],
        };

        TrackPoint Pt(Guid trackId, long frame, double x1) => new()
        {
            TrackId = trackId,
            Frame = frame,
            BBox = new ImageBox(x1, 20, x1 + 40, 100),
            Foot = new ImagePoint(x1 + 20, 100),
            Pitch = Known.Unknown<PitchPoint>(UnknownReason.NoCalibration),
            InPitch = Known.Unknown<bool>(UnknownReason.MissingData),
            Source = Source.Cv,
            Confidence = Known.Of(0.8),
        };

        source.PointsByTrack[trackAId] = [Pt(trackAId, 5, 100), Pt(trackAId, 8, 105), Pt(trackAId, 25, 200)];
        source.PointsByTrack[trackBId] = [Pt(trackBId, 5, 300), Pt(trackBId, 15, 310)];
        source.PointsByTrack[trackUnkId] = [Pt(trackUnkId, 5, 500)];

        var cache = new TrackOverlayCache(windowSize: 10, maxCachedWindows: 2);
        var callerThread = Environment.CurrentManagedThreadId;
        var seenThreads = new List<int>();
        cache.StorageCallObserver = _ => seenThreads.Add(Environment.CurrentManagedThreadId);

        // Window 0 (frames 0..9): reads off calling thread
        var f5 = await cache.GetOverlaysAsync(source, videoId, 5);
        Assert.Equal(3, f5.Count);
        Assert.Contains(f5, b => b.Kind == OverlayKind.TeamA && b.Label == "#7" && b.X == 100 && b.Width == 40);
        Assert.Contains(f5, b => b.Kind == OverlayKind.TeamB && b.Label == "#12" && b.X == 300);
        Assert.Contains(f5, b => b.Kind == OverlayKind.Unknown && b.Label == "#99" && b.X == 500);
        Assert.Single(seenThreads);
        Assert.NotEqual(callerThread, seenThreads[0]);
        Assert.Equal(1, cache.StoreReadCount);

        // Frame 8 is in same window 0 -> cache hit, 0 new reads
        var f8 = await cache.GetOverlaysAsync(source, videoId, 8);
        Assert.Single(f8);
        Assert.Equal(1, cache.StoreReadCount);

        // Window 1 (frames 10..19) & Window 2 (frames 20..29) -> evicts window 0 since maxCachedWindows=2
        _ = await cache.GetOverlaysAsync(source, videoId, 15);
        _ = await cache.GetOverlaysAsync(source, videoId, 25);
        Assert.Equal(3, cache.StoreReadCount);
        Assert.Equal(2, cache.CachedWindowCount);
        Assert.False(cache.TryGetCached(videoId, 5, out _));

        // Invalidate clears cache
        cache.Invalidate();
        Assert.Equal(0, cache.CachedWindowCount);
    }

    // ---------------------------------------------------------------- T18a: read-ahead of the next window

    private static (FakeTrackSource Source, VideoId VideoId) OneTrackSource()
    {
        var videoId = VideoId.Parse(VideoHex);
        var trackId = Guid.NewGuid();
        var source = new FakeTrackSource
        {
            Tracks =
            [
                new Track
                {
                    Id = trackId,
                    VideoId = videoId,
                    CvRunId = null,
                    CvTrackId = null,
                    IsPinned = false,
                    NeedsReview = false,
                    Role = Known.Of(TrackRole.Player),
                    TeamId = Known.Unknown<Guid>(UnknownReason.NotApplicable),
                    TeamConfidence = Known.Unknown<double>(UnknownReason.NotApplicable),
                    KitColourLab = Known.Unknown<LabColour>(UnknownReason.NotTagged),
                    PlayerId = Known.Unknown<Guid>(UnknownReason.NotTagged),
                    IdentitySource = Source.Human,
                    Source = Source.Human,
                    Confidence = Known.Unknown<double>(UnknownReason.NotApplicable),
                },
            ],
        };
        source.PointsByTrack[trackId] =
        [
            .. Enumerable.Range(0, 100).Select(f => new TrackPoint
            {
                TrackId = trackId,
                Frame = f,
                BBox = new ImageBox(f, 0, f + 10, 10),
                Foot = new ImagePoint(f + 5, 10),
                Pitch = Known.Unknown<PitchPoint>(UnknownReason.NoCalibration),
                InPitch = Known.Unknown<bool>(UnknownReason.NotApplicable),
                Source = Source.Human,
                Confidence = Known.Unknown<double>(UnknownReason.NotApplicable),
            }),
        ];
        return (source, videoId);
    }

    [Fact]
    public async Task Read_ahead_loads_the_next_window_only_near_the_window_end_once_and_never_past_the_last_frame()
    {
        var (source, videoId) = OneTrackSource();
        var cache = new TrackOverlayCache(windowSize: 20, maxCachedWindows: 4);
        Assert.False(cache.IsNearWindowEnd(5));
        Assert.True(cache.IsNearWindowEnd(15)); // 15 of 0..19 is past 75 %
        Assert.False(cache.IsNearWindowEnd(-1));

        await cache.PrefetchNextWindowAsync(source, videoId, 5, 100, CancellationToken.None); // early in the window: nothing
        Assert.Equal(0, cache.StoreReadCount);

        await cache.PrefetchNextWindowAsync(source, videoId, 17, 100, CancellationToken.None); // window 1 is read
        Assert.Equal(1, cache.StoreReadCount);
        Assert.True(cache.TryGetCached(videoId, 25, out var boxes));
        Assert.Single(boxes);

        await cache.PrefetchNextWindowAsync(source, videoId, 18, 100, CancellationToken.None); // cached: no second read
        Assert.Equal(1, cache.StoreReadCount);

        await cache.PrefetchNextWindowAsync(source, videoId, 97, 100, CancellationToken.None); // window 5 would start at frame 100 = past the last frame
        Assert.Equal(1, cache.StoreReadCount);
        Assert.Equal(1, cache.TrackListReadCount); // and the track list was read once for all of it
    }

    [Fact]
    public async Task Read_ahead_never_throws_on_cancel_or_on_a_failing_read_and_a_cancelled_one_stores_nothing()
    {
        var (source, videoId) = OneTrackSource();
        var cache = new TrackOverlayCache(windowSize: 20, maxCachedWindows: 4);

        using var cancelled = new CancellationTokenSource();
        await cancelled.CancelAsync();
        await cache.PrefetchNextWindowAsync(source, videoId, 17, 100, cancelled.Token);
        Assert.Equal(0, cache.StoreReadCount);

        // cancelled while the read is running: the read finishes, but its window is not stored
        using var late = new CancellationTokenSource();
        cache.StorageCallObserver = _ => late.Cancel();
        await cache.PrefetchNextWindowAsync(source, videoId, 17, 100, late.Token);
        Assert.False(cache.TryGetCached(videoId, 25, out _));

        cache.StorageCallObserver = _ => throw new InvalidOperationException("storage is gone");
        await cache.PrefetchNextWindowAsync(source, videoId, 17, 100, CancellationToken.None); // must not throw
        Assert.False(cache.TryGetCached(videoId, 25, out _));

        // the same window can be read again afterwards: a failed or cancelled read-ahead does not block it
        cache.StorageCallObserver = null;
        await cache.PrefetchNextWindowAsync(source, videoId, 17, 100, CancellationToken.None);
        Assert.True(cache.TryGetCached(videoId, 25, out _));
    }

    [Fact]
    public async Task A_window_read_that_loses_a_race_with_Invalidate_is_read_again_and_never_answers_with_a_guess()
    {
        var (source, videoId) = OneTrackSource();
        var cache = new TrackOverlayCache(windowSize: 20, maxCachedWindows: 4);
        var invalidations = 0;
        cache.StorageCallObserver = _ =>
        {
            if (invalidations++ == 0)
            {
                cache.Invalidate(); // a CV import finishes while the first read is running
            }
        };

        var boxes = await cache.GetOverlaysAsync(source, videoId, 25);

        Assert.Single(boxes); // the frame HAS a box; "no boxes" would have been a wrong answer
        Assert.Equal(2, cache.StoreReadCount);

        cache.StorageCallObserver = _ => cache.Invalidate(); // invalidated on every attempt: the call gives up instead of guessing
        cache.Invalidate();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => cache.GetOverlaysAsync(source, videoId, 45));
    }

    [Fact]
    public async Task Callers_that_need_the_same_cold_window_share_one_read_and_a_second_read_ahead_call_returns_the_read_that_is_running()
    {
        var (source, videoId) = OneTrackSource();
        var cache = new TrackOverlayCache(windowSize: 20, maxCachedWindows: 4);
        using var entered = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        cache.StorageCallObserver = _ =>
        {
            entered.Set();
            release.Wait(TimeSpan.FromSeconds(10));
        };

        var first = cache.PrefetchNextWindowAsync(source, videoId, 17, 100, CancellationToken.None); // window 1 starts
        Assert.True(entered.Wait(TimeSpan.FromSeconds(10)));
        var second = cache.PrefetchNextWindowAsync(source, videoId, 18, 100, CancellationToken.None);
        var readers = Enumerable.Range(0, 3).Select(i => cache.GetOverlaysAsync(source, videoId, 21 + i)).ToList(); // the user arrives at window 1 before it is ready
        await Task.Delay(200);
        Assert.False(first.IsCompleted);
        Assert.False(second.IsCompleted, "the second call must be the read that is running, not an already finished task");
        Assert.All(readers, r => Assert.False(r.IsCompleted));

        release.Set();
        await Task.WhenAll([first, second, .. readers]);
        Assert.Equal(1, cache.StoreReadCount); // one read for the window, however many asked
        Assert.All(readers, r => Assert.Single(r.Result));
    }

    [Fact]
    public async Task A_read_ahead_that_finishes_for_another_video_does_not_throw_away_the_windows_on_screen()
    {
        var (source, videoId) = OneTrackSource();
        var otherVideo = VideoId.Parse(new string('e', 64));
        var cache = new TrackOverlayCache(windowSize: 20, maxCachedWindows: 4);

        _ = await cache.GetOverlaysAsync(source, videoId, 5);
        Assert.True(cache.TryGetCached(videoId, 5, out _));

        await cache.PrefetchNextWindowAsync(source, otherVideo, 17, 100, CancellationToken.None);

        Assert.True(cache.TryGetCached(videoId, 5, out _)); // the video on screen keeps its window
        Assert.False(cache.TryGetCached(otherVideo, 25, out _));

        _ = await cache.GetOverlaysAsync(source, otherVideo, 25); // asking for the other video on purpose does replace them
        Assert.True(cache.TryGetCached(otherVideo, 25, out _));
        Assert.False(cache.TryGetCached(videoId, 5, out _));
    }
}
