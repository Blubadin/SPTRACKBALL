using Sptb.Analytics.Projection;
using Sptb.Desktop.MatchSetup;
using Sptb.Domain;
using Sptb.Storage;

namespace Sptb.Desktop.Export;

/// <summary>
/// The fingerprint of the calibration inputs of every video as they are now, worked out the same way the pitch projection service does it. The export puts it next to the stored fingerprint in the manifest, so a reader can see
/// whether the pitch positions of the track points are up to date. Call off the UI thread.
/// </summary>
internal static class ProjectionCurrency
{
    /// <summary>Fingerprint per video id (hex) for every video of the project.</summary>
    public static IReadOnlyDictionary<string, string> Fingerprints(ProjectStore store)
    {
        ArgumentNullException.ThrowIfNull(store);
        var match = ActiveMatchResolver.Resolve(store.ListMatches());
        var length = match?.PitchLength ?? Known.Unknown<double>(UnknownReason.NotTagged);
        var width = match?.PitchWidth ?? Known.Unknown<double>(UnknownReason.NotTagged);
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var video in store.ListVideos())
        {
            result[video.Id.Hex] = TrackPitchProjector.Create(store.ListCalibrations(video.Id), length, width, video.Width, video.Height).Fingerprint;
        }

        return result;
    }
}
