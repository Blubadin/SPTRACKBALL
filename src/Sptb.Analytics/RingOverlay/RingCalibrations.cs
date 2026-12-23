using Sptb.Analytics.Calibration;
using Sptb.Analytics.Projection;
using Sptb.Domain;

namespace Sptb.Analytics.RingOverlay;

/// <summary>
/// The calibrations of one video that can be used to draw on the pitch (T40a). A calibration is usable exactly when <see cref="TrackPitchProjector"/> would use it, and a frame that two
/// usable calibrations hold gets none, as in the projector.
/// </summary>
public sealed class RingCalibrations
{
    private readonly (FrameSpan Span, ICalibrationMap Map)[] _usable;

    private RingCalibrations((FrameSpan Span, ICalibrationMap Map)[] usable, double length, double width)
    {
        _usable = usable;
        PitchLength = length;
        PitchWidth = width;
    }

    /// <summary>Pitch length in metres; 0 when no calibration can be used.</summary>
    internal double PitchLength { get; }

    /// <summary>Pitch width in metres; 0 when no calibration can be used.</summary>
    internal double PitchWidth { get; }

    /// <summary>Takes the calibrations of a video and the pitch size the match has confirmed, and keeps those that can be used. Never throws for bad data.</summary>
    /// <param name="calibrations">Every stored calibration of the video.</param>
    /// <param name="pitchLengthM">Confirmed pitch length.</param>
    /// <param name="pitchWidthM">Confirmed pitch width.</param>
    /// <param name="imageWidthPx">Picture width in pixels.</param>
    /// <param name="imageHeightPx">Picture height in pixels.</param>
    /// <returns>The usable calibrations.</returns>
    public static RingCalibrations Create(IReadOnlyList<Sptb.Domain.Calibration> calibrations, Known<double> pitchLengthM, Known<double> pitchWidthM, double imageWidthPx, double imageHeightPx)
    {
        ArgumentNullException.ThrowIfNull(calibrations);
        var usable = new List<(FrameSpan, ICalibrationMap)>();
        foreach (var calibration in calibrations)
        {
            // the projector owns the validity rules: ask it, one calibration at a time
            if (TrackPitchProjector.Create([calibration], pitchLengthM, pitchWidthM, imageWidthPx, imageHeightPx).UsableCalibrationCount != 1) continue;
            ICalibrationMap? map = calibration.ModelKind switch
            {
                CalibrationModelKind.Homography => Homography.FromValues(calibration.Homography) is { } matrix ? new HomographyMap(matrix) : null,
                CalibrationModelKind.Cylinder => CylinderModel.FromStored(calibration.Homography, calibration.ModelParams, imageWidthPx),
                _ => null,
            };
            if (map is not null) usable.Add((calibration.ValidSpan, map));
        }

        return usable.Count > 0
            ? new RingCalibrations([.. usable], pitchLengthM.Value, pitchWidthM.Value)
            : new RingCalibrations([], 0, 0);
    }

    /// <summary>The map of the one usable calibration that holds <paramref name="frame"/>; null when there is none, or more than one.</summary>
    /// <param name="frame">The frame.</param>
    /// <returns>The map, or null.</returns>
    public ICalibrationMap? MapAt(long frame)
    {
        ICalibrationMap? found = null;
        foreach (var (span, map) in _usable)
        {
            if (!span.Contains(frame)) continue;
            if (found is not null) return null;
            found = map;
        }

        return found;
    }
}
