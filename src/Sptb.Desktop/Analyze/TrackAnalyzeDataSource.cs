using Sptb.Analytics.Tracking;
using Sptb.Desktop.MatchSetup;
using Sptb.Storage;

namespace Sptb.Desktop.Analyze;

/// <summary>What one reading of the project gives the track statistics page: the input of <see cref="TrackStatsCalculator"/> and the settings that go with it.</summary>
/// <param name="Input">The statistics input (no filter set).</param>
/// <param name="Settings">The settings kept in the project.</param>
public sealed record TrackAnalyzeLoaded(TrackStatsInput Input, TrackAnalyzeSettingsValues Settings);

/// <summary>
/// Reads everything the track statistics need from the project (T21b): the active match (only through <see cref="ActiveMatchResolver"/>), its teams, players, halves, attacking directions, the videos, the tracks that
/// are not deleted with all their points, and the settings. The reading itself is <see cref="ProjectStore.ReadTrackStatsSource"/>, which the export uses too, so the screen and the export start from the same data.
/// Reads only; call it off the UI thread (a full match is about 1.8 million points).
/// </summary>
public static class TrackAnalyzeDataSource
{
    /// <summary>Reads the input for the active match of <paramref name="store"/>.</summary>
    /// <param name="store">The open project.</param>
    /// <returns>The input and settings, or null when the project has no match at all.</returns>
    public static TrackAnalyzeLoaded? Load(ProjectStore store)
    {
        ArgumentNullException.ThrowIfNull(store);
        if (ActiveMatchResolver.Resolve(store) is not { } match)
        {
            return null;
        }

        return new TrackAnalyzeLoaded(ToInput(store.ReadTrackStatsSource(match.Id)), TrackAnalyzeSettings.Load(store));
    }

    /// <summary>Turns what Storage read into the input of the statistics library (no filter).</summary>
    /// <param name="source">What Storage read.</param>
    /// <returns>The input.</returns>
    public static TrackStatsInput ToInput(TrackStatsSource source)
    {
        ArgumentNullException.ThrowIfNull(source);
        return new TrackStatsInput
        {
            Match = source.Match,
            Teams = source.Teams,
            Players = source.Players,
            Periods = source.Periods,
            AttackingDirections = source.AttackingDirections,
            Videos = source.Videos,
            Tracks = [.. source.Tracks.Select(t => new TrackWithPoints(t.Track, t.Points))],
        };
    }
}
