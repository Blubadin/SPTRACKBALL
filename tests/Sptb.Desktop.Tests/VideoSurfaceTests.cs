using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Sptb.Desktop.Mvvm;
using Sptb.Desktop.Theming;
using Sptb.Desktop.Video;
using Xunit;

namespace Sptb.Desktop.Tests;

/// <summary>
/// Acceptance 4 (overlay): the overlay boxes sit on the marker boxes the test player paints into the picture, at every size of the video area (resize = new mapping).
/// Checked on the rendered pixels, not only on the numbers.
/// </summary>
public sealed class VideoSurfaceTests : IDisposable
{
    private readonly string _file = Path.Combine(Path.GetTempPath(), $"sptb-t05-{Guid.NewGuid():N}.bin");

    public VideoSurfaceTests()
    {
        File.WriteAllBytes(_file, [4, 2]);
    }

    public void Dispose()
    {
        File.Delete(_file);
    }

    [Theory]
    [InlineData(800, 600)]
    [InlineData(1400, 500)]
    [InlineData(500, 900)]
    public Task Overlay_boxes_sit_on_the_painted_markers_at_any_size(int width, int height) => Sta.RunAsync(async () =>
    {
        using var player = new FakeVideoPlayer(1280, 720, 300, 25, 1);
        using var video = new VideoViewModel(player, new DispatcherUiDispatcher(Sta.Dispatcher), App.SimulatedOverlays);
        var info = await player.OpenAsync(_file, null, CancellationToken.None);
        await video.OnOpenedAsync(info);
        await Sta.DrainAsync();

        ThemeManager.Apply(Application.Current.Resources, ThemeKind.Dark); // control styles are StaticResource: the app resources must have them before the control loads
        var surface = new VideoSurface { DataContext = video };
        var host = new Border { Child = surface };

        // First at another size, then at the size under test: the overlay must follow the resize.
        foreach (var (w, h) in new[] { (640, 480), (width, height) })
        {
            host.Measure(new Size(w, h));
            host.Arrange(new Rect(0, 0, w, h));
            host.UpdateLayout();
        }

        var map = surface.Mapper;
        Assert.True(map.Scale > 0);
        var rectangles = surface.OverlayRectangles;
        Assert.Equal(2, rectangles.Count);
        foreach (var (rectangle, box) in rectangles.Zip(video.Overlays))
        {
            var (left, top) = map.SourceToControl(box.X, box.Y);
            var (right, bottom) = map.SourceToControl(box.X + box.Width, box.Y + box.Height);
            Assert.Equal(left, Canvas.GetLeft(rectangle), 6);
            Assert.Equal(top, Canvas.GetTop(rectangle), 6);
            Assert.Equal(right - left, rectangle.Width, 6);
            Assert.Equal(bottom - top, rectangle.Height, 6);
        }

        // The rendered picture: the light marker box of team A must be where the overlay says (±2 px of layout rounding).
        var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(host);
        var stride = width * 4;
        var pixels = new byte[stride * height];
        bitmap.CopyPixels(pixels, stride, 0);
        var stageHeight = (int)Math.Floor(surface.OverlayCanvas().ActualHeight);
        var found = LightBox(pixels, width, stageHeight, stride, map, video.Overlays[0]);
        var (expLeft, expTop) = map.SourceToControl(video.Overlays[0].X, video.Overlays[0].Y);
        var (expRight, expBottom) = map.SourceToControl(video.Overlays[0].X + video.Overlays[0].Width, video.Overlays[0].Y + video.Overlays[0].Height);
        Assert.InRange(found.Left, expLeft - 2, expLeft + 3);
        Assert.InRange(found.Right, expRight - 3, expRight + 2);
        Assert.InRange(found.Top, expTop - 2, expTop + 3);
        Assert.InRange(found.Bottom, expBottom - 3, expBottom + 2);
    });

    [Fact]
    public Task Presented_frame_of_the_surface_is_the_painted_frame() => Sta.RunAsync(async () =>
    {
        using var player = new FakeVideoPlayer(320, 180, 50, 25, 1);
        using var video = new VideoViewModel(player, new DispatcherUiDispatcher(Sta.Dispatcher));
        ThemeManager.Apply(Application.Current.Resources, ThemeKind.Dark);
        var surface = new VideoSurface { DataContext = video };
        Assert.Equal(-1, surface.PresentedFrame);
        var info = await player.OpenAsync(_file, null, CancellationToken.None);
        await video.OnOpenedAsync(info);
        await Sta.DrainAsync();
        await player.SeekAsync(7, CancellationToken.None);
        Assert.Equal(0, surface.PresentedFrame); // decoded, not yet painted
        await Sta.DrainAsync();
        Assert.Equal(7, surface.PresentedFrame);
    });

    /// <summary>Finds the bounds of the light (marker) pixels inside a search window around the expected box (the overlay stroke is orange, not light grey).</summary>
    private static (double Left, double Top, double Right, double Bottom) LightBox(byte[] pixels, int width, int height, int stride, LetterboxMapper map, OverlayBox box)
    {
        var (l, t) = map.SourceToControl(box.X, box.Y);
        var (r, b) = map.SourceToControl(box.X + box.Width, box.Y + box.Height);
        int minX = int.MaxValue, minY = int.MaxValue, maxX = -1, maxY = -1;
        for (var y = Math.Max(0, (int)t - 12); y < Math.Min(height, (int)b + 12); y++)
        {
            for (var x = Math.Max(0, (int)l - 12); x < Math.Min(width, (int)r + 12); x++)
            {
                var i = (y * stride) + (x * 4);
                var (bb, gg, rr) = (pixels[i], pixels[i + 1], pixels[i + 2]);
                if (bb > 200 && gg > 200 && rr > 200 && Math.Abs(bb - rr) < 20)
                {
                    minX = Math.Min(minX, x);
                    maxX = Math.Max(maxX, x);
                    minY = Math.Min(minY, y);
                    maxY = Math.Max(maxY, y);
                }
            }
        }

        Assert.True(maxX >= 0, "marker box not found in the rendered picture");
        return (minX, minY, maxX + 1, maxY + 1);
    }
}

internal static class VideoSurfaceTestExtensions
{
    public static FrameworkElement OverlayCanvas(this VideoSurface surface) => (FrameworkElement)surface.FindName("OverlayCanvas");
}
