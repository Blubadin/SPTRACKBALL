using System.Diagnostics;
using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Sptb.Analytics.Tracking;
using Sptb.Desktop.Controls;
using Sptb.Desktop.Mvvm;
using Sptb.Desktop.Pages;
using Sptb.Desktop.Shell;
using Sptb.Desktop.Theming;
using Sptb.Domain;
using Xunit;
using Xunit.Abstractions;

namespace Sptb.Desktop.Tests;

/// <summary>T39: the bar control, the page that holds it, and what it costs.</summary>
public sealed class SeenBarControlTests(ITestOutputHelper output)
{
    private static TrackCoverage Coverage(params (long Frame, Source Source)[] points) =>
        TrackCoverageBuilder.Build(
            points.Select(p => new TrackPoint
            {
                TrackId = Guid.Empty,
                Frame = p.Frame,
                BBox = new ImageBox(0, 0, 1, 1),
                Foot = new ImagePoint(0, 0),
                Pitch = Known.Unknown<PitchPoint>(UnknownReason.NoCalibration),
                InPitch = Known.Unknown<bool>(UnknownReason.NoCalibration),
                Source = p.Source,
                Confidence = Known.Unknown<double>(UnknownReason.MissingData),
            }),
            0,
            99,
            new FrameSpan(0, 99));

    private static SeenBar Arranged(TrackCoverage coverage, double width = 200)
    {
        _ = new ApplicationThemeService(Application.Current.Resources, ThemeKind.Dark);
        var bar = new SeenBar { Width = width, Height = 22, Coverage = coverage };
        bar.Measure(new Size(width, 22));
        bar.Arrange(new Rect(0, 0, width, 22));
        bar.UpdateLayout(); // the size-changed notice, which draws, is sent by the layout pass
        return bar;
    }

    [Fact]
    public void The_place_of_a_click_is_the_frame_the_command_gets() => Sta.Run(() =>
    {
        var got = new List<object?>();
        var bar = Arranged(Coverage((0, Source.Cv)));
        bar.SeekCommand = new RelayCommand(got.Add);
        bar.SeekAt(0);
        bar.SeekAt(101);
        bar.SeekAt(1000);
        bar.SeekAt(-3);
        Assert.Equal([0L, 50L, 99L, 0L], got);
    });

    [Fact]
    public void Automation_sees_a_custom_control_with_its_name() => Sta.Run(() =>
    {
        var bar = Arranged(Coverage((0, Source.Cv)));
        AutomationProperties.SetName(bar, "name of the bar");
        var peer = UIElementAutomationPeer.CreatePeerForElement(bar);
        Assert.Equal(nameof(SeenBar), peer.GetClassName());
        Assert.Equal(AutomationControlType.Custom, peer.GetAutomationControlType());
        Assert.Equal("name of the bar", peer.GetName());
    });

    [Fact]
    public void Moving_the_playhead_does_not_draw_the_segments_again() => Sta.Run(() =>
    {
        var bar = Arranged(Coverage((0, Source.Cv), (50, Source.Interpolated)));
        var drawn = bar.SegmentDrawCount;
        Assert.True(drawn > 0);
        for (var frame = 0; frame < 100; frame++)
        {
            bar.PlayheadFrame = frame;
        }

        Assert.Equal(drawn, bar.SegmentDrawCount);
        Assert.Contains(bar.DrawnRuns, r => r.State == TrackCoverageState.Missing);
        Assert.Contains(bar.DrawnRuns, r => r.State == TrackCoverageState.Filled);
    });

    /// <summary>A left button press as the input system raises it: UIElement turns it into MouseLeftButtonDown on the way.</summary>
    private static bool Press(SeenBar bar)
    {
        var press = new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Left) { RoutedEvent = UIElement.MouseDownEvent };
        bar.RaiseEvent(press);
        return press.Handled;
    }

    [Fact]
    public void A_left_button_press_reaches_the_command_once_and_is_handled() => Sta.Run(() =>
    {
        var got = new List<object?>();
        var bar = Arranged(Coverage((0, Source.Cv)));
        bar.SeekCommand = new RelayCommand(got.Add);
        Assert.True(Press(bar));
        var frame = Assert.IsType<long>(Assert.Single(got));
        Assert.InRange(frame, 0, 99); // where the real pointer happens to be

        bar.Coverage = null;
        Assert.False(Press(bar)); // nothing to seek in: the press goes on to whoever is under the bar
        Assert.Single(got);
    });

    [Fact]
    public Task A_press_on_the_bar_of_a_list_row_is_the_rows_click_only() => Sta.RunAsync(async () =>
    {
        _ = new ApplicationThemeService(Application.Current.Resources, ThemeKind.Dark);
        using var rig = await SeenRig.OpenAsync();
        using var vm = new ReviewTracksViewModel(rig.Video, null);
        vm.SeenBar.SourceOverride = rig.Source;
        vm.SeenBar.Invalidate();
        await SeenRig.WaitUntilAsync(() => vm.SeenBar.Rows.Count > 0, "the rows");
        var page = new ReviewTracksPage { DataContext = vm, Width = 1200, Height = 900 };
        var window = Host(page);
        try
        {
            window.Show();
            window.UpdateLayout();
            await Sta.DrainAsync();
            var bar = Assert.IsType<SeenBar>(Find(page, AutomationIds.ReviewSeenRow(0, AutomationIds.ReviewSeenRowPartBar)));
            var row = vm.SeenBar.Rows[0];
            Assert.Same(row.SeekCommand, bar.SeekCommand);
            var got = new List<object?>();
            bar.SeekCommand = new RelayCommand(got.Add);
            Assert.True(Press(bar));
            Assert.Single(got);
            Assert.Null(vm.MiniMap.SelectedTrackId); // the list item did not take the press as well
        }
        finally
        {
            window.Close();
        }
    });

    [Fact]
    public void A_change_of_theme_draws_the_bar_again() => Sta.Run(() =>
    {
        var host = new Border();
        ThemeManager.Apply(host.Resources, ThemeKind.Dark);
        var bar = new SeenBar { Width = 200, Height = 26, Coverage = Coverage((0, Source.Cv)) };
        host.Child = bar;
        host.Measure(new Size(200, 26));
        host.Arrange(new Rect(0, 0, 200, 26));
        host.UpdateLayout();
        var drawn = bar.SegmentDrawCount;
        ThemeManager.Apply(host.Resources, ThemeKind.Light);
        host.UpdateLayout();
        Assert.True(bar.SegmentDrawCount > drawn);
    });

    [Fact]
    public void The_playhead_marker_never_covers_a_segment() => Sta.Run(() =>
    {
        var bar = Arranged(Coverage((0, Source.Cv), (2, Source.Cv))); // frame 1 is a gap of one frame
        foreach (var frame in new long[] { 0, 1, 99 })
        {
            bar.PlayheadFrame = frame;
            Assert.False(bar.PlayheadBounds.IsEmpty);
            Assert.True(bar.PlayheadBounds.Bottom <= bar.SegmentTop, "marker reaches into the segments");
            Assert.True(bar.PlayheadBounds.Left >= -0.01 && bar.PlayheadBounds.Right <= bar.ActualWidth + 0.01, "marker leaves the bar");
        }
    });

    [Fact]
    public Task Rows_line_up_and_the_list_card_keeps_its_height_while_reading() => Sta.RunAsync(async () =>
    {
        _ = new ApplicationThemeService(Application.Current.Resources, ThemeKind.Dark);
        using var rig = await SeenRig.OpenAsync();
        rig.Source.Add(rig.VideoId, 3, 0, SeenRig.Frames - 1, missing: [(1, 1499)]); // "less than 0.1%", the longest text
        using var vm = new ReviewTracksViewModel(rig.Video, null);
        vm.SeenBar.SourceOverride = rig.Source;
        vm.SeenBar.Invalidate();
        await SeenRig.WaitUntilAsync(() => vm.SeenBar.Rows.Count == 2, "the rows");
        var page = new ReviewTracksPage { DataContext = vm, Width = 1200, Height = 900 };
        var window = Host(page);
        try
        {
            window.Show();
            window.UpdateLayout();
            await Sta.DrainAsync();
            var bars = Enumerable.Range(0, 2).Select(i => (SeenBar)Find(page, AutomationIds.ReviewSeenRow(i, AutomationIds.ReviewSeenRowPartBar))!).ToList();
            Assert.Equal(bars[0].ActualWidth, bars[1].ActualWidth);
            var card = (FrameworkElement)VisualTreeHelper.GetParent(Find(page, AutomationIds.ReviewSeenList)!);
            var height = card.ActualHeight;
            rig.Source.Hold();
            vm.SeenBar.Invalidate();
            window.UpdateLayout();
            Assert.Equal(height, card.ActualHeight);
        }
        finally
        {
            window.Close();
        }
    });

    private static DependencyObject? Find(DependencyObject root, string automationId)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (AutomationProperties.GetAutomationId(child) == automationId)
            {
                return child;
            }

            if (Find(child, automationId) is { } found)
            {
                return found;
            }
        }

        return null;
    }

    private static Window Host(ReviewTracksPage page) => new()
    {
        Content = page,
        Width = 1200,
        Height = 900,
        WindowStartupLocation = WindowStartupLocation.Manual,
        Left = -20000,
        Top = -20000,
        ShowActivated = false,
        ShowInTaskbar = false,
    };

    [Fact]
    public Task The_page_loads_and_every_new_control_is_in_the_automation_tree() => Sta.RunAsync(async () =>
    {
        _ = new ApplicationThemeService(Application.Current.Resources, ThemeKind.Dark);
        using var rig = await SeenRig.OpenAsync();
        using var vm = new ReviewTracksViewModel(rig.Video, null);
        vm.SeenBar.SourceOverride = rig.Source;
        vm.SeenBar.Invalidate();
        await SeenRig.WaitUntilAsync(() => vm.SeenBar.Rows.Count > 0, "the rows");
        vm.MiniMap.SelectTrack(rig.A);
        var page = new ReviewTracksPage { DataContext = vm, Width = 1200, Height = 900 };
        var window = Host(page);
        try
        {
            window.Show();
            window.UpdateLayout();
            await Sta.DrainAsync();

            string[] ids =
            [
                AutomationIds.ReviewSeenSelectedBar, AutomationIds.ReviewSeenRange, AutomationIds.ReviewSeenShareSeen, AutomationIds.ReviewSeenShareFilled, AutomationIds.ReviewSeenShareEdited,
                AutomationIds.ReviewSeenShareMissing, AutomationIds.ReviewSeenGaps, AutomationIds.ReviewSeenLongest, AutomationIds.ReviewSeenPrevious, AutomationIds.ReviewSeenNext,
                AutomationIds.ReviewSeenLegendSeen, AutomationIds.ReviewSeenLegendFilled, AutomationIds.ReviewSeenLegendMissing, AutomationIds.ReviewSeenLegendEdited,
                AutomationIds.ReviewSeenLegendOutside, AutomationIds.ReviewSeenList,
                AutomationIds.ReviewSeenRow(0, AutomationIds.ReviewSeenRowPartLabel), AutomationIds.ReviewSeenRow(0, AutomationIds.ReviewSeenRowPartBar),
                AutomationIds.ReviewSeenRow(0, AutomationIds.ReviewSeenRowPartSeen),
            ];
            foreach (var id in ids)
            {
                var element = Find(page, id);
                Assert.True(element is not null, "Not in the visual tree: " + id);
                var peer = UIElementAutomationPeer.CreatePeerForElement((UIElement)element!);
                Assert.True(peer is not null, "No automation peer: " + id);
                Assert.Equal(id, peer!.GetAutomationId());
                Assert.False(string.IsNullOrWhiteSpace(peer.GetName()), "No accessible name: " + id);
            }

            Assert.NotNull(Find(page, AutomationIds.ReviewSeenStatus));
            Assert.NotNull(Find(page, AutomationIds.ReviewSeenListStatus));
            Assert.NotNull(Find(page, AutomationIds.ReviewSeenOutside));
        }
        finally
        {
            window.Close();
        }
    });

    [Theory]
    [InlineData(22, false)]
    [InlineData(300, false)]
    [InlineData(22, true)]
    [InlineData(300, true)]
    public Task Showing_the_rows_of_a_new_page_blocks_the_window_at_most_80_ms(int tracks, bool selected) => Sta.RunAsync(async () =>
    {
        _ = new ApplicationThemeService(Application.Current.Resources, ThemeKind.Dark);
        using var rig = await SeenRig.OpenAsync();
        rig.Source.Tracks.Clear();
        rig.Source.Points.Clear();
        for (var n = 0; n < tracks; n++)
        {
            // The same number of rows on the first two pages, so the second page is a full rebuild of a warm list.
            rig.Source.Add(rig.VideoId, n + 1, 1400, 1600, missing: [(1450, 1455)]);
        }

        using var vm = new ReviewTracksViewModel(rig.Video, null);
        vm.SeenBar.SourceOverride = rig.Source;
        var page = new ReviewTracksPage { DataContext = vm, Width = 1200, Height = 900 };
        var window = Host(page);
        try
        {
            window.Show();
            vm.SeenBar.Invalidate();
            await SeenRig.WaitUntilAsync(() => vm.SeenBar.Rows.Count == tracks, "the first page");
            if (selected)
            {
                vm.MiniMap.SelectTrack(vm.SeenBar.Rows[0].TrackId); // its bar, numbers and buttons are refreshed with the rows
            }

            window.UpdateLayout();
            await Sta.DrainAsync();

            rig.Source.Hold();
            await rig.GoToAsync(1550);
            await SeenRig.WaitUntilAsync(() => rig.Source.HeldReads == 1, "the read of the second page");
            var longest = 0.0;
            var beat = Stopwatch.StartNew();
            rig.Source.Release();
            var shown = false;
            var total = Stopwatch.StartNew();
            while (!shown && total.Elapsed < TimeSpan.FromSeconds(20))
            {
                await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.ApplicationIdle);
                if (vm.SeenBar.Rows.Count == tracks)
                {
                    window.UpdateLayout();
                    shown = true;
                }

                longest = Math.Max(longest, beat.Elapsed.TotalMilliseconds);
                beat.Restart();
            }

            output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"{tracks} rows: the UI thread was held at most {longest:F1} ms"));
            Assert.True(shown);
            // F-56: the product owner accepted a UI hold of up to 80 ms here (was 50 ms).
            Assert.True(longest <= 80, string.Create(CultureInfo.InvariantCulture, $"{tracks} rows held the UI thread {longest:F1} ms"));
        }
        finally
        {
            window.Close();
        }
    });

    [Fact]
    public void A_full_match_reads_and_builds_page_by_page_and_the_times_are_reported_apart()
    {
        using var match = new SyntheticMatchProject();
        var store = match.Store;
        var timer = Stopwatch.StartNew();
        var spans = store.ListTrackSpans(match.VideoId);
        var spanMs = timer.Elapsed.TotalMilliseconds;
        var lives = spans.ToDictionary(s => s.Key, s => new FrameSpan(s.Value.Start, s.Value.End));

        const long Page = 1800; // 60 s at 30 fps
        var points = new List<TrackPoint>();
        timer.Restart();
        var slowestRead = 0.0;
        for (var start = 0L; start < SyntheticMatchProject.FrameCount; start += Page)
        {
            var one = Stopwatch.StartNew();
            points.AddRange(store.ListTrackPointsInRange(match.VideoId, start, start + Page - 1));
            slowestRead = Math.Max(slowestRead, one.Elapsed.TotalMilliseconds);
        }

        var readMs = timer.Elapsed.TotalMilliseconds;
        _ = TrackCoverageBuilder.BuildAll(points, 0, SyntheticMatchProject.FrameCount - 1, lives);
        timer.Restart();
        var all = TrackCoverageBuilder.BuildAll(points, 0, SyntheticMatchProject.FrameCount - 1, lives);
        var buildMs = timer.Elapsed.TotalMilliseconds;
        output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"spans {spanMs:F0} ms; all pages read {readMs:F0} ms (slowest page {slowestRead:F0} ms); bars of 22 x 81000 built {buildMs:F0} ms"));
        Assert.Equal(SyntheticMatchProject.TrackCount, all.Count);
        Assert.True(buildMs <= 300, string.Create(CultureInfo.InvariantCulture, $"build took {buildMs:F0} ms"));
    }
}
