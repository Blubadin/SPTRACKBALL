using Sptb.Analytics.Calibration;
using Sptb.Domain;

namespace Sptb.Analytics.RingOverlay;

/// <summary>How a ring was made.</summary>
public enum RingShapeKind
{
    /// <summary>A circle of fixed radius on the pitch, projected into the picture through a calibration.</summary>
    PitchCircle = 1,

    /// <summary>An ellipse in the picture sized from the box width (no usable calibration).</summary>
    BoxEllipse = 2,
}

/// <summary>The ring under one person's feet.</summary>
/// <param name="Kind">How it was made.</param>
/// <param name="Foot">The foot point it is drawn around.</param>
/// <param name="Outline">The closed outline in order, the first point not repeated, in pixels of the source picture.</param>
public sealed record RingShape(RingShapeKind Kind, ImagePoint Foot, IReadOnlyList<ImagePoint> Outline);

/// <summary>Sizes of the ring. The defaults are PROPOSED: not tuned on real footage.</summary>
public sealed record RingGeometryOptions
{
    /// <summary>Radius of the pitch circle in metres (PROPOSED).</summary>
    public double RadiusMetres { get; init; } = 0.9;

    /// <summary>Number of points of the outline, at least 8 (PROPOSED).</summary>
    public int OutlinePoints { get; init; } = 48;

    /// <summary>Full width of the box ellipse divided by the box width (PROPOSED).</summary>
    public double BoxWidthFactor { get; init; } = 1.2;

    /// <summary>Height of the box ellipse divided by its width (PROPOSED).</summary>
    public double BoxHeightRatio { get; init; } = 0.35;

    /// <summary>A foot further than this outside the pitch gets the box ellipse: the calibration was never checked there, and rings near the horizon become enormous (PROPOSED).</summary>
    public double MaxOutsidePitchMetres { get; init; } = 10;

    /// <summary>Throws <see cref="ArgumentException"/> when a value cannot be used.</summary>
    public void Validate()
    {
        static void Check(bool ok, string message)
        {
            if (!ok) throw new ArgumentException(message);
        }

        Check(double.IsFinite(RadiusMetres) && RadiusMetres > 0, "RadiusMetres must be positive.");
        Check(OutlinePoints >= 8, "OutlinePoints must be at least 8.");
        Check(double.IsFinite(BoxWidthFactor) && BoxWidthFactor > 0, "BoxWidthFactor must be positive.");
        Check(double.IsFinite(BoxHeightRatio) && BoxHeightRatio > 0, "BoxHeightRatio must be positive.");
        Check(double.IsFinite(MaxOutsidePitchMetres) && MaxOutsidePitchMetres >= 0, "MaxOutsidePitchMetres must not be negative.");
    }
}

/// <summary>Works out the ring of one track point (T40a). Pure geometry: no drawing and no colour.</summary>
public static class RingGeometry
{
    /// <summary>
    /// A circle on the pitch around the foot when a usable calibration holds the frame and the whole circle can be projected; otherwise an ellipse from the box width, never a mix of
    /// the two. <see cref="TrackPoint.Foot"/> is used as it is, never recomputed from the box.
    /// </summary>
    /// <param name="point">The track point.</param>
    /// <param name="calibrations">The usable calibrations of the video.</param>
    /// <param name="options">The sizes; the defaults when null.</param>
    /// <returns>The ring, or null when none can be drawn (the foot is not a number, or the ellipse is needed and the box has no width).</returns>
    public static RingShape? Create(TrackPoint point, RingCalibrations calibrations, RingGeometryOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(point);
        ArgumentNullException.ThrowIfNull(calibrations);
        var opt = options ?? new RingGeometryOptions();
        opt.Validate();
        var foot = point.Foot;
        if (!double.IsFinite(foot.X) || !double.IsFinite(foot.Y)) return null;
        if (calibrations.MapAt(point.Frame) is { } map && PitchCircle(map, foot, calibrations, opt) is { } circle)
        {
            return new RingShape(RingShapeKind.PitchCircle, foot, circle);
        }

        var width = point.BBox.X2 - point.BBox.X1;
        if (!double.IsFinite(width) || !(width > 0)) return null;
        var halfWidth = width * opt.BoxWidthFactor / 2;
        var halfHeight = halfWidth * opt.BoxHeightRatio;
        var ellipse = new ImagePoint[opt.OutlinePoints];
        for (var i = 0; i < ellipse.Length; i++)
        {
            var (sin, cos) = Math.SinCos(2 * Math.PI * i / ellipse.Length);
            ellipse[i] = new ImagePoint(foot.X + halfWidth * cos, foot.Y + halfHeight * sin);
        }

        return new RingShape(RingShapeKind.BoxEllipse, foot, ellipse);
    }

    private static ImagePoint[]? PitchCircle(ICalibrationMap map, ImagePoint foot, RingCalibrations pitch, RingGeometryOptions opt)
    {
        if (map.ImageToPitch(foot.X, foot.Y) is not { } centre || !double.IsFinite(centre.X) || !double.IsFinite(centre.Y)) return null;
        var outsideX = Math.Max(0, Math.Max(-centre.X, centre.X - pitch.PitchLength));
        var outsideY = Math.Max(0, Math.Max(-centre.Y, centre.Y - pitch.PitchWidth));
        if (double.Hypot(outsideX, outsideY) > opt.MaxOutsidePitchMetres) return null;
        var outline = new ImagePoint[opt.OutlinePoints];
        for (var i = 0; i < outline.Length; i++)
        {
            var (sin, cos) = Math.SinCos(2 * Math.PI * i / outline.Length);
            if (map.PitchToImage(centre.X + opt.RadiusMetres * cos, centre.Y + opt.RadiusMetres * sin) is not { } image || !double.IsFinite(image.X) || !double.IsFinite(image.Y)) return null;
            outline[i] = image;
        }

        return outline;
    }
}
