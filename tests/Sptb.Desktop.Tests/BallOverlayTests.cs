using System.Windows;
using System.Windows.Media;
using Sptb.Desktop.Mvvm;
using Sptb.Desktop.Theming;
using Sptb.Desktop.Video;
using Sptb.Domain;
using Xunit;

namespace Sptb.Desktop.Tests;

/// <summary>T17b: Video <see cref="BallOverlay"/> and <see cref="VideoSurface"/> drawing rules (solid vs dashed ring, trail breaks at UNKNOWN, nothing when UNKNOWN/NotVisible).</summary>
public sealed class BallOverlayTests : IDisposable
{
    private static readonly VideoId Video = VideoId.Parse(new string('b', 64));
    private readonly string _file = Path.Combine(Path.GetTempPath(), $"sptb-ball-{Guid.NewGuid():N}.bin");

    public BallOverlayTests() => File.WriteAllBytes(_file, [4, 2]);

    public void Dispose()
    {
        if (File.Exists(_file)) File.Delete(_file);
    }

    private static BallPoint Pt(long frame, double x, double y, Source src = Source.Cv) => new()
    {
        VideoId = Video,
        Frame = frame,
        State = Known.Of(BallState.Visible),
        Image = Known.Of(new ImagePoint(x, y)),
        Pitch = Known.Unknown<PitchPoint>(UnknownReason.NoCalibration),
        Source = src,
        Confidence = Known.Of(0.9),
    };

    private static BallPoint UnknownPt(long frame, BallState? state = null) => new()
    {
        VideoId = Video,
        Frame = frame,
        State = state is { } s ? Known.Of(s) : Known.Unknown<BallState>(UnknownReason.NotObserved),
        Image = Known.Unknown<ImagePoint>(UnknownReason.NotObserved),
        Pitch = Known.Unknown<PitchPoint>(UnknownReason.NotObserved),
        Source = Source.Cv,
        Confidence = Known.Of(0.0),
    };

    [Fact]
    public void Trail_breaks_across_unknown_gap_and_nothing_is_built_when_current_is_unknown()
    {
        var points = new List<BallPoint>
        {
            Pt(0, 100, 100),
            Pt(1, 110, 105),
            UnknownPt(2),
            UnknownPt(3, BallState.NotVisible),
            Pt(4, 140, 120, Source.Interpolated),
            Pt(5, 150, 125, Source.Cv),
        };

        // Frame 2 is UNKNOWN -> Empty (nothing drawn)
        Assert.Equal(BallOverlay.Empty, BallOverlay.FromPoints(2, points));
        // Frame 3 is NotVisible -> Empty (nothing drawn)
        Assert.Equal(BallOverlay.Empty, BallOverlay.FromPoints(3, points));

        // Frame 5 is visible -> 2 separate segments (frames 0..1, and frames 4..5), NEVER bridging across 2..3
        var ov = BallOverlay.FromPoints(5, points);
        Assert.NotNull(ov.Current);
        Assert.False(ov.Current!.IsInterpolated);
        Assert.Equal(2, ov.Segments.Count);
        Assert.Equal([0L, 1L], ov.Segments[0].Points.Select(p => p.Frame).ToArray());
        Assert.Equal([4L, 5L], ov.Segments[1].Points.Select(p => p.Frame).ToArray());
        Assert.True(ov.Segments[1].IsInterpolated);
    }

    [Fact]
    public Task Video_surface_draws_solid_for_cv_hollow_dashed_for_interpolated_and_nothing_for_unknown() => Sta.RunAsync(async () =>
    {
        using var player = new FakeVideoPlayer(1280, 720, 100, 25, 1);
        using var vm = new VideoViewModel(player, new DispatcherUiDispatcher(Sta.Dispatcher));
        ThemeManager.Apply(Application.Current.Resources, ThemeKind.Dark);
        var surface = new VideoSurface { DataContext = vm };
        var host = new System.Windows.Controls.Border { Child = surface };
        surface.RaiseEvent(new RoutedEventArgs(FrameworkElement.LoadedEvent));
        try
        {
            host.Measure(new Size(640, 360));
            host.Arrange(new Rect(0, 0, 640, 360));
            host.UpdateLayout();
            var info = await player.OpenAsync(_file, null, CancellationToken.None);
            await vm.OnOpenedAsync(info);
            await Sta.DrainAsync();

            // 1. Cv -> solid circle + solid trail
            var cvPoints = new[] { Pt(0, 200, 200), Pt(1, 220, 210) };
            vm.SetBallOverlay(BallOverlay.FromPoints(1, cvPoints));
            var solidEllipse = Assert.Single(surface.BallEllipses);
            Assert.NotEqual(Brushes.Transparent, solidEllipse.Fill);
            Assert.Empty(solidEllipse.StrokeDashArray);
            var solidTrail = Assert.Single(surface.BallTrails);
            Assert.Empty(solidTrail.StrokeDashArray);

            // 2. Interpolated -> hollow dashed ring + dashed trail
            var interpPoints = new[] { Pt(0, 200, 200), Pt(1, 220, 210, Source.Interpolated) };
            vm.SetBallOverlay(BallOverlay.FromPoints(1, interpPoints));
            var dashedEllipse = Assert.Single(surface.BallEllipses);
            Assert.Equal(Brushes.Transparent, dashedEllipse.Fill);
            Assert.NotEmpty(dashedEllipse.StrokeDashArray);
            var dashedTrail = Assert.Single(surface.BallTrails);
            Assert.NotEmpty(dashedTrail.StrokeDashArray);

            // 3. Unknown -> nothing drawn
            vm.SetBallOverlay(BallOverlay.Empty);
            Assert.Empty(surface.BallEllipses);
            Assert.Empty(surface.BallTrails);
        }
        finally
        {
            surface.RaiseEvent(new RoutedEventArgs(FrameworkElement.UnloadedEvent));
        }
    });
}
