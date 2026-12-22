using Sptb.Domain;

namespace Sptb.Analytics.RingOverlay;

/// <summary>Stub.</summary>
public enum RingShapeKind
{
    /// <summary>Stub.</summary>
    PitchCircle = 1,

    /// <summary>Stub.</summary>
    BoxEllipse = 2,
}

/// <summary>Stub.</summary>
/// <param name="Kind">Stub.</param>
/// <param name="Foot">Stub.</param>
/// <param name="Outline">Stub.</param>
public sealed record RingShape(RingShapeKind Kind, ImagePoint Foot, IReadOnlyList<ImagePoint> Outline);

/// <summary>Stub.</summary>
public sealed record RingGeometryOptions
{
    /// <summary>Stub.</summary>
    public double RadiusMetres { get; init; }

    /// <summary>Stub.</summary>
    public int OutlinePoints { get; init; }

    /// <summary>Stub.</summary>
    public double BoxWidthFactor { get; init; }

    /// <summary>Stub.</summary>
    public double BoxHeightRatio { get; init; }

    /// <summary>Stub.</summary>
    public double MaxOutsidePitchMetres { get; init; }

    /// <summary>Stub.</summary>
    public void Validate() => throw new NotImplementedException();
}

/// <summary>Stub.</summary>
public static class RingGeometry
{
    /// <summary>Stub.</summary>
    public static RingShape? Create(TrackPoint point, RingCalibrations calibrations, RingGeometryOptions? options = null) => throw new NotImplementedException();
}
