using Sptb.Domain;

namespace Sptb.Analytics.Tagging;

/// <summary>
/// The output of <see cref="TagStatsCalculator.Compute"/>. All counts are kept per (half, team, player) cell; every cell has its own events, so any
/// regrouping adds up to <see cref="Diagnostics"/>.EventsCounted. The same input gives the same output whatever the order of its events.
/// </summary>
public sealed class TagStatsResult
{
    internal const int UnknownPeriod = -1;

    private readonly Dictionary<(int Period, Guid? Team, Guid? Player), StatsAccumulator> _cells;
    private readonly IReadOnlyList<int> _periodIndexes;
    private readonly IReadOnlyList<Team> _teamOrder;
    private readonly IReadOnlyDictionary<Guid, Team> _teams;
    private readonly IReadOnlyDictionary<Guid, Player> _players;

    internal TagStatsResult(
        Dictionary<(int Period, Guid? Team, Guid? Player), StatsAccumulator> cells,
        IReadOnlyList<int> periodIndexes,
        IReadOnlyList<Team> teamOrder,
        IReadOnlyDictionary<Guid, Team> teams,
        IReadOnlyDictionary<Guid, Player> players,
        IReadOnlyList<EventRow> rows,
        IReadOnlyList<ShotMapEntry> shots,
        IReadOnlyList<PassMapEntry> passes,
        PassNetwork passNetwork,
        TagStatsDiagnostics diagnostics)
    {
        _cells = cells;
        _periodIndexes = periodIndexes;
        _teamOrder = teamOrder;
        _teams = teams;
        _players = players;
        Rows = rows;
        Shots = shots;
        Passes = passes;
        PassNetwork = passNetwork;
        Diagnostics = diagnostics;
    }

    /// <summary>The event table, ordered by video, frame, end frame and event id.</summary>
    public IReadOnlyList<EventRow> Rows { get; }

    /// <summary>The shots, in the same order as <see cref="Rows"/>.</summary>
    public IReadOnlyList<ShotMapEntry> Shots { get; }

    /// <summary>The passes, in the same order as <see cref="Rows"/>.</summary>
    public IReadOnlyList<PassMapEntry> Passes { get; }

    /// <summary>The pass network (edges UNKNOWN until receivers are tagged).</summary>
    public PassNetwork PassNetwork { get; }

    /// <summary>What the calculator noticed.</summary>
    public TagStatsDiagnostics Diagnostics { get; }

    /// <summary>The counts of the events that pass the filter.</summary>
    /// <param name="filter">Half, team and player selectors.</param>
    /// <returns>The merged counts.</returns>
    public StatsBlock Summarize(TagStatsFilter filter)
    {
        ArgumentNullException.ThrowIfNull(filter);
        var sum = new StatsAccumulator();
        foreach (var (key, acc) in _cells)
        {
            if (filter.Period.Matches(key.Period == UnknownPeriod ? null : key.Period) && filter.Team.Matches(key.Team) && filter.Player.Matches(key.Player)) sum.Add(acc);
        }

        return sum.Build();
    }

    /// <summary>Counts per half in a fixed order: the halves of the match by index, then the unknown-half group.</summary>
    /// <returns>One group per half plus the unknown-half group (always present).</returns>
    public IReadOnlyList<PeriodStatsGroup> ByPeriod()
    {
        var list = _periodIndexes.Select(i => new PeriodStatsGroup(Known.Of(i), Summarize(new TagStatsFilter(Selector.Is(i), default, default)))).ToList();
        list.Add(new PeriodStatsGroup(Known.Unknown<int>(UnknownReason.NotTagged), Summarize(new TagStatsFilter(Selector.UnknownOnly<int>(), default, default))));
        return list;
    }

    /// <summary>Counts per team and per player for the chosen half(s). Order: the home and away team, other teams by id, then the unknown-team group (always present).</summary>
    /// <param name="period">Which half to count (<c>default</c> = all).</param>
    /// <returns>The team groups; their counts add up to <c>Summarize</c> of the same half.</returns>
    public IReadOnlyList<TeamStatsGroup> ByTeam(Selector<int> period)
    {
        var teamIds = _teamOrder.Select(t => (Guid?)t.Id).ToList();
        foreach (var id in _cells.Keys.Select(k => k.Team).Where(t => t is not null && !_teams.ContainsKey(t.Value)).Distinct().OrderBy(t => t))
        {
            teamIds.Add(id);
        }

        teamIds.Add(null);
        var groups = new List<TeamStatsGroup>();
        foreach (var teamId in teamIds)
        {
            var name = teamId is null ? Known.Unknown<string>(UnknownReason.NotTagged)
                : _teams.TryGetValue(teamId.Value, out var t) ? Known.Of(t.Name) : Known.Unknown<string>(UnknownReason.MissingData);
            groups.Add(new TeamStatsGroup(
                teamId is null ? Known.Unknown<Guid>(UnknownReason.NotTagged) : Known.Of(teamId.Value),
                name,
                Summarize(new TagStatsFilter(period, teamId is null ? Selector.UnknownOnly<Guid>() : Selector.Is(teamId.Value), default)),
                PlayersOf(teamId, period)));
        }

        return groups;
    }

    private List<PlayerStatsGroup> PlayersOf(Guid? teamId, Selector<int> period)
    {
        var ids = new SortedSet<Guid>();
        foreach (var p in _players.Values.Where(p => teamId is not null && p.TeamId == teamId.Value)) ids.Add(p.Id);
        foreach (var key in _cells.Keys.Where(k => k.Team == teamId && k.Player is not null)) ids.Add(key.Player!.Value);

        var ordered = ids
            .Select(id => (Id: id, Player: _players.GetValueOrDefault(id)))
            .OrderBy(x => x.Player is null ? 1 : 0)
            .ThenBy(x => x.Player?.DisplayName, StringComparer.Ordinal)
            .ThenBy(x => x.Id);
        var list = new List<PlayerStatsGroup>();
        var teamSel = teamId is null ? Selector.UnknownOnly<Guid>() : Selector.Is(teamId.Value);
        foreach (var (id, player) in ordered)
        {
            list.Add(new PlayerStatsGroup(
                Known.Of(id),
                player is null ? Known.Unknown<string>(UnknownReason.MissingData) : Known.Of(player.DisplayName),
                Summarize(new TagStatsFilter(period, teamSel, Selector.Is(id)))));
        }

        list.Add(new PlayerStatsGroup(
            Known.Unknown<Guid>(UnknownReason.NotTagged),
            Known.Unknown<string>(UnknownReason.NotTagged),
            Summarize(new TagStatsFilter(period, teamSel, Selector.UnknownOnly<Guid>()))));
        return list;
    }
}
