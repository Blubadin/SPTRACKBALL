using Sptb.Analytics.Tracking;
using Sptb.Desktop.MatchSetup;
using Sptb.Storage;

namespace Sptb.Desktop.Analyze;

/// <summary>What one reading of the project gives the track statistics page: the input of <see cref="TrackStatsCalculator"/> and the settings that go with it.</summary>
/// <param name="Input">The statistics input (no filter set).</param>
/// <param name="Settings">The settings kept in the project.</param>
/// <param name="Token">What <see cref="TrackAnalyzeDataSource.ReadToken"/> gives while the data is unchanged (the match and the change token of the transaction that read it); null: not known, so the data is always read again.</param>
public sealed record TrackAnalyzeLoaded(TrackStatsInput Input, TrackAnalyzeSettingsValues Settings, string? Token = null);

/// <summary>
/// Reads everything the track statistics need from the project (T21b): the active match (only through <see cref="ActiveMatchResolver"/>), its teams, players, halves, attacking directions, the videos, the tracks that
/// are not deleted with all their points, and the settings. The reading itself is <see cref="ProjectStore.ReadTrackStatsSource"/>, which the export uses too, so the screen and the export start from the same data.
/// Reads only; call it off the UI thread (a full match is about 1.8 million points).
/// </summary>
public static class TrackAnalyzeDataSource
{
    /// <summary>Reads the input for the active match of <paramref name="store"/>. The points are read by several connections at once, see <see cref="ProjectStore.ReadTrackStatsSource"/> for what that guarantees.</summary>
    /// <param name="store">The open project.</param>
    /// <param name="cancellationToken">Stops the read (it ends with an <see cref="OperationCanceledException"/>).</param>
    /// <returns>The input and settings, or null when the project has no match at all.</returns>
    public static TrackAnalyzeLoaded? Load(ProjectStore store, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(store);
        if (ActiveMatchResolver.Resolve(store) is not { } match)
        {
            return null;
        }

        var source = store.ReadTrackStatsSource(match.Id, singleTransaction: false, cancellationToken);
        return new TrackAnalyzeLoaded(ToInput(source), TrackAnalyzeSettings.Load(store), TokenOf(match.Id, source.ChangeToken));
    }

    /// <summary>
    /// A cheap token (no points are read) that is the same as <see cref="TrackAnalyzeLoaded.Token"/> while the data that was read is still current: the active match and the project's change token. Used when the tab is
    /// shown again, to skip the read when nothing changed.
    /// </summary>
    /// <param name="store">The open project.</param>
    /// <returns>The token, or null when the project has no match.</returns>
    public static string? ReadToken(ProjectStore store)
    {
        ArgumentNullException.ThrowIfNull(store);
        return ActiveMatchResolver.Resolve(store) is { } match ? TokenOf(match.Id, store.ReadTrackStatsChangeToken()) : null;
    }

    private static string? TokenOf(Guid matchId, string? changeToken) => changeToken is null ? null : matchId.ToString("N") + "|" + changeToken;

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
