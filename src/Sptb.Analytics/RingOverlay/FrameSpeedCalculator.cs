using Sptb.Analytics.Tracking;
using Sptb.Domain;

namespace Sptb.Analytics.RingOverlay;

/// <summary>Stub.</summary>
public sealed class FrameSpeeds
{
    /// <summary>Stub.</summary>
    public Known<double> KmhAt(Guid trackId, long frame) => throw new NotImplementedException();
}

/// <summary>Stub.</summary>
public static class FrameSpeedCalculator
{
    /// <summary>Stub.</summary>
    public static FrameSpeeds Compute(TrackStatsInput input, TrackStatsOptions? options = null) => throw new NotImplementedException();
}
