using Sptb.CvHost;
using Sptb.Domain;
using DomainMatch = Sptb.Domain.Match;

namespace Sptb.Desktop.MatchSetup;

/// <summary>Maps domain match/team setup entities to <see cref="CvConfigBuilder"/> options (cv-io-v1 §2 and §10).</summary>
public static class MatchCvMapping
{
    /// <summary>Converts a <see cref="Team"/>'s kit colours to a <see cref="CvTeamKit"/>.</summary>
    public static CvTeamKit ToCvTeamKit(Team team)
    {
        ArgumentNullException.ThrowIfNull(team);
        var primary = new CvRgb(team.KitPrimary.R, team.KitPrimary.G, team.KitPrimary.B);
        CvRgb? goalkeeper = team.GoalkeeperKit.TryGetValue(out var gk) ? new CvRgb(gk.R, gk.G, gk.B) : null;
        return new CvTeamKit(primary, goalkeeper);
    }

    /// <summary>Builds <see cref="CvTeamOptions"/> (<c>team.enabled = true</c>, <c>team.references.a</c> = home, <c>b</c> = away).</summary>
    public static CvTeamOptions ToCvTeamOptions(Team home, Team away)
    {
        ArgumentNullException.ThrowIfNull(home);
        ArgumentNullException.ThrowIfNull(away);
        return CvTeamOptions.WithKits(ToCvTeamKit(home), ToCvTeamKit(away));
    }

    /// <summary>Builds <see cref="CvCameraOptions"/> with pitch dimensions and <c>assumed</c>/<c>confirmed</c> status (domain-v1 §3, cv-io-v1 §10).</summary>
    public static CvCameraOptions ToCvCameraOptions(DomainMatch match)
    {
        ArgumentNullException.ThrowIfNull(match);
        var hasLength = match.PitchLength.TryGetValue(out var length);
        var hasWidth = match.PitchWidth.TryGetValue(out var width);
        var confirmed = hasLength && hasWidth;
        return new CvCameraOptions
        {
            PitchLengthM = confirmed ? length : null,
            PitchWidthM = confirmed ? width : null,
            PitchStatus = confirmed ? CvPitchStatus.Confirmed : CvPitchStatus.Assumed,
        };
    }
}
