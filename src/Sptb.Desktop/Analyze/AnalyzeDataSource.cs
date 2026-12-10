using Sptb.Analytics.Tagging;
using Sptb.Desktop.MatchSetup;
using Sptb.Domain;
using Sptb.Storage;

namespace Sptb.Desktop.Analyze;

/// <summary>
/// Reads everything the tag statistics need from the project (T20b): the active match (only through <see cref="ActiveMatchResolver"/>), its teams, players, halves, attacking
/// directions, the videos, the events that are not deleted and the buttons of every template version those events name. The result is the input of <c>TagStatsCalculator</c>.
/// Reads only; call it off the UI thread (every <see cref="ProjectStore"/> call blocks).
/// </summary>
public static class AnalyzeDataSource
{
    /// <summary>Reads the input for the active match of <paramref name="store"/>.</summary>
    /// <param name="store">The open project.</param>
    /// <returns>The input, or null when the project has no match at all.</returns>
    public static TagStatsInput? Load(ProjectStore store)
    {
        ArgumentNullException.ThrowIfNull(store);
        if (ActiveMatchResolver.Resolve(store) is not { } match)
        {
            return null;
        }

        var teams = store.ListTeams();
        var wanted = new[] { match.HomeTeamId, match.AwayTeamId }.Distinct().ToList();
        var matchTeams = teams.Where(t => wanted.Contains(t.Id)).ToList();
        var players = wanted.SelectMany(id => store.ListPlayers(id)).ToList();
        var events = store.ListEvents(match.Id);
        var buttons = new Dictionary<(Guid TemplateId, int TemplateVersion), IReadOnlyList<CodeButton>>();
        foreach (var key in events.Select(e => (e.TemplateId, e.TemplateVersion)).Distinct())
        {
            buttons[key] = store.ListButtons(key.TemplateId, key.TemplateVersion);
        }

        return new TagStatsInput
        {
            Match = match,
            Teams = matchTeams,
            Players = players,
            Periods = store.ListPeriods(match.Id),
            AttackingDirections = store.ListAttackingDirections(match.Id),
            Videos = store.ListVideos(),
            Events = events,
            CodeButtons = buttons,
        };
    }
}
