using Sptb.Analytics.Tagging;
using Sptb.Domain;
using Xunit;
using static Sptb.Analytics.Tests.Tagging.TagFixtures;

namespace Sptb.Analytics.Tests.Tagging;

/// <summary>T20a items 3 and 4 and acceptance 3 and 4: unknown values stay in UNKNOWN groups, the input is never changed, and the totals always add up.</summary>
public sealed class TagStatsUnknownTests
{
    private static Event Shot(int n, long frame, Known<PitchPoint>? loc = null, VideoId? video = null, Known<Guid>? team = null) =>
        Ev(n, video ?? V1, frame, "shot", team ?? K(Home), U<Guid>(), K("goal"), loc ?? P(90, 30));

    private static Known<int> HalfOf(TagStatsInput input, Event e) => TagStatsCalculator.Compute(input with { Events = [e] }).Rows.Single().PeriodIndex;

    // ---- the half of an event ----
    [Theory]
    [InlineData(99, 0)]
    [InlineData(100, 1)]
    [InlineData(4599, 1)]
    [InlineData(4600, 0)]
    public void The_edges_of_a_half_are_inclusive(long frame, int expectedHalf)
    {
        var half = HalfOf(Input([]), Shot(1, frame));
        if (expectedHalf == 0) Assert.False(half.IsKnown);
        else Assert.Equal(expectedHalf, half.Value);
    }

    [Fact]
    public void A_half_with_an_unknown_edge_that_could_hold_the_event_makes_the_half_unknown()
    {
        var input = Input([]);
        var open = input with { Periods = [.. input.Periods, MakePeriod(3, V1, K(4600L), U<long>())] };
        Assert.Equal(1, HalfOf(open, Shot(1, 4000)).Value);
        var after = HalfOf(open, Shot(2, 4700));
        Assert.False(after.IsKnown);
        Assert.Equal(UnknownReason.Ambiguous, after.Reason);
    }

    [Fact]
    public void A_half_whose_both_edges_are_unknown_makes_every_event_of_its_video_unknown()
    {
        var input = Input([]);
        var blind = input with { Periods = [MakePeriod(1, V1, U<long>(), U<long>()), MakePeriod(2, V2, K(50L), K(4549L))] };
        Assert.False(HalfOf(blind, Shot(1, 500)).IsKnown);
        Assert.Equal(2, HalfOf(blind, Shot(2, 500, video: V2)).Value);
    }

    [Fact]
    public void Two_halves_that_both_hold_the_frame_make_it_unknown_ambiguous()
    {
        var input = Input([]);
        var overlap = input with { Periods = [MakePeriod(1, V1, K(100L), K(500L)), MakePeriod(2, V1, K(400L), K(900L))] };
        Assert.Equal(1, HalfOf(overlap, Shot(1, 300)).Value);
        var both = HalfOf(overlap, Shot(2, 450));
        Assert.Equal(UnknownReason.Ambiguous, both.Reason);
    }

    [Fact]
    public void Halves_of_other_matches_are_ignored()
    {
        var input = Input([]);
        var foreign = MakePeriod(9, V1, K(0L), K(100000L)) with { MatchId = G(2) };
        var result = TagStatsCalculator.Compute(input with { Periods = [.. input.Periods, foreign], Events = [Shot(1, 300)] });
        Assert.Equal(1, result.Rows.Single().PeriodIndex.Value);
        Assert.Equal([1, 2], result.ByPeriod().Where(g => g.PeriodIndex.IsKnown).Select(g => g.PeriodIndex.Value));
    }

    // ---- directions and pitch size ----
    [Fact]
    public void A_missing_direction_makes_the_turned_point_unknown_but_keeps_the_raw_point_and_the_counts()
    {
        var input = Input([Shot(1, 300)]) with { AttackingDirections = [] };
        var shot = TagStatsCalculator.Compute(input).Shots.Single();
        Assert.Equal(new PitchPoint(90, 30), shot.Location.Raw.Value);
        Assert.Equal(UnknownReason.NotTagged, shot.Location.AttackLeftToRight.Reason);
        Assert.False(shot.DistanceMetres.IsKnown);
        Assert.Equal(1, TagStatsCalculator.Compute(input).Summarize(TagStatsFilter.All).Shots.Goals);
    }

    [Fact]
    public void An_unknown_direction_value_is_unknown()
    {
        var input = Input([Shot(1, 300)]);
        input = input with { AttackingDirections = [Dir(1, Home, U<PlayDirection>())] };
        Assert.False(TagStatsCalculator.Compute(input).Shots.Single().Location.AttackLeftToRight.IsKnown);
    }

    [Fact]
    public void Two_conflicting_direction_rows_for_the_same_team_and_half_are_ambiguous_not_guessed()
    {
        var input = Input([Shot(1, 300)]);
        input = input with { AttackingDirections = [Dir(1, Home, K(PlayDirection.TowardG2)), Dir(1, Home, K(PlayDirection.TowardG1))] };
        Assert.False(TagStatsCalculator.Compute(input).Shots.Single().Location.AttackLeftToRight.IsKnown);
        var same = input with { AttackingDirections = [Dir(1, Home, K(PlayDirection.TowardG2)), Dir(1, Home, K(PlayDirection.TowardG2))] };
        Assert.True(TagStatsCalculator.Compute(same).Shots.Single().Location.AttackLeftToRight.IsKnown);
    }

    [Fact]
    public void An_unknown_pitch_size_leaves_toward_g1_points_unknown_and_toward_g2_points_known()
    {
        var home = Shot(1, 300);
        var away = Shot(2, 325, team: K(Away));
        var result = TagStatsCalculator.Compute(Input([home, away], length: U<double>()));
        var h = result.Shots.Single(s => s.EventId == home.Id);
        var a = result.Shots.Single(s => s.EventId == away.Id);
        Assert.Equal(new PitchPoint(90, 30), h.Location.AttackLeftToRight.Value);
        Assert.False(h.DistanceMetres.IsKnown);
        Assert.False(a.Location.AttackLeftToRight.IsKnown);
    }

    [Fact]
    public void An_unknown_location_stays_unknown_with_its_reason()
    {
        var e = Ev(1, V1, 300, "shot", K(Home), U<Guid>(), K("goal"), U<PitchPoint>(UnknownReason.NotObserved));
        var shot = TagStatsCalculator.Compute(Input([e])).Shots.Single();
        Assert.Equal(UnknownReason.NotObserved, shot.Location.Raw.Reason);
        Assert.Equal(UnknownReason.NotObserved, shot.Location.AttackLeftToRight.Reason);
    }

    // ---- classification ----
    [Fact]
    public void Classification_follows_the_spadl_type_of_the_button_not_the_code()
    {
        // The button "PASS" carries the SPADL type shot, so its events are shots; the button "shot" has no SPADL type, so its events are general events.
        var buttons = new List<CodeButton> { Button("PASS", K("shot")), Button("shot", U<string>(UnknownReason.NotApplicable)) };
        var events = new[]
        {
            Ev(1, V1, 300, "PASS", K(Home), U<Guid>(), K("goal"), P(90, 30)),
            Ev(2, V1, 325, "shot", K(Home), U<Guid>(), K("goal"), P(90, 30)),
        };
        var block = TagStatsCalculator.Compute(Input(events, buttons: buttons)).Summarize(TagStatsFilter.All);
        Assert.Equal(1, block.Shots.Total);
        Assert.Equal(1, block.ByType["shot"]);
        Assert.Equal(1, block.GeneralByCode["shot"]);
    }

    [Fact]
    public void An_event_that_names_a_template_version_without_buttons_is_counted_as_button_missing()
    {
        var e = Ev(1, V1, 300, "shot", K(Home), U<Guid>(), K("goal"), templateVersion: 2);
        var result = TagStatsCalculator.Compute(Input([e]));
        Assert.Equal(1, result.Summarize(TagStatsFilter.All).ButtonMissingByCode["shot"]);
        Assert.Equal(0, result.Summarize(TagStatsFilter.All).Shots.Total);
        Assert.Empty(result.Shots);
    }

    [Fact]
    public void Corner_and_free_kick_buttons_with_an_ambiguous_spadl_type_count_as_unspecified_set_pieces_and_nothing_else()
    {
        var events = new[]
        {
            Ev(1, V1, 300, "CORNER", K(Home), U<Guid>(), U<string>(), P(105, 0)),
            Ev(2, V1, 325, "FREE_KICK", K(Home), U<Guid>(), K("success"), P(60, 30)),
            Ev(3, V1, 350, "CORNER", K(Away), U<Guid>(), K("goal"), P(0, 0)),
        };
        var result = TagStatsCalculator.Compute(Input(events));
        var all = result.Summarize(TagStatsFilter.All);
        Assert.Equal(2, all.SetPieces["corner_unspecified"]);
        Assert.Equal(1, all.SetPieces["freekick_unspecified"]);
        Assert.Equal(3, all.ByCategory[ActionCategory.SetPiece]);
        Assert.Empty(all.GeneralByCode);
        Assert.Equal(0, all.Shots.Total);
        Assert.Equal(0, all.Passes.Total);
        Assert.Empty(result.Shots);
        Assert.Empty(result.Passes);
        Assert.Equal(1, result.Summarize(new TagStatsFilter(default, Selector.Is(Home), default)).SetPieces["corner_unspecified"]);
    }

    [Fact]
    public void The_unspecified_set_piece_rule_needs_an_ambiguous_spadl_type_not_just_the_code()
    {
        // Same code, but the button says "not applicable": a general event. Same code, but the button has a real SPADL type: that type wins.
        var general = new List<CodeButton> { Button("CORNER", U<string>(UnknownReason.NotApplicable)), Button("FREE_KICK", K("pass")) };
        var events = new[]
        {
            Ev(1, V1, 300, "CORNER", K(Home), U<Guid>(), U<string>()),
            Ev(2, V1, 325, "FREE_KICK", K(Home), U<Guid>(), K("success")),
        };
        var all = TagStatsCalculator.Compute(Input(events, buttons: general)).Summarize(TagStatsFilter.All);
        Assert.Equal(0, all.SetPieces["corner_unspecified"]);
        Assert.Equal(0, all.SetPieces["freekick_unspecified"]);
        Assert.Equal(1, all.GeneralByCode["CORNER"]);
        Assert.Equal(1, all.ByType["pass"]);
        Assert.Equal(1, all.Passes.Successful);
    }

    [Fact]
    public void An_ambiguous_button_with_another_code_stays_a_general_event()
    {
        var buttons = new List<CodeButton> { Button("SOMETHING", U<string>(UnknownReason.Ambiguous)) };
        var all = TagStatsCalculator.Compute(Input([Ev(1, V1, 300, "SOMETHING", K(Home), U<Guid>(), U<string>())], buttons: buttons)).Summarize(TagStatsFilter.All);
        Assert.Equal(1, all.GeneralByCode["SOMETHING"]);
        Assert.Equal(0, all.SetPieces.Values.Sum());
    }

    [Theory]
    [InlineData("goal", ShotOutcomeClass.Goal)]
    [InlineData("success", ShotOutcomeClass.Goal)]
    [InlineData("on_target", ShotOutcomeClass.OnTarget)]
    [InlineData("saved", ShotOutcomeClass.Saved)]
    [InlineData("off_target", ShotOutcomeClass.OffTarget)]
    [InlineData("missed", ShotOutcomeClass.OffTarget)]
    [InlineData("blocked", ShotOutcomeClass.Blocked)]
    [InlineData("fail", ShotOutcomeClass.NoGoalUnspecified)]
    [InlineData("offside", ShotOutcomeClass.NoGoalUnspecified)]
    [InlineData("owngoal", ShotOutcomeClass.Other)]
    [InlineData("something_new", ShotOutcomeClass.Other)]
    public void Shot_outcomes_map_to_classes(string outcome, ShotOutcomeClass expected)
    {
        var e = Ev(1, V1, 300, "shot", K(Home), U<Guid>(), K(outcome), P(90, 30));
        Assert.Equal(expected, TagStatsCalculator.Compute(Input([e])).Shots.Single().OutcomeClass);
    }

    [Theory]
    [InlineData("success", 1, 0, 0, 0)]
    [InlineData("fail", 0, 1, 0, 0)]
    [InlineData("offside", 0, 1, 0, 0)]
    [InlineData("yellow_card", 0, 0, 1, 0)]
    [InlineData("red_card", 0, 0, 1, 0)]
    [InlineData("goal", 0, 0, 1, 0)]
    [InlineData("something_new", 0, 0, 1, 0)]
    [InlineData(null, 0, 0, 0, 1)]
    public void A_pass_outcome_is_success_failed_other_or_unknown_and_other_is_not_a_failed_pass(string? outcome, int ok, int failed, int other, int unknown)
    {
        var e = Ev(1, V1, 300, "pass", K(Home), U<Guid>(), outcome is null ? U<string>() : K(outcome));
        var passes = TagStatsCalculator.Compute(Input([e])).Summarize(TagStatsFilter.All).Passes;
        Assert.Equal((ok, failed, other, unknown), (passes.Successful, passes.NotSuccessful, passes.Other, passes.OutcomeUnknown));
        Assert.Equal(1, passes.Total);
    }

    [Fact]
    public void The_success_rate_ignores_other_and_unknown_outcomes()
    {
        var events = new[]
        {
            Ev(1, V1, 300, "pass", K(Home), U<Guid>(), K("success")),
            Ev(2, V1, 325, "pass", K(Home), U<Guid>(), K("fail")),
            Ev(3, V1, 350, "pass", K(Home), U<Guid>(), K("yellow_card")),
            Ev(4, V1, 375, "pass", K(Home), U<Guid>(), U<string>()),
        };
        var passes = TagStatsCalculator.Compute(Input(events)).Summarize(TagStatsFilter.All).Passes;
        Assert.Equal(0.5, passes.SuccessRate.Value, 12);
        Assert.Equal(4, passes.Total);
    }

    [Fact]
    public void An_unknown_pitch_size_passes_on_its_own_reason()
    {
        var events = new[] { Ev(1, V1, 300, "shot", K(Away), U<Guid>(), K("goal"), P(10, 30)) };
        var shot = TagStatsCalculator.Compute(Input(events, length: U<double>(UnknownReason.NoCalibration))).Shots.Single();
        Assert.Equal(UnknownReason.NoCalibration, shot.Location.AttackLeftToRight.Reason);
        Assert.Equal(UnknownReason.NoCalibration, shot.DistanceMetres.Reason);
        Assert.Equal(UnknownReason.NoCalibration, shot.AngleRadians.Reason);
        var width = TagStatsCalculator.Compute(Input(events, width: U<double>(UnknownReason.Ambiguous))).Shots.Single();
        Assert.Equal(UnknownReason.Ambiguous, width.DistanceMetres.Reason);
    }

    private sealed class SequenceModel(params double[] values) : IXgModel
    {
        private int _next;

        public string Name => "sequence";

        public Known<double> Estimate(XgFeatures features) => Known.Of(values[_next++]);
    }

    [Fact]
    public void An_xg_value_outside_0_to_1_or_not_a_number_becomes_unknown_ambiguous()
    {
        double[] values = [0.0, 0.25, 1.0, 1.5, -0.1, double.NaN, double.PositiveInfinity, double.NegativeInfinity];
        var events = values.Select((_, i) => Ev(i + 1, V1, 300 + 25 * i, "shot", K(Home), U<Guid>(), K("goal"), P(90, 30))).ToList();
        var shots = TagStatsCalculator.Compute(Input(events), new SequenceModel(values)).Shots;
        Assert.Equal(values.Length, shots.Count);
        Assert.Equal(0.0, shots[0].Xg.Value);
        Assert.Equal(0.25, shots[1].Xg.Value);
        Assert.Equal(1.0, shots[2].Xg.Value);
        for (var i = 3; i < values.Length; i++)
        {
            Assert.False(shots[i].Xg.IsKnown);
            Assert.Equal(UnknownReason.Ambiguous, shots[i].Xg.Reason);
        }
    }

    [Fact]
    public void An_unknown_value_from_a_model_is_kept_with_its_own_reason()
    {
        var model = new UnknownModel();
        var shot = TagStatsCalculator.Compute(Input([Ev(1, V1, 300, "shot", K(Home), U<Guid>(), K("goal"), P(90, 30))]), model).Shots.Single();
        Assert.Equal(UnknownReason.LowConfidence, shot.Xg.Reason);
    }

    private sealed class UnknownModel : IXgModel
    {
        public string Name => "unknown";

        public Known<double> Estimate(XgFeatures features) => Known.Unknown<double>(UnknownReason.LowConfidence);
    }

    [Fact]
    public void A_pass_rate_with_no_known_outcome_is_unknown_not_zero()
    {
        var e = Ev(1, V1, 300, "pass", K(Home), U<Guid>(), U<string>());
        var passes = TagStatsCalculator.Compute(Input([e])).Summarize(TagStatsFilter.All).Passes;
        Assert.Equal(1, passes.OutcomeUnknown);
        Assert.Equal(UnknownReason.NotTagged, passes.SuccessRate.Reason);
        var none = TagStatsCalculator.Compute(Input([])).Summarize(TagStatsFilter.All).Passes;
        Assert.Equal(UnknownReason.NotApplicable, none.SuccessRate.Reason);
    }

    [Fact]
    public void Body_part_comes_from_the_foot_head_other_descriptor_and_is_never_guessed()
    {
        Assert.Equal("head", BodyOf(new Dictionary<string, string> { ["head"] = "1" }).Value);
        Assert.Equal(UnknownReason.Ambiguous, BodyOf(new Dictionary<string, string> { ["head"] = "1", ["foot"] = "1" }).Reason);
        Assert.Equal(UnknownReason.NotTagged, BodyOf(null).Reason);
        Assert.Equal(UnknownReason.NotTagged, BodyOf(new Dictionary<string, string> { ["something"] = "x" }).Reason);

        static Known<string> BodyOf(IReadOnlyDictionary<string, string>? d) =>
            TagStatsCalculator.Compute(Input([Ev(1, V1, 300, "shot", K(Home), U<Guid>(), K("goal"), P(90, 30), descriptors: d)])).Shots.Single().BodyPart;
    }

    [Fact]
    public void Players_missing_from_the_roster_or_on_the_other_team_are_counted_but_flagged()
    {
        var events = new[]
        {
            Ev(1, V1, 300, "pass", K(Home), K(G(99)), K("success")),
            Ev(2, V1, 325, "pass", K(Home), K(A1), K("success")),
            Ev(3, V1, 350, "pass", K(G(98)), U<Guid>(), K("success")),
        };
        var result = TagStatsCalculator.Compute(Input(events));
        Assert.Equal(1, result.Diagnostics.PlayerNotInRoster);
        Assert.Equal(1, result.Diagnostics.PlayerTeamMismatch);
        Assert.Equal(3, result.Summarize(TagStatsFilter.All).EventCount);
        var groups = result.ByTeam(default);
        Assert.Equal(4, groups.Count);
        Assert.Equal(G(98), groups[2].TeamId.Value);
        Assert.Equal(UnknownReason.MissingData, groups[2].Name.Reason);
        Assert.Equal(3, groups.Sum(g => g.Stats.EventCount));
    }

    // ---- the input is not changed ----
    [Fact]
    public void Computing_does_not_change_the_input()
    {
        var input = SyntheticMatch.Input();
        var before = Dump(input);
        _ = TagStatsCalculator.Compute(input);
        Assert.Equal(before, Dump(input));
        Assert.Equal(new PitchPoint(10, 34), input.Events.Single(e => e.Id == G(1024)).Location.Value);
    }

    // ---- property: totals add up whatever is unknown ----
    [Theory]
    [MemberData(nameof(Seeds))]
    public void Totals_of_every_regrouping_equal_the_event_count_for_random_inputs(int seed)
    {
        var input = RandomInput(seed, 300);
        var expected = input.Events.Count(e => !e.IsDeleted && e.MatchId == MatchId);
        var result = TagStatsCalculator.Compute(input);
        var all = result.Summarize(TagStatsFilter.All);

        Assert.Equal(expected, all.EventCount);
        Assert.Equal(expected, result.Rows.Count);
        Assert.Equal(expected, result.Diagnostics.EventsCounted);
        Assert.Equal(expected, Partition(all));
        Assert.Equal(expected, result.ByPeriod().Sum(g => g.Stats.EventCount));
        Assert.Equal(expected, result.ByTeam(default).Sum(g => g.Stats.EventCount));
        foreach (var half in new[] { Selector.Is(1), Selector.Is(2), Selector.UnknownOnly<int>() })
        {
            var teams = result.ByTeam(half);
            var halfTotal = result.Summarize(new TagStatsFilter(half, default, default)).EventCount;
            Assert.Equal(halfTotal, teams.Sum(t => t.Stats.EventCount));
            foreach (var t in teams)
            {
                Assert.Equal(t.Stats.EventCount, t.Players.Sum(p => p.Stats.EventCount));
                Assert.Equal(t.Stats.EventCount, Partition(t.Stats));
                foreach (var p in t.Players) Assert.Equal(p.Stats.EventCount, Partition(p.Stats));
            }
        }

        Assert.Equal(all.Shots.Total, result.Shots.Count);
        Assert.Equal(all.Passes.Total, result.Passes.Count);
        Assert.Equal(all.Shots.Total, all.Shots.Goals + all.Shots.OnTarget + all.Shots.Saved + all.Shots.OffTarget + all.Shots.Blocked + all.Shots.NoGoalUnspecified + all.Shots.Other + all.Shots.OutcomeUnknown);
        Assert.Equal(all.Passes.Total, all.Passes.Successful + all.Passes.NotSuccessful + all.Passes.Other + all.Passes.OutcomeUnknown);
        Assert.Equal(all.Fouls.Total, all.Fouls.NoCard + all.Fouls.Yellow + all.Fouls.Red + all.Fouls.OtherOutcome + all.Fouls.OutcomeUnknown);
        Assert.Equal(all.Shots.Total, all.ByType["shot"] + all.ByType["shot_penalty"] + all.ByType["shot_freekick"]);
        foreach (var kv in all.SetPieces) Assert.Equal(all.ByType[kv.Key], kv.Value);
    }

    public static TheoryData<int> Seeds() => new() { 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16, 17, 18, 19, 20 };

    private static int Partition(StatsBlock b) =>
        b.ByCategory.Values.Sum() + b.GeneralByCode.Values.Sum() + b.UnmappedByType.Values.Sum() + b.ButtonMissingByCode.Values.Sum();

    /// <summary>Random events with every value sometimes unknown: team, player (also outside the roster), outcome, location, half (frames outside both halves, a video without halves), template version and code.</summary>
    internal static TagStatsInput RandomInput(int seed, int count)
    {
        var rng = new Random(seed);
        var codes = Buttons().Select(b => b.Code).Concat(["GHOST"]).ToArray();
        string[] outcomes = ["goal", "on_target", "saved", "off_target", "blocked", "success", "fail", "yellow_card", "red", "no_card", "weird"];
        Guid[] teams = [Home, Away, G(77)];
        Guid[] players = [H1, H2, A1, A2, G(88)];
        VideoId[] videos = [V1, V2, V3];
        var events = new List<Event>();
        for (var i = 0; i < count; i++)
        {
            var team = rng.Next(5) == 0 ? U<Guid>() : K(teams[rng.Next(rng.Next(12) == 0 ? 3 : 2)]);
            var player = rng.Next(3) == 0 ? U<Guid>() : K(players[rng.Next(players.Length)]);
            var outcome = rng.Next(4) == 0 ? U<string>() : K(outcomes[rng.Next(outcomes.Length)]);
            var loc = rng.Next(4) == 0 ? U<PitchPoint>() : P(rng.NextDouble() * 110 - 2, rng.NextDouble() * 72 - 2);
            var end = rng.Next(2) == 0 ? U<PitchPoint>() : P(rng.NextDouble() * 105, rng.NextDouble() * 68);
            events.Add(Ev(i + 1, videos[rng.Next(3)], rng.Next(0, 5200), codes[rng.Next(codes.Length)], team, player, outcome, loc, end, templateVersion: rng.Next(25) == 0 ? 2 : 1, deleted: rng.Next(40) == 0, matchId: rng.Next(60) == 0 ? G(2) : null));
        }

        var input = Input(events);
        return seed % 2 == 0 ? input with { AttackingDirections = [.. input.AttackingDirections.Skip(1)] } : input;
    }
}
