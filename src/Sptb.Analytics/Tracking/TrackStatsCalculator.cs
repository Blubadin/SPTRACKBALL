using Sptb.Domain;

namespace Sptb.Analytics.Tracking;

/// <summary>
/// Turns tracks with pitch positions into statistics a researcher can trust (T21a): heatmaps, mean positions, team shape, distance and speed zones. Pure: no I/O, no
/// clock, no random, the input is never changed, and the same input and options give the same result whatever the order of the lists or the number of threads.
/// A value that could not be measured is UNKNOWN with its reason; nothing is zero-filled, interpolated across a gap, or guessed.
/// </summary>
/// <remarks>
/// Pipeline per person and video: take the points with a pitch position; drop frames that have two points; drop spikes (far from the per-axis median of the
/// neighbours); cut the track at long gaps and at jumps; drop segments that are too short; smooth with a local least-squares polynomial (Savitzky-Golay); then
/// take distances, speeds, zones, sprints, heatmap and mean position from the smoothed positions. Short gaps are bridged for distance only (no position is invented for them).
/// </remarks>
public static class TrackStatsCalculator
{
    /// <summary>Computes everything for the filter in the input.</summary>
    /// <param name="input">The data.</param>
    /// <param name="options">The parameters; <see cref="TrackStatsOptions.Default"/> when null.</param>
    /// <returns>The result.</returns>
    public static TrackStatsResult Compute(TrackStatsInput input, TrackStatsOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(input);
        var opt = options ?? TrackStatsOptions.Default;
        opt.Validate();
        var c = new StatsContext(input, opt);

        var diag = BuildSubjects(c, out var subjects, out var unusable, out var counters);
        var work = subjects;
        if (opt.MaxDegreeOfParallelism > 1 && work.Count > 1)
        {
            Parallel.For(0, work.Count, new ParallelOptions { MaxDegreeOfParallelism = opt.MaxDegreeOfParallelism }, i => SeriesProcessor.ProcessSubject(c, work[i]));
        }
        else
        {
            foreach (var s in work) SeriesProcessor.ProcessSubject(c, s);
        }

        var reported = work.Where(s => s.Reported).ToList();
        var subjectStats = reported.Select(s => BuildSubject(c, s)).ToList();
        var teams = BuildTeams(c, reported);
        var shapes = BuildShapes(c, work);

        return new TrackStatsResult
        {
            Options = opt,
            PitchLength = c.Length,
            PitchWidth = c.Width,
            Subjects = subjectStats,
            Teams = teams,
            TeamShapes = shapes,
            Diagnostics = diag with
            {
                PointsOfOtherTrack = work.Sum(s => s.PointsOfOtherTrack),
                StepsCrossingPeriods = work.Sum(s => s.StepsCrossingPeriods),
                PeriodsIgnored = c.PeriodsIgnored,
                PlayerNotInRoster = counters.NotInRoster,
                PlayerTeamMismatch = counters.Mismatch,
                UnusableVideos = unusable,
            },
        };
    }

    private sealed class Counters
    {
        internal int NotInRoster { get; set; }

        internal int Mismatch { get; set; }
    }

    private static GroupAccumulator NewGroup(StatsContext c, Known<Guid> team, int periodKey) => new(c.Options.SpeedZones.Count, c.DirectionOf(team, periodKey));

    private static TrackStatsDiagnostics BuildSubjects(StatsContext c, out List<SubjectWork> subjects, out List<UnusableVideo> unusable, out Counters counters)
    {
        counters = new Counters();
        var given = 0;
        var deleted = 0;
        var roleOut = 0;
        var videoOut = 0;
        var used = 0;
        var bad = new SortedDictionary<string, UnusableVideo>(StringComparer.Ordinal);
        var groups = new Dictionary<(bool IsPlayer, Guid Id), List<TrackWithPoints>>();
        foreach (var tw in c.Input.Tracks)
        {
            given++;
            var t = tw.Track;
            if (t.IsDeleted)
            {
                deleted++;
                continue;
            }

            var roleOk = t.Role.TryGetValue(out var role) ? c.AllowedRoles.Contains(role) : c.Filter.IncludeUnknownRole;
            if (!roleOk)
            {
                roleOut++;
                continue;
            }

            if (!c.Clocks.ContainsKey(t.VideoId))
            {
                videoOut++;
                bad[t.VideoId.Hex] = new UnusableVideo(t.VideoId, c.Problems.TryGetValue(t.VideoId, out var why) ? why : UnknownReason.MissingData);
                continue;
            }

            used++;
            var key = t.PlayerId.TryGetValue(out var pid) ? (true, pid) : (false, t.Id);
            if (!groups.TryGetValue(key, out var list)) groups[key] = list = [];
            list.Add(tw);
            if (pid != Guid.Empty && t.PlayerId.IsKnown)
            {
                if (!c.Players.TryGetValue(pid, out var pl)) counters.NotInRoster++;
                else if (t.TeamId.TryGetValue(out var tteam) && tteam != pl.TeamId) counters.Mismatch++;
            }
        }

        var teamOrder = c.TeamOrder;
        int Rank(Known<Guid> team) => !team.TryGetValue(out var id) ? teamOrder.Count + 1 : (IndexOf(teamOrder, id) is var i and >= 0 ? i : teamOrder.Count);
        var built = new List<(SubjectWork Work, int Rank, Guid TeamGuid, int Kind, Guid Id)>();
        foreach (var ((isPlayer, id), list) in groups)
        {
            list.Sort((a, b) => a.Track.Id.CompareTo(b.Track.Id));
            var team = SubjectTeam(c, isPlayer ? id : null, list);
            var role = SubjectRole(list);
            Guid? playerId = isPlayer ? id : null;
            var teamPasses = c.Filter.Team.Matches(team.TryGetValue(out var tid) ? tid : null);
            if (!teamPasses) continue;
            var reported = c.Filter.Player.Matches(playerId);
            var needsShape = team.IsKnown;
            if (!reported && !needsShape) continue;
            var rank = Rank(team);
            var work = new SubjectWork(playerId, list, team, role, (tm, pk) => NewGroup(c, tm, pk)) { SortRank = rank, Reported = reported, NeedsShape = needsShape };
            built.Add((work, rank, team.TryGetValue(out var tg) ? tg : Guid.Empty, isPlayer ? 0 : 1, id));
        }

        built.Sort((a, b) =>
        {
            var r = a.Rank.CompareTo(b.Rank);
            if (r != 0) return r;
            r = a.TeamGuid.CompareTo(b.TeamGuid);
            if (r != 0) return r;
            r = a.Kind.CompareTo(b.Kind);
            return r != 0 ? r : a.Id.CompareTo(b.Id);
        });
        subjects = [.. built.Select(b => b.Work)];
        unusable = [.. bad.Values];
        return new TrackStatsDiagnostics
        {
            TracksGiven = given,
            TracksDeleted = deleted,
            TracksExcludedRole = roleOut,
            TracksOnUnusableVideo = videoOut,
            TracksUsed = used,
            UnusableVideos = unusable,
        };
    }

    /// <summary>A confirmed player takes the roster team; otherwise the tracks must agree.</summary>
    private static Known<Guid> SubjectTeam(StatsContext c, Guid? playerId, List<TrackWithPoints> tracks)
    {
        if (playerId is { } pid && c.Players.TryGetValue(pid, out var player)) return Known.Of(player.TeamId);
        var teams = tracks.Select(t => t.Track.TeamId).Where(t => t.IsKnown).Select(t => t.Value).Distinct().ToList();
        if (teams.Count == 1) return Known.Of(teams[0]);
        if (teams.Count > 1) return Known.Unknown<Guid>(UnknownReason.Ambiguous);
        return Known.Unknown<Guid>(tracks[0].Track.TeamId.Reason ?? UnknownReason.NotTagged);
    }

    private static Known<TrackRole> SubjectRole(List<TrackWithPoints> tracks)
    {
        var roles = tracks.Select(t => t.Track.Role).Where(r => r.IsKnown).Select(r => r.Value).Distinct().ToList();
        if (roles.Count == 1) return Known.Of(roles[0]);
        if (roles.Count > 1) return Known.Unknown<TrackRole>(UnknownReason.Ambiguous);
        return Known.Unknown<TrackRole>(tracks[0].Track.Role.Reason ?? UnknownReason.NotTagged);
    }

    private static int IndexOf(IReadOnlyList<Guid> list, Guid id)
    {
        for (var i = 0; i < list.Count; i++)
        {
            if (list[i] == id) return i;
        }

        return -1;
    }

    private static List<Guid> OrderTeams(StatsContext c, IEnumerable<SubjectWork> subjects)
    {
        var order = new List<Guid>(c.TeamOrder);
        foreach (var id in subjects.Where(s => s.Team.IsKnown).Select(s => s.Team.Value).Distinct().Where(id => !order.Contains(id)).Order()) order.Add(id);
        return order;
    }

    private static readonly Known<long> UnknownWindow = Known.Unknown<long>(UnknownReason.NotApplicable);

    private static List<int> KeysOf(StatsContext c, IEnumerable<IReadOnlyDictionary<int, GroupAccumulator>> groupSets)
    {
        var keys = new List<int>(c.GroupKeys);
        if (groupSets.Any(g => g.ContainsKey(StatsContext.UnknownPeriodKey))) keys.Add(StatsContext.UnknownPeriodKey);
        return keys;
    }

    private static (IReadOnlyList<GroupStats> Periods, GroupStats Total) BuildGroups(StatsContext c, List<int> keys, Func<int, GroupAccumulator?> get, bool isTeam)
    {
        var periods = new List<GroupStats>(keys.Count);
        var total = new GroupAccumulator(c.Options.SpeedZones.Count, Known.Unknown<PlayDirection>(UnknownReason.NotApplicable));
        long knownObserved = 0;
        long windowSum = 0;
        var anyWindow = false;
        foreach (var key in keys)
        {
            var acc = get(key) ?? new GroupAccumulator(c.Options.SpeedZones.Count, Known.Unknown<PlayDirection>(UnknownReason.NotTagged));
            total.Add(acc);
            if (key == StatsContext.UnknownPeriodKey)
            {
                periods.Add(GroupBuilder.Build(c, acc, Known.Unknown<int>(UnknownReason.NotTagged), false, UnknownWindow, 0));
                continue;
            }

            var window = c.WindowFramesOf(key);
            windowSum += window;
            anyWindow = true;
            knownObserved += acc.Observed;
            periods.Add(GroupBuilder.Build(c, acc, Known.Of(key), false, isTeam ? UnknownWindow : Known.Of(window), acc.Observed));
        }

        Known<long> totalWindow = isTeam ? UnknownWindow : (anyWindow ? Known.Of(windowSum) : Known.Unknown<long>(UnknownReason.MissingData));
        var totalStats = GroupBuilder.Build(c, total, Known.Unknown<int>(UnknownReason.NotApplicable), true, totalWindow, knownObserved);
        return (periods, totalStats);
    }

    private static SubjectStats BuildSubject(StatsContext c, SubjectWork s)
    {
        var keys = KeysOf(c, [s.Groups]);
        var (periods, total) = BuildGroups(c, keys, k => s.Groups.TryGetValue(k, out var g) ? g : null, false);
        return new SubjectStats
        {
            PlayerId = s.PlayerId,
            TrackIds = [.. s.Tracks.Select(t => t.Track.Id)],
            Team = s.Team,
            Role = s.Role,
            Periods = periods,
            Total = total,
        };
    }

    private static List<TeamStats> BuildTeams(StatsContext c, List<SubjectWork> reported)
    {
        var order = OrderTeams(c, reported);

        var keys = KeysOf(c, reported.Select(s => s.Groups));
        var result = new List<TeamStats>();
        TeamStats Make(Known<Guid> teamId, List<SubjectWork> members)
        {
            var (periods, total) = BuildGroups(c, keys, k =>
            {
                GroupAccumulator? sum = null;
                foreach (var m in members)
                {
                    if (!m.Groups.TryGetValue(k, out var g)) continue;
                    sum ??= new GroupAccumulator(c.Options.SpeedZones.Count, Known.Unknown<PlayDirection>(UnknownReason.NotApplicable));
                    sum.Add(g);
                }

                return sum;
            }, true);
            return new TeamStats { TeamId = teamId, SubjectCount = members.Count, Periods = periods, Total = total };
        }

        foreach (var id in order)
        {
            if (!c.Filter.Team.Matches(id)) continue;
            result.Add(Make(Known.Of(id), [.. reported.Where(s => s.Team.TryGetValue(out var t) && t == id)]));
        }

        var unknownMembers = reported.Where(s => !s.Team.IsKnown).ToList();
        if (unknownMembers.Count > 0 && c.Filter.Team.Matches(null)) result.Add(Make(Known.Unknown<Guid>(UnknownReason.NotTagged), unknownMembers));
        return result;
    }

    private static List<TeamShapeSeries> BuildShapes(StatsContext c, List<SubjectWork> work)
    {
        var order = OrderTeams(c, work);

        var list = new List<TeamShapeSeries>();
        foreach (var id in order)
        {
            var series = TeamShapeCalculator.Compute(c, id, work);
            if (series is not null) list.Add(series);
        }

        return list;
    }
}
