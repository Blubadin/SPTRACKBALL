using System.Diagnostics;
using Sptb.Analytics.Calibration;
using Sptb.Domain;
using Xunit;

namespace Sptb.Analytics.Tests;

[CollectionDefinition("GrassPitchMaskSpeed", DisableParallelization = true)]
public sealed class GrassPitchMaskSpeedSuite;

[Collection("GrassPitchMaskSpeed")]
public sealed class GrassPitchMaskTests
{
    private static (byte[] Pixels, int Width, int Height, IReadOnlyList<ImagePoint> GroundTruth) BuildTrapezoidFrame(
        int width = 640,
        int height = 360,
        byte grassB = 40,
        byte grassG = 145,
        byte grassR = 45,
        bool addLinesAndPlayers = true,
        bool addGreenBanner = true)
    {
        var pixels = new byte[width * height * 4];
        // Fill dark stands background (B=45, G=38, R=35, A=255)
        for (var i = 0; i < pixels.Length; i += 4)
        {
            pixels[i] = 45;
            pixels[i + 1] = 38;
            pixels[i + 2] = 35;
            pixels[i + 3] = 255;
        }

        IReadOnlyList<ImagePoint> gt =
        [
            new(width * 0.14, height * 0.28),
            new(width * 0.86, height * 0.28),
            new(width * 0.96, height * 0.92),
            new(width * 0.04, height * 0.92),
        ];

        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                if (PointInPolygon(x + 0.5, y + 0.5, gt))
                {
                    var stripe = addLinesAndPlayers && ((x / 40) % 2 == 0);
                    var b = (byte)Math.Min(255, grassB + (stripe ? 6 : 0));
                    var g = (byte)Math.Min(255, grassG + (stripe ? 16 : 0));
                    var r = (byte)Math.Min(255, grassR + (stripe ? 6 : 0));
                    SetPixel(pixels, width, x, y, b, g, r);
                }
            }
        }

        if (addLinesAndPlayers)
        {
            // White halfway line
            var midX = width / 2;
            var yTop = (int)(height * 0.28);
            var yBot = (int)(height * 0.92);
            for (var y = yTop; y <= yBot; y++)
            {
                for (var dx = -1; dx <= 1; dx++)
                {
                    SetPixel(pixels, width, midX + dx, y, 240, 240, 240);
                }
            }

            // Small player boxes on the pitch
            (int X, int Y)[] players = [(200, 180), (310, 210), (420, 195), (270, 260), (480, 240)];
            foreach (var (px, py) in players)
            {
                FillRect(pixels, width, height, px - 5, py - 14, px + 5, py + 4, 30, 30, 210);
            }
        }

        if (addGreenBanner)
        {
            // Small green ad banner in top stands that morphology + largest component must reject
            FillRect(pixels, width, height, 30, 12, 95, 30, 35, 150, 40);
        }

        return (pixels, width, height, gt);
    }

    private static void SetPixel(byte[] pixels, int width, int x, int y, byte b, byte g, byte r)
    {
        var idx = ((y * width) + x) * 4;
        pixels[idx] = b;
        pixels[idx + 1] = g;
        pixels[idx + 2] = r;
        pixels[idx + 3] = 255;
    }

    private static void FillRect(byte[] pixels, int width, int height, int x1, int y1, int x2, int y2, byte b, byte g, byte r)
    {
        for (var y = Math.Max(0, y1); y <= Math.Min(height - 1, y2); y++)
        {
            for (var x = Math.Max(0, x1); x <= Math.Min(width - 1, x2); x++)
            {
                SetPixel(pixels, width, x, y, b, g, r);
            }
        }
    }

    private static bool PointInPolygon(double px, double py, IReadOnlyList<ImagePoint> poly)
    {
        var inside = false;
        for (int i = 0, j = poly.Count - 1; i < poly.Count; j = i++)
        {
            var yi = poly[i].Y;
            var yj = poly[j].Y;
            if ((yi > py) != (yj > py))
            {
                var xIntersect = ((poly[j].X - poly[i].X) * (py - yi) / (yj - yi)) + poly[i].X;
                if (px < xIntersect)
                {
                    inside = !inside;
                }
            }
        }

        return inside;
    }

    private static double PolygonIoU(IReadOnlyList<ImagePoint> a, IReadOnlyList<ImagePoint> b, int width, int height)
    {
        var inter = 0;
        var union = 0;
        const int step = 2;
        for (var y = 0; y < height; y += step)
        {
            for (var x = 0; x < width; x += step)
            {
                var inA = PointInPolygon(x + 0.5, y + 0.5, a);
                var inB = PointInPolygon(x + 0.5, y + 0.5, b);
                if (inA && inB) inter++;
                if (inA || inB) union++;
            }
        }

        return union > 0 ? (double)inter / union : 0.0;
    }

    [Fact]
    public void Synthetic_green_trapezoid_returns_polygon_with_high_iou()
    {
        var (pixels, width, height, gt) = BuildTrapezoidFrame();
        var proposal = GrassPitchMask.DetectFromBgra32(pixels, width, height, width * 4);

        Assert.True(proposal.IsWideShot);
        Assert.Equal(GrassPitchMaskReason.Ok, proposal.Reason);
        Assert.NotNull(proposal.Polygon);
        Assert.InRange(proposal.Polygon!.Count, 4, 16);
        Assert.All(proposal.Polygon, p =>
        {
            Assert.True(double.IsFinite(p.X) && double.IsFinite(p.Y));
            Assert.InRange(p.X, 0, width);
            Assert.InRange(p.Y, 0, height);
        });

        var iou = PolygonIoU(proposal.Polygon, gt, width, height);
        Assert.True(iou >= 0.90, $"Expected polygon IoU >= 0.90, got {iou:0.0000}");
    }

    [Fact]
    public void Row_stride_larger_than_width_times_four_is_honoured_and_not_taken_for_the_work_width()
    {
        // Regression: the 4-argument call used to bind its stride to the work-width parameter (full-resolution run, stride ignored).
        var (tight, width, height, gt) = BuildTrapezoidFrame();
        const int pad = 64;
        var stride = (width * 4) + pad;
        var padded = new byte[stride * height];
        for (var y = 0; y < height; y++)
        {
            Buffer.BlockCopy(tight, y * width * 4, padded, y * stride, width * 4);
        }

        var proposal = GrassPitchMask.DetectFromBgra32(padded, width, height, stride);

        Assert.True(proposal.IsWideShot);
        Assert.NotNull(proposal.Polygon);
        var iou = PolygonIoU(proposal.Polygon!, gt, width, height);
        Assert.True(iou >= 0.90, $"Expected polygon IoU >= 0.90 with padded rows, got {iou:0.0000}");
    }

    [Theory]
    [InlineData(16, 16)]
    [InlineData(24, 20)]
    [InlineData(31, 31)]
    public void Frames_narrower_than_the_minimum_work_width_do_not_throw(int width, int height)
    {
        var pixels = new byte[width * height * 4];
        for (var i = 0; i < pixels.Length; i += 4)
        {
            pixels[i] = 40;
            pixels[i + 1] = 145;
            pixels[i + 2] = 45;
            pixels[i + 3] = 255;
        }

        var proposal = GrassPitchMask.DetectFromBgra32(pixels, width, height, width * 4);

        // All-green tiny frame: whatever the verdict is, it must be a valid proposal (polygon null = UNKNOWN, or finite points inside the frame).
        if (proposal.Polygon is { } poly)
        {
            Assert.All(poly, p => Assert.True(p.X >= 0 && p.X <= width && p.Y >= 0 && p.Y <= height));
        }
    }

    [Theory]
    [InlineData(42, 138, 46)] // natural grass
    [InlineData(72, 148, 35)] // bluish artificial turf
    [InlineData(28, 84, 34)]  // night floodlight dark grass
    public void Adaptive_threshold_handles_turf_and_lighting_variants(byte b, byte g, byte r)
    {
        var (pixels, width, height, gt) = BuildTrapezoidFrame(grassB: b, grassG: g, grassR: r);
        var proposal = GrassPitchMask.DetectFromBgra32(pixels, width, height, width * 4);

        Assert.True(proposal.IsWideShot);
        Assert.NotNull(proposal.Polygon);
        var iou = PolygonIoU(proposal.Polygon!, gt, width, height);
        Assert.True(iou >= 0.90, $"Expected IoU >= 0.90 for BGR({b},{g},{r}), got {iou:0.0000}");
    }

    [Fact]
    public void Non_grass_frame_returns_unknown_and_never_invents_a_rectangle()
    {
        const int width = 640;
        const int height = 360;
        var pixels = new byte[width * height * 4];
        for (var i = 0; i < pixels.Length; i += 4)
        {
            pixels[i] = 120;
            pixels[i + 1] = 40;
            pixels[i + 2] = 25;
            pixels[i + 3] = 255;
        }

        var proposal = GrassPitchMask.DetectFromBgra32(pixels, width, height, width * 4);

        Assert.Null(proposal.Polygon);
        Assert.False(proposal.IsWideShot);
        Assert.Equal(GrassPitchMaskReason.LowGrassRatio, proposal.Reason);
    }

    [Fact]
    public void Closeup_frame_with_little_grass_returns_unknown()
    {
        const int width = 640;
        const int height = 360;
        var pixels = new byte[width * height * 4];
        for (var i = 0; i < pixels.Length; i += 4)
        {
            pixels[i] = 40;
            pixels[i + 1] = 140;
            pixels[i + 2] = 45;
            pixels[i + 3] = 255;
        }

        // Player torso fills nearly the whole frame
        FillRect(pixels, width, height, 60, 10, 580, 355, 165, 135, 195);

        var proposal = GrassPitchMask.DetectFromBgra32(pixels, width, height, width * 4);

        Assert.Null(proposal.Polygon);
        Assert.False(proposal.IsWideShot);
    }

    [Fact]
    public void Detection_on_hd_frame_is_fast_under_budget()
    {
        var (pixels, width, height, _) = BuildTrapezoidFrame(1920, 1080, addLinesAndPlayers: false, addGreenBanner: false);
        // Warm up JIT once
        _ = GrassPitchMask.DetectFromBgra32(pixels, width, height, width * 4);

        var sw = Stopwatch.StartNew();
        var proposal = GrassPitchMask.DetectFromBgra32(pixels, width, height, width * 4);
        sw.Stop();

        Assert.True(proposal.IsWideShot);
        Assert.NotNull(proposal.Polygon);
#if RELEASE
        Assert.True(sw.ElapsedMilliseconds < 30, $"Expected < 30 ms in Release, took {sw.ElapsedMilliseconds} ms");
#else
        Assert.True(sw.ElapsedMilliseconds < 1000, $"Expected < 1000 ms in Debug, took {sw.ElapsedMilliseconds} ms");
#endif
    }
}
