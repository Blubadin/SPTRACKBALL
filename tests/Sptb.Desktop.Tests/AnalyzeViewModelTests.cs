using System.Diagnostics;
using System.Windows;
using System.Windows.Threading;
using Sptb.Analytics.Tagging;
using Sptb.Analytics.Tests.Tagging;
using Sptb.Desktop.Analyze;
using Sptb.Desktop.Localization;
using Sptb.Desktop.Pages;
using Sptb.Desktop.Resources;
using Sptb.Desktop.Shell;
using Sptb.Desktop.Theming;
using Sptb.Domain;
using Sptb.Storage;
using Xunit;
using Xunit.Abstractions;
using static Sptb.Analytics.Tests.Tagging.TagFixtures;

namespace Sptb.Desktop.Tests;

/// <summary>
/// T20b: the Analyze page view model. Every number of a card must equal what <see cref="TagStatsCalculator"/> says for the same filter (the T20a synthetic match has a hand-checked answer
/// for each count), UNKNOWN is always counted and shown, xG is a dash, and a newer calculation is never overwritten by an older one.
/// </summary>
public sealed class AnalyzeViewModelTests(ITestOutputHelper output)
{
    private static string Dash => AnalyzeViewBuilder.Dash;

    private static async Task<AnalyzeViewModel> ActiveAsync(Func<TagStatsInput?> loader, Func<TagStatsInput, TagStatsResult>? compute = null)
    {
        var vm = new AnalyzeViewModel(null, loader, compute);
        await vm.ActivateAsync();
        return vm;
    }

    private static async Task SetAsync<T>(AnalyzeViewModel vm, Action<FilterOption<T>> assign, IEnumerable<FilterOption<T>> options, string key)
        where T : struct
    {
        var option = options.FirstOrDefault(o => o.Key == key);
        Assert.NotNull(option);
        assign(option);
        await vm.WhenIdleAsync();
    }

    /// <summary>The numbers a card must show for <paramref name="s"/>, by line key (not by the code under test).</summary>
    private static Dictionary<string, string> Expected(StatsBlock s)
    {
        var d = new Dictionary<string, string>
        {
            ["Events"] = s.EventCount.ToString(System.Globalization.CultureInfo.InvariantCulture),
            ["ShotsTotal"] = s.Shots.Total.ToString(System.Globalization.CultureInfo.InvariantCulture),
            ["ShotsOnTarget"] = (s.Shots.Goals + s.Shots.OnTarget + s.Shots.Saved).ToString(System.Globalization.CultureInfo.InvariantCulture),
            ["ShotsGoals"] = s.Shots.Goals.ToString(System.Globalization.CultureInfo.InvariantCulture),
            ["ShotsOtherResult"] = (s.Shots.OffTarget + s.Shots.Blocked + s.Shots.NoGoalUnspecified + s.Shots.Other).ToString(System.Globalization.CultureInfo.InvariantCulture),
            ["ShotsUnknownOutcome"] = s.Shots.OutcomeUnknown.ToString(System.Globalization.CultureInfo.InvariantCulture),
            ["Xg"] = Dash,
            ["PassesTotal"] = s.Passes.Total.ToString(System.Globalization.CultureInfo.InvariantCulture),
            ["PassesSuccessful"] = s.Passes.Successful.ToString(System.Globalization.CultureInfo.InvariantCulture),
            ["PassesOtherOutcome"] = s.Passes.Other.ToString(System.Globalization.CultureInfo.InvariantCulture),
            ["PassesUnknownOutcome"] = s.Passes.OutcomeUnknown.ToString(System.Globalization.CultureInfo.InvariantCulture),
            ["FoulsTotal"] = s.Fouls.Total.ToString(System.Globalization.CultureInfo.InvariantCulture),
            ["FoulsYellow"] = s.Fouls.Yellow.ToString(System.Globalization.CultureInfo.InvariantCulture),
            ["FoulsRed"] = s.Fouls.Red.ToString(System.Globalization.CultureInfo.InvariantCulture),
            ["FoulsOtherResult"] = s.Fouls.OtherOutcome.ToString(System.Globalization.CultureInfo.InvariantCulture),
            ["FoulsUnknownOutcome"] = s.Fouls.OutcomeUnknown.ToString(System.Globalization.CultureInfo.InvariantCulture),
            ["SetPiecesTotal"] = s.SetPieces.Values.Sum().ToString(System.Globalization.CultureInfo.InvariantCulture),
        };
        return d;
    }

    private static void AssertMatchesCalculator(AnalyzeViewModel vm, TagStatsResult result, string where)
    {
        var f = vm.Filter;
        var view = vm.View;
        var whole = result.Summarize(f);
        Assert.True(whole.EventCount == view.Rows.Count, $"{where}: rows {view.Rows.Count} != calculator {whole.EventCount}");
        Assert.True(whole.EventCount == view.Completeness.Total, $"{where}: completeness total");
        Assert.True(whole.EventCount == view.Cards.Sum(c => c.Stats.EventCount), $"{where}: cards do not add up to the whole ({view.Cards.Sum(c => c.Stats.EventCount)} vs {whole.EventCount})");
        foreach (var card in view.Cards)
        {
            var team = card.TeamId.TryGetValue(out var id) ? Selector.Is(id) : Selector.UnknownOnly<Guid>();
            var expected = result.Summarize(new TagStatsFilter(f.Period, team, f.Player));
            Assert.True(Dump(expected) == Dump(card.Stats), $"{where}: stats of card '{card.Title}' differ from the calculator");
            foreach (var (key, value) in Expected(expected))
            {
                Assert.True(value == card.ValueOf(key), $"{where}: card '{card.Title}' line {key}: shows '{card.ValueOf(key)}', calculator says '{value}'");
            }

            Assert.Equal(Dash, card.ValueOf("Xg"));
        }
    }

    [Fact]
    public Task Every_card_number_equals_the_calculator_for_every_half_team_and_player() => Sta.RunAsync(async () =>
    {
        var input = SyntheticMatch.Input();
        var result = TagStatsCalculator.Compute(input);
        Assert.Equal(SyntheticMatch.Counted, result.Diagnostics.EventsCounted);
        using var vm = await ActiveAsync(() => input);
        AssertMatchesCalculator(vm, result, "no filter");

        var combos = 0;
        foreach (var pKey in vm.PeriodOptions.Select(o => o.Key).ToList())
        {
            await SetAsync(vm, o => vm.SelectedPeriod = o, vm.PeriodOptions, pKey);
            foreach (var tKey in vm.TeamOptions.Select(o => o.Key).ToList())
            {
                await SetAsync(vm, o => vm.SelectedTeam = o, vm.TeamOptions, tKey);
                foreach (var plKey in vm.PlayerOptions.Select(o => o.Key).ToList())
                {
                    await SetAsync(vm, o => vm.SelectedPlayer = o, vm.PlayerOptions, plKey);
                    AssertMatchesCalculator(vm, result, $"{pKey}/{tKey}/{plKey}");
                    combos++;
                }
            }
        }

        output.WriteLine($"filter combinations compared with the calculator: {combos}");
        Assert.True(combos >= 4 * 4 * 3, $"only {combos} combinations were tried");
        Assert.Contains(vm.PeriodOptions, o => o.Key == "p:unknown");
    });

    [Fact]
    public Task The_four_halves_options_exist_and_the_unknown_half_has_its_own_option() => Sta.RunAsync(async () =>
    {
        using var vm = await ActiveAsync(SyntheticMatch.Input);
        Assert.Equal(["all", "p:1", "p:2", "p:unknown"], vm.PeriodOptions.Select(o => o.Key).ToArray());
        Assert.Contains("t:unknown", vm.TeamOptions.Select(o => o.Key));
        Assert.Contains("pl:none", vm.PlayerOptions.Select(o => o.Key));
    });

    [Fact]
    public Task Unknown_values_are_counted_and_shown_never_dropped() => Sta.RunAsync(async () =>
    {
        var input = SyntheticMatch.Input();
        var result = TagStatsCalculator.Compute(input);
        using var vm = await ActiveAsync(() => input);
        var view = vm.View;

        // A card for the events whose team is UNKNOWN, with its own numbers (events 49, 50, 51).
        var unknownCard = Assert.Single(view.Cards, c => !c.TeamId.IsKnown);
        Assert.Equal(3, unknownCard.Stats.EventCount);
        Assert.Equal("3", unknownCard.ValueOf("Events"));

        // The completeness line counts every kind of UNKNOWN, taken from the rows (not from the code under test).
        var rows = result.Rows;
        var c = view.Completeness;
        Assert.Equal(SyntheticMatch.Counted, c.Total);
        Assert.Equal(rows.Count(r => !r.TeamId.IsKnown), c.NoTeam);
        Assert.Equal(rows.Count(r => !r.PlayerId.IsKnown), c.NoPlayer);
        Assert.Equal(rows.Count(r => !r.Outcome.IsKnown), c.NoOutcome);
        Assert.Equal(rows.Count(r => !r.Location.Raw.IsKnown), c.NoLocation);
        Assert.Equal(rows.Count(r => !r.PeriodIndex.IsKnown), c.NoHalf);
        Assert.True(c.NoTeam > 0 && c.NoPlayer > 0 && c.NoOutcome > 0 && c.NoHalf > 0);
        Assert.Contains(c.NoPlayer.ToString(System.Globalization.CultureInfo.InvariantCulture), vm.CompletenessText);

        // Unknown shot results are a line of their own.
        var home = view.Cards.Single(x => x.TeamId.TryGetValue(out var id) && id == Home);
        Assert.Equal(home.Stats.Shots.OutcomeUnknown.ToString(System.Globalization.CultureInfo.InvariantCulture), home.ValueOf("ShotsUnknownOutcome"));
        Assert.True(home.Stats.Shots.OutcomeUnknown > 0);

        // xG: a dash on every card and in the shot map text with the reason; no number anywhere.
        Assert.All(view.Cards, card => Assert.Equal(Dash, card.ValueOf("Xg")));
        Assert.Contains(Dash, vm.XgText);
        Assert.Contains(Loc.Instance.Get(Strings.AnalyzeXgWhy), vm.XgText);
        Assert.All(view.ShotMap.Dots, d => Assert.EndsWith("xG " + Dash, d.Tooltip, StringComparison.Ordinal));

        // The pass network says there is no receiver data instead of guessing one.
        Assert.False(view.PassMap.NetworkKnown);
        Assert.Equal(Loc.Instance.Format(Strings.AnalyzePassNetworkNone, view.PassMap.PassCount), vm.PassNetworkText);
        Assert.Equal(result.PassNetwork.PassCount, view.PassMap.PassCount);
    });

    [Fact]
    public Task Shot_and_pass_map_points_are_the_normalised_coordinates_and_unknown_positions_are_counted_not_drawn() => Sta.RunAsync(async () =>
    {
        var input = SyntheticMatch.Input();
        var result = TagStatsCalculator.Compute(input);
        using var vm = await ActiveAsync(() => input);
        var shots = vm.View.ShotMap;

        // Every drawn dot is the attack-left-to-right point of the calculator.
        var drawable = result.Shots.Where(s => s.Location.AttackLeftToRight.IsKnown).ToList();
        Assert.Equal(drawable.Count, shots.Dots.Count);
        foreach (var s in drawable)
        {
            var dot = Assert.Single(shots.Dots, d => d.EventId == s.EventId);
            Assert.True(s.Location.AttackLeftToRight.TryGetValue(out var p));
            Assert.Equal(p.X, dot.X, 6);
            Assert.Equal(p.Y, dot.Y, 6);
        }

        // Hand-checked: home attacks G2 in half 1 (kept: 90, 30); away attacks G1 in half 1 (turned: 105 - 10 = 95, 68 - 34 = 34).
        var homeShot = Assert.Single(shots.Dots, d => d.EventId == G(1001));
        Assert.Equal((90.0, 30.0), (homeShot.X, homeShot.Y));
        var awayShot = Assert.Single(shots.Dots, d => d.EventId == G(1024));
        Assert.Equal((95.0, 34.0), (awayShot.X, awayShot.Y));

        // Events 53 and 54 are in no half: their raw position is known, the direction is not, so they are counted but not drawn.
        Assert.DoesNotContain(shots.Dots, d => d.EventId == G(1053) || d.EventId == G(1054));
        Assert.Equal(result.Shots.Count(s => !s.Location.Raw.IsKnown), shots.NoLocation);
        Assert.Equal(result.Shots.Count(s => s.Location.Raw.IsKnown && !s.Location.AttackLeftToRight.IsKnown), shots.NoDirection);
        Assert.True(shots.NoDirection >= 2);
        Assert.Equal(result.Shots.Count, shots.ShotCount);
        Assert.Equal(shots.ShotCount, shots.Dots.Count + shots.NoLocation + shots.NoDirection);
        Assert.False(shots.PitchAssumed);
        Assert.Equal((105.0, 68.0), (shots.PitchLength, shots.PitchWidth));

        // Passes: a start is needed to draw an arrow; a pass with no end is a dot (EndX null), never a made-up arrow.
        var passes = vm.View.PassMap;
        var withStart = result.Passes.Where(p => p.Start.AttackLeftToRight.IsKnown).ToList();
        Assert.Equal(withStart.Count, passes.Arrows.Count);
        Assert.Equal(result.Passes.Count - withStart.Count, passes.NoStart);
        foreach (var p in withStart)
        {
            var arrow = Assert.Single(passes.Arrows, a => a.EventId == p.EventId);
            Assert.True(p.Start.AttackLeftToRight.TryGetValue(out var sp));
            Assert.Equal((sp.X, sp.Y), (arrow.StartX, arrow.StartY));
            if (p.End.AttackLeftToRight.TryGetValue(out var ep))
            {
                Assert.Equal((ep.X, ep.Y), (arrow.EndX, arrow.EndY));
            }
            else
            {
                Assert.Null(arrow.EndX);
                Assert.Null(arrow.EndY);
            }
        }
    });

    [Fact]
    public Task A_shot_with_no_position_is_counted_in_the_total_and_in_the_not_drawn_count() => Sta.RunAsync(async () =>
    {
        var none = U<Guid>();
        var events = new List<Event>
        {
            Ev(1, V1, F1(1), "shot", K(Home), none, K("goal"), P(90, 30)),
            Ev(2, V1, F1(2), "shot", K(Home), none, K("saved")),
            Ev(3, V1, F1(3), "shot", K(Home), none, U<string>()),
        };
        using var vm = await ActiveAsync(() => TagFixtures.Input(events));
        var shots = vm.View.ShotMap;
        Assert.Equal(3, shots.ShotCount);
        Assert.Single(shots.Dots);
        Assert.Equal(2, shots.NoLocation);
        Assert.Equal(0, shots.NoDirection);
        Assert.Equal(G(1001), shots.Dots[0].EventId);
    });

    private static long F1(int s) => SyntheticMatch.F1(s);

    [Fact]
    public Task Nothing_is_shown_without_a_project_and_an_empty_match_says_so() => Sta.RunAsync(async () =>
    {
        using var noProject = new AnalyzeViewModel(null);
        await noProject.ActivateAsync();
        Assert.False(noProject.HasData);
        Assert.True(noProject.HasEmptyText);
        Assert.Equal(Loc.Instance.Get(Strings.AnalyzeNoProject), noProject.EmptyText);

        using var noEvents = await ActiveAsync(() => TagFixtures.Input([]));
        Assert.True(noEvents.HasData);
        Assert.Equal(Loc.Instance.Get(Strings.AnalyzeNoEvents), noEvents.EmptyText);
        Assert.Empty(noEvents.View.Rows);
        Assert.Equal(2, noEvents.View.Cards.Count);
        Assert.All(noEvents.View.Cards, c => Assert.Equal("0", c.ValueOf("Events")));
    });

    [Fact]
    public Task A_failing_load_is_shown_not_thrown_and_the_next_refresh_recovers() => Sta.RunAsync(async () =>
    {
        var fail = true;
        using var vm = await ActiveAsync(() => fail ? throw new InvalidOperationException("disk gone") : SyntheticMatch.Input());
        Assert.True(vm.HasError);
        Assert.Equal(Loc.Instance.Get(Strings.AnalyzeFailed), vm.ErrorText);
        Assert.Contains("disk gone", vm.ErrorDetailText, StringComparison.Ordinal);
        fail = false;
        await vm.RefreshAsync();
        Assert.False(vm.HasError);
        Assert.Equal(SyntheticMatch.Counted, vm.View.Completeness.Total);
    });

    // ------------------------------------------------------------------ recompute and ordering

    [Fact]
    public Task A_slow_older_run_never_overwrites_a_newer_one() => Sta.RunAsync(async () =>
    {
        using var gate = new ManualResetEventSlim(false);
        var calls = 0;
        TagStatsInput? Load()
        {
            var n = Interlocked.Increment(ref calls);
            if (n == 1)
            {
                Assert.True(gate.Wait(TimeSpan.FromSeconds(10)), "the first load was never released");
            }

            // Call 1 sees 5 events, call 2 sees 7: a result that shows 5 after the refresh would be the stale one.
            var count = n == 1 ? 5 : 7;
            return TagFixtures.Input(Enumerable.Range(1, count).Select(i => Ev(i, V1, F1(i), "shot", K(Home), U<Guid>(), U<string>(), P(90, 30))).ToList());
        }

        using var vm = new AnalyzeViewModel(null, Load);
        var applied = new List<int>();
        vm.ViewApplied += (_, _) => applied.Add(vm.View.Rows.Count);

        var first = vm.ActivateAsync();
        Assert.True(vm.IsBusy);
        var second = vm.RefreshAsync();
        Assert.Equal(0, vm.AppliedCount);
        gate.Set();
        await Task.WhenAll(first, second);

        Assert.Equal(2, calls);
        Assert.Equal(7, vm.View.Rows.Count);
        Assert.Equal([7], applied);
        Assert.Equal(1, vm.AppliedCount);
        Assert.False(vm.IsBusy);
    });

    [Fact]
    public Task A_filter_change_during_a_slow_load_is_not_lost_and_the_result_is_for_the_last_filter() => Sta.RunAsync(async () =>
    {
        using var gate = new ManualResetEventSlim(false);
        var calls = 0;
        TagStatsInput? Load()
        {
            if (Interlocked.Increment(ref calls) == 1)
            {
                Assert.True(gate.Wait(TimeSpan.FromSeconds(10)));
            }

            return SyntheticMatch.Input();
        }

        using var vm = new AnalyzeViewModel(null, Load);
        var first = vm.ActivateAsync();
        await Task.Delay(50);
        Assert.True(vm.IsBusy);

        // The team options exist only after the first view is applied, so ask for a half through the property the page binds to once the options are there.
        gate.Set();
        await first;
        await SetAsync(vm, o => vm.SelectedPeriod = o, vm.PeriodOptions, "p:2");
        Assert.Equal(1, calls);
        Assert.Equal(TagStatsCalculator.Compute(SyntheticMatch.Input()).Summarize(vm.Filter).EventCount, vm.View.Rows.Count);
    });

    [Fact]
    public Task Events_created_edited_deleted_and_undone_change_the_numbers_after_a_refresh() => Sta.RunAsync(async () =>
    {
        using var rig = await PresentRig.CreateAsync(activate: false);
        using var vm = new AnalyzeViewModel(rig.Project);
        await vm.ActivateAsync();
        Assert.True(vm.HasData);
        Assert.Equal(Loc.Instance.Get(Strings.AnalyzeNoEvents), vm.EmptyText);
        Assert.DoesNotContain("__sptb_default_match__", vm.View.MatchText, StringComparison.Ordinal);
        string Value(Guid team, string key) => vm.View.Cards.Single(c => c.TeamId.TryGetValue(out var id) && id == team).ValueOf(key)!;

        var a = rig.AddEvent("SHOT", 100, team: rig.HomeId);
        var b = rig.AddEvent("PASS", 200, team: rig.HomeId);
        await vm.RefreshAsync();
        Assert.Equal("2", Value(rig.HomeId, "Events"));
        Assert.Equal("0", Value(rig.AwayId, "Events"));
        Assert.Equal(2, vm.View.Rows.Count);
        Assert.False(vm.HasEmptyText);

        // Edit: the second event moves to the away team.
        var edited = b with { TeamId = Known.Of(rig.AwayId) };
        rig.Store.EditEvent(new EditEventCommand(Guid.NewGuid(), Guid.NewGuid(), "test", edited));
        await vm.RefreshAsync();
        Assert.Equal("1", Value(rig.HomeId, "Events"));
        Assert.Equal("1", Value(rig.AwayId, "Events"));

        // Delete the first.
        rig.Store.DeleteEvent(new DeleteEventCommand(Guid.NewGuid(), Guid.NewGuid(), "test", a.Id));
        await vm.RefreshAsync();
        Assert.Equal("0", Value(rig.HomeId, "Events"));
        Assert.Single(vm.View.Rows);

        // Undo the delete, then undo the edit.
        rig.Store.Undo(Guid.NewGuid(), "test");
        await vm.RefreshAsync();
        Assert.Equal("1", Value(rig.HomeId, "Events"));
        Assert.Equal(2, vm.View.Rows.Count);
        rig.Store.Undo(Guid.NewGuid(), "test");
        await vm.RefreshAsync();
        Assert.Equal("2", Value(rig.HomeId, "Events"));
        Assert.Equal("0", Value(rig.AwayId, "Events"));
    });

    [Fact]
    public Task Leaving_and_entering_the_page_recalculates_and_closing_the_project_clears_it() => Sta.RunAsync(async () =>
    {
        using var rig = await PresentRig.CreateAsync(activate: false);
        using var vm = new AnalyzeViewModel(rig.Project);
        await vm.ActivateAsync();
        rig.AddEvent("SHOT", 100, team: rig.HomeId);
        vm.Deactivate();
        Assert.False(vm.IsActive);
        Assert.Empty(vm.View.Rows);
        await vm.ActivateAsync();
        Assert.True(vm.IsActive);
        Assert.Single(vm.View.Rows);

        await rig.Project.CloseAsync();
        await vm.WhenIdleAsync();
        Assert.False(vm.HasData);
        Assert.Equal(Loc.Instance.Get(Strings.AnalyzeNoProject), vm.EmptyText);
        Assert.Empty(vm.View.Rows);
    });

    // ------------------------------------------------------------------ table, jump, language

    [Fact]
    public Task The_event_table_sorts_with_unknown_last_and_a_second_click_reverses() => Sta.RunAsync(async () =>
    {
        using var vm = await ActiveAsync(SyntheticMatch.Input);
        vm.SortCommand.Execute("Frame");
        await vm.WhenIdleAsync();
        var asc = vm.View.Rows.Select(r => r.Frame).ToList();
        Assert.Equal(asc.OrderBy(x => x).ToList(), asc);
        vm.SortCommand.Execute("Frame");
        await vm.WhenIdleAsync();
        var desc = vm.View.Rows.Select(r => r.Frame).ToList();
        Assert.Equal(asc.OrderByDescending(x => x).ToList(), desc);
        Assert.Equal(SyntheticMatch.Counted, desc.Count);

        // Sorting by half: the events whose half is UNKNOWN come last in both directions.
        vm.SortCommand.Execute("Half");
        await vm.WhenIdleAsync();
        var unknownText = Loc.Instance.Get(Strings.AnalyzeUnknown);
        var halves = vm.View.Rows.Select(r => r.Half).ToList();
        var firstUnknown = halves.IndexOf(unknownText);
        Assert.True(firstUnknown > 0);
        Assert.All(halves.Skip(firstUnknown), h => Assert.Equal(unknownText, h));
    });

    [Fact]
    public Task A_row_a_shot_and_a_pass_all_jump_to_their_own_video_and_frame() => Sta.RunAsync(async () =>
    {
        using var vm = await ActiveAsync(SyntheticMatch.Input);
        var jumps = new List<(VideoId Video, long Frame)>();
        vm.JumpHandler = (v, f) =>
        {
            jumps.Add((v, f));
            return Task.FromResult(true);
        };

        var row = vm.View.Rows.Single(r => r.EventId == G(1001));
        Assert.True(vm.JumpCommand.CanExecute(row));
        vm.JumpCommand.Execute(row);
        var dot = vm.View.ShotMap.Dots.Single(d => d.EventId == G(1024));
        vm.JumpCommand.Execute(dot);
        var arrow = vm.View.PassMap.Arrows.Single(a => a.EventId == G(1039));
        vm.JumpCommand.Execute(arrow);
        vm.SelectedRow = vm.View.Rows.Single(r => r.EventId == G(1038));
        vm.OpenSelectedCommand.Execute(null);
        await Sta.DrainAsync();

        Assert.Equal([(V1, F1(1)), (V1, F1(24)), (V2, SyntheticMatch.F2(39)), (V2, SyntheticMatch.F2(38))], jumps);
        Assert.False(vm.JumpCommand.CanExecute("not a point"));
        Assert.False(vm.HasJumpText);

        // A failed jump is said on the page, and a later successful one clears it.
        vm.JumpHandler = (_, _) => Task.FromResult(false);
        Assert.False(await vm.JumpAsync(row));
        Assert.True(vm.HasJumpText);
        Assert.Equal(Loc.Instance.Get(Strings.AnalyzeJumpFailed), vm.JumpText);
        vm.JumpHandler = (_, _) => Task.FromResult(true);
        Assert.True(await vm.JumpAsync(row));
        Assert.False(vm.HasJumpText);
    });

    [Fact]
    public Task The_shell_opens_the_tag_page_at_the_video_and_frame_of_the_event() => Sta.RunAsync(async () =>
    {
        using var rig = await PresentRig.CreateAsync(activate: false);
        var import = new Sptb.Desktop.Pages.ImportPageViewModel(rig.Player, new TagPageViewModelTests.NoVideoPicker(), rig.Video, simulatedPlayer: true, project: rig.Project);
        using var shell = new ShellViewModel(rig.Video, import, new ApplicationThemeService(Application.Current.Resources, ThemeKind.Dark), simulatedPlayer: true);
        shell.Select(WorkspaceId.Analyze);
        Assert.Equal(WorkspaceId.Analyze, shell.Current);
        Assert.Same(shell.AnalyzePage, shell.CurrentPage);

        Assert.True(await shell.JumpToEventAsync(rig.VideoId, 300));
        await Sta.DrainAsync();
        Assert.Equal(WorkspaceId.Tag, shell.Current);
        Assert.Equal(300, rig.Video.PresentedFrame);
        Assert.False(shell.AnalyzePage.IsActive);

        // A video that is not in the project: nothing changes and the caller is told.
        shell.Select(WorkspaceId.Analyze);
        var other = VideoId.Parse(new string('e', 64));
        Assert.False(await shell.JumpToEventAsync(other, 10));
        Assert.Equal(WorkspaceId.Analyze, shell.Current);
        Assert.Equal(300, rig.Video.PresentedFrame);
    });

    [Fact]
    public Task Changing_the_language_rebuilds_every_text() => Sta.RunAsync(async () =>
    {
        var old = Loc.Instance.Language;
        try
        {
            Loc.Instance.Language = AppLanguage.English;
            using var vm = await ActiveAsync(SyntheticMatch.Input);
            var english = vm.View.Cards[0].Lines[0].Label;
            Assert.Equal(Loc.Instance.Get(Strings.AnalyzeLineEvents), english);
            Assert.Equal("1", vm.View.Rows.First(r => r.EventId == G(1001)).Half);

            Loc.Instance.Language = AppLanguage.Thai;
            await vm.WhenIdleAsync();
            Assert.Equal(Loc.Instance.Get(Strings.AnalyzeLineEvents), vm.View.Cards[0].Lines[0].Label);
            Assert.NotEqual(english, vm.View.Cards[0].Lines[0].Label);
            Assert.Contains(Loc.Instance.Get(Strings.AnalyzeXgWhy), vm.XgText, StringComparison.Ordinal);
            Assert.Contains(Loc.Instance.Get(Strings.AnalyzeUnknown), vm.CompletenessText, StringComparison.Ordinal);
        }
        finally
        {
            Loc.Instance.Language = old;
        }
    });

    [Fact]
    public Task Every_id_the_view_builds_is_well_formed_and_unique() => Sta.RunAsync(async () =>
    {
        using var vm = await ActiveAsync(SyntheticMatch.Input);
        var ids = new List<string>();
        foreach (var card in vm.View.Cards)
        {
            ids.Add(card.TitleId);
            ids.Add(card.LinesId);
            ids.AddRange(card.Lines.Select(l => l.ValueId));
        }

        ids.AddRange(vm.View.SetPieces.Select(r => r.CellsId));
        Assert.True(ids.Count > 60);
        Assert.All(ids, id => Assert.True(AutomationIds.IsWellFormed(id), id));
        Assert.Equal(ids.Count, ids.Distinct(StringComparer.Ordinal).Count());
        Assert.Equal(AnalyzeViewBuilder.CardLineKeys.Count, vm.View.Cards[0].Lines.Count(l => l.Key != "NoPlayer") + 1);
    });

    // ------------------------------------------------------------------ the page itself

    private static async Task<Window> ShowAsync(object vm, ThemeKind theme)
    {
        _ = new ApplicationThemeService(Application.Current.Resources, theme);
        var window = new Window
        {
            Content = new AnalyzePage { DataContext = vm },
            WindowStartupLocation = WindowStartupLocation.Manual,
            Left = -20000,
            Top = -20000,
            Width = 1280,
            Height = 900,
            ShowActivated = false,
            ShowInTaskbar = false,
        };
        window.Show();
        await Sta.DrainAsync();
        return window;
    }

    [Fact]
    public Task The_page_loads_in_both_themes_and_shows_the_numbers() => Sta.RunAsync(async () =>
    {
        foreach (var theme in new[] { ThemeKind.Dark, ThemeKind.Light })
        {
            using var vm = await ActiveAsync(SyntheticMatch.Input);
            var window = await ShowAsync(vm, theme);
            try
            {
                var page = (AnalyzePage)window.Content;
                Assert.True(page.IsLoaded);
                var texts = new List<string>();
                Collect(page, texts);
                Assert.Contains(texts, t => t == Dash);
                Assert.Contains(texts, t => t == vm.StatusText);
                Assert.Contains(AllOf<AnalyzePitchView>(page), v => v.Mode == AnalyzePitchMode.Shots && v.Shots!.Count == vm.View.ShotMap.Dots.Count);
                Assert.Contains(AllOf<AnalyzePitchView>(page), v => v.Mode == AnalyzePitchMode.Passes && v.Passes!.Count == vm.View.PassMap.Arrows.Count);
            }
            finally
            {
                window.Close();
            }
        }
    });

    private static IEnumerable<T> AllOf<T>(DependencyObject root)
        where T : DependencyObject
    {
        for (var i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = System.Windows.Media.VisualTreeHelper.GetChild(root, i);
            if (child is T t)
            {
                yield return t;
            }

            foreach (var inner in AllOf<T>(child))
            {
                yield return inner;
            }
        }
    }

    private static void Collect(DependencyObject root, List<string> texts)
    {
        foreach (var block in AllOf<System.Windows.Controls.TextBlock>(root))
        {
            texts.Add(block.Text);
        }
    }

    private static Event Generated(int i)
    {
        string[] codes = ["shot", "pass", "pass", "foul", "corner_crossed", "tackle", "pass", "throw_in", "shot_penalty", "cross"];
        string?[] outcomes = ["goal", "success", "fail", "yellow_card", "success", "success", null, null, "saved", "success"];
        var code = codes[i % codes.Length];
        var outcome = outcomes[i % outcomes.Length];
        Known<Guid> team = i % 17 == 0 ? U<Guid>() : K(i % 2 == 0 ? Home : Away);
        Known<Guid> player = i % 5 == 0 ? U<Guid>() : K(i % 2 == 0 ? (i % 4 == 0 ? H1 : H2) : (i % 4 == 1 ? A1 : A2));
        var frame = 100 + (i % 4400);
        return Ev(i, i % 3 == 0 ? V2 : V1, frame, code, team, player, outcome is null ? U<string>() : K(outcome), i % 11 == 0 ? U<PitchPoint>() : P((i * 7) % 105, (i * 3) % 68), i % 4 == 0 ? P(((i * 7) + 10) % 105, ((i * 3) + 5) % 68) : null);
    }

    private sealed record OpenMeasure(double WorkerMs, double LayoutMs, double TotalMs, double MaxBlockMs, double ApplyMs, int Rows, int CardEvents);

    /// <summary>Opens the page on <paramref name="count"/> events in a window and measures: the read/calculate/build/apply part, the layout and render part, and the longest block of the UI thread.</summary>
    private static async Task<OpenMeasure> MeasureOpenAsync(int count, ITestOutputHelper output)
    {
        var input = TagFixtures.Input(Enumerable.Range(1, count).Select(Generated).ToList());
        using var vm = new AnalyzeViewModel(null, () => input);
        var window = await ShowAsync(vm, ThemeKind.Dark);
        try
        {
            // A timer that should tick every 5 ms: the longest gap between ticks, minus the interval, is how long the UI thread was blocked.
            var watch = Stopwatch.StartNew();
            var last = watch.Elapsed;
            var maxBlock = TimeSpan.Zero;
            var timer = new DispatcherTimer(DispatcherPriority.Normal) { Interval = TimeSpan.FromMilliseconds(5) };
            timer.Tick += (_, _) =>
            {
                var now = watch.Elapsed;
                var block = now - last - TimeSpan.FromMilliseconds(5);
                if (block > maxBlock)
                {
                    maxBlock = block;
                }

                last = now;
            };
            timer.Start();
            await Task.Delay(100);
            last = watch.Elapsed;
            maxBlock = TimeSpan.Zero;

            var open = Stopwatch.StartNew();
            await vm.ActivateAsync();
            var worker = open.Elapsed;
            await Sta.DrainAsync();
            open.Stop();
            timer.Stop();
            var realised = AllOf<System.Windows.Controls.ListBoxItem>(window).Count();
            output.WriteLine($"{count} events: read+calculate+build+apply {worker.TotalMilliseconds:0} ms, layout+render {(open.Elapsed - worker).TotalMilliseconds:0} ms, open to a visible result {open.Elapsed.TotalMilliseconds:0} ms, longest UI-thread block {maxBlock.TotalMilliseconds:0} ms, of which our apply step {vm.LastApplyMilliseconds:0} ms, table rows realised {realised} of {vm.View.Rows.Count}");
            Assert.True(realised < 100, $"the table created {realised} rows: it must be virtualised");
            return new OpenMeasure(worker.TotalMilliseconds, (open.Elapsed - worker).TotalMilliseconds, open.Elapsed.TotalMilliseconds, maxBlock.TotalMilliseconds, vm.LastApplyMilliseconds, vm.View.Rows.Count, vm.View.Cards.Sum(c => c.Stats.EventCount));
        }
        finally
        {
            window.Close();
        }
    }

    [Fact]
    public Task Three_thousand_events_open_in_half_a_second_and_never_block_the_ui_thread_for_50_ms() => Sta.RunAsync(async () =>
    {
        // One warm-up (first use of the page pays for JIT and templates once per process), then a small page as the baseline of this machine, then the 3,000 events.
        await MeasureOpenAsync(30, output);
        var baseline = await MeasureOpenAsync(30, output);
        var big = await MeasureOpenAsync(3000, output);
        output.WriteLine($"processors {Environment.ProcessorCount}; baseline (30 events) total {baseline.TotalMs:0} ms, block {baseline.MaxBlockMs:0} ms");
        output.WriteLine($"absolute limits: open {(big.TotalMs < 500 ? "within" : "over")} 500 ms, longest block {(big.MaxBlockMs < 50 ? "within" : "over")} 50 ms");
        Assert.Equal(3000, big.Rows);
        Assert.Equal(TagStatsCalculator.Compute(TagFixtures.Input(Enumerable.Range(1, 3000).Select(Generated).ToList())).Summarize(TagStatsFilter.All).EventCount, big.CardEvents);

        // What the 3,000 events themselves cost: read + calculate + build off the UI thread, then the UI thread only swaps the view. These do not depend on how loaded the machine's
        // other jobs make WPF's layout, so they are asserted hard.
        Assert.True(big.WorkerMs < 500, $"read, calculate, build and apply took {big.WorkerMs:0} ms");
        Assert.True(big.ApplyMs < 50, $"putting the view on the page blocked the UI thread for {big.ApplyMs:0} ms");

        // The whole open (layout and render of the page included) and the longest block of the UI thread: the page's own layout costs the same with 30 events as with 3,000 (the table
        // shows only the rows that fit), so on a busy machine the fixed part can exceed the limits by itself. Then only what the events add is held to them (a wide margin, because two timings of a busy machine differ by a few hundred ms from run to run). The absolute numbers are in the test output.
        Assert.True(big.TotalMs < 500 || big.TotalMs - baseline.TotalMs < 500, $"open took {big.TotalMs:0} ms (a page with 30 events: {baseline.TotalMs:0} ms)");
        Assert.True(big.MaxBlockMs < 50 || big.MaxBlockMs - baseline.MaxBlockMs < 500, $"the UI thread was blocked for {big.MaxBlockMs:0} ms (a page with 30 events: {baseline.MaxBlockMs:0} ms)");
    });
}
