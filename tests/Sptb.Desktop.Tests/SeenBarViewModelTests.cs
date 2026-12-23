using System.Diagnostics;
using System.Windows;
using Sptb.Desktop.Controls;
using Sptb.Desktop.Localization;
using Sptb.Desktop.Mvvm;
using Sptb.Desktop.Pages;
using Sptb.Desktop.Resources;
using Sptb.Desktop.Review;
using Sptb.Desktop.Video;
using Sptb.Domain;
using Sptb.Storage;
using Xunit;

namespace Sptb.Desktop.Tests;

/// <summary>A track source in memory that records what was asked of it, and can hold its point reads back.</summary>
internal sealed class FakeSeenSource : ISeenBarSource, IDisposable
{
    private readonly ManualResetEventSlim _gate = new(true);
    private readonly List<(long Start, long End)> _ranges = [];
    private int _trackReads;
    private int _held;
    private int _maxHeld;

    public List<Track> Tracks { get; } = [];

    public Dictionary<Guid, List<TrackPoint>> Points { get; } = [];

    public bool Fail { get; set; }

    public int TrackReads => Volatile.Read(ref _trackReads);

    public int HeldReads => Volatile.Read(ref _held);

    /// <summary>The most point reads that ran at the same time.</summary>
    public int MaxHeldReads => Volatile.Read(ref _maxHeld);

    public (long Start, long End)[] Ranges
    {
        get
        {
            lock (_ranges)
            {
                return [.. _ranges];
            }
        }
    }

    public void Hold() => _gate.Reset();

    public void Release() => _gate.Set();

    public void Dispose() => _gate.Dispose();

    /// <summary>A track whose life is <paramref name="first"/>..<paramref name="last"/>, seen in every frame except the missing and the filled ones.</summary>
    public Guid Add(VideoId video, long cvId, long first, long last, (long From, long To)[]? missing = null, (long From, long To)[]? filled = null)
    {
        var id = Guid.NewGuid();
        Tracks.Add(new Track
        {
            Id = id,
            VideoId = video,
            CvRunId = null,
            CvTrackId = cvId,
            IsPinned = false,
            NeedsReview = false,
            Role = Known.Unknown<TrackRole>(UnknownReason.NotTagged),
            TeamId = Known.Unknown<Guid>(UnknownReason.NotTagged),
            TeamConfidence = Known.Unknown<double>(UnknownReason.NotTagged),
            KitColourLab = Known.Unknown<LabColour>(UnknownReason.NotTagged),
            PlayerId = Known.Unknown<Guid>(UnknownReason.NotTagged),
            IdentitySource = Source.Cv,
            Source = Source.Cv,
            Confidence = Known.Unknown<double>(UnknownReason.MissingData),
        });
        var points = new List<TrackPoint>();
        for (var frame = first; frame <= last; frame++)
        {
            if (missing?.Any(m => frame >= m.From && frame <= m.To) == true)
            {
                continue;
            }

            points.Add(new TrackPoint
            {
                TrackId = id,
                Frame = frame,
                BBox = new ImageBox(0, 0, 10, 20),
                Foot = new ImagePoint(5, 20),
                Pitch = Known.Unknown<PitchPoint>(UnknownReason.NoCalibration),
                InPitch = Known.Unknown<bool>(UnknownReason.NoCalibration),
                Source = filled?.Any(f => frame >= f.From && frame <= f.To) == true ? Source.Interpolated : Source.Cv,
                Confidence = Known.Unknown<double>(UnknownReason.MissingData),
            });
        }

        Points[id] = points;
        return id;
    }

    public IReadOnlyList<Track> ListTracks(VideoId videoId)
    {
        Interlocked.Increment(ref _trackReads);
        return [.. Tracks];
    }

    public IReadOnlyDictionary<Guid, TrackSpanInfo> ListTrackSpans(VideoId videoId) =>
        Points.Where(p => p.Value.Count > 0).ToDictionary(p => p.Key, p => new TrackSpanInfo(p.Value[0].Frame, p.Value[^1].Frame, p.Value.Count));

    public IReadOnlyList<TrackPoint> ListTrackPointsInRange(VideoId videoId, long startFrame, long endFrame)
    {
        lock (_ranges)
        {
            _ranges.Add((startFrame, endFrame));
        }

        var now = Interlocked.Increment(ref _held);
        lock (_ranges)
        {
            _maxHeld = Math.Max(_maxHeld, now);
        }

        _gate.Wait(TimeSpan.FromSeconds(20));
        Interlocked.Decrement(ref _held);
        if (Fail)
        {
            throw new IOException("read refused by the test");
        }

        return [.. Points.Values.SelectMany(p => p).Where(p => p.Frame >= startFrame && p.Frame <= endFrame).OrderBy(p => p.Frame).ThenBy(p => p.TrackId)];
    }
}

/// <summary>A test video of three pages of 1500 frames (25 fps) with the seen bars over a fake source.</summary>
internal sealed class SeenRig : IDisposable
{
    public const long Frames = 4500;

    private readonly string _dir = Path.Combine(Path.GetTempPath(), "sptb-t39-" + Guid.NewGuid().ToString("N"));

    private SeenRig()
    {
        Player = new FakeVideoPlayer(640, 360, Frames, 25, 1);
        Video = new VideoViewModel(Player, new DispatcherUiDispatcher(Sta.Dispatcher));
    }

    public FakeVideoPlayer Player { get; }

    public VideoViewModel Video { get; }

    public VideoId VideoId { get; private set; }

    public MiniMapViewModel Map { get; } = new();

    public FakeSeenSource Source { get; } = new();

    public SeenBarViewModel Bars { get; private set; } = null!;

    /// <summary>Track A: the whole video with gaps 100..109 and 2000..2004 and filled frames 200..299. Track B: 1600..1700, no gap.</summary>
    public Guid A { get; private set; }

    public Guid B { get; private set; }

    /// <summary>Opens the video (call on the STA thread).</summary>
    public static async Task<SeenRig> OpenAsync()
    {
        var rig = new SeenRig();
        Directory.CreateDirectory(rig._dir);
        var path = Path.Combine(rig._dir, "clip.mp4");
        await File.WriteAllBytesAsync(path, [1, 2, 3, 4]);
        var info = await rig.Player.OpenAsync(path, null, CancellationToken.None);
        await rig.Video.OnOpenedAsync(info);
        await WaitUntilAsync(() => rig.Video.PresentedFrame == 0, "the first frame");
        rig.VideoId = VideoId.Parse(info.VideoId);
        rig.A = rig.Source.Add(rig.VideoId, 1, 0, Frames - 1, missing: [(100, 109), (2000, 2004)], filled: [(200, 299)]);
        rig.B = rig.Source.Add(rig.VideoId, 2, 1600, 1700);
        return rig;
    }

    /// <summary>Makes the bars and waits for the first page.</summary>
    public async Task<SeenBarViewModel> StartAsync()
    {
        Bars = new SeenBarViewModel(Video, Map, () => null) { SourceOverride = Source };
        Bars.Invalidate();
        await WaitUntilAsync(() => Bars.Rows.Count > 0, "the first page");
        return Bars;
    }

    public async Task GoToAsync(long frame)
    {
        await Video.GoToFrameAsync(frame);
        await WaitUntilAsync(() => Video.PresentedFrame == frame, "frame " + frame);
    }

    public static async Task WaitUntilAsync(Func<bool> condition, string what, double timeoutSeconds = 15)
    {
        var timer = Stopwatch.StartNew();
        while (timer.Elapsed.TotalSeconds < timeoutSeconds)
        {
            await Sta.DrainAsync();
            if (condition())
            {
                return;
            }

            await Task.Delay(10);
        }

        throw new TimeoutException("Timed out waiting for " + what);
    }

    public void Dispose()
    {
        Source.Release();
        Bars?.Dispose();
        Source.Dispose();
        Video.Dispose();
        Player.Dispose();
        try
        {
            Directory.Delete(_dir, recursive: true);
        }
        catch (IOException)
        {
        }
    }
}

/// <summary>T39: the view model of the "seen" bars (acceptance 2 to 5).</summary>
public sealed class SeenBarViewModelTests
{
    private static string T(string key, params object[] args) => Loc.Instance.Format(key, args);

    [Fact]
    public Task Only_the_page_of_the_frame_is_read_and_playing_inside_it_reads_and_rebuilds_nothing() => Sta.RunAsync(async () =>
    {
        using var rig = await SeenRig.OpenAsync();
        var bars = await rig.StartAsync();
        Assert.Equal([(0L, 1499L)], rig.Source.Ranges);
        Assert.Equal(T(Strings.SeenBarRange, "0", "1499"), bars.RangeText);
        Assert.Equal("#1", Assert.Single(bars.Rows).Label); // track B begins on the second page

        var rows = bars.Rows;
        var changed = new List<string?>();
        bars.PropertyChanged += (_, e) => changed.Add(e.PropertyName);
        await rig.GoToAsync(700);
        Assert.Equal(700, bars.PlayheadFrame);
        Assert.Same(rows, bars.Rows);
        Assert.All(changed, name => Assert.Equal(nameof(SeenBarViewModel.PlayheadFrame), name));
        Assert.Single(rig.Source.Ranges);

        await rig.GoToAsync(1600);
        await SeenRig.WaitUntilAsync(() => bars.Rows.Count == 2, "the second page");
        await rig.GoToAsync(5);
        await SeenRig.WaitUntilAsync(() => bars.Rows.Count == 1, "the first page again");
        Assert.Equal([(0L, 1499L), (1500L, 2999L)], rig.Source.Ranges); // the first page was still held
        Assert.Equal(1, rig.Source.TrackReads);
    });

    [Fact]
    public Task Nothing_is_read_while_the_page_is_not_active() => Sta.RunAsync(async () =>
    {
        using var rig = await SeenRig.OpenAsync();
        var bars = await rig.StartAsync();
        bars.SetActive(false);
        await rig.GoToAsync(3100);
        bars.Invalidate();
        await Task.Delay(100);
        Assert.Single(rig.Source.Ranges);
        bars.SetActive(true);
        await SeenRig.WaitUntilAsync(() => bars.RangeText == T(Strings.SeenBarRange, "3000", "4499"), "the page after entering again");
        Assert.Equal([(0L, 1499L), (3000L, 4499L)], rig.Source.Ranges);
    });

    [Fact]
    public Task A_read_of_a_page_the_user_has_left_is_never_shown_and_only_the_newest_page_waits() => Sta.RunAsync(async () =>
    {
        using var rig = await SeenRig.OpenAsync();
        var bars = await rig.StartAsync();
        var rowCounts = new List<int>();
        bars.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(SeenBarViewModel.Rows))
            {
                rowCounts.Add(bars.Rows.Count);
            }
        };

        rig.Source.Hold();
        await rig.GoToAsync(1600);
        await SeenRig.WaitUntilAsync(() => rig.Source.HeldReads == 1, "the read of page two");
        Assert.Empty(bars.Rows); // the bar of the page left is not kept
        Assert.Equal(T(Strings.SeenBarLoading), bars.ListStatusText);
        await rig.GoToAsync(3100);
        await rig.GoToAsync(3200);
        Assert.Equal(1, rig.Source.HeldReads); // one read at a time
        rig.Source.Release();
        await SeenRig.WaitUntilAsync(() => bars.Rows.Count > 0, "the third page");
        Assert.Equal(T(Strings.SeenBarRange, "3000", "4499"), bars.RangeText);
        Assert.DoesNotContain(2, rowCounts); // only page two has both tracks
        Assert.Equal([(0L, 1499L), (1500L, 2999L), (3000L, 4499L)], rig.Source.Ranges);
    });

    [Fact]
    public Task Invalidate_reads_the_tracks_again_and_a_read_from_before_is_dropped() => Sta.RunAsync(async () =>
    {
        using var rig = await SeenRig.OpenAsync();
        var bars = await rig.StartAsync();
        rig.Source.Add(rig.VideoId, 3, 0, 10);
        rig.Source.Hold();
        bars.Invalidate();
        await SeenRig.WaitUntilAsync(() => rig.Source.HeldReads == 1, "the read");
        bars.Invalidate(); // the tracks changed again while it was read
        rig.Source.Release();
        await SeenRig.WaitUntilAsync(() => bars.Rows.Count == 2, "the new rows");
        Assert.Equal(3, rig.Source.TrackReads);
    });

    [Fact]
    public Task Next_and_previous_gap_search_one_page_at_a_time_across_pages() => Sta.RunAsync(async () =>
    {
        using var rig = await SeenRig.OpenAsync();
        var bars = await rig.StartAsync();
        Assert.False(bars.NextGapCommand.CanExecute(null)); // no selection
        rig.Map.SelectTrack(rig.A);
        Assert.True(bars.NextGapCommand.CanExecute(null));

        bars.NextGapCommand.Execute(null);
        await SeenRig.WaitUntilAsync(() => rig.Video.PresentedFrame == 100, "the first gap");
        bars.NextGapCommand.Execute(null);
        await SeenRig.WaitUntilAsync(() => rig.Video.PresentedFrame == 2000 && bars.SelectedCoverage is not null, "the gap on the next page");
        Assert.Contains((1499L, 2999L), rig.Source.Ranges); // one page with one frame of overlap
        Assert.All(rig.Source.Ranges, r => Assert.True(r.End - r.Start <= 1500));

        bars.PreviousGapCommand.Execute(null);
        await SeenRig.WaitUntilAsync(() => rig.Video.PresentedFrame == 100, "back to the first gap");
        bars.PreviousGapCommand.Execute(null);
        await SeenRig.WaitUntilAsync(() => bars.StatusText == T(Strings.SeenBarNoGapBefore), "no gap before");
        Assert.Equal(100, rig.Video.PresentedFrame);
    });

    [Fact]
    public Task A_gap_that_crosses_a_page_edge_is_found_at_its_true_start() => Sta.RunAsync(async () =>
    {
        using var rig = await SeenRig.OpenAsync();
        var c = rig.Source.Add(rig.VideoId, 3, 0, SeenRig.Frames - 1, missing: [(1495, 1510)]);
        var bars = await rig.StartAsync();
        await rig.GoToAsync(2500);
        await SeenRig.WaitUntilAsync(() => bars.Rows.Count > 0, "the second page");
        rig.Map.SelectTrack(c);
        bars.PreviousGapCommand.Execute(null);
        await SeenRig.WaitUntilAsync(() => rig.Video.PresentedFrame == 1495, "the true start");
    });

    [Fact]
    public Task A_track_without_a_gap_says_so() => Sta.RunAsync(async () =>
    {
        using var rig = await SeenRig.OpenAsync();
        var bars = await rig.StartAsync();
        rig.Map.SelectTrack(rig.B);
        bars.NextGapCommand.Execute(null);
        await SeenRig.WaitUntilAsync(() => bars.StatusText == T(Strings.SeenBarNoGapAfter), "no gap after");
        Assert.Equal(0, rig.Video.PresentedFrame);
    });

    [Fact]
    public Task A_new_selection_cancels_the_search() => Sta.RunAsync(async () =>
    {
        using var rig = await SeenRig.OpenAsync();
        var bars = await rig.StartAsync();
        rig.Map.SelectTrack(rig.A);
        await rig.GoToAsync(500);
        rig.Source.Hold();
        bars.NextGapCommand.Execute(null);
        await SeenRig.WaitUntilAsync(() => rig.Source.HeldReads == 1, "the search read");
        Assert.Equal(T(Strings.SeenBarSearching, "2999"), bars.StatusText);
        rig.Map.SelectTrack(rig.B);
        rig.Source.Release();
        await Task.Delay(100);
        await Sta.DrainAsync();
        Assert.Equal(500, rig.Video.PresentedFrame);
        Assert.NotEqual(T(Strings.SeenBarSearching, "2999"), bars.StatusText);
    });

    [Fact]
    public Task Shares_are_rounded_down_and_the_numbers_say_what_is_unknown() => Sta.RunAsync(async () =>
    {
        var old = Loc.Instance.Language;
        using var rig = await SeenRig.OpenAsync();
        try
        {
            Loc.Instance.Language = AppLanguage.English;
            var one = rig.Source.Add(rig.VideoId, 3, 0, 1499, missing: [(700, 700)]);
            var bars = await rig.StartAsync();
            rig.Map.SelectTrack(one);
            Assert.Equal("Seen: 99.9%", bars.SeenText); // never 100% while a frame is missing
            Assert.Equal("Missing or unknown: less than 0.1%", bars.MissingText); // a gap is never shown as 0.0%
            Assert.Equal("Number of gaps: 1", bars.GapsText);
            Assert.Equal("Longest gap: 0.04 seconds", bars.LongestText);
            Assert.Equal("Seen 99.9%", bars.Rows.Single(r => r.TrackId == one).SeenText);

            rig.Map.SelectTrack(rig.A);
            Assert.Equal("Filled in: 6.6%", bars.FilledText); // interpolated frames are filled in, never seen
            Assert.Equal("Seen: 92.6%", bars.SeenText);

            rig.Map.SelectTrack(rig.B); // its life does not reach the first page
            Assert.True(bars.HasSelectedBar);
            Assert.True(bars.IsOutside);
            Assert.Equal("Positions edited by a person: unknown", bars.EditedText);
            Assert.Equal("Seen: unknown", bars.SeenText);
            Assert.Equal("Number of gaps: unknown", bars.GapsText);
            Assert.Equal(Loc.Instance.Get(Strings.SeenBarLongestUnknown), bars.LongestText);

            rig.Map.SelectTrack(null);
            Assert.False(bars.HasSelectedBar);

            var row = bars.Rows[0];
            var raised = new List<string?>();
            row.PropertyChanged += (_, e) => raised.Add(e.PropertyName);
            Loc.Instance.Language = AppLanguage.Thai;
            Assert.Contains(nameof(SeenBarRow.SeenText), raised);
            Assert.Matches("[\u0E00-\u0E7F]", row.SeenText);
            Assert.Matches("[\u0E00-\u0E7F]", bars.RangeText);
        }
        finally
        {
            Loc.Instance.Language = old;
        }
    });

    [Fact]
    public Task A_failed_read_says_so_and_never_shows_an_old_bar() => Sta.RunAsync(async () =>
    {
        using var rig = await SeenRig.OpenAsync();
        var bars = await rig.StartAsync();
        rig.Map.SelectTrack(rig.A);
        rig.Source.Fail = true;
        await rig.GoToAsync(1600);
        await SeenRig.WaitUntilAsync(() => bars.StatusText == T(Strings.SeenBarFailed), "the error");
        Assert.Empty(bars.Rows);
        Assert.Null(bars.SelectedCoverage);
        var reads = rig.Source.Ranges.Length;
        await rig.GoToAsync(1700); // same page: not tried again frame after frame
        Assert.Equal(reads, rig.Source.Ranges.Length);
        rig.Source.Fail = false;
        await rig.GoToAsync(3100);
        await SeenRig.WaitUntilAsync(() => bars.Rows.Count > 0, "a later page");
        Assert.Equal(string.Empty, bars.StatusText);
    });

    /// <summary>Starts a "next gap" search from frame 500 of track A whose page read is held back.</summary>
    private static async Task<SeenBarViewModel> HeldSearchAsync(SeenRig rig)
    {
        var bars = await rig.StartAsync();
        rig.Map.SelectTrack(rig.A);
        await rig.GoToAsync(500);
        rig.Source.Hold();
        bars.NextGapCommand.Execute(null);
        await SeenRig.WaitUntilAsync(() => rig.Source.HeldReads == 1, "the search read");
        return bars;
    }

    private static async Task ReleaseAndSettleAsync(SeenRig rig)
    {
        rig.Source.Release();
        await Task.Delay(200);
        await Sta.DrainAsync();
    }

    [Theory]
    [InlineData("seek")]
    [InlineData("bar")]
    [InlineData("row")]
    public Task A_search_never_pulls_the_user_back_after_they_went_somewhere_else(string how) => Sta.RunAsync(async () =>
    {
        using var rig = await SeenRig.OpenAsync();
        var bars = await HeldSearchAsync(rig);
        var row = bars.Rows[0];
        var target = how == "seek" ? 4000L : 500L; // a click on the frame already shown changes no frame and still cancels
        if (how == "seek")
        {
            await rig.GoToAsync(target);
        }
        else
        {
            (how == "bar" ? bars.SelectedSeekCommand : row.SeekCommand).Execute(target);
            await Task.Delay(50); // let the click's own frame arrive first
        }

        await ReleaseAndSettleAsync(rig);
        Assert.Equal(target, rig.Video.PresentedFrame);
        Assert.DoesNotContain("Looking", bars.StatusText, StringComparison.Ordinal);
    });

    [Fact]
    public Task Playing_does_not_cancel_a_search() => Sta.RunAsync(async () =>
    {
        using var rig = await SeenRig.OpenAsync();
        var bars = await HeldSearchAsync(rig);
        rig.Player.Play();
        await SeenRig.WaitUntilAsync(() => rig.Video.IsPlaying && rig.Video.PresentedFrame > 500, "playing");
        rig.Source.Release();
        await SeenRig.WaitUntilAsync(() => rig.Video.PresentedFrame >= 2000, "the gap found while playing");
        rig.Player.Pause();
    });

    [Fact]
    public Task A_share_that_is_not_zero_is_never_shown_as_zero() => Sta.RunAsync(async () =>
    {
        var old = Loc.Instance.Language;
        using var rig = await SeenRig.OpenAsync();
        try
        {
            Loc.Instance.Language = AppLanguage.English;
            var thin = rig.Source.Add(rig.VideoId, 3, 0, SeenRig.Frames - 1, missing: [(1, 1499)]);
            var bars = await rig.StartAsync();
            rig.Map.SelectTrack(thin);
            var row = bars.Rows.Single(r => r.TrackId == thin);
            Assert.Equal("Seen: less than 0.1%", bars.SeenText);
            Assert.Equal("Seen less than 0.1%", row.SeenText);
            Assert.Equal("Filled in: 0.0%", bars.FilledText); // really none
            Loc.Instance.Language = AppLanguage.Thai;
            Assert.Contains("\u0E19\u0E49\u0E2D\u0E22\u0E01\u0E27\u0E48\u0E32 0.1%", row.SeenText, StringComparison.Ordinal);
        }
        finally
        {
            Loc.Instance.Language = old;
        }
    });

    [Fact]
    public Task Reading_again_keeps_the_block_and_never_shows_old_numbers() => Sta.RunAsync(async () =>
    {
        using var rig = await SeenRig.OpenAsync();
        var bars = await rig.StartAsync();
        rig.Map.SelectTrack(rig.A);
        var range = bars.RangeText;
        var seen = bars.SeenText;
        var states = new List<(bool Block, bool Bar, string Seen, string Range, bool Next)>();
        bars.PropertyChanged += (_, _) => states.Add((bars.HasSelectedBar, bars.SelectedCoverage is not null, bars.SeenText, bars.RangeText, bars.NextGapCommand.CanExecute(null)));
        rig.Source.Hold();
        bars.Invalidate();
        await SeenRig.WaitUntilAsync(() => rig.Source.HeldReads == 1, "the read");
        Assert.All(states, x => Assert.True(x.Block)); // the block never goes away while a track is selected
        Assert.Null(bars.SelectedCoverage);
        Assert.False(bars.NextGapCommand.CanExecute(null));
        Assert.NotEqual(seen, bars.SeenText);
        Assert.DoesNotContain("%", bars.SeenText, StringComparison.Ordinal);
        Assert.Equal(range, bars.RangeText); // the same page, so the same line
        foreach (var line in new[] { bars.FilledText, bars.EditedText, bars.MissingText, bars.GapsText, bars.LongestText })
        {
            Assert.NotEqual(string.Empty, line);
        }

        rig.Source.Release();
        await SeenRig.WaitUntilAsync(() => bars.SelectedCoverage is not null, "read again");
        Assert.Equal(seen, bars.SeenText);
        Assert.All(states, x => Assert.True(x.Block));
    });

    [Fact]
    public Task A_selected_track_without_data_says_so() => Sta.RunAsync(async () =>
    {
        var old = Loc.Instance.Language;
        using var rig = await SeenRig.OpenAsync();
        try
        {
            Loc.Instance.Language = AppLanguage.English;
            var bars = await rig.StartAsync();
            rig.Map.SelectTrack(rig.A);
            rig.Source.Tracks.RemoveAll(t => t.Id == rig.A); // deleted
            rig.Source.Points.Remove(rig.A);
            bars.Invalidate();
            await SeenRig.WaitUntilAsync(() => bars.RangeText.Length > 0 && bars.ListStatusText == T(Strings.SeenBarEmpty), "read again");
            Assert.True(bars.HasSelectedBar);
            Assert.Null(bars.SelectedCoverage);
            Assert.True(bars.IsOutside);
            Assert.Contains("no data", bars.OutsideText, StringComparison.Ordinal);
            Assert.Equal("Seen: unknown", bars.SeenText);
            Assert.DoesNotContain("Reading", bars.StatusText, StringComparison.Ordinal);
        }
        finally
        {
            Loc.Instance.Language = old;
        }
    });

    [Fact]
    public Task Many_quick_presses_read_one_at_a_time_and_shutdown_waits_for_the_read_that_runs() => Sta.RunAsync(async () =>
    {
        using var rig = await SeenRig.OpenAsync();
        var bars = await HeldSearchAsync(rig);
        for (var i = 0; i < 5; i++)
        {
            bars.NextGapCommand.Execute(null);
            await Task.Delay(30);
        }

        Assert.Equal(1, rig.Source.MaxHeldReads);
        var shutdown = bars.PrepareForShutdownAsync();
        await Task.Delay(100);
        Assert.False(shutdown.IsCompleted);
        await ReleaseAndSettleAsync(rig);
        await shutdown;
        Assert.Equal(1, rig.Source.MaxHeldReads);
        Assert.Equal(500, rig.Video.PresentedFrame);
    });

    [Fact]
    public Task A_long_search_says_how_far_it_has_got() => Sta.RunAsync(async () =>
    {
        var old = Loc.Instance.Language;
        using var rig = await SeenRig.OpenAsync();
        try
        {
            Loc.Instance.Language = AppLanguage.English;
            var bars = await HeldSearchAsync(rig);
            Assert.Equal("Looking for a gap... frame 2999", bars.StatusText);
            await ReleaseAndSettleAsync(rig);
        }
        finally
        {
            Loc.Instance.Language = old;
        }
    });

    [Fact]
    public Task A_second_press_before_the_frame_is_shown_goes_on_from_the_asked_frame() => Sta.RunAsync(async () =>
    {
        using var rig = await SeenRig.OpenAsync();
        var bars = await rig.StartAsync();
        rig.Map.SelectTrack(rig.A);
        bars.NextGapCommand.Execute(null); // found in the page that is already held: the jump is on its way
        bars.NextGapCommand.Execute(null);
        await SeenRig.WaitUntilAsync(() => rig.Video.PresentedFrame == 2000, "the second gap", 5);
    });

    [Fact]
    public Task A_fault_outside_the_read_ends_in_the_failed_state() => Sta.RunAsync(async () =>
    {
        using var rig = await SeenRig.OpenAsync();
        var bars = await rig.StartAsync();
        rig.Map.SelectTrack(rig.A);

        var fault = true;
        bars.PropertyChanged += (_, e) =>
        {
            if (fault && e.PropertyName == nameof(SeenBarViewModel.Rows) && bars.Rows.Count > 0)
            {
                fault = false;
                throw new InvalidOperationException("fault while showing");
            }
        };
        bars.Invalidate();
        await SeenRig.WaitUntilAsync(() => bars.StatusText == T(Strings.SeenBarFailed), "failed, not reading for ever", 5);
        Assert.Empty(bars.Rows);

        await rig.GoToAsync(1600);
        await SeenRig.WaitUntilAsync(() => bars.SelectedCoverage is not null, "the next page works");
        var searchFault = true;
        bars.PropertyChanged += (_, e) =>
        {
            if (searchFault && e.PropertyName == nameof(SeenBarViewModel.StatusText))
            {
                searchFault = false;
                throw new InvalidOperationException("fault while searching");
            }
        };
        bars.NextGapCommand.Execute(null);
        await SeenRig.WaitUntilAsync(() => bars.StatusText == T(Strings.SeenBarFailed), "the search failed", 5);
    });

    [Fact]
    public Task A_click_on_the_bar_shows_the_frame_under_it_through_the_control_and_through_a_row() => Sta.RunAsync(async () =>
    {
        using var rig = await SeenRig.OpenAsync();
        var bars = await rig.StartAsync();
        rig.Map.SelectTrack(rig.A);
        var bar = new SeenBar { Width = 1500, Height = 22, Coverage = bars.SelectedCoverage, SeekCommand = bars.SelectedSeekCommand };
        bar.Measure(new Size(1500, 22));
        bar.Arrange(new Rect(0, 0, 1500, 22));
        bar.SeekAt(750.5);
        await SeenRig.WaitUntilAsync(() => rig.Video.PresentedFrame == 750, "frame 750 through the control");

        rig.Map.SelectTrack(null);
        var row = bars.Rows[0];
        var small = new SeenBar { Width = 1500, Height = 12, Coverage = row.Coverage, SeekCommand = row.SeekCommand };
        small.Measure(new Size(1500, 12));
        small.Arrange(new Rect(0, 0, 1500, 12));
        small.SeekAt(1234.2);
        await SeenRig.WaitUntilAsync(() => rig.Video.PresentedFrame == 1234, "frame 1234 through the row");
        Assert.Equal(rig.A, rig.Map.SelectedTrackId);
        Assert.Same(bars.Rows[0], bars.SelectedRow);
    });
}
