using Sptb.Analytics.Calibration;
using Sptb.Domain;

namespace Sptb.Analytics.RingOverlay;

/// <summary>Stub.</summary>
public sealed class RingCalibrations
{
    /// <summary>Stub.</summary>
    public static RingCalibrations Create(IReadOnlyList<Sptb.Domain.Calibration> calibrations, Known<double> pitchLengthM, Known<double> pitchWidthM, double imageWidthPx, double imageHeightPx) => throw new NotImplementedException();

    /// <summary>Stub.</summary>
    public ICalibrationMap? MapAt(long frame) => throw new NotImplementedException();
}
