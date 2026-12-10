using System.Globalization;
using Sptb.Analytics.Calibration;
using Sptb.Analytics.Tagging;
using Sptb.Desktop.Resources;
using Sptb.Desktop.Shell;
using Sptb.Domain;

namespace Sptb.Desktop.Analyze;

/// <summary>
/// Turns the output of <see cref="TagStatsCalculator"/> into what the Analyze page shows (T20b). Pure: no I/O, no clock; it runs on a worker thread. Every number comes from the
/// calculator (<c>Summarize</c>, <c>Rows</c>, <c>Shots</c>, <c>Passes</c>); nothing is computed again here except sums of those numbers and the filter on the rows. UNKNOWN is never
/// dropped: unknown counts are lines of their own, and a shot or pass that cannot be drawn is counted.
/// </summary>
public static class AnalyzeViewBuilder
{
    /// <summary>The text shown where a number does not exist (xG). Not a translatable word.</summary>
    public const string Dash = "—";

    private const double DefaultLength = 105;
    private const double DefaultWidth = 68;

    private static readonly Dictionary<string, string> KindLabelKeys = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["pass"] = Strings.AnalyzeKindPass,
        ["cross"] = Strings.AnalyzeKindCross,
        ["throw_in"] = Strings.AnalyzeKindThrowIn,
        ["freekick_crossed"] = Strings.AnalyzeKindFreekickCrossed,
        ["freekick_short"] = Strings.AnalyzeKindFreekickShort,
        ["corner_crossed"] = Strings.AnalyzeKindCornerCrossed,
        ["corner_short"] = Strings.AnalyzeKindCornerShort,
        ["take_on"] = Strings.AnalyzeKindTakeOn,
        ["foul"] = Strings.AnalyzeKindFoul,
        ["tackle"] = Strings.AnalyzeKindTackle,
        ["interception"] = Strings.AnalyzeKindInterception,
        ["shot"] = Strings.AnalyzeKindShot,
        ["shot_penalty"] = Strings.AnalyzeKindShotPenalty,
        ["shot_freekick"] = Strings.AnalyzeKindShotFreekick,
        ["keeper_save"] = Strings.AnalyzeKindKeeperSave,
        ["keeper_claim"] = Strings.AnalyzeKindKeeperClaim,
        ["keeper_punch"] = Strings.AnalyzeKindKeeperPunch,
        ["keeper_pick_up"] = Strings.AnalyzeKindKeeperPickUp,
        ["clearance"] = Strings.AnalyzeKindClearance,
        ["bad_touch"] = Strings.AnalyzeKindBadTouch,
        ["dribble"] = Strings.AnalyzeKindDribble,
        ["goalkick"] = Strings.AnalyzeKindGoalkick,
        ["corner_unspecified"] = Strings.AnalyzeKindCornerUnspecified,
        ["freekick_unspecified"] = Strings.AnalyzeKindFreekickUnspecified,
    };

    /// <summary>The text of one team-card line key (for tests and the card).</summary>
    public static IReadOnlyList<string> CardLineKeys { get; } =
    [
        "Events", "ShotsTotal", "ShotsOnTarget", "ShotsGoals", "ShotsOtherResult", "ShotsUnknownOutcome", "Xg",
        "PassesTotal", "PassesSuccessful", "PassesRate", "PassesOtherOutcome", "PassesUnknownOutcome",
        "FoulsTotal", "FoulsYellow", "FoulsRed", "FoulsOtherResult", "FoulsUnknownOutcome",
        "SetPiecesTotal", "EventsOther", "NoPlayer",
    ];

    /// <summary>Builds the view.</summary>
    /// <param name="input">The data the result was computed from.</param>
    /// <param name="result">The calculator output for <paramref name="input"/>.</param>
    /// <param name="filter">Half, team and player.</param>
    /// <param name="sort">Column of the event table.</param>
    /// <param name="descending">True for the reverse order.</param>
    /// <param name="t">Text of a resource key in the language shown.</param>
    /// <param name="culture">The culture of that language.</param>
    /// <returns>The view.</returns>
    public static AnalyzeView Build(TagStatsInput input, TagStatsResult result, TagStatsFilter filter, EventSortKey sort, bool descending, Func<string, string> t, CultureInfo culture)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(result);
        ArgumentNullException.ThrowIfNull(filter);
        ArgumentNullException.ThrowIfNull(t);
        ArgumentNullException.ThrowIfNull(culture);
        var text = new Text(t, culture);
        var teamNames = input.Teams.ToDictionary(x => x.Id, x => x.Name);
        var (length, width, assumed) = PitchSize(input.Match);
        var teamGroups = result.ByTeam(filter.Period);
        var cards = BuildCards(input, result, filter, teamGroups, text);
        var rows = result.Rows.Where(r => Matches(filter, r.PeriodIndex, r.TeamId, r.PlayerId)).ToList();
        var shots = result.Shots.Where(s => Matches(filter, s.PeriodIndex, s.TeamId, s.PlayerId)).ToList();
        var passes = result.Passes.Where(p => Matches(filter, p.PeriodIndex, p.TeamId, p.PasserId)).ToList();
        var (setHeader, setRows) = BuildSetPieces(cards, text);
        var directions = new Directions(input);

        return new AnalyzeView
        {
            HasMatch = true,
            MatchText = MatchText(input.Match, teamNames, text),
            PitchText = assumed ? text.T(Strings.AnalyzePitchAssumed) : text.F(Strings.AnalyzePitchSize, length.ToString("0.#", culture), width.ToString("0.#", culture)),
            Diagnostics = result.Diagnostics,
            Cards = cards,
            Completeness = new Completeness(
                rows.Count,
                rows.Count(r => !r.TeamId.IsKnown),
                rows.Count(r => !r.PlayerId.IsKnown),
                rows.Count(r => !r.Outcome.IsKnown),
                rows.Count(r => !r.Location.Raw.IsKnown),
                rows.Count(r => !r.PeriodIndex.IsKnown)),
            ShotMap = BuildShotMap(shots, teamNames, input, length, width, assumed, directions, text),
            PassMap = BuildPassMap(passes, teamNames, input, result, length, width, assumed, text),
            SetPieceHeader = setHeader,
            SetPieces = setRows,
            Rows = SortRows(rows.Select(r => RowItem(r, directions, text)).ToList(), sort, descending, culture),
            PeriodOptions = PeriodOptions(result, text),
            TeamOptions = TeamOptions(result, filter, text),
            PlayerOptions = PlayerOptions(result, filter, teamGroups, text),
        };
    }

    /// <summary>True when a value of the event passes a selector (same rule as the calculator: UNKNOWN matches only "unknown").</summary>
    /// <typeparam name="T">Key type.</typeparam>
    /// <param name="selector">The selector.</param>
    /// <param name="value">The value of the event.</param>
    /// <returns>True when the event is chosen.</returns>
    public static bool Matches<T>(Selector<T> selector, Known<T> value)
        where T : struct => selector.Kind switch
        {
            SelectorKind.Any => true,
            SelectorKind.Is => value.TryGetValue(out var v) && EqualityComparer<T>.Default.Equals(v, selector.Value.GetValueOrDefault()),
            _ => !value.IsKnown,
        };

    private static bool Matches(TagStatsFilter filter, Known<int> period, Known<Guid> team, Known<Guid> player) =>
        Matches(filter.Period, period) && Matches(filter.Team, team) && Matches(filter.Player, player);

    private static (double Length, double Width, bool Assumed) PitchSize(Match match)
    {
        if (match.PitchLength.TryGetValue(out var l) && match.PitchWidth.TryGetValue(out var w) && PitchModel.IsUsableSize(l, w))
        {
            return (l, w, false);
        }

        return (DefaultLength, DefaultWidth, true);
    }

    private static string MatchText(Match match, Dictionary<Guid, string> names, Text text)
    {
        var home = names.TryGetValue(match.HomeTeamId, out var h) ? h : text.T(Strings.AnalyzeUnknown);
        var away = names.TryGetValue(match.AwayTeamId, out var a) ? a : text.T(Strings.AnalyzeUnknown);
        return text.F(Strings.AnalyzeMatchText, home, away);
    }

    // ------------------------------------------------------------------ cards

    private static List<TeamCard> BuildCards(TagStatsInput input, TagStatsResult result, TagStatsFilter filter, IReadOnlyList<TeamStatsGroup> groups, Text text)
    {
        var rosterTeams = input.Teams.Select(x => x.Id).ToHashSet();
        var cards = new List<TeamCard>();
        foreach (var group in groups)
        {
            if (!Matches(filter.Team, group.TeamId))
            {
                continue;
            }

            var teamSelector = group.TeamId.TryGetValue(out var id) ? Selector.Is(id) : Selector.UnknownOnly<Guid>();
            var stats = result.Summarize(new TagStatsFilter(filter.Period, teamSelector, filter.Player));
            var isRosterTeam = group.TeamId.TryGetValue(out var gid) && rosterTeams.Contains(gid);
            if (!(isRosterTeam && filter.Player.Kind == SelectorKind.Any) && stats.EventCount == 0)
            {
                continue;
            }

            var noPlayer = filter.Player.Kind == SelectorKind.Any
                ? result.Summarize(new TagStatsFilter(filter.Period, teamSelector, Selector.UnknownOnly<Guid>())).EventCount
                : (int?)null;
            var index = cards.Count;
            var title = group.TeamId.IsKnown
                ? (group.Name.TryGetValue(out var name) ? name : text.T(Strings.AnalyzeCardTeamMissing))
                : text.T(Strings.AnalyzeCardUnknownTeam);
            cards.Add(new TeamCard(index, group.TeamId, title, stats, CardLines(index, stats, noPlayer, text), AutomationIds.AnalyzeCard(index, "Title"), AutomationIds.AnalyzeCard(index, "Lines")));
        }

        return cards;
    }

    private static List<CardLine> CardLines(int index, StatsBlock s, int? noPlayer, Text text)
    {
        var lines = new List<CardLine>();

        void Add(string key, string labelKey, string value, bool unknownLine = false) =>
            lines.Add(new CardLine(key, text.T(labelKey), value, unknownLine, AutomationIds.AnalyzeCardLine(index, key)));

        var other = s.GeneralByCode.Values.Sum() + s.UnmappedByType.Values.Sum() + s.ButtonMissingByCode.Values.Sum();
        Add("Events", Strings.AnalyzeLineEvents, Text.N(s.EventCount));
        Add("ShotsTotal", Strings.AnalyzeLineShotsTotal, Text.N(s.Shots.Total));
        Add("ShotsOnTarget", Strings.AnalyzeLineShotsOnTarget, Text.N(s.Shots.OnTargetTotal));
        Add("ShotsGoals", Strings.AnalyzeLineShotsGoals, Text.N(s.Shots.Goals));
        Add("ShotsOtherResult", Strings.AnalyzeLineShotsOtherResult, Text.N(s.Shots.OffTarget + s.Shots.Blocked + s.Shots.NoGoalUnspecified + s.Shots.Other));
        Add("ShotsUnknownOutcome", Strings.AnalyzeLineShotsUnknown, Text.N(s.Shots.OutcomeUnknown), unknownLine: true);
        Add("Xg", Strings.AnalyzeLineXg, Dash, unknownLine: true);
        Add("PassesTotal", Strings.AnalyzeLinePassesTotal, Text.N(s.Passes.Total));
        Add("PassesSuccessful", Strings.AnalyzeLinePassesSuccessful, Text.N(s.Passes.Successful));
        Add("PassesRate", Strings.AnalyzeLinePassesRate, s.Passes.SuccessRate.TryGetValue(out var rate) ? (rate * 100).ToString("0.#", text.Culture) + "%" : text.T(Strings.AnalyzeUnknown));
        Add("PassesOtherOutcome", Strings.AnalyzeLinePassesOther, Text.N(s.Passes.Other), unknownLine: true);
        Add("PassesUnknownOutcome", Strings.AnalyzeLinePassesUnknown, Text.N(s.Passes.OutcomeUnknown), unknownLine: true);
        Add("FoulsTotal", Strings.AnalyzeLineFoulsTotal, Text.N(s.Fouls.Total));
        Add("FoulsYellow", Strings.AnalyzeLineFoulsYellow, Text.N(s.Fouls.Yellow));
        Add("FoulsRed", Strings.AnalyzeLineFoulsRed, Text.N(s.Fouls.Red));
        Add("FoulsOtherResult", Strings.AnalyzeLineFoulsOther, Text.N(s.Fouls.OtherOutcome), unknownLine: true);
        Add("FoulsUnknownOutcome", Strings.AnalyzeLineFoulsUnknown, Text.N(s.Fouls.OutcomeUnknown), unknownLine: true);
        Add("SetPiecesTotal", Strings.AnalyzeLineSetPieces, Text.N(s.SetPieces.Values.Sum()));
        Add("EventsOther", Strings.AnalyzeLineEventsOther, Text.N(other), unknownLine: true);
        if (noPlayer is { } n)
        {
            Add("NoPlayer", Strings.AnalyzeLineNoPlayer, Text.N(n), unknownLine: true);
        }

        return lines;
    }

    private static (List<string> Header, List<SetPieceRow> Rows) BuildSetPieces(IReadOnlyList<TeamCard> cards, Text text)
    {
        var header = cards.Select(c => c.Title).Append(text.T(Strings.AnalyzeSetPiecesTotal)).ToList();
        var kinds = SpadlTypeMap.SetPieceTypes;
        var rows = new List<SetPieceRow>();
        foreach (var kind in kinds)
        {
            var counts = cards.Select(c => c.Stats.SetPieces.GetValueOrDefault(kind)).ToList();
            var cells = counts.Select(n => Text.N(n)).Append(Text.N(counts.Sum())).ToList();
            rows.Add(new SetPieceRow(rows.Count, kind, KindLabel(kind, text), cells, AutomationIds.AnalyzeSetPiece(rows.Count, "Cells")));
        }

        return (header, rows);
    }

    private static string KindLabel(string kind, Text text) => KindLabelKeys.TryGetValue(kind, out var key) ? text.T(key) : kind;

    // ------------------------------------------------------------------ maps

    private static ShotMapData BuildShotMap(List<ShotMapEntry> shots, IReadOnlyDictionary<Guid, string> teams, TagStatsInput input, double length, double width, bool assumed, Directions directions, Text text)
    {
        var players = input.Players.ToDictionary(p => p.Id, p => p.DisplayName);
        var dots = new List<ShotDot>();
        int noLocation = 0, noDirection = 0, noPitchSize = 0;
        foreach (var s in shots)
        {
            if (s.Location.AttackLeftToRight.TryGetValue(out var p))
            {
                dots.Add(new ShotDot(s.EventId, s.VideoId, s.Frame, p.X, p.Y, s.OutcomeClass, ShotTooltip(s, teams, players, text)));
            }
            else if (s.Location.Raw.IsKnown)
            {
                // Known place, but it could not be turned: either the team's direction is unknown, or it is known and the match has no pitch size to turn with (a team attacking toward G1).
                if (directions.IsKnown(s.PeriodIndex, s.TeamId))
                {
                    noPitchSize++;
                }
                else
                {
                    noDirection++;
                }
            }
            else
            {
                noLocation++;
            }
        }

        return new ShotMapData(length, width, assumed, dots, shots.Count, noLocation, noDirection, noPitchSize);
    }

    private static string ShotTooltip(ShotMapEntry s, IReadOnlyDictionary<Guid, string> teams, IReadOnlyDictionary<Guid, string> players, Text text)
    {
        var xg = s.Xg.TryGetValue(out var v) ? v.ToString("0.00", text.Culture) : Dash;
        return string.Join(" | ", new[]
        {
            Where(s.PeriodIndex, s.Frame, text),
            NameOf(s.TeamId, teams, text),
            NameOf(s.PlayerId, players, text),
            KindLabel(s.SpadlType, text),
            s.Outcome.TryGetValue(out var o) ? o : text.T(Strings.AnalyzeUnknown),
            text.F(Strings.AnalyzeTipXg, xg),
        });
    }

    private static PassMapData BuildPassMap(List<PassMapEntry> passes, IReadOnlyDictionary<Guid, string> teams, TagStatsInput input, TagStatsResult result, double length, double width, bool assumed, Text text)
    {
        var players = input.Players.ToDictionary(p => p.Id, p => p.DisplayName);
        var arrows = new List<PassArrow>();
        int noStart = 0, noEnd = 0;
        foreach (var p in passes)
        {
            if (!p.Start.AttackLeftToRight.TryGetValue(out var start))
            {
                noStart++;
                continue;
            }

            double? endX = null, endY = null;
            if (p.End.AttackLeftToRight.TryGetValue(out var end))
            {
                endX = end.X;
                endY = end.Y;
            }
            else
            {
                noEnd++;
            }

            var cls = p.Success.TryGetValue(out var ok) ? (ok ? PassDrawClass.Success : PassDrawClass.Failed)
                : p.Success.Reason == UnknownReason.Ambiguous ? PassDrawClass.Other : PassDrawClass.Unknown;
            var tip = string.Join(" | ", new[]
            {
                Where(p.PeriodIndex, p.Frame, text),
                NameOf(p.TeamId, teams, text),
                NameOf(p.PasserId, players, text),
                KindLabel(p.SpadlType, text),
                cls switch
                {
                    PassDrawClass.Success => text.T(Strings.AnalyzePassSuccess),
                    PassDrawClass.Failed => text.T(Strings.AnalyzePassFailed),
                    PassDrawClass.Other => text.T(Strings.AnalyzePassOther),
                    _ => text.T(Strings.AnalyzeUnknown),
                },
            });
            arrows.Add(new PassArrow(p.EventId, p.VideoId, p.Frame, start.X, start.Y, endX, endY, cls, tip));
        }

        return new PassMapData(length, width, assumed, arrows, passes.Count, noStart, noEnd, result.PassNetwork.Edges.IsKnown);
    }

    /// <summary>The attacking directions the match has, to tell why a known place could not be turned.</summary>
    private sealed class Directions
    {
        private readonly HashSet<(int Period, Guid Team)> _known;

        public Directions(TagStatsInput input) =>
            _known = input.AttackingDirections.Where(d => d.Direction.IsKnown).Select(d => (d.PeriodIndex, d.TeamId)).ToHashSet();

        /// <summary>True when the direction of the team in that half is known.</summary>
        public bool IsKnown(Known<int> period, Known<Guid> team) => period.TryGetValue(out var p) && team.TryGetValue(out var t) && _known.Contains((p, t));
    }

    private static string Where(Known<int> period, long frame, Text text) =>
        text.F(
            Strings.AnalyzeTipTime,
            period.TryGetValue(out var h) ? text.F(Strings.AnalyzeHalfShort, Text.N(h)) : text.T(Strings.AnalyzeUnknown),
            Text.N(frame));

    private static string NameOf(Known<Guid> id, IReadOnlyDictionary<Guid, string> names, Text text) =>
        id.TryGetValue(out var v) ? (names.TryGetValue(v, out var n) ? n : text.T(Strings.AnalyzeUnknown)) : text.T(Strings.AnalyzeUnknown);

    // ------------------------------------------------------------------ event table

    private static EventRowItem RowItem(EventRow r, Directions directions, Text text)
    {
        var unknown = text.T(Strings.AnalyzeUnknown);

        string Or(Known<string> k) => k.TryGetValue(out var v) ? v : unknown;

        string Point(PitchPointPair pair) =>
            pair.AttackLeftToRight.TryGetValue(out var p)
                ? p.X.ToString("0.0", text.Culture) + ", " + p.Y.ToString("0.0", text.Culture)
                : pair.Raw.IsKnown ? text.T(directions.IsKnown(r.PeriodIndex, r.TeamId) ? Strings.AnalyzeLocNoPitchSize : Strings.AnalyzeLocNoDirection) : unknown;

        var label = text.Culture.TwoLetterISOLanguageName == "th"
            ? (r.LabelTh.TryGetValue(out var th) ? th : r.Code)
            : (r.LabelEn.TryGetValue(out var en) ? en : r.Code);
        return new EventRowItem(
            r,
            r.PeriodIndex.TryGetValue(out var half) ? Text.N(half) : unknown,
            Or(r.PeriodClock),
            Text.N(r.Frame),
            Or(r.TeamName),
            Or(r.PlayerName),
            label,
            r.ActionKind.TryGetValue(out var kind) ? KindLabel(kind, text) : unknown,
            Or(r.Outcome),
            Point(r.Location),
            Point(r.EndLocation),
            text.T(SourceKey(r.Source)),
            r.TimeQuality.TryGetValue(out var q) ? text.T(q == TimeQuality.FrameVerified ? Strings.AnalyzeQualityVerified : Strings.AnalyzeQualityTagged) : unknown);
    }

    private static string SourceKey(Source source) => source switch
    {
        Source.Human => Strings.AnalyzeSourceHuman,
        Source.Cv => Strings.AnalyzeSourceCv,
        Source.Interpolated => Strings.AnalyzeSourceInterpolated,
        Source.Inferred => Strings.AnalyzeSourceInferred,
        _ => Strings.AnalyzeSourceImported,
    };

    private static List<EventRowItem> SortRows(List<EventRowItem> rows, EventSortKey key, bool descending, CultureInfo culture)
    {
        if (key == EventSortKey.Time)
        {
            if (descending)
            {
                rows.Reverse();
            }

            return rows;
        }

        var compare = StringComparer.Create(culture, ignoreCase: true);
        return key switch
        {
            EventSortKey.Half => ByNumber(rows, r => r.Source.PeriodIndex.TryGetValue(out var h) ? h : null, descending),
            EventSortKey.Frame => ByNumber(rows, r => r.Source.Frame, descending),
            EventSortKey.Clock => ByText(rows, r => r.Source.PeriodClock.TryGetValue(out var c) ? c : null, compare, descending),
            EventSortKey.Team => ByText(rows, r => r.Source.TeamName.TryGetValue(out var v) ? v : null, compare, descending),
            EventSortKey.Player => ByText(rows, r => r.Source.PlayerName.TryGetValue(out var v) ? v : null, compare, descending),
            EventSortKey.Label => ByText(rows, r => r.Label, compare, descending),
            EventSortKey.Kind => ByText(rows, r => r.Source.ActionKind.TryGetValue(out var v) ? r.Kind : null, compare, descending),
            _ => ByText(rows, r => r.Source.Outcome.TryGetValue(out var v) ? v : null, compare, descending),
        };
    }

    // UNKNOWN (null) always goes last, whichever way the column is sorted; equal values keep the order of the calculator (the sorts are stable).
    private static List<EventRowItem> ByNumber(List<EventRowItem> rows, Func<EventRowItem, long?> key, bool descending)
    {
        var known = rows.Where(r => key(r) is not null);
        var ordered = descending ? known.OrderByDescending(r => key(r)) : known.OrderBy(r => key(r));
        return [.. ordered, .. rows.Where(r => key(r) is null)];
    }

    private static List<EventRowItem> ByText(List<EventRowItem> rows, Func<EventRowItem, string?> key, StringComparer compare, bool descending)
    {
        var known = rows.Where(r => key(r) is not null);
        var ordered = descending ? known.OrderByDescending(key, compare) : known.OrderBy(key, compare);
        return [.. ordered, .. rows.Where(r => key(r) is null)];
    }

    // ------------------------------------------------------------------ filter options

    private static List<FilterOption<int>> PeriodOptions(TagStatsResult result, Text text)
    {
        var groups = result.ByPeriod();
        var options = new List<FilterOption<int>> { new("all", text.F(Strings.AnalyzeOptionAllPeriods, Text.N(result.Diagnostics.EventsCounted)), Selector.Any<int>()) };
        foreach (var g in groups)
        {
            if (g.PeriodIndex.TryGetValue(out var index))
            {
                options.Add(new FilterOption<int>("p:" + index.ToString(CultureInfo.InvariantCulture), text.F(Strings.AnalyzeOptionPeriod, Text.N(index), Text.N(g.Stats.EventCount)), Selector.Is(index)));
            }
            else
            {
                options.Add(new FilterOption<int>("p:unknown", text.F(Strings.AnalyzeOptionPeriodUnknown, Text.N(g.Stats.EventCount)), Selector.UnknownOnly<int>()));
            }
        }

        return options;
    }

    private static List<FilterOption<Guid>> TeamOptions(TagStatsResult result, TagStatsFilter filter, Text text)
    {
        var groups = result.ByTeam(filter.Period);
        var options = new List<FilterOption<Guid>> { new("all", text.F(Strings.AnalyzeOptionAllTeams, Text.N(groups.Sum(g => g.Stats.EventCount))), Selector.Any<Guid>()) };
        foreach (var g in groups)
        {
            if (g.TeamId.TryGetValue(out var id))
            {
                var name = g.Name.TryGetValue(out var n) ? n : text.T(Strings.AnalyzeCardTeamMissing);
                options.Add(new FilterOption<Guid>("t:" + id.ToString("N"), name + " (" + Text.N(g.Stats.EventCount) + ")", Selector.Is(id)));
            }
            else
            {
                options.Add(new FilterOption<Guid>("t:unknown", text.F(Strings.AnalyzeOptionTeamUnknown, Text.N(g.Stats.EventCount)), Selector.UnknownOnly<Guid>()));
            }
        }

        return options;
    }

    private static List<FilterOption<Guid>> PlayerOptions(TagStatsResult result, TagStatsFilter filter, IReadOnlyList<TeamStatsGroup> groups, Text text)
    {
        var shown = groups.Where(g => Matches(filter.Team, g.TeamId)).ToList();
        var options = new List<FilterOption<Guid>> { new("all", text.F(Strings.AnalyzeOptionAllPlayers, Text.N(shown.Sum(g => g.Stats.EventCount))), Selector.Any<Guid>()) };
        var noPlayer = 0;
        foreach (var g in shown)
        {
            foreach (var p in g.Players)
            {
                if (p.PlayerId.TryGetValue(out var id))
                {
                    var name = p.DisplayName.TryGetValue(out var n) ? n : text.F(Strings.AnalyzeOptionPlayerUnlisted, id.ToString("N")[..8]);
                    var label = shown.Count > 1 && g.Name.TryGetValue(out var team) ? name + " - " + team : name;
                    options.Add(new FilterOption<Guid>("pl:" + id.ToString("N"), label + " (" + Text.N(p.Stats.EventCount) + ")", Selector.Is(id)));
                }
                else
                {
                    noPlayer += p.Stats.EventCount;
                }
            }
        }

        options.Add(new FilterOption<Guid>("pl:none", text.F(Strings.AnalyzeOptionNoPlayer, Text.N(noPlayer)), Selector.UnknownOnly<Guid>()));
        return options;
    }

    private sealed class Text(Func<string, string> t, CultureInfo culture)
    {
        public CultureInfo Culture { get; } = culture;

        public string T(string key) => t(key);

        public string F(string key, params object?[] args) => string.Format(Culture, t(key), args);

        public static string N(long value) => value.ToString(CultureInfo.InvariantCulture);
    }
}
