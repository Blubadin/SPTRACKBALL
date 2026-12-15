using System.Globalization;
using Sptb.Analytics.Tagging;
using Sptb.Analytics.Tracking;
using Sptb.Desktop.Resources;
using Sptb.Desktop.Shell;
using Sptb.Domain;

namespace Sptb.Desktop.Analyze;

/// <summary>What a view depends on besides the numbers: how the table is sorted, what the heatmap and the chart show, and the coverage threshold. Changing it builds the view again; it never calculates again.</summary>
/// <param name="Sort">The sorted column.</param>
/// <param name="Descending">True for a reverse order.</param>
/// <param name="HeatmapKey">The key of the heatmap choice (empty: the first).</param>
/// <param name="Metric">The metric of the chart.</param>
/// <param name="CoverageMin">The coverage below which a mean position is faded (0 to 1).</param>
/// <param name="TeamKey">The key of the team filter (the player choices follow it).</param>
public sealed record TrackViewSpec(TrackSortKey Sort, bool Descending, string HeatmapKey, ShapeMetric Metric, double CoverageMin, string TeamKey);

/// <summary>
/// Turns the output of <see cref="TrackStatsCalculator"/> into what the track statistics tab shows (T21b). Pure: no I/O, no clock; it runs on a worker thread. It copies the library's numbers and formats them; nothing
/// is calculated again here except sums of the library's numbers (the coverage bar adds up the people shown) and the sort. UNKNOWN is never turned into a number: a dash and the reason as a tool tip.
/// </summary>
public static class TrackAnalyzeViewBuilder
{
    /// <summary>The text shown where a number does not exist.</summary>
    public const string Dash = AnalyzeViewBuilder.Dash;

    /// <summary>The columns of the physical table, in order (names of <see cref="TrackSortKey"/>).</summary>
    public static IReadOnlyList<string> ColumnKeys { get; } =
    [
        nameof(TrackSortKey.Name), nameof(TrackSortKey.Team), nameof(TrackSortKey.Observed), nameof(TrackSortKey.Coverage), nameof(TrackSortKey.Distance),
        nameof(TrackSortKey.Zone1), nameof(TrackSortKey.Zone2), nameof(TrackSortKey.Zone3), nameof(TrackSortKey.Zone4), nameof(TrackSortKey.Zone5),
        nameof(TrackSortKey.MaxSpeed), nameof(TrackSortKey.Sprints),
    ];

    private static readonly Dictionary<string, string> ZoneNameKeys = new(StringComparer.Ordinal)
    {
        ["walk"] = Strings.TrackAnalyzeZoneWalk,
        ["jog"] = Strings.TrackAnalyzeZoneJog,
        ["run"] = Strings.TrackAnalyzeZoneRun,
        ["high_speed"] = Strings.TrackAnalyzeZoneHighSpeed,
        ["sprint"] = Strings.TrackAnalyzeZoneSprint,
    };

    /// <summary>The text of a reason (one sentence).</summary>
    /// <param name="t">Looks up a resource.</param>
    /// <param name="reason">The reason.</param>
    /// <returns>The text.</returns>
    public static string ReasonText(Func<string, string> t, UnknownReason reason)
    {
        ArgumentNullException.ThrowIfNull(t);
        return t(reason switch
        {
            UnknownReason.NotObserved => Strings.TrackAnalyzeReasonNotObserved,
            UnknownReason.NotTagged => Strings.TrackAnalyzeReasonNotTagged,
            UnknownReason.LowConfidence => Strings.TrackAnalyzeReasonLowConfidence,
            UnknownReason.NoCalibration => Strings.TrackAnalyzeReasonNoCalibration,
            UnknownReason.Ambiguous => Strings.TrackAnalyzeReasonAmbiguous,
            UnknownReason.NotApplicable => Strings.TrackAnalyzeReasonNotApplicable,
            _ => Strings.TrackAnalyzeReasonMissingData,
        });
    }

    /// <summary>Builds the view.</summary>
    /// <param name="input">The input the result was calculated from (its filter is ignored for the choices).</param>
    /// <param name="result">The calculated result.</param>
    /// <param name="spec">How to sort and what to show.</param>
    /// <param name="t">Looks up a resource.</param>
    /// <param name="culture">The culture of numbers.</param>
    /// <returns>The view.</returns>
    public static TrackAnalyzeView Build(TrackStatsInput input, TrackStatsResult result, TrackViewSpec spec, Func<string, string> t, CultureInfo culture)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(result);
        ArgumentNullException.ThrowIfNull(spec);
        var text = new Text(t, culture);
        var teamNames = input.Teams.ToDictionary(x => x.Id, x => x.Name);
        var players = input.Players.ToDictionary(p => p.Id);
        var teamIndex = input.Teams.Select((x, i) => (x.Id, Index: Math.Min(i, 1))).ToDictionary(x => x.Id, x => x.Index);
        var rows = Rows(result, spec, text, teamNames, players);
        var heat = Heatmaps(result, spec, text, teamNames, players);
        return new TrackAnalyzeView
        {
            HasMatch = true,
            StatusText = Status(input, result, text),
            Headers = Headers(result, text),
            Rows = rows,
            Coverage = Coverage(result, text),
            HeatmapChoices = heat.Choices,
            HeatmapKey = heat.Key,
            Heatmap = heat.View,
            MeanPositions = MeanPositions(result, spec, text, teamNames, players, teamIndex),
            Shape = Shape(result, spec, text, teamNames, teamIndex),
            PeriodOptions = PeriodOptions(input, text),
            TeamOptions = TeamOptions(input, text),
            PlayerOptions = PlayerOptions(input, spec, text),
        };
    }

    // ------------------------------------------------------------------ status and headers

    private static string Status(TrackStatsInput input, TrackStatsResult result, Text text)
    {
        var home = input.Teams.FirstOrDefault(x => x.Id == input.Match.HomeTeamId)?.Name ?? text.T(Strings.AnalyzeCardTeamMissing);
        var away = input.Teams.FirstOrDefault(x => x.Id == input.Match.AwayTeamId)?.Name ?? text.T(Strings.AnalyzeCardTeamMissing);
        var pitch = result.PitchLength.TryGetValue(out var l) && result.PitchWidth.TryGetValue(out var w)
            ? text.F(Strings.TrackAnalyzePitchKnown, text.N(l, "0.#"), text.N(w, "0.#"))
            : text.T(Strings.TrackAnalyzePitchUnknown);
        return text.F(Strings.TrackAnalyzeStatus, home, away, Text.N(result.Subjects.Count), pitch);
    }

    private static List<TrackColumnHeader> Headers(TrackStatsResult result, Text text)
    {
        var zones = result.Options.SpeedZones;
        string Zone(int i)
        {
            var z = zones[i];
            var name = ZoneNameKeys.TryGetValue(z.Name, out var key) ? text.T(key) : z.Name;
            var range = i + 1 < zones.Count ? text.N(z.LowerKmh, "0.##") + "–" + text.N(zones[i + 1].LowerKmh, "0.##") : ">" + text.N(z.LowerKmh, "0.##");
            return name + " " + range;
        }

        return
        [
            new(nameof(TrackSortKey.Name), text.T(Strings.TrackAnalyzeColName)),
            new(nameof(TrackSortKey.Team), text.T(Strings.TrackAnalyzeColTeam)),
            new(nameof(TrackSortKey.Observed), text.T(Strings.TrackAnalyzeColObserved)),
            new(nameof(TrackSortKey.Coverage), text.T(Strings.TrackAnalyzeColCoverage)),
            new(nameof(TrackSortKey.Distance), text.T(Strings.TrackAnalyzeColDistance)),
            new(nameof(TrackSortKey.Zone1), Zone(0)),
            new(nameof(TrackSortKey.Zone2), Zone(1)),
            new(nameof(TrackSortKey.Zone3), Zone(2)),
            new(nameof(TrackSortKey.Zone4), Zone(3)),
            new(nameof(TrackSortKey.Zone5), Zone(4)),
            new(nameof(TrackSortKey.MaxSpeed), text.T(Strings.TrackAnalyzeColMaxSpeed)),
            new(nameof(TrackSortKey.Sprints), text.T(Strings.TrackAnalyzeColSprints)),
        ];
    }

    // ------------------------------------------------------------------ the physical table

    private sealed class Draft(TrackTableRow row, string name, string team, int order, int teamGroup)
    {
        public TrackTableRow Row { get; } = row;

        public string Name { get; } = name;

        public string Team { get; } = team;

        public int Order { get; } = order;

        public int TeamGroup { get; } = teamGroup;
    }

    private static List<TrackTableRow> Rows(TrackStatsResult result, TrackViewSpec spec, Text text, Dictionary<Guid, string> teamNames, Dictionary<Guid, Player> players)
    {
        var groupOf = new Dictionary<string, int>(StringComparer.Ordinal);
        int GroupOf(Known<Guid> team)
        {
            var key = team.TryGetValue(out var id) ? id.ToString("N") : "unknown";
            if (!groupOf.TryGetValue(key, out var g))
            {
                groupOf[key] = g = groupOf.Count;
            }

            return g;
        }

        var drafts = new List<Draft>();
        foreach (var s in result.Subjects)
        {
            var group = GroupOf(s.Team);
            var team = TeamName(s.Team, teamNames, text);
            var name = SubjectName(s, players, text);
            var role = s.Role.TryGetValue(out var r) ? r.ToString() : Dash;
            var nameTip = text.F(Strings.TrackAnalyzeNameTip, role, Text.N(s.TrackIds.Count));
            drafts.Add(new Draft(Row(SubjectKey(s), false, name, nameTip, team, s.Total, spec, text), name, team, drafts.Count, group));
        }

        var teamTotals = new List<(int Group, TrackTableRow Row)>();
        foreach (var ts in result.Teams)
        {
            var group = GroupOf(ts.TeamId);
            var team = TeamName(ts.TeamId, teamNames, text);
            var key = "tt:" + (ts.TeamId.TryGetValue(out var id) ? id.ToString("N") : "unknown");
            var name = text.F(Strings.TrackAnalyzeTeamTotal, team);
            teamTotals.Add((group, Row(key, true, name, text.F(Strings.TrackAnalyzeTeamTotalTip, Text.N(ts.SubjectCount)), team, ts.Total, spec, text)));
        }

        var rows = new List<TrackTableRow>();
        foreach (var group in groupOf.Values.Order())
        {
            foreach (var d in Sort(drafts.Where(d => d.TeamGroup == group).ToList(), spec))
            {
                rows.Add(d.Row);
            }

            foreach (var total in teamTotals.Where(x => x.Group == group))
            {
                rows.Add(total.Row);
            }
        }

        return [.. rows.Select((row, i) => row with { RowId = AutomationIds.AnalyzeTrackRow(i) })];
    }

    private static string SubjectKey(SubjectStats s) => s.PlayerId is { } pid ? "pl:" + pid.ToString("N") : "tr:" + (s.TrackIds.Count > 0 ? s.TrackIds[0].ToString("N") : "none");

    private static IEnumerable<Draft> Sort(List<Draft> members, TrackViewSpec spec)
    {
        if (spec.Sort == TrackSortKey.Default)
        {
            return members.OrderBy(d => d.Order);
        }

        if (spec.Sort is TrackSortKey.Name or TrackSortKey.Team)
        {
            var byText = spec.Sort == TrackSortKey.Name ? members.OrderBy(d => d.Name, StringComparer.CurrentCultureIgnoreCase) : members.OrderBy(d => d.Team, StringComparer.CurrentCultureIgnoreCase);
            var ordered = byText.ThenBy(d => d.Order).ToList();
            if (spec.Descending)
            {
                ordered.Reverse();
            }

            return ordered;
        }

        // Numbers: UNKNOWN is always last, in either direction.
        var column = ColumnKeys.ToList().IndexOf(spec.Sort.ToString());
        var known = members.Where(d => d.Row.SortValues[column].HasValue);
        var unknown = members.Where(d => !d.Row.SortValues[column].HasValue).OrderBy(d => d.Order);
        var sorted = spec.Descending
            ? known.OrderByDescending(d => d.Row.SortValues[column]!.Value).ThenBy(d => d.Order)
            : known.OrderBy(d => d.Row.SortValues[column]!.Value).ThenBy(d => d.Order);
        return sorted.Concat(unknown);
    }

    private static TrackTableRow Row(string key, bool isTeamTotal, string name, string nameTip, string team, GroupStats g, TrackViewSpec spec, Text text)
    {
        var c = g.Coverage;
        var p = g.Physical;
        var cells = new List<TrackCell>(ColumnKeys.Count);
        var sort = new List<double?>(ColumnKeys.Count);

        void Add(TrackCell cell, double? value)
        {
            cells.Add(cell);
            sort.Add(value);
        }

        Add(new TrackCell(name, nameTip, false), null);
        Add(new TrackCell(team, null, false), null);
        Add(new TrackCell(Duration(c.ObservedSeconds), text.F(Strings.TrackAnalyzeObservedTip, Text.N(c.ObservedFrames), Text.N(c.PointsGiven), Text.N(c.Dropped.PointsDropped)), false), c.ObservedSeconds);
        var lowCoverage = false;
        if (c.FractionOfWindow.TryGetValue(out var fraction))
        {
            lowCoverage = !isTeamTotal && fraction < spec.CoverageMin;
            var tip = c.WindowFrames.TryGetValue(out var window) ? text.F(Strings.TrackAnalyzeCoverageTip, Text.N(c.ObservedFrames), Text.N(window)) : null;
            Add(new TrackCell(text.N(fraction * 100, "0") + "%", tip, false), fraction);
        }
        else
        {
            Add(Unknown(c.FractionOfWindow.Reason!.Value, text), null);
        }

        Add(Number(p.TotalMetres, "N0", text), p.TotalMetres.TryGetValue(out var total) ? total : null);
        for (var i = 0; i < 5; i++)
        {
            var zone = i < p.Zones.Count ? p.Zones[i].Metres : Known.Unknown<double>(UnknownReason.MissingData);
            Add(Number(zone, "N0", text), zone.TryGetValue(out var z) ? z : null);
        }

        Add(Number(p.MaxSpeedKmh, "0.0", text), p.MaxSpeedKmh.TryGetValue(out var max) ? max : null);
        if (p.Sprints.TryGetValue(out var sprints))
        {
            Add(new TrackCell(Text.N(sprints), null, false), sprints);
        }
        else
        {
            Add(Unknown(p.Sprints.Reason!.Value, text), null);
        }

        return new TrackTableRow(key, string.Empty, isTeamTotal, lowCoverage, cells, sort);
    }

    private static TrackCell Number(Known<double> value, string format, Text text) =>
        value.TryGetValue(out var v) ? new TrackCell(text.N(v, format), null, false) : Unknown(value.Reason!.Value, text);

    private static TrackCell Unknown(UnknownReason reason, Text text) => new(Dash, text.F(Strings.TrackAnalyzeUnknownTip, ReasonText(text.T, reason)), true);

    private static string TeamName(Known<Guid> team, Dictionary<Guid, string> names, Text text) =>
        team.TryGetValue(out var id) ? (names.TryGetValue(id, out var n) ? n : text.T(Strings.AnalyzeCardTeamMissing)) : text.T(Strings.TrackAnalyzeTeamUnknown);

    private static string SubjectName(SubjectStats s, Dictionary<Guid, Player> players, Text text)
    {
        if (s.PlayerId is { } id)
        {
            if (players.TryGetValue(id, out var player))
            {
                return player.ShirtNumber.TryGetValue(out var number) ? player.DisplayName + " #" + Text.N(number) : player.DisplayName;
            }

            return text.F(Strings.AnalyzeOptionPlayerUnlisted, id.ToString("N")[..8]);
        }

        return text.F(Strings.TrackAnalyzeTrackName, s.TrackIds.Count > 0 ? s.TrackIds[0].ToString("N")[..8] : "?");
    }

    private static string Duration(double seconds)
    {
        var span = TimeSpan.FromSeconds((long)Math.Round(seconds, MidpointRounding.AwayFromZero));
        return span.TotalHours >= 1
            ? string.Create(CultureInfo.InvariantCulture, $"{(long)span.TotalHours}:{span.Minutes:00}:{span.Seconds:00}")
            : string.Create(CultureInfo.InvariantCulture, $"{span.Minutes}:{span.Seconds:00}");
    }

    // ------------------------------------------------------------------ coverage and limitations

    private static TrackCoverageView Coverage(TrackStatsResult result, Text text)
    {
        // The library's own totals per team (a team's total is its own sum over its people): the bar adds at most the three team totals, never the numbers of every person.
        var groups = result.Teams.Select(t => t.Total).ToList();
        var physical = groups.Select(g => g.Physical).ToList();
        var coverage = groups.Select(g => g.Coverage).ToList();
        var noSpeed = physical.Sum(p => p.NoSpeedSeconds);
        var held = physical.Sum(p => p.HeldEdgeSeconds);
        var below = physical.Sum(p => p.DistanceBelowStationaryMetres);
        var deadband = physical.Count > 0 ? physical.Max(p => p.ZoneDeadbandKmh) : result.Options.StationaryBelowKmh; // the library's value of the numbers shown; the option only when nothing was calculated
        var given = coverage.Sum(c => c.PointsGiven);
        var dropped = coverage.Sum(c => c.Dropped.PointsDropped);
        var noPitch = coverage.Sum(c => c.Dropped.NoPitch);
        var noCal = coverage.Sum(c => c.Dropped.NoPitchNoCalibration);
        var d = result.Diagnostics;
        return new TrackCoverageView
        {
            NoSpeedSeconds = noSpeed,
            HeldEdgeSeconds = held,
            DistanceBelowStationaryMetres = below,
            ZoneDeadbandKmh = deadband,
            PointsGiven = given,
            PointsDropped = dropped,
            NoPitch = noPitch,
            NoPitchNoCalibration = noCal,
            TracksUsed = d.TracksUsed,
            TracksExcludedRole = d.TracksExcludedRole,
            TracksOnUnusableVideo = d.TracksOnUnusableVideo,
            SummaryText = text.F(Strings.TrackAnalyzeCoverageSummary, text.N(noSpeed, "0.0"), text.N(held, "0.0"), text.N(below, "N0"), text.N(deadband, "0.##")),
            PointsText = text.F(Strings.TrackAnalyzeCoveragePoints, Text.N(given), Text.N(dropped), Text.N(noPitch), Text.N(noCal), Text.N(d.TracksUsed), Text.N(d.TracksExcludedRole), Text.N(d.TracksOnUnusableVideo)),
            LimitationsText = text.T(Strings.TrackAnalyzeLimitations),
        };
    }

    // ------------------------------------------------------------------ heatmap

    private sealed record HeatChoices(List<ChoiceItem> Choices, string Key, HeatmapView View);

    private static HeatChoices Heatmaps(TrackStatsResult result, TrackViewSpec spec, Text text, Dictionary<Guid, string> teamNames, Dictionary<Guid, Player> players)
    {
        var choices = new List<ChoiceItem>();
        var groups = new Dictionary<string, GroupStats>(StringComparer.Ordinal);
        foreach (var ts in result.Teams)
        {
            var key = "t:" + (ts.TeamId.TryGetValue(out var id) ? id.ToString("N") : "unknown");
            choices.Add(new ChoiceItem(key, text.F(Strings.TrackAnalyzeHeatTeam, TeamName(ts.TeamId, teamNames, text))));
            groups[key] = ts.Total;
        }

        foreach (var s in result.Subjects)
        {
            var key = SubjectKey(s);
            choices.Add(new ChoiceItem(key, SubjectName(s, players, text) + " - " + TeamName(s.Team, teamNames, text)));
            groups[key] = s.Total;
        }

        if (choices.Count == 0)
        {
            return new HeatChoices(choices, string.Empty, new HeatmapView(string.Empty, null, string.Empty, text.T(Strings.TrackAnalyzeNothing)));
        }

        var selected = choices.FirstOrDefault(c => string.Equals(c.Key, spec.HeatmapKey, StringComparison.Ordinal)) ?? choices[0];
        var g = groups[selected.Key];
        if (!g.Heatmap.TryGetValue(out var heat))
        {
            return new HeatChoices(choices, selected.Key, new HeatmapView(selected.Label, null, string.Empty, ReasonText(text.T, g.Heatmap.Reason!.Value)));
        }

        var max = heat.Seconds.Count == 0 ? 0 : heat.Seconds.Max();
        var data = new HeatmapData(heat.Columns, heat.Rows, heat.Seconds, max, heat.PitchLength, heat.PitchWidth, heat.CellMetres, heat.SecondsInGrid);
        var status = text.F(Strings.TrackAnalyzeHeatScale, text.N(max, "0.#"), text.N(heat.CellMetres, "0.##"))
            + " " + text.F(Strings.TrackAnalyzeHeatAside, text.N(heat.SecondsInGrid, "0"), text.N(heat.SecondsOutsideGrid, "0"), text.N(heat.SecondsNotNormalizable, "0"));
        var title = text.F(Strings.TrackAnalyzeHeatTitle, selected.Label, text.N(heat.TotalObservedSeconds, "0"));
        return new HeatChoices(choices, selected.Key, new HeatmapView(title, data, status, null));
    }

    // ------------------------------------------------------------------ mean positions

    private const string TeamMark = "◆";

    private static MeanMapView MeanPositions(TrackStatsResult result, TrackViewSpec spec, Text text, Dictionary<Guid, string> teamNames, Dictionary<Guid, Player> players, Dictionary<Guid, int> teamIndex)
    {
        if (!result.PitchLength.TryGetValue(out var length) || !result.PitchWidth.TryGetValue(out var width))
        {
            var reason = result.PitchLength.Reason ?? result.PitchWidth.Reason ?? UnknownReason.NotTagged;
            return new MeanMapView(0, 0, [], string.Empty, text.F(Strings.TrackAnalyzeMeanNoPitch, ReasonText(text.T, reason)));
        }

        var dots = new List<MeanDot>();
        var notDrawn = 0;
        UnknownReason? firstReason = null;
        foreach (var s in result.Subjects)
        {
            var index = s.Team.TryGetValue(out var id) && teamIndex.TryGetValue(id, out var ti) ? ti : 2;
            if (!s.Total.MeanPositionAttackLeftToRight.TryGetValue(out var point))
            {
                notDrawn++;
                firstReason ??= s.Total.MeanPositionAttackLeftToRight.Reason;
                continue;
            }

            string label;
            if (s.PlayerId is { } pid && players.TryGetValue(pid, out var player))
            {
                label = player.ShirtNumber.TryGetValue(out var number) ? Text.N(number) : Initials(player.DisplayName);
            }
            else
            {
                label = text.T(Strings.TrackAnalyzeMeanTrackMark);
            }

            var fraction = s.Total.Coverage.FractionOfWindow;
            var faded = fraction.TryGetValue(out var f) && f < spec.CoverageMin;
            var coverageText = fraction.TryGetValue(out var fv) ? text.N(fv * 100, "0") + "%" : Dash;
            var tip = SubjectName(s, players, text) + " - " + TeamName(s.Team, teamNames, text) + " - " + text.F(Strings.TrackAnalyzeMeanTip, text.N(point.X, "0.0"), text.N(point.Y, "0.0"), coverageText);
            dots.Add(new MeanDot(point.X, point.Y, faded ? label + "*" : label, index, faded, tip));
        }

        var players_drawn = dots.Count;
        foreach (var ts in result.Teams)
        {
            if (!ts.Total.MeanPositionAttackLeftToRight.TryGetValue(out var point))
            {
                continue;
            }

            var index = ts.TeamId.TryGetValue(out var id) && teamIndex.TryGetValue(id, out var ti) ? ti : 2;
            var name = TeamName(ts.TeamId, teamNames, text);
            dots.Add(new MeanDot(point.X, point.Y, TeamMark, index, false, text.F(Strings.TrackAnalyzeMeanTeamTip, name, text.N(point.X, "0.0"), text.N(point.Y, "0.0"))));
        }

        var status = text.F(Strings.TrackAnalyzeMeanStatus, Text.N(players_drawn), Text.N(notDrawn), text.N(spec.CoverageMin * 100, "0"));
        if (notDrawn > 0 && firstReason is { } r)
        {
            status += " " + text.F(Strings.TrackAnalyzeMeanNotDrawnWhy, ReasonText(text.T, r));
        }

        return new MeanMapView(length, width, dots, status, null);
    }

    private static string Initials(string name)
    {
        var parts = name.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return parts.Length == 0 ? "?" : string.Concat(parts.Take(2).Select(p => char.ToUpperInvariant(p[0])));
    }

    // ------------------------------------------------------------------ team shape

    private static ShapeView Shape(TrackStatsResult result, TrackViewSpec spec, Text text, Dictionary<Guid, string> teamNames, Dictionary<Guid, int> teamIndex)
    {
        if (result.TeamShapes.Count == 0)
        {
            return new ShapeView(null, string.Empty, text.T(Strings.TrackAnalyzeShapeNone));
        }

        var interval = result.Options.ShapeIntervalSeconds;
        var unit = spec.Metric == ShapeMetric.Area ? "m²" : "m";

        // The videos one after the other on one time axis, in the order of the halves they hold (a video no half knows comes last).
        var firstPeriod = new Dictionary<VideoId, int>();
        foreach (var sample in result.TeamShapes.SelectMany(x => x.Samples))
        {
            var p = sample.Period.TryGetValue(out var idx) ? idx : int.MaxValue;
            firstPeriod[sample.VideoId] = firstPeriod.TryGetValue(sample.VideoId, out var old) ? Math.Min(old, p) : p;
        }

        var videos = firstPeriod.OrderBy(kv => kv.Value).ThenBy(kv => kv.Key.Hex, StringComparer.Ordinal).Select(kv => kv.Key).ToList();
        var length = result.TeamShapes.SelectMany(x => x.Samples).GroupBy(x => x.VideoId).ToDictionary(g => g.Key, g => g.Max(x => x.Seconds));
        var offset = new Dictionary<VideoId, double>();
        var starts = new List<double>();
        var running = 0.0;
        foreach (var v in videos)
        {
            offset[v] = running;
            starts.Add(running);
            running += length[v] + (2 * interval);
        }

        var series = new List<ShapeSeriesData>();
        var lines = new List<string>();
        var yMax = 0.0;
        foreach (var ts in result.TeamShapes)
        {
            var name = teamNames.TryGetValue(ts.TeamId, out var n) ? n : text.T(Strings.AnalyzeCardTeamMissing);
            var index = teamIndex.TryGetValue(ts.TeamId, out var ti) ? ti : 2;
            var points = new List<ShapePoint>(ts.Samples.Count);
            foreach (var s in ts.Samples.OrderBy(s => offset[s.VideoId] + s.Seconds))
            {
                var value = spec.Metric switch
                {
                    ShapeMetric.Width => s.Width,
                    ShapeMetric.Length => s.Length,
                    ShapeMetric.Area => s.HullAreaSquareMetres,
                    _ => s.DefensiveLineHeight,
                };
                double? y = value.TryGetValue(out var v) ? v : null;
                if (y is { } known)
                {
                    yMax = Math.Max(yMax, known);
                }

                var when = Duration(s.Seconds);
                var tip = y is { } yy
                    ? text.F(Strings.TrackAnalyzeShapePointTip, name, when, Text.N(s.Frame), text.N(yy, "0.0"), unit, Text.N(s.PlayersUsed))
                    : text.F(Strings.TrackAnalyzeShapePointUnknownTip, name, when, Text.N(s.Frame), ReasonText(text.T, value.Reason!.Value), Text.N(s.PlayersUsed));
                points.Add(new ShapePoint(offset[s.VideoId] + s.Seconds, y, s.VideoId, s.Frame, tip));
            }

            series.Add(new ShapeSeriesData(index, name, points));
            var mean = spec.Metric switch
            {
                ShapeMetric.Width => ts.Summary.MeanWidth,
                ShapeMetric.Length => ts.Summary.MeanLength,
                ShapeMetric.Area => ts.Summary.MeanHullAreaSquareMetres,
                _ => ts.Summary.MeanDefensiveLineHeight,
            };
            var meanText = mean.TryGetValue(out var m) ? text.N(m, "0.0") + " " + unit : Dash;
            var expected = ts.Summary.InstantsExpected.TryGetValue(out var e) ? Text.N(e) : Dash;
            var fraction = ts.Summary.InstantsKnownFraction.TryGetValue(out var fr) ? text.N(fr * 100, "0") + "%" : Dash;
            lines.Add(text.F(Strings.TrackAnalyzeShapeTeamLine, name, meanText, Text.N(ts.Summary.InstantsKnown), expected, fraction));
        }

        var xMax = Math.Max(running - (2 * interval), 1);
        var data = new ShapeChartData(unit, series, xMax, Math.Max(yMax, 1), (1.5 * interval) + 1e-6, starts);
        return new ShapeView(data, string.Join(Environment.NewLine, lines), null);
    }

    // ------------------------------------------------------------------ the choices of the filters

    private static List<FilterOption<int>> PeriodOptions(TrackStatsInput input, Text text)
    {
        var options = new List<FilterOption<int>> { new("all", text.T(Strings.TrackAnalyzeOptionAllHalves), Selector.Any<int>()) };
        foreach (var index in input.Periods.Select(p => p.Index).Distinct().Order())
        {
            options.Add(new FilterOption<int>("p:" + Text.N(index), text.F(Strings.TrackAnalyzeOptionHalf, Text.N(index)), Selector.Is(index)));
        }

        options.Add(new FilterOption<int>("p:unknown", text.T(Strings.TrackAnalyzeOptionOutsideHalves), Selector.UnknownOnly<int>()));
        return options;
    }

    private static List<FilterOption<Guid>> TeamOptions(TrackStatsInput input, Text text)
    {
        var options = new List<FilterOption<Guid>> { new("all", text.T(Strings.TrackAnalyzeOptionAllTeams), Selector.Any<Guid>()) };
        foreach (var team in input.Teams)
        {
            options.Add(new FilterOption<Guid>("t:" + team.Id.ToString("N"), team.Name, Selector.Is(team.Id)));
        }

        options.Add(new FilterOption<Guid>("t:unknown", text.T(Strings.TrackAnalyzeOptionTeamUnknown), Selector.UnknownOnly<Guid>()));
        return options;
    }

    private static List<FilterOption<Guid>> PlayerOptions(TrackStatsInput input, TrackViewSpec spec, Text text)
    {
        var options = new List<FilterOption<Guid>> { new("all", text.T(Strings.TrackAnalyzeOptionAllPlayers), Selector.Any<Guid>()) };
        foreach (var player in input.Players)
        {
            if (spec.TeamKey.StartsWith("t:", StringComparison.Ordinal) && spec.TeamKey != "t:" + player.TeamId.ToString("N"))
            {
                continue;
            }

            var label = player.ShirtNumber.TryGetValue(out var number) ? player.DisplayName + " #" + Text.N(number) : player.DisplayName;
            options.Add(new FilterOption<Guid>("pl:" + player.Id.ToString("N"), label, Selector.Is(player.Id)));
        }

        options.Add(new FilterOption<Guid>("pl:none", text.T(Strings.TrackAnalyzeOptionNoPlayer), Selector.UnknownOnly<Guid>()));
        return options;
    }

    private sealed class Text(Func<string, string> t, CultureInfo culture)
    {
        public string T(string key) => t(key);

        public string F(string key, params object?[] args) => string.Format(culture, t(key), args);

        public string N(double value, string format) => value.ToString(format, culture);

        public static string N(long value) => value.ToString(CultureInfo.InvariantCulture);
    }
}
