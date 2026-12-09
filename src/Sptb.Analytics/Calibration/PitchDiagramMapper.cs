using Sptb.Domain;

namespace Sptb.Analytics.Calibration;

/// <summary>
/// Maps pitch metres to a flat side-on drawing of the pitch and back, drawn as the camera sees it from above: when G1 is on the left of the picture T1 is the top side; when G1 is on the right the pitch is
/// turned by 180 degrees (G1 right, T1 at the bottom). The drawing keeps the proportions and is centred. Pitch coordinates never change with the side: only the drawing does.
/// </summary>
/// <param name="LengthM">Pitch length in metres.</param>
/// <param name="WidthM">Pitch width in metres.</param>
/// <param name="G1Side">Which side of the picture holds G1.</param>
/// <param name="DiagramWidth">Width of the drawing area.</param>
/// <param name="DiagramHeight">Height of the drawing area.</param>
/// <param name="Margin">Empty margin round the pitch.</param>
public readonly record struct PitchDiagramMapper(double LengthM, double WidthM, ImageSide G1Side, double DiagramWidth, double DiagramHeight, double Margin)
{
    /// <summary>Gets the drawing scale (area units per metre); 0 when nothing can be drawn.</summary>
    public double Scale
    {
        get
        {
            if (!(LengthM > 0) || !(WidthM > 0) || !double.IsFinite(LengthM) || !double.IsFinite(WidthM))
            {
                return 0;
            }

            var s = Math.Min((DiagramWidth - (2 * Margin)) / LengthM, (DiagramHeight - (2 * Margin)) / WidthM);
            return double.IsFinite(s) && s > 0 ? s : 0;
        }
    }

    /// <summary>Gets a value indicating whether the area is big enough to draw in.</summary>
    public bool IsUsable => Scale > 0;

    private double OffsetX => (DiagramWidth - (LengthM * Scale)) / 2;

    private double OffsetY => (DiagramHeight - (WidthM * Scale)) / 2;

    /// <summary>Maps a pitch point to the drawing; (0, 0) when the drawing is not usable.</summary>
    public (double X, double Y) ToDiagram(PitchPoint point)
    {
        var s = Scale;
        if (s <= 0)
        {
            return (0, 0);
        }

        return G1Side == ImageSide.Right
            ? (OffsetX + ((LengthM - point.X) * s), OffsetY + ((WidthM - point.Y) * s))
            : (OffsetX + (point.X * s), OffsetY + (point.Y * s));
    }

    /// <summary>Maps a place in the drawing back to pitch metres; (0, 0) when the drawing is not usable.</summary>
    public PitchPoint ToPitch(double x, double y)
    {
        var s = Scale;
        if (s <= 0)
        {
            return new PitchPoint(0, 0);
        }

        var u = (x - OffsetX) / s;
        var v = (y - OffsetY) / s;
        return G1Side == ImageSide.Right ? new PitchPoint(LengthM - u, WidthM - v) : new PitchPoint(u, v);
    }
}
