namespace Sptb.Analytics.Tracking;

/// <summary>Small 2-D helpers written here on purpose (no dependency): convex hull, polygon area.</summary>
internal static class Geometry2D
{
    /// <summary>Andrew's monotone chain. Returns the hull counter-clockwise (Y up) without repeated or collinear points; fewer than 3 distinct points are returned as they are.</summary>
    /// <param name="points">The points, any order.</param>
    /// <returns>The hull vertices.</returns>
    internal static List<(double X, double Y)> ConvexHull(IReadOnlyList<(double X, double Y)> points)
    {
        var pts = points.Distinct().ToList();
        pts.Sort((a, b) => a.X != b.X ? a.X.CompareTo(b.X) : a.Y.CompareTo(b.Y));
        if (pts.Count < 3) return pts;

        var hull = new List<(double X, double Y)>(pts.Count * 2);
        foreach (var p in pts)
        {
            while (hull.Count >= 2 && Cross(hull[^2], hull[^1], p) <= 0) hull.RemoveAt(hull.Count - 1);
            hull.Add(p);
        }

        var lowerCount = hull.Count + 1;
        for (var i = pts.Count - 2; i >= 0; i--)
        {
            var p = pts[i];
            while (hull.Count >= lowerCount && Cross(hull[^2], hull[^1], p) <= 0) hull.RemoveAt(hull.Count - 1);
            hull.Add(p);
        }

        hull.RemoveAt(hull.Count - 1);
        return hull;
    }

    /// <summary>Area of a simple polygon (shoelace); 0 for fewer than 3 vertices.</summary>
    /// <param name="polygon">The vertices in order.</param>
    /// <returns>The area, never negative.</returns>
    internal static double PolygonArea(IReadOnlyList<(double X, double Y)> polygon)
    {
        if (polygon.Count < 3) return 0;
        double sum = 0;
        for (var i = 0; i < polygon.Count; i++)
        {
            var a = polygon[i];
            var b = polygon[(i + 1) % polygon.Count];
            sum += a.X * b.Y - b.X * a.Y;
        }

        return Math.Abs(sum) / 2;
    }

    private static double Cross((double X, double Y) o, (double X, double Y) a, (double X, double Y) b) => (a.X - o.X) * (b.Y - o.Y) - (a.Y - o.Y) * (b.X - o.X);
}
