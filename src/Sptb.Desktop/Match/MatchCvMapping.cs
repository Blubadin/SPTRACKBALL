using Sptb.CvHost;
using Sptb.Domain;
using DomainMatch = Sptb.Domain.Match;

namespace Sptb.Desktop.MatchSetup;

/// <summary>Maps domain match/team setup entities to <see cref="CvConfigBuilder"/> options (cv-io-v1 §2 and §10).</summary>
public static class MatchCvMapping
{
    /// <summary>
    /// Converts a <see cref="Team"/>'s kit colours to a <see cref="CvTeamKit"/>; null when the main colour is UNKNOWN (the user did not pick one, F-33): a colour nobody picked is never sent to the CV.
    /// </summary>
    public static CvTeamKit? ToCvTeamKit(Team team)
    {
        ArgumentNullException.ThrowIfNull(team);
        if (!team.KitPrimary.TryGetValue(out var kit))
        {
            return null;
        }

        CvRgb? goalkeeper = team.GoalkeeperKit.TryGetValue(out var gk) ? new CvRgb(gk.R, gk.G, gk.B) : null;
        return new CvTeamKit(new CvRgb(kit.R, kit.G, kit.B), goalkeeper);
    }

    /// <summary>True when both teams have a picked main colour, so their colours may be sent as <c>team.references</c>.</summary>
    public static bool HasTeamReferences(Team home, Team away)
    {
        ArgumentNullException.ThrowIfNull(home);
        ArgumentNullException.ThrowIfNull(away);
        return home.KitPrimary.IsKnown && away.KitPrimary.IsKnown;
    }

    /// <summary>
    /// Builds <see cref="CvTeamOptions"/> with <c>team.enabled = true</c>. Only when BOTH teams have a picked main colour, <c>team.references.a</c> = home and <c>b</c> = away; otherwise no references are sent
    /// (cv-io-v1 §2: <c>references = null</c> lets the CV group the shirt colours itself) and not even the colour of the one team that was picked.
    /// </summary>
    public static CvTeamOptions ToCvTeamOptions(Team home, Team away)
    {
        ArgumentNullException.ThrowIfNull(home);
        ArgumentNullException.ThrowIfNull(away);
        return HasTeamReferences(home, away)
            ? CvTeamOptions.WithKits(ToCvTeamKit(home), ToCvTeamKit(away))
            : new CvTeamOptions { Enabled = true };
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
