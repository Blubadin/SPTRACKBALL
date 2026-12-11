using System.Globalization;
using Sptb.Analytics.Tagging;
using Sptb.Analytics.Tests.Tracking;
using Sptb.Analytics.Tracking;
using Sptb.Desktop.Analyze;
using Sptb.Desktop.Localization;
using Sptb.Desktop.Resources;
using Sptb.Domain;
using Xunit;
using static Sptb.Analytics.Tests.Tagging.TagFixtures;
using static Sptb.Analytics.Tests.Tracking.TrackFixtures;

namespace Sptb.Desktop.Tests;

/// <summary>
/// T21b: the "from tracks" tab of the Analyze page. Every number on it must equal what <see cref="TrackStatsCalculator"/> says for the same filter (the tab never calculates a statistic),
/// UNKNOWN is shown as a dash with its reason, and an older calculation never replaces a newer one. The data is a small match built with the T21a fixtures.
/// </summary>
public sealed class TrackAnalyzeViewModelTests
{
    private static string Dash => TrackAnalyzeViewBuilder.Dash;

    private static CultureInfo Culture => Loc.Instance.Culture;

    /// <summary>
    /// Home: Hanna (track 1 in half 1, track 7 in half 2 - one subject with two tracks), the keeper Hugo, a track with no player. Away: Anna, Axel (half 2), and a referee with no team.
    /// </summary>
    internal static TrackStatsInput Data()
    {
        var t1 = MakeTrack(1, player: K(H1));
        var t2 = MakeTrack(2, role: K(TrackRole.Goalkeeper), player: K(H2));
        var t3 = MakeTrack(3, team: K(Away), player: K(A1));
        var t4 = MakeTrack(4, team: K(Away), player: K(A2), video: V2);
        var t5 = MakeTrack(5, team: U<Guid>(), role: K(TrackRole.Referee));
        var t6 = MakeTrack(6);
        var t7 = MakeTrack(7, player: K(H1), video: V2);
        return TrackFixtures.Input(
        [
            With(t1, Points(t1, 0, 3000, i => (50 + (30 * Math.Sin(i / 150.0)), 20))),
            With(t2, Stand(t2, 0, 4000, 5, 34)),
            With(t3, Points(t3, 0, 3000, i => (60, 34 + (20 * Math.Sin(i / 120.0))))),
            With(t4, Points(t4, 0, 3000, i => (70 + (20 * Math.Cos(i / 130.0)), 40))),
            With(t5, Points(t5, 0, 2000, i => (52 + (10 * Math.Sin(i / 100.0)), 34))),
            With(t6, Run(t6, 500, 1000, 10, 50, 3)),
            With(t7, Points(t7, 0, 1000, i => (40 + (25 * Math.Sin(i / 90.0)), 30))),
        ]);
    }

    private static TrackAnalyzeLoaded Loaded(TrackStatsInput input) => new(input, TrackAnalyzeSettingsValues.Default);

    private static async Task<TrackAnalyzeViewModel> ActiveAsync(TrackStatsInput? input = null, Func<TrackStatsInput, TrackStatsOptions, TrackStatsResult>? compute = null)
    {
        var data = input ?? Data();
        var vm = new TrackAnalyzeViewModel(null, () => Loaded(data), compute);
        await vm.ActivateAsync();
        return vm;
    }

    private static async Task SelectAsync<T>(TrackAnalyzeViewModel vm, IEnumerable<FilterOption<T>> options, string key, Action<FilterOption<T>> assign)
        where T : struct
    {
        var option = options.FirstOrDefault(o => o.Key == key);
        Assert.NotNull(option);
        assign(option);
        await vm.WhenIdleAsync();
    }

    // ------------------------------------------------------------------ expected texts (made here, from the library's numbers)

    private static string Num(Known<double> k, string format) => k.TryGetValue(out var v) ? v.ToString(format, Culture) : Dash;

    private static string Clock(double seconds)
    {
        var span = TimeSpan.FromSeconds((long)Math.Round(seconds, MidpointRounding.AwayFromZero));
        return span.TotalHours >= 1
            ? string.Create(CultureInfo.InvariantCulture, $"{(long)span.TotalHours}:{span.Minutes:00}:{span.Seconds:00}")
            : string.Create(CultureInfo.InvariantCulture, $"{span.Minutes}:{span.Seconds:00}");
    }

    /// <summary>The numbers of a row (observed time, coverage, distance, five zones, top speed, sprints) as the library gives them.</summary>
    private static string Signature(GroupStats g)
    {
        var p = g.Physical;
        var parts = new List<string>
        {
            Clock(g.Coverage.ObservedSeconds),
            g.Coverage.FractionOfWindow.TryGetValue(out var f) ? (f * 100).ToString("0", Culture) + "%" : Dash,
            Num(p.TotalMetres, "N0"),
        };
        parts.AddRange(p.Zones.Select(z => Num(z.Metres, "N0")));
        parts.Add(Num(p.MaxSpeedKmh, "0.0"));
        parts.Add(p.Sprints.TryGetValue(out var s) ? s.ToString(CultureInfo.InvariantCulture) : Dash);
        return string.Join("|", parts);
    }

    private static string Signature(TrackTableRow row) => string.Join("|", row.Cells.Skip(2).Select(c => c.Text));

    private static void AssertEqualsCalculator(TrackAnalyzeViewModel vm, TrackStatsInput input, TrackStatsFilter filter, string where)
    {
        var expected = TrackStatsCalculator.Compute(input with { Filter = filter }, TrackStatsOptions.Default);
        var subjects = expected.Subjects.Select(s => Signature(s.Total)).Order(StringComparer.Ordinal).ToList();
        var actual = vm.View.Rows.Where(r => !r.IsTeamTotal).Select(Signature).Order(StringComparer.Ordinal).ToList();
        Assert.True(subjects.SequenceEqual(actual), $"{where}: subjects\nexpected {string.Join(" ; ", subjects)}\nactual   {string.Join(" ; ", actual)}");
        var teams = expected.Teams.Select(t => Signature(t.Total)).Order(StringComparer.Ordinal).ToList();
        var actualTeams = vm.View.Rows.Where(r => r.IsTeamTotal).Select(Signature).Order(StringComparer.Ordinal).ToList();
        Assert.True(teams.SequenceEqual(actualTeams), $"{where}: team totals\nexpected {string.Join(" ; ", teams)}\nactual   {string.Join(" ; ", actualTeams)}");
        Assert.Equal(expected.Diagnostics.TracksUsed, vm.View.Coverage.TracksUsed);
        Assert.Equal(expected.Diagnostics.TracksExcludedRole, vm.View.Coverage.TracksExcludedRole);
    }

    // ------------------------------------------------------------------ the numbers equal the calculator for every filter

    public static TheoryData<string> FilterCases => new() { "all", "half1", "half2", "window", "home", "away", "teamUnknown", "player", "noPlayer", "referees", "half2+away+referees", "half1+home+hanna" };

    private static TrackStatsFilter Explicit(string name) => name switch
    {
        "all" => TrackStatsFilter.All,
        "half1" => new TrackStatsFilter { Period = Selector.Is(1) },
        "half2" => new TrackStatsFilter { Period = Selector.Is(2) },
        "window" => new TrackStatsFilter { Period = Selector.Is(1), Window = new TrackTimeWindow(V1, new FrameSpan(0, 1499)) },
        "home" => new TrackStatsFilter { Team = Selector.Is(Home) },
        "away" => new TrackStatsFilter { Team = Selector.Is(Away) },
        "teamUnknown" => new TrackStatsFilter { Team = Selector.UnknownOnly<Guid>(), Roles = [TrackRole.Player, TrackRole.Goalkeeper, TrackRole.Referee] },
        "player" => new TrackStatsFilter { Player = Selector.Is(H1) },
        "noPlayer" => new TrackStatsFilter { Player = Selector.UnknownOnly<Guid>() },
        "referees" => new TrackStatsFilter { Roles = [TrackRole.Player, TrackRole.Goalkeeper, TrackRole.Referee] },
        "half2+away+referees" => new TrackStatsFilter { Period = Selector.Is(2), Team = Selector.Is(Away), Roles = [TrackRole.Player, TrackRole.Goalkeeper, TrackRole.Referee] },
        "half1+home+hanna" => new TrackStatsFilter { Period = Selector.Is(1), Team = Selector.Is(Home), Player = Selector.Is(H1) },
        _ => throw new ArgumentOutOfRangeException(nameof(name)),
    };

    private static async Task ApplyAsync(TrackAnalyzeViewModel vm, string name)
    {
        foreach (var part in name.Split('+'))
        {
            switch (part)
            {
                case "half1": await SelectAsync(vm, vm.PeriodOptions, "p:1", o => vm.SelectedPeriod = o); break;
                case "half2": await SelectAsync(vm, vm.PeriodOptions, "p:2", o => vm.SelectedPeriod = o); break;
                case "window":
                    await SelectAsync(vm, vm.PeriodOptions, "p:1", o => vm.SelectedPeriod = o);
                    vm.WindowStartText = "0";
                    vm.WindowEndText = "1";
                    await vm.WhenIdleAsync();
                    break;
                case "home": await SelectAsync(vm, vm.TeamOptions, "t:" + Home.ToString("N"), o => vm.SelectedTeam = o); break;
                case "away": await SelectAsync(vm, vm.TeamOptions, "t:" + Away.ToString("N"), o => vm.SelectedTeam = o); break;
                case "teamUnknown": await SelectAsync(vm, vm.TeamOptions, "t:unknown", o => vm.SelectedTeam = o); vm.IncludeReferees = true; await vm.WhenIdleAsync(); break;
                case "player": await SelectAsync(vm, vm.PlayerOptions, "pl:" + H1.ToString("N"), o => vm.SelectedPlayer = o); break;
                case "hanna": await SelectAsync(vm, vm.PlayerOptions, "pl:" + H1.ToString("N"), o => vm.SelectedPlayer = o); break;
                case "noPlayer": await SelectAsync(vm, vm.PlayerOptions, "pl:none", o => vm.SelectedPlayer = o); break;
                case "referees": vm.IncludeReferees = true; await vm.WhenIdleAsync(); break;
                case "all": break;
                default: throw new ArgumentOutOfRangeException(nameof(name));
            }
        }
    }

    [Theory]
    [MemberData(nameof(FilterCases))]
    public Task Every_number_equals_what_the_calculator_says_for_the_filter(string name) => Sta.RunAsync(async () =>
    {
        var input = Data();
        using var vm = await ActiveAsync(input);
        await ApplyAsync(vm, name);
        AssertEqualsCalculator(vm, input, Explicit(name), name);
        Assert.NotEmpty(vm.View.Rows); // a filter that shows nothing would make the comparison empty and prove nothing
    });

    [Fact]
    public Task Referees_are_left_out_by_default_and_counted_when_asked() => Sta.RunAsync(async () =>
    {
        var input = Data();
        using var vm = await ActiveAsync(input);
        var without = vm.View.Rows.Count(r => !r.IsTeamTotal);
        Assert.Equal(1, vm.View.Coverage.TracksExcludedRole);
        vm.IncludeReferees = true;
        await vm.WhenIdleAsync();
        Assert.Equal(without + 1, vm.View.Rows.Count(r => !r.IsTeamTotal));
        Assert.Equal(0, vm.View.Coverage.TracksExcludedRole);
        Assert.Contains(TrackRole.Referee, vm.Filter.Roles!);
    });

    [Fact]
    public Task The_team_filter_limits_the_players_that_can_be_chosen() => Sta.RunAsync(async () =>
    {
        using var vm = await ActiveAsync();
        var all = vm.PlayerOptions.Count;
        await SelectAsync(vm, vm.TeamOptions, "t:" + Away.ToString("N"), o => vm.SelectedTeam = o);
        Assert.True(vm.PlayerOptions.Count < all);
        Assert.DoesNotContain(vm.PlayerOptions, o => o.Key == "pl:" + H1.ToString("N"));
        Assert.Contains(vm.PlayerOptions, o => o.Key == "pl:" + A1.ToString("N"));
    });

    [Fact]
    public Task A_time_window_needs_one_half_and_a_valid_range_and_says_so() => Sta.RunAsync(async () =>
    {
        var input = Data();
        using var vm = await ActiveAsync(input);
        var before = vm.View;

        vm.WindowStartText = "5";
        await vm.WhenIdleAsync();
        Assert.True(vm.HasWindowError);
        Assert.Equal(Loc.Instance.Get(Strings.TrackAnalyzeWindowNeedsHalf), vm.WindowErrorText);
        Assert.Same(before, vm.View); // nothing was calculated with a made-up window

        await SelectAsync(vm, vm.PeriodOptions, "p:1", o => vm.SelectedPeriod = o);
        Assert.True(vm.HasWindowError); // minute 5 of a half that is 2 minutes 40 long
        Assert.Equal(Loc.Instance.Get(Strings.TrackAnalyzeWindowInvalid), vm.WindowErrorText);

        vm.WindowStartText = "1";
        vm.WindowEndText = "2";
        await vm.WhenIdleAsync();
        Assert.False(vm.HasWindowError);
        AssertEqualsCalculator(vm, input, new TrackStatsFilter { Period = Selector.Is(1), Window = new TrackTimeWindow(V1, new FrameSpan(1500, 2999)) }, "minute 1 to 2 of half 1");
    });

    [Theory]
    [InlineData("-1", "3")]
    [InlineData("3", "2")]
    [InlineData("abc", "")]
    public Task An_invalid_time_window_is_refused_with_a_message(string start, string end) => Sta.RunAsync(async () =>
    {
        using var vm = await ActiveAsync();
        await SelectAsync(vm, vm.PeriodOptions, "p:1", o => vm.SelectedPeriod = o);
        var before = vm.View;
        vm.WindowStartText = start;
        vm.WindowEndText = end;
        await vm.WhenIdleAsync();
        Assert.True(vm.HasWindowError);
        Assert.Equal(Loc.Instance.Get(Strings.TrackAnalyzeWindowInvalid), vm.WindowErrorText);
        Assert.Same(before, vm.View);
    });

    [Fact]
    public void The_window_is_made_from_minutes_of_the_half_and_the_frame_rate_of_its_video()
    {
        var input = Data();
        var (filter, error) = TrackAnalyzeViewModel.BuildFilter(input, Selector.Is(2), default, default, "1", "2", false);
        Assert.Null(error);
        Assert.Equal(new TrackTimeWindow(V2, new FrameSpan(1500, 2999)), filter!.Window);

        var (open, _) = TrackAnalyzeViewModel.BuildFilter(input, Selector.Is(1), default, default, "", "1", false);
        Assert.Equal(new TrackTimeWindow(V1, new FrameSpan(0, 1499)), open!.Window);

        var (past, pastError) = TrackAnalyzeViewModel.BuildFilter(input, Selector.Is(1), default, default, "100", "", false);
        Assert.Null(past);
        Assert.Equal(Strings.TrackAnalyzeWindowInvalid, pastError);

        var noHalf = input with { Periods = [MakePeriod(1, V1, U<long>(), U<long>())] };
        Assert.Equal(Strings.TrackAnalyzeWindowUnknownHalf, TrackAnalyzeViewModel.BuildFilter(noHalf, Selector.Is(1), default, default, "0", "1", false).ErrorKey);
        Assert.Equal(Strings.TrackAnalyzeWindowNeedsHalf, TrackAnalyzeViewModel.BuildFilter(input, default, default, default, "0", "1", false).ErrorKey);
    }

    // ------------------------------------------------------------------ UNKNOWN is visible

    [Fact]
    public Task Without_a_calibration_every_physical_number_is_a_dash_with_its_reason_never_a_zero() => Sta.RunAsync(async () =>
    {
        var t1 = MakeTrack(1, player: K(H1));
        var points = Points(t1, 0, 500, _ => (0, 0)).Select(p => p with { Pitch = U<PitchPoint>(UnknownReason.NoCalibration) }).ToList();
        using var vm = await ActiveAsync(TrackFixtures.Input([With(t1, points)]));
        var row = vm.View.Rows.First(r => !r.IsTeamTotal);
        var reason = Loc.Instance.Get(Strings.TrackAnalyzeReasonNoCalibration);
        foreach (var index in new[] { 4, 5, 6, 7, 8, 9, 10 })
        {
            Assert.Equal(Dash, row.Cells[index].Text);
            Assert.True(row.Cells[index].IsUnknown);
            Assert.Contains(reason, row.Cells[index].Tip, StringComparison.Ordinal);
        }

        Assert.DoesNotContain(vm.View.Rows.SelectMany(r => r.Cells), c => c.Text == "0" && c.IsUnknown);
        Assert.Equal(500, vm.View.Coverage.NoPitchNoCalibration);
        Assert.NotNull(vm.Heatmap.UnknownText);
        Assert.Null(vm.Heatmap.Data);
    });

    [Fact]
    public Task An_unknown_pitch_size_is_said_on_the_status_line_and_the_mean_map_has_no_dots() => Sta.RunAsync(async () =>
    {
        var input = Data();
        input = input with { Match = MakeMatch(U<double>(), U<double>()) };
        using var vm = await ActiveAsync(input);
        Assert.EndsWith(Loc.Instance.Get(Strings.TrackAnalyzePitchUnknown), vm.StatusText, StringComparison.Ordinal);
        Assert.NotNull(vm.MeanPositions.UnknownText);
        Assert.Empty(vm.MeanPositions.Dots);
    });

    [Fact]
    public Task Unknown_halves_give_an_unknown_coverage_and_the_minutes_outside_the_halves_stay_visible() => Sta.RunAsync(async () =>
    {
        var input = Data() with { Periods = [], AttackingDirections = [] };
        using var vm = await ActiveAsync(input);
        var row = vm.View.Rows.First(r => !r.IsTeamTotal);
        Assert.Equal(Dash, row.Cells[3].Text);
        Assert.True(row.Cells[3].IsUnknown);
        var why = TrackStatsCalculator.Compute(input).Subjects[0].Total.Coverage.FractionOfWindow.Reason!.Value; // the library's own reason, shown as text
        Assert.Contains(TrackAnalyzeViewBuilder.ReasonText(key => Loc.Instance.Get(key), why), row.Cells[3].Tip, StringComparison.Ordinal);
        Assert.Contains(vm.PeriodOptions, o => o.Key == "p:unknown");
        AssertEqualsCalculator(vm, input, TrackStatsFilter.All, "no halves");
    });

    [Fact]
    public Task The_team_shape_never_joins_a_line_across_unknown_instants_and_the_summary_counts_them() => Sta.RunAsync(async () =>
    {
        // Eight home tracks; one is not seen for 20 s, so the team has 7 players and the shape is UNKNOWN there (MinPlayersForShape = 8).
        var tracks = new List<TrackWithPoints>();
        for (var n = 1; n <= 8; n++)
        {
            var t = MakeTrack(n);
            var gone = n == 8 ? Enumerable.Range(1000, 500).ToHashSet() : [];
            var pts = Points(t, 0, 3000, i => (20 + (n * 8), 10 + (n * 5) + (3 * Math.Sin(i / 100.0)))).Where(p => !gone.Contains((int)p.Frame)).ToList();
            tracks.Add(With(t, pts));
        }

        var input = TrackFixtures.Input(tracks);
        using var vm = await ActiveAsync(input);
        var series = vm.Shape.Data!.Series.Single(s => s.TeamIndex == 0);
        var unknown = series.Points.Where(p => p.Y is null).ToList();
        Assert.NotEmpty(unknown);
        var expected = TrackStatsCalculator.Compute(input).TeamShapes.Single(t => t.TeamId == Home);
        Assert.Equal(expected.Samples.Count(s => !s.Width.IsKnown), unknown.Count);

        var runs = ShapeRuns.Of(series.Points, vm.Shape.Data.GapSeconds);
        Assert.True(runs.Count >= 2, "the line must be cut where the shape is UNKNOWN");
        foreach (var run in runs)
        {
            Assert.All(run, p => Assert.NotNull(p.Y));
            var firstUnknown = unknown.Min(p => p.X);
            var lastUnknown = unknown.Max(p => p.X);
            Assert.False(run[0].X < firstUnknown && run[^1].X > lastUnknown, "a run spans the unknown instants");
        }

        Assert.Contains(expected.Summary.InstantsKnown.ToString(CultureInfo.InvariantCulture), vm.Shape.StatusText, StringComparison.Ordinal);
    });

    [Fact]
    public void A_line_is_cut_at_an_unknown_value_and_at_a_gap_in_time_and_a_lone_point_is_a_run_of_one()
    {
        static ShapePoint P(double x, double? y) => new(x, y, V1, (long)(x * 25), "t");
        var points = new[] { P(0, 1), P(1, 2), P(2, null), P(3, 3), P(4, 4), P(10, 5), P(20, 6), P(21, 7) };
        var runs = ShapeRuns.Of(points, 1.5);
        Assert.Equal([2, 2, 1, 2], runs.Select(r => r.Count));
        Assert.Empty(ShapeRuns.Of([P(0, null), P(1, null)], 1.5));
        Assert.Empty(ShapeRuns.Of([], 1.5));
    }

    [Fact]
    public Task The_coverage_bar_shows_the_real_numbers_of_the_library() => Sta.RunAsync(async () =>
    {
        var input = Data();
        using var vm = await ActiveAsync(input);
        var expected = TrackStatsCalculator.Compute(input);
        var c = vm.Coverage;
        Assert.Equal(expected.Subjects.Sum(s => s.Total.Physical.NoSpeedSeconds), c.NoSpeedSeconds, 9);
        Assert.Equal(expected.Subjects.Sum(s => s.Total.Physical.HeldEdgeSeconds), c.HeldEdgeSeconds, 9);
        Assert.Equal(expected.Subjects.Sum(s => s.Total.Physical.DistanceBelowStationaryMetres), c.DistanceBelowStationaryMetres, 9);
        Assert.Equal(expected.Options.StationaryBelowKmh, c.ZoneDeadbandKmh, 9);
        Assert.Equal(expected.Subjects.Sum(s => s.Total.Coverage.PointsGiven), c.PointsGiven);
        Assert.Equal(expected.Subjects.Sum(s => s.Total.Coverage.Dropped.PointsDropped), c.PointsDropped);
        Assert.True(c.NoSpeedSeconds > 0 || c.HeldEdgeSeconds > 0, "the fixture should have edge or no-speed seconds so this test means something");
        Assert.Contains(c.NoSpeedSeconds.ToString("0.0", Culture), c.SummaryText, StringComparison.Ordinal);
        Assert.Contains(expected.Options.StationaryBelowKmh.ToString("0.##", Culture), c.SummaryText, StringComparison.Ordinal);
        Assert.Equal(Loc.Instance.Get(Strings.TrackAnalyzeLimitations), c.LimitationsText);
        Assert.False(string.IsNullOrWhiteSpace(c.LimitationsText));
    });

    // ------------------------------------------------------------------ table order, mean positions, heatmap

    private static IEnumerable<List<TrackTableRow>> Groups(TrackAnalyzeViewModel vm)
    {
        var group = new List<TrackTableRow>();
        foreach (var row in vm.Rows)
        {
            if (row.IsTeamTotal)
            {
                yield return group;
                group = [];
            }
            else
            {
                group.Add(row);
            }
        }
    }

    [Fact]
    public Task Sorting_puts_unknown_last_in_both_directions_inside_each_team_and_the_default_order_comes_back() => Sta.RunAsync(async () =>
    {
        // Home: two tracks with a position and one with no calibration (distance UNKNOWN); the order of the library puts the unknown one in the middle.
        var a = MakeTrack(1);
        var b = MakeTrack(2);
        var c = MakeTrack(3);
        var unknownPoints = Points(b, 0, 500, _ => (0, 0)).Select(p => p with { Pitch = U<PitchPoint>(UnknownReason.NoCalibration) }).ToList();
        var input = TrackFixtures.Input([With(a, Run(a, 0, 500, 10, 20, 2)), With(b, unknownPoints), With(c, Run(c, 0, 500, 10, 30, 4))]);
        using var vm = await ActiveAsync(input);
        var defaultOrder = vm.Rows.Select(r => r.Key).ToList();

        vm.SortCommand.Execute("Distance");
        await vm.WhenIdleAsync();
        var ascending = Groups(vm).First().Select(r => r.SortValues[4]).ToList();
        Assert.Equal([true, true, false], ascending.Select(v => v.HasValue));
        Assert.True(ascending[0] < ascending[1]);

        vm.SortCommand.Execute("Distance");
        await vm.WhenIdleAsync();
        var descending = Groups(vm).First().Select(r => r.SortValues[4]).ToList();
        Assert.True(vm.SortDescending);
        Assert.Equal([true, true, false], descending.Select(v => v.HasValue));
        Assert.True(descending[0] > descending[1]);
        Assert.Equal(ascending[1], descending[0]);

        vm.SortCommand.Execute("Distance");
        await vm.WhenIdleAsync();
        Assert.Equal(TrackSortKey.Default, vm.SortKey);
        Assert.Equal(defaultOrder, vm.Rows.Select(r => r.Key).ToList());
        Assert.Equal(1, vm.ComputeCount); // sorting never calculates again
    });

    [Fact]
    public Task Rows_come_in_team_groups_with_the_team_total_after_each_group_and_have_ids() => Sta.RunAsync(async () =>
    {
        using var vm = await ActiveAsync();
        var rows = vm.Rows;
        var totals = rows.Select((r, i) => (r, i)).Where(x => x.r.IsTeamTotal).Select(x => x.i).ToList();
        Assert.Equal(TrackStatsCalculator.Compute(Data()).Teams.Count, totals.Count);
        Assert.Equal(rows.Count - 1, totals[^1]);
        Assert.Equal(rows.Count, rows.Select(r => r.RowId).Distinct().Count());
        Assert.All(rows, r => Assert.StartsWith("Analyze.Track.Row", r.RowId, StringComparison.Ordinal));
    });

    [Fact]
    public Task A_person_seen_for_too_little_is_faded_and_the_threshold_is_a_setting() => Sta.RunAsync(async () =>
    {
        var input = Data();
        using var vm = await ActiveAsync(input);
        var expected = TrackStatsCalculator.Compute(input);
        var low = expected.Subjects.Count(s => s.Total.Coverage.FractionOfWindow.TryGetValue(out var f) && f < 0.30);
        Assert.Equal(low, vm.Rows.Count(r => r.IsLowCoverage));
        Assert.Equal(low, vm.MeanPositions.Dots.Count(d => d.Faded && d.Label != "◆"));
        Assert.All(vm.MeanPositions.Dots.Where(d => d.Faded), d => Assert.EndsWith("*", d.Label, StringComparison.Ordinal));

        vm.CoveragePercentText = "100";
        await vm.ApplySettingsAsync();
        await vm.WhenIdleAsync();
        Assert.True(vm.Rows.Count(r => r.IsLowCoverage) >= low);
        Assert.Equal(1.0, vm.Settings.CoverageMinFraction, 9);
    });

    [Fact]
    public Task The_heatmap_is_the_libraries_grid_and_the_choices_are_teams_then_people() => Sta.RunAsync(async () =>
    {
        var input = Data();
        using var vm = await ActiveAsync(input);
        var expected = TrackStatsCalculator.Compute(input);
        Assert.StartsWith("t:", vm.HeatmapChoices[0].Key, StringComparison.Ordinal);
        var first = expected.Teams[0].Total.Heatmap.Value;
        var data = vm.Heatmap.Data!;
        Assert.Equal(first.Columns, data.Columns);
        Assert.Equal(first.Seconds, data.Seconds);
        Assert.Equal(first.Seconds.Max(), data.MaxSeconds);

        var player = vm.HeatmapChoices.First(c => c.Key == "pl:" + H1.ToString("N"));
        vm.SelectedHeatmap = player;
        await vm.WhenIdleAsync();
        var hanna = expected.Subjects.First(s => s.PlayerId == H1).Total.Heatmap.Value;
        Assert.Equal(hanna.Seconds, vm.Heatmap.Data!.Seconds);
        Assert.Equal(1, vm.ComputeCount); // a different choice builds the view again, it does not calculate again
    });

    [Fact]
    public Task Mean_positions_are_the_attack_left_to_right_positions_with_the_shirt_number_or_a_mark() => Sta.RunAsync(async () =>
    {
        var input = Data();
        var h1 = input.Players.First(p => p.Id == H1) with { ShirtNumber = K(9) };
        using var vm = await ActiveAsync(input with { Players = [h1, .. input.Players.Where(p => p.Id != H1)] });
        var expected = TrackStatsCalculator.Compute(input);
        var hanna = expected.Subjects.First(s => s.PlayerId == H1).Total.MeanPositionAttackLeftToRight.Value;
        var dot = vm.MeanPositions.Dots.First(d => d.Label.StartsWith('9'));
        Assert.Equal(hanna.X, dot.X, 9);
        Assert.Equal(hanna.Y, dot.Y, 9);
        Assert.Contains(vm.MeanPositions.Dots, d => d.Label.StartsWith(Loc.Instance.Get(Strings.TrackAnalyzeMeanTrackMark), StringComparison.Ordinal)); // the track with no player
        Assert.Contains(vm.MeanPositions.Dots, d => d.Label == "◆");
    });
}
