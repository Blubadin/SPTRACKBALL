using Sptb.Domain;

namespace Sptb.Desktop.Pages;

/// <summary>
/// Pure C# coordinate mapper between canonical pitch coordinates in metres (<see cref="PitchPoint"/>, G1 at X=0 -> G2 at X=PitchLengthM,
/// T1 at Y=0 -> T2 at Y=PitchWidthM per domain-v1 §3) and a uniformly scaled, centred control rectangle.
/// </summary>
/// <param name="PitchLengthM">Pitch length in metres (must be positive).</param>
/// <param name="PitchWidthM">Pitch width in metres (must be positive).</param>
/// <param name="ControlWidth">Available control width in DIPs.</param>
/// <param name="ControlHeight">Available control height in DIPs.</param>
public readonly record struct PitchCoordinateMapper(double PitchLengthM, double PitchWidthM, double ControlWidth, double ControlHeight)
{
    /// <summary>Default assumed pitch length in metres when Match.PitchLength is UNKNOWN.</summary>
    public const double DefaultPitchLengthM = 105.0;

    /// <summary>Default assumed pitch width in metres when Match.PitchWidth is UNKNOWN.</summary>
    public const double DefaultPitchWidthM = 68.0;

    /// <summary>Gets whether all dimensions are finite positive numbers.</summary>
    public bool IsValid =>
        double.IsFinite(PitchLengthM) && PitchLengthM > 0
        && double.IsFinite(PitchWidthM) && PitchWidthM > 0
        && double.IsFinite(ControlWidth) && ControlWidth > 0
        && double.IsFinite(ControlHeight) && ControlHeight > 0;

    /// <summary>Gets the uniform metres-to-DIP scale factor (0 when invalid).</summary>
    public double Scale => IsValid ? Math.Min(ControlWidth / PitchLengthM, ControlHeight / PitchWidthM) : 0.0;

    /// <summary>Gets the horizontal letterbox offset in DIPs.</summary>
    public double OffsetX => Scale > 0 ? (ControlWidth - (PitchLengthM * Scale)) / 2.0 : 0.0;

    /// <summary>Gets the vertical letterbox offset in DIPs.</summary>
    public double OffsetY => Scale > 0 ? (ControlHeight - (PitchWidthM * Scale)) / 2.0 : 0.0;

    /// <summary>Gets the pitch rectangle (X, Y, Width, Height) inside the control.</summary>
    public (double X, double Y, double Width, double Height) PitchRect =>
        (OffsetX, OffsetY, PitchLengthM * Scale, PitchWidthM * Scale);

    /// <summary>Maps a canonical <see cref="PitchPoint"/> (metres) to control coordinates (DIPs).</summary>
    public (double X, double Y) PitchToControl(PitchPoint point) =>
        (OffsetX + (point.X * Scale), OffsetY + (point.Y * Scale));

    /// <summary>Maps control coordinates (DIPs) back to a canonical <see cref="PitchPoint"/> (metres), or null when invalid.</summary>
    public PitchPoint? ControlToPitch(double controlX, double controlY)
    {
        var scale = Scale;
        if (scale <= 0 || !double.IsFinite(controlX) || !double.IsFinite(controlY))
        {
            return null;
        }

        return new PitchPoint((controlX - OffsetX) / scale, (controlY - OffsetY) / scale);
    }
}
