using Sptb.Domain;

namespace Sptb.Analytics.Calibration;

/// <summary>Reason describing the outcome of automatic HSV grass pitch mask extraction (T28).</summary>
public enum GrassPitchMaskReason
{
    /// <summary>A wide-angle grass pitch polygon was detected.</summary>
    Ok = 0,

    /// <summary>The input frame dimensions or pixel buffer were invalid.</summary>
    InvalidFrame = 1,

    /// <summary>The fraction of grass-coloured pixels was below the wide-shot threshold.</summary>
    LowGrassRatio = 2,

    /// <summary>No connected grass component survived morphological cleanup.</summary>
    NoPitchComponent = 3,

    /// <summary>The largest connected grass region covered too little of the frame.</summary>
    LowCoverage = 4,

    /// <summary>The largest grass region did not span enough width or height for a wide shot.</summary>
    NarrowPitchRegion = 5,

    /// <summary>The largest grass region was too fragmented / non-compact compared to its convex hull.</summary>
    FragmentedGrass = 6,

    /// <summary>The simplified polygon collapsed to fewer than 3 vertices.</summary>
    DegeneratePolygon = 7,
}

/// <summary>
/// Proposal returned by <see cref="GrassPitchMask.DetectFromBgra32(ReadOnlySpan{byte}, int, int, int, int)"/>.
/// When the frame is not a clear wide-angle pitch view, <see cref="Polygon"/> is <see langword="null"/> (UNKNOWN — never a guessed rectangle)
/// and <see cref="IsWideShot"/> is <see langword="false"/>.
/// </summary>
/// <param name="Polygon">Proposed polygon vertices in display image pixels, or <see langword="null"/> when UNKNOWN.</param>
/// <param name="GrassRatio">Share of sampled pixels matching the adaptive HSV grass threshold (0..1).</param>
/// <param name="CoverageRatio">Share of the frame covered by the largest filled grass region (0..1).</param>
/// <param name="IsWideShot">True when the frame passes wide-angle pitch checks.</param>
/// <param name="Reason">Machine-readable reason for acceptance or rejection.</param>
public sealed record PitchPolygonProposal(
    IReadOnlyList<ImagePoint>? Polygon,
    double GrassRatio,
    double CoverageRatio,
    bool IsWideShot,
    GrassPitchMaskReason Reason);

/// <summary>
/// Fast, dependency-free HSV grass pitch mask detector operating directly on a BGRA32 frame buffer (T28).
/// Mirrors the Python algorithm in <c>sptb_cv.camera.grass.extract_pitch_polygon</c>:
/// adaptive HSV threshold + morphological close/open + largest connected component + hole fill + convex hull + Ramer-Douglas-Peucker.
/// </summary>
public static class GrassPitchMask
{
    private const int DefaultHLo = 30;
    private const int DefaultHHi = 90;
    private const int DefaultSMin = 45;
    private const int DefaultVMin = 35;

    private const int AdaptiveHLo = 24;
    private const int AdaptiveHHi = 98;
    private const int AdaptiveSFloor = 25;
    private const int AdaptiveVFloor = 20;

    private const double MinGrassRatio = 0.25;
    private const double MinCoverageRatio = 0.20;
    private const double MinWidthSpan = 0.35;
    private const double MinHeightSpan = 0.20;
    private const double MinSolidity = 0.50;
    private const int MinVertices = 4;
    private const int MaxVertices = 16;

    /// <summary>Extracts a pitch polygon proposal from a tightly packed BGRA32 frame (<c>stride = width * 4</c>).</summary>
    /// <param name="bgra32">Pixel bytes in BGRA32 order.</param>
    /// <param name="width">Frame width in pixels.</param>
    /// <param name="height">Frame height in pixels.</param>
    /// <param name="workWidth">Internal downscaled working width (default 320 for sub-10 ms execution).</param>
    /// <returns>A <see cref="PitchPolygonProposal"/>; <see cref="PitchPolygonProposal.Polygon"/> is null when the frame is not a wide pitch view.</returns>
    public static PitchPolygonProposal DetectFromBgra32(ReadOnlySpan<byte> bgra32, int width, int height, int workWidth = 320) =>
        DetectFromBgra32(bgra32, width, height, width * 4, workWidth);

    /// <summary>Extracts a pitch polygon proposal from a BGRA32 frame buffer with explicit row stride.</summary>
    /// <param name="bgra32">Pixel bytes in BGRA32 order.</param>
    /// <param name="width">Frame width in pixels.</param>
    /// <param name="height">Frame height in pixels.</param>
    /// <param name="stride">Bytes per row (must be at least <c>width * 4</c>).</param>
    /// <param name="workWidth">Internal downscaled working width (default 320).</param>
    /// <returns>A <see cref="PitchPolygonProposal"/>; <see cref="PitchPolygonProposal.Polygon"/> is null when the frame is not a wide pitch view.</returns>
    public static PitchPolygonProposal DetectFromBgra32(ReadOnlySpan<byte> bgra32, int width, int height, int stride, int workWidth = 320)
    {
        if (width < 16 || height < 16 || stride < width * 4 || bgra32.Length < ((long)(height - 1) * stride) + (width * 4L))
        {
            return new PitchPolygonProposal(null, 0, 0, false, GrassPitchMaskReason.InvalidFrame);
        }

        var targetW = Math.Clamp(workWidth, 32, width);
        var targetH = Math.Max(16, (int)Math.Round(height * (targetW / (double)width)));
        var total = targetW * targetH;

        var hBuf = new byte[total];
        var sBuf = new byte[total];
        var vBuf = new byte[total];

        Span<int> histH = stackalloc int[180];
        Span<int> histS = stackalloc int[256];
        Span<int> histV = stackalloc int[256];
        var candCount = 0;

        // Pass 1: downsample directly from BGRA32 into OpenCV-compatible HSV (H: 0..179, S: 0..255, V: 0..255)
        for (var wy = 0; wy < targetH; wy++)
        {
            var sy = Math.Min(height - 1, (int)(((wy + 0.5) * height) / targetH));
            var rowBase = sy * stride;
            var dstRow = wy * targetW;
            for (var wx = 0; wx < targetW; wx++)
            {
                var sx = Math.Min(width - 1, (int)(((wx + 0.5) * width) / targetW));
                var idx = rowBase + (sx * 4);
                var b = bgra32[idx];
                var g = bgra32[idx + 1];
                var r = bgra32[idx + 2];

                RgbToOpenCvHsv(r, g, b, out var h, out var s, out var v);
                var pos = dstRow + wx;
                hBuf[pos] = h;
                sBuf[pos] = s;
                vBuf[pos] = v;

                if (h >= 26 && h <= 96 && s >= 30 && v >= 25)
                {
                    candCount++;
                    histH[h]++;
                    histS[s]++;
                    histV[v]++;
                }
            }
        }

        var hLo = DefaultHLo;
        var hHi = DefaultHHi;
        var sMin = DefaultSMin;
        var vMin = DefaultVMin;

        if ((candCount / (double)total) >= 0.05)
        {
            var medH = HistogramPercentile(histH, candCount, 0.50);
            var p10S = HistogramPercentile(histS, candCount, 0.10);
            var p10V = HistogramPercentile(histV, candCount, 0.10);

            hLo = Math.Max(AdaptiveHLo, medH - 22);
            hHi = Math.Min(AdaptiveHHi, medH + 22);
            sMin = Math.Max(AdaptiveSFloor, Math.Min(DefaultSMin, p10S - 8));
            vMin = Math.Max(AdaptiveVFloor, Math.Min(DefaultVMin, p10V - 8));
        }

        // Pass 2: binary grass mask
        var mask = new byte[total];
        var grassCount = 0;
        for (var i = 0; i < total; i++)
        {
            var h = hBuf[i];
            if (h >= hLo && h <= hHi && sBuf[i] >= sMin && vBuf[i] >= vMin)
            {
                mask[i] = 1;
                grassCount++;
            }
        }

        var rawRatio = grassCount / (double)total;
        if (rawRatio < MinGrassRatio)
        {
            return new PitchPolygonProposal(null, rawRatio, 0, false, GrassPitchMaskReason.LowGrassRatio);
        }

        // Morphology: close (bridge lines/players) then open (drop green ad boards/crowd)
        var closeR = Math.Max(3, (int)Math.Round(targetW * 0.0125));
        var openR = Math.Max(2, (int)Math.Round(targetW * 0.0075));
        var scratch = new byte[total];

        Dilate(mask, scratch, targetW, targetH, closeR);
        Erode(scratch, mask, targetW, targetH, closeR);
        Erode(mask, scratch, targetW, targetH, openR);
        Dilate(scratch, mask, targetW, targetH, openR);

        // Largest connected component (8-connected BFS)
        var labels = new int[total];
        var queue = new int[total];
        var bestLabel = 0;
        var bestArea = 0;
        var currentLabel = 0;

        for (var i = 0; i < total; i++)
        {
            if (mask[i] == 0 || labels[i] != 0)
            {
                continue;
            }

            currentLabel++;
            var head = 0;
            var tail = 0;
            queue[tail++] = i;
            labels[i] = currentLabel;

            while (head < tail)
            {
                var p = queue[head++];
                var px = p % targetW;
                var py = p / targetW;

                for (var dy = -1; dy <= 1; dy++)
                {
                    var ny = py + dy;
                    if (ny < 0 || ny >= targetH) continue;
                    var nRow = ny * targetW;
                    for (var dx = -1; dx <= 1; dx++)
                    {
                        if (dx == 0 && dy == 0) continue;
                        var nx = px + dx;
                        if (nx < 0 || nx >= targetW) continue;
                        var np = nRow + nx;
                        if (mask[np] != 0 && labels[np] == 0)
                        {
                            labels[np] = currentLabel;
                            queue[tail++] = np;
                        }
                    }
                }
            }

            if (tail > bestArea)
            {
                bestArea = tail;
                bestLabel = currentLabel;
            }
        }

        if (bestLabel == 0 || bestArea == 0)
        {
            return new PitchPolygonProposal(null, rawRatio, 0, false, GrassPitchMaskReason.NoPitchComponent);
        }

        // Fill holes: flood-fill outside background starting from all image border pixels not in bestLabel
        var outside = new byte[total];
        var qHead = 0;
        var qTail = 0;

        void TrySeedBorder(int idx)
        {
            if (labels[idx] != bestLabel && outside[idx] == 0)
            {
                outside[idx] = 1;
                queue[qTail++] = idx;
            }
        }

        for (var x = 0; x < targetW; x++)
        {
            TrySeedBorder(x);
            TrySeedBorder(((targetH - 1) * targetW) + x);
        }

        for (var y = 1; y < targetH - 1; y++)
        {
            TrySeedBorder(y * targetW);
            TrySeedBorder((y * targetW) + (targetW - 1));
        }

        while (qHead < qTail)
        {
            var p = queue[qHead++];
            var px = p % targetW;
            var py = p / targetW;

            if (px > 0)
            {
                var n = p - 1;
                if (outside[n] == 0 && labels[n] != bestLabel) { outside[n] = 1; queue[qTail++] = n; }
            }

            if (px + 1 < targetW)
            {
                var n = p + 1;
                if (outside[n] == 0 && labels[n] != bestLabel) { outside[n] = 1; queue[qTail++] = n; }
            }

            if (py > 0)
            {
                var n = p - targetW;
                if (outside[n] == 0 && labels[n] != bestLabel) { outside[n] = 1; queue[qTail++] = n; }
            }

            if (py + 1 < targetH)
            {
                var n = p + targetW;
                if (outside[n] == 0 && labels[n] != bestLabel) { outside[n] = 1; queue[qTail++] = n; }
            }
        }

        // Collect filled area, bbox, and boundary points (sorted by X then Y for monotone chain hull)
        var filledArea = 0;
        var minX = targetW;
        var maxX = -1;
        var minY = targetH;
        var maxY = -1;
        var boundary = new List<ImagePoint>(targetW * 2);

        for (var x = 0; x < targetW; x++)
        {
            var topY = -1;
            var botY = -1;
            for (var y = 0; y < targetH; y++)
            {
                if (outside[(y * targetW) + x] == 0)
                {
                    filledArea++;
                    if (topY < 0) topY = y;
                    botY = y;
                    if (x < minX) minX = x;
                    if (x > maxX) maxX = x;
                    if (y < minY) minY = y;
                    if (y > maxY) maxY = y;
                }
            }

            if (topY >= 0)
            {
                boundary.Add(new ImagePoint(x, topY));
                if (botY != topY)
                {
                    boundary.Add(new ImagePoint(x, botY));
                }
            }
        }

        var coverage = filledArea / (double)total;
        if (coverage < MinCoverageRatio)
        {
            return new PitchPolygonProposal(null, rawRatio, coverage, false, GrassPitchMaskReason.LowCoverage);
        }

        var spanW = (maxX - minX + 1) / (double)targetW;
        var spanH = (maxY - minY + 1) / (double)targetH;
        if (spanW < MinWidthSpan || spanH < MinHeightSpan)
        {
            return new PitchPolygonProposal(null, rawRatio, coverage, false, GrassPitchMaskReason.NarrowPitchRegion);
        }

        var hull = ConvexHullMonotoneChain(boundary);
        var hullArea = PolygonArea(hull);
        if (hull.Count < 3 || hullArea <= 0 || (filledArea / hullArea) < MinSolidity)
        {
            return new PitchPolygonProposal(null, rawRatio, coverage, false, GrassPitchMaskReason.FragmentedGrass);
        }

        var peri = PolygonPerimeter(hull);
        if (peri <= 0)
        {
            return new PitchPolygonProposal(null, rawRatio, coverage, false, GrassPitchMaskReason.DegeneratePolygon);
        }

        var eps = 0.008 * peri;
        var approx = SimplifyClosedPolygon(hull, eps);
        while (approx.Count > MaxVertices && eps < 0.25 * peri)
        {
            eps *= 1.25;
            approx = SimplifyClosedPolygon(hull, eps);
        }

        if (approx.Count < MinVertices && hull.Count >= MinVertices)
        {
            double[] factors = [0.004, 0.002, 0.001];
            foreach (var factor in factors)
            {
                var candidate = SimplifyClosedPolygon(hull, factor * peri);
                if (candidate.Count >= MinVertices && candidate.Count <= MaxVertices)
                {
                    approx = candidate;
                    break;
                }
            }
        }

        if (approx.Count < 3)
        {
            return new PitchPolygonProposal(null, rawRatio, coverage, false, GrassPitchMaskReason.DegeneratePolygon);
        }

        if (approx.Count > MaxVertices)
        {
            var subsampled = new List<ImagePoint>(MaxVertices);
            for (var i = 0; i < MaxVertices; i++)
            {
                var idx = (int)Math.Round(i * (approx.Count - 1) / (double)(MaxVertices - 1));
                subsampled.Add(approx[idx]);
            }

            approx = subsampled;
        }

        // Map work coordinates (pixel centres) back to full image coordinates and clamp to [0, width] x [0, height].
        var scaleX = width / (double)targetW;
        var scaleY = height / (double)targetH;
        var polygon = new ImagePoint[approx.Count];
        for (var i = 0; i < approx.Count; i++)
        {
            var x = Math.Clamp(Math.Round((approx[i].X + 0.5) * scaleX, 2), 0.0, width);
            var y = Math.Clamp(Math.Round((approx[i].Y + 0.5) * scaleY, 2), 0.0, height);
            polygon[i] = new ImagePoint(x, y);
        }

        return new PitchPolygonProposal(polygon, rawRatio, coverage, true, GrassPitchMaskReason.Ok);
    }

    private static void RgbToOpenCvHsv(byte r, byte g, byte b, out byte h, out byte s, out byte v)
    {
        var max = Math.Max(r, Math.Max(g, b));
        var min = Math.Min(r, Math.Min(g, b));
        var delta = max - min;

        v = max;
        s = max == 0 ? (byte)0 : (byte)((255 * delta + (max / 2)) / max);
        if (delta == 0)
        {
            h = 0;
            return;
        }

        double hue;
        if (max == r)
        {
            hue = 30.0 * (g - b) / delta;
        }
        else if (max == g)
        {
            hue = 60.0 + (30.0 * (b - r) / delta);
        }
        else
        {
            hue = 120.0 + (30.0 * (r - g) / delta);
        }

        if (hue < 0)
        {
            hue += 180.0;
        }

        var hi = (int)Math.Round(hue);
        if (hi >= 180) hi -= 180;
        h = (byte)hi;
    }

    private static int HistogramPercentile(ReadOnlySpan<int> hist, int total, double quantile)
    {
        var target = (int)Math.Ceiling(total * quantile);
        var acc = 0;
        for (var i = 0; i < hist.Length; i++)
        {
            acc += hist[i];
            if (acc >= target)
            {
                return i;
            }
        }

        return hist.Length - 1;
    }

    private static void Dilate(byte[] src, byte[] dst, int w, int h, int radius)
    {
        var tmp = new byte[w * h];
        // Horizontal pass via sliding count
        for (var y = 0; y < h; y++)
        {
            var row = y * w;
            var count = 0;
            var initEnd = Math.Min(w - 1, radius);
            for (var x = 0; x <= initEnd; x++) count += src[row + x];
            for (var x = 0; x < w; x++)
            {
                tmp[row + x] = count > 0 ? (byte)1 : (byte)0;
                var leave = x - radius;
                if (leave >= 0) count -= src[row + leave];
                var enter = x + radius + 1;
                if (enter < w) count += src[row + enter];
            }
        }

        // Vertical pass
        for (var x = 0; x < w; x++)
        {
            var count = 0;
            var initEnd = Math.Min(h - 1, radius);
            for (var y = 0; y <= initEnd; y++) count += tmp[(y * w) + x];
            for (var y = 0; y < h; y++)
            {
                dst[(y * w) + x] = count > 0 ? (byte)1 : (byte)0;
                var leave = y - radius;
                if (leave >= 0) count -= tmp[(leave * w) + x];
                var enter = y + radius + 1;
                if (enter < h) count += tmp[(enter * w) + x];
            }
        }
    }

    private static void Erode(byte[] src, byte[] dst, int w, int h, int radius)
    {
        var tmp = new byte[w * h];
        // Horizontal pass: eroded pixel is 1 iff every pixel in [x-r, x+r] (clamped to bounds) is 1
        for (var y = 0; y < h; y++)
        {
            var row = y * w;
            var zeros = 0;
            var initEnd = Math.Min(w - 1, radius);
            for (var x = 0; x <= initEnd; x++)
            {
                if (src[row + x] == 0) zeros++;
            }

            for (var x = 0; x < w; x++)
            {
                tmp[row + x] = zeros == 0 ? (byte)1 : (byte)0;
                var leave = x - radius;
                if (leave >= 0 && src[row + leave] == 0) zeros--;
                var enter = x + radius + 1;
                if (enter < w && src[row + enter] == 0) zeros++;
            }
        }

        // Vertical pass
        for (var x = 0; x < w; x++)
        {
            var zeros = 0;
            var initEnd = Math.Min(h - 1, radius);
            for (var y = 0; y <= initEnd; y++)
            {
                if (tmp[(y * w) + x] == 0) zeros++;
            }

            for (var y = 0; y < h; y++)
            {
                dst[(y * w) + x] = zeros == 0 ? (byte)1 : (byte)0;
                var leave = y - radius;
                if (leave >= 0 && tmp[(leave * w) + x] == 0) zeros--;
                var enter = y + radius + 1;
                if (enter < h && tmp[(enter * w) + x] == 0) zeros++;
            }
        }
    }

    private static List<ImagePoint> ConvexHullMonotoneChain(List<ImagePoint> sortedByXY)
    {
        if (sortedByXY.Count <= 2)
        {
            return [.. sortedByXY];
        }

        var lower = new List<ImagePoint>(sortedByXY.Count);
        foreach (var p in sortedByXY)
        {
            while (lower.Count >= 2 && Cross(lower[^2], lower[^1], p) <= 0)
            {
                lower.RemoveAt(lower.Count - 1);
            }

            lower.Add(p);
        }

        var upper = new List<ImagePoint>(sortedByXY.Count);
        for (var i = sortedByXY.Count - 1; i >= 0; i--)
        {
            var p = sortedByXY[i];
            while (upper.Count >= 2 && Cross(upper[^2], upper[^1], p) <= 0)
            {
                upper.RemoveAt(upper.Count - 1);
            }

            upper.Add(p);
        }

        lower.RemoveAt(lower.Count - 1);
        upper.RemoveAt(upper.Count - 1);
        lower.AddRange(upper);
        return lower;
    }

    private static double Cross(ImagePoint o, ImagePoint a, ImagePoint b) =>
        ((a.X - o.X) * (b.Y - o.Y)) - ((a.Y - o.Y) * (b.X - o.X));

    private static double PolygonArea(List<ImagePoint> poly)
    {
        if (poly.Count < 3) return 0;
        double sum = 0;
        for (var i = 0; i < poly.Count; i++)
        {
            var a = poly[i];
            var b = poly[(i + 1) % poly.Count];
            sum += (a.X * b.Y) - (b.X * a.Y);
        }

        return Math.Abs(sum) * 0.5;
    }

    private static double PolygonPerimeter(List<ImagePoint> poly)
    {
        if (poly.Count < 2) return 0;
        double sum = 0;
        for (var i = 0; i < poly.Count; i++)
        {
            var a = poly[i];
            var b = poly[(i + 1) % poly.Count];
            sum += double.Hypot(b.X - a.X, b.Y - a.Y);
        }

        return sum;
    }

    private static List<ImagePoint> SimplifyClosedPolygon(List<ImagePoint> poly, double epsilon)
    {
        var n = poly.Count;
        if (n <= 3) return [.. poly];

        // Split closed hull at the two farthest vertices so cyclic RDP has two stable anchors.
        var idxA = 0;
        var idxB = n / 2;
        var maxDistSq = -1.0;
        for (var i = 0; i < n; i++)
        {
            for (var j = i + 1; j < n; j++)
            {
                var dx = poly[j].X - poly[i].X;
                var dy = poly[j].Y - poly[i].Y;
                var d2 = (dx * dx) + (dy * dy);
                if (d2 > maxDistSq)
                {
                    maxDistSq = d2;
                    idxA = i;
                    idxB = j;
                }
            }
        }

        var chain1 = new List<ImagePoint>();
        for (var i = idxA; ; i = (i + 1) % n)
        {
            chain1.Add(poly[i]);
            if (i == idxB) break;
        }

        var chain2 = new List<ImagePoint>();
        for (var i = idxB; ; i = (i + 1) % n)
        {
            chain2.Add(poly[i]);
            if (i == idxA) break;
        }

        var simp1 = RdpOpen(chain1, epsilon);
        var simp2 = RdpOpen(chain2, epsilon);

        var combined = new List<ImagePoint>(simp1.Count + simp2.Count - 2);
        for (var i = 0; i < simp1.Count - 1; i++) combined.Add(simp1[i]);
        for (var i = 0; i < simp2.Count - 1; i++) combined.Add(simp2[i]);

        // Also drop collinear/nearly-redundant anchor vertices at idxA / idxB if within epsilon.
        var changed = true;
        while (changed && combined.Count > 3)
        {
            changed = false;
            for (var i = 0; i < combined.Count && combined.Count > 3; i++)
            {
                var prev = combined[(i - 1 + combined.Count) % combined.Count];
                var curr = combined[i];
                var next = combined[(i + 1) % combined.Count];
                if (PerpendicularDistance(curr, prev, next) <= epsilon)
                {
                    combined.RemoveAt(i);
                    changed = true;
                    break;
                }
            }
        }

        return combined;
    }

    private static List<ImagePoint> RdpOpen(List<ImagePoint> pts, double epsilon)
    {
        if (pts.Count <= 2) return [.. pts];
        var maxDist = -1.0;
        var index = 0;
        var first = pts[0];
        var last = pts[^1];
        for (var i = 1; i < pts.Count - 1; i++)
        {
            var d = PerpendicularDistance(pts[i], first, last);
            if (d > maxDist)
            {
                maxDist = d;
                index = i;
            }
        }

        if (maxDist > epsilon)
        {
            var left = RdpOpen(pts.GetRange(0, index + 1), epsilon);
            var right = RdpOpen(pts.GetRange(index, pts.Count - index), epsilon);
            left.RemoveAt(left.Count - 1);
            left.AddRange(right);
            return left;
        }

        return [first, last];
    }

    private static double PerpendicularDistance(ImagePoint p, ImagePoint a, ImagePoint b)
    {
        var dx = b.X - a.X;
        var dy = b.Y - a.Y;
        var len = double.Hypot(dx, dy);
        if (len <= 1e-12)
        {
            return double.Hypot(p.X - a.X, p.Y - a.Y);
        }

        return Math.Abs((dy * p.X) - (dx * p.Y) + (b.X * a.Y) - (b.Y * a.X)) / len;
    }
}
