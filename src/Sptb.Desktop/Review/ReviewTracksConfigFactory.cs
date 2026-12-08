using Sptb.CvHost;
using Sptb.Desktop.MatchSetup;
using Sptb.Domain;
using Sptb.Storage;
using DomainMatch = Sptb.Domain.Match;

namespace Sptb.Desktop.Review;

/// <summary>Snapshot of the project's match and teams needed to build a CV config and import mapping.</summary>
public sealed record ReviewMatchContext(
    DomainMatch? Match,
    Team? HomeTeam,
    Team? AwayTeam)
{
    /// <summary>True when a real user-configured match (not the TagPage placeholder) is present.</summary>
    public bool HasConfiguredMatch => Match is not null && !string.Equals(Match.Title, ReviewTracksConfigFactory.PlaceholderMatchTitle, StringComparison.Ordinal);
}

/// <summary>Built CV configuration and import team mapping for one run.</summary>
public sealed record ReviewCvBuildResult(
    CvConfigOptions ConfigOptions,
    CvTeamMapping TeamMapping,
    string ConfigJson);

/// <summary>
/// Builds typed <see cref="CvConfigOptions"/>, <see cref="CvTeamMapping"/>, and <c>config.json</c> via
/// <see cref="CvConfigBuilder"/> and <see cref="MatchCvMapping"/>. Unset options remain contract defaults.
/// </summary>
public static class ReviewTracksConfigFactory
{
    /// <summary>Placeholder match title created by TagPage when tagging before MatchSetup.</summary>
    internal const string PlaceholderMatchTitle = "__sptb_default_match__";

    /// <summary>Reads the active match and its home/away teams from <paramref name="store"/> (call off the UI thread).</summary>
    public static ReviewMatchContext ReadMatchContext(ProjectStore store)
    {
        ArgumentNullException.ThrowIfNull(store);
        var matches = store.ListMatches();
        var match = matches.FirstOrDefault(m => !string.Equals(m.Title, PlaceholderMatchTitle, StringComparison.Ordinal))
                    ?? (matches.Count > 0 ? matches[0] : null);
        if (match is null)
        {
            return new ReviewMatchContext(null, null, null);
        }

        var home = store.GetTeam(match.HomeTeamId);
        var away = store.GetTeam(match.AwayTeamId);
        return new ReviewMatchContext(match, home, away);
    }

    /// <summary>
    /// Builds <see cref="CvConfigOptions"/>, <see cref="CvTeamMapping"/>, and validates/serializes <c>config.json</c>
    /// via <see cref="CvConfigBuilder.Build"/>.
    /// </summary>
    public static ReviewCvBuildResult Build(VerifiedVideo video, ReviewMatchContext context, CvFrameRange? frameRange = null)
    {
        ArgumentNullException.ThrowIfNull(video);
        ArgumentNullException.ThrowIfNull(context);

        CvTeamOptions? teamOptions = null;
        CvCameraOptions? cameraOptions = null;
        var teamA = Known.Unknown<Guid>(UnknownReason.NotTagged);
        var teamB = Known.Unknown<Guid>(UnknownReason.NotTagged);

        if (context.HasConfiguredMatch && context.Match is { } match)
        {
            cameraOptions = MatchCvMapping.ToCvCameraOptions(match);
            if (context.HomeTeam is { } home && context.AwayTeam is { } away)
            {
                teamOptions = MatchCvMapping.ToCvTeamOptions(home, away);
                teamA = Known.Of(home.Id);
                teamB = Known.Of(away.Id);
            }
            else if (context.HomeTeam is not null || context.AwayTeam is not null)
            {
                var kitA = context.HomeTeam is { } h ? MatchCvMapping.ToCvTeamKit(h) : null;
                var kitB = context.AwayTeam is { } a ? MatchCvMapping.ToCvTeamKit(a) : null;
                teamOptions = CvTeamOptions.WithKits(kitA, kitB);
                if (context.HomeTeam is not null) teamA = Known.Of(context.HomeTeam.Id);
                if (context.AwayTeam is not null) teamB = Known.Of(context.AwayTeam.Id);
            }
        }

        var options = new CvConfigOptions
        {
            Team = teamOptions,
            Frames = frameRange,
            Camera = cameraOptions,
        };

        var json = CvConfigBuilder.Build(video, options);
        var mapping = new CvTeamMapping(teamA, teamB);
        return new ReviewCvBuildResult(options, mapping, json);
    }
}
