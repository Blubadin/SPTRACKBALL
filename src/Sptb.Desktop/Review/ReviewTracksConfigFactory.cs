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
    Team? AwayTeam,
    IReadOnlyDictionary<VideoId, IReadOnlyList<ImagePoint>>? PitchMasks = null)
{
    /// <summary>True when a real user-configured match (not the TagPage placeholder) is present.</summary>
    public bool HasConfiguredMatch => Match is not null && !ActiveMatchResolver.IsPlaceholder(Match);
}

/// <summary>Built CV configuration and import team mapping for one run.</summary>
public sealed record ReviewCvBuildResult(
    CvConfigOptions ConfigOptions,
    CvTeamMapping TeamMapping,
    string ConfigJson)
{
    /// <summary>True when the config carries the kit colours of both teams as <c>team.references</c> (F-33: only when the user picked both main colours).</summary>
    public bool SendsTeamReferences => ConfigOptions.Team?.References is not null;
}

/// <summary>
/// Builds typed <see cref="CvConfigOptions"/>, <see cref="CvTeamMapping"/>, and <c>config.json</c> via
/// <see cref="CvConfigBuilder"/> and <see cref="MatchCvMapping"/>. Unset options remain contract defaults.
/// </summary>
public static class ReviewTracksConfigFactory
{
    /// <summary>Reads the active match, its home/away teams, and any saved pitch masks from <paramref name="store"/> (call off the UI thread).</summary>
    public static ReviewMatchContext ReadMatchContext(ProjectStore store)
    {
        ArgumentNullException.ThrowIfNull(store);
        var pitchMasks = store.ListPitchMasks().ToDictionary(m => m.VideoId, m => m.Vertices);
        var match = ActiveMatchResolver.Resolve(store);
        if (match is null)
        {
            return new ReviewMatchContext(null, null, null, pitchMasks);
        }

        var home = store.GetTeam(match.HomeTeamId);
        var away = store.GetTeam(match.AwayTeamId);
        return new ReviewMatchContext(match, home, away, pitchMasks);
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
            if (context.HomeTeam is { } home && context.AwayTeam is { } away && MatchCvMapping.HasTeamReferences(home, away))
            {
                // Both main colours were picked: the CV gets them as references, and a/b are remembered as home/away.
                teamOptions = MatchCvMapping.ToCvTeamOptions(home, away);
                teamA = Known.Of(home.Id);
                teamB = Known.Of(away.Id);
            }
            else
            {
                // F-33: a colour nobody picked is not sent. The CV groups the teams by shirt colour itself (references null), so its clusters a/b are not tied to the home/away teams (mapping stays UNKNOWN).
                teamOptions = new CvTeamOptions { Enabled = true };
            }
        }

        IReadOnlyList<CvPoint>? pitchPolygon = null;
        if (context.PitchMasks is not null
            && context.PitchMasks.TryGetValue(video.Id, out var maskVertices)
            && maskVertices.Count >= 3)
        {
            pitchPolygon = maskVertices.Select(p => new CvPoint(p.X, p.Y)).ToList();
        }

        var options = new CvConfigOptions
        {
            PitchPolygon = pitchPolygon,
            Team = teamOptions,
            Frames = frameRange,
            Camera = cameraOptions,
        };

        var json = CvConfigBuilder.Build(video, options);
        var mapping = new CvTeamMapping(teamA, teamB);
        return new ReviewCvBuildResult(options, mapping, json);
    }
}
