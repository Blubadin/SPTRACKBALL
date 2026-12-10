using Sptb.Analytics.Tagging;
using Sptb.Domain;
using Xunit;
using static Sptb.Analytics.Tests.Tagging.TagFixtures;

namespace Sptb.Analytics.Tests.Tagging;

/// <summary>
/// T20a acceptance 2: a two-half synthetic match (56 counted events, directions swapped in half 2) whose every number was counted by hand from SyntheticMatch.
/// </summary>
public sealed class TagStatsSyntheticMatchTests
{
    private static readonly TagStatsResult Result = TagStatsCalculator.Compute(SyntheticMatch.Input());

    private static StatsBlock S(Selector<int> period = default, Selector<Guid> team = default, Selector<Guid> player = default) => Result.Summarize(new TagStatsFilter(period, team, player));

    private static Selector<int> Half(int i) => Selector.Is(i);

    private static Selector<Guid> Is(Guid id) => Selector.Is(id);

    private static int Cat(StatsBlock b, ActionCategory c) => b.ByCategory[c];

    [Fact]
    public void Totals_and_diagnostics()
    {
        Assert.Equal(63, S().EventCount);
        Assert.Equal(65, Result.Diagnostics.EventsGiven);
        Assert.Equal(1, Result.Diagnostics.ExcludedDeleted);
        Assert.Equal(1, Result.Diagnostics.ExcludedOtherMatch);
        Assert.Equal(63, Result.Diagnostics.EventsCounted);
        Assert.Equal(63, Result.Rows.Count);
        Assert.Equal(0, Result.Diagnostics.PlayerNotInRoster);
        Assert.Equal(0, Result.Diagnostics.PlayerTeamMismatch);
    }

    [Fact]
    public void Whole_match_shots_passes_and_fouls()
    {
        var b = S();
        Assert.Equal(18, b.Shots.Total);
        Assert.Equal(5, b.Shots.Goals);
        Assert.Equal(1, b.Shots.NoGoalUnspecified);
        Assert.Equal(1, b.Shots.Other);
        Assert.Equal(13, b.Passes.Successful);
        Assert.Equal(4, b.Passes.NotSuccessful);
        Assert.Equal(1, b.Passes.Other);
        Assert.Equal(1, b.Passes.OutcomeUnknown);
        Assert.Equal(19, b.Passes.Total);
        Assert.Equal(13.0 / 17.0, b.Passes.SuccessRate.Value, 12);
        Assert.Equal(7, b.Fouls.Total);
        Assert.Equal(1, b.Fouls.OtherOutcome);
        Assert.Equal(2, b.Fouls.Yellow);
        Assert.Equal(2, b.Fouls.Red);
        Assert.Equal(1, b.Fouls.NoCard);
        Assert.Equal(1, b.Fouls.OutcomeUnknown);
    }

    [Fact]
    public void Halves_split_44_16_and_3_unknown()
    {
        Assert.Equal(44, S(Half(1)).EventCount);
        Assert.Equal(16, S(Half(2)).EventCount);
        Assert.Equal(3, S(Selector.UnknownOnly<int>()).EventCount);
        var groups = Result.ByPeriod();
        Assert.Equal([1, 2], groups.Take(2).Select(g => g.PeriodIndex.Value));
        Assert.False(groups[2].PeriodIndex.IsKnown);
        Assert.Equal([44, 16, 3], groups.Select(g => g.Stats.EventCount));
    }

    [Fact]
    public void Teams_split_39_21_and_3_unknown_team()
    {
        Assert.Equal(39, S(team: Is(Home)).EventCount);
        Assert.Equal(21, S(team: Is(Away)).EventCount);
        Assert.Equal(3, S(team: Selector.UnknownOnly<Guid>()).EventCount);
        var groups = Result.ByTeam(default);
        Assert.Equal(3, groups.Count);
        Assert.Equal(Home, groups[0].TeamId.Value);
        Assert.Equal("Home", groups[0].Name.Value);
        Assert.Equal(Away, groups[1].TeamId.Value);
        Assert.False(groups[2].TeamId.IsKnown);
        Assert.Equal(63, groups.Sum(g => g.Stats.EventCount));
    }

    [Fact]
    public void Home_first_half_counts()
    {
        var b = S(Half(1), Is(Home));
        Assert.Equal(28, b.EventCount);
        Assert.Equal(7, b.Shots.Total);
        Assert.Equal(2, b.Shots.Goals);
        Assert.Equal(1, b.Shots.OnTarget);
        Assert.Equal(1, b.Shots.Saved);
        Assert.Equal(1, b.Shots.OffTarget);
        Assert.Equal(1, b.Shots.Blocked);
        Assert.Equal(1, b.Shots.OutcomeUnknown);
        Assert.Equal(0, b.Shots.NoGoalUnspecified);
        Assert.Equal(0, b.Shots.Other);
        Assert.Equal(4, b.Shots.OnTargetTotal);
        Assert.Equal(8, b.Passes.Total);
        Assert.Equal(5, b.Passes.Successful);
        Assert.Equal(2, b.Passes.NotSuccessful);
        Assert.Equal(0, b.Passes.Other);
        Assert.Equal(1, b.Passes.OutcomeUnknown);
        Assert.Equal(5.0 / 7.0, b.Passes.SuccessRate.Value, 12);
        Assert.Equal(3, b.Fouls.Total);
        Assert.Equal(1, b.Fouls.Yellow);
        Assert.Equal(1, b.Fouls.NoCard);
        Assert.Equal(1, b.Fouls.OtherOutcome);
        Assert.Equal(1, b.SetPieces["freekick_crossed"]);
        Assert.Equal(1, b.SetPieces["throw_in"]);
        Assert.Equal(1, b.SetPieces["goalkick"]);
        Assert.Equal(1, b.SetPieces["corner_crossed"]);
        Assert.Equal(1, b.SetPieces["shot_penalty"]);
        Assert.Equal(0, b.SetPieces["freekick_short"]);
        Assert.Equal(1, b.SetPieces["corner_unspecified"]);
        Assert.Equal(0, b.SetPieces["freekick_unspecified"]);
        Assert.Equal(10, b.SetPieces.Count);
        Assert.Equal(7, Cat(b, ActionCategory.Shot));
        Assert.Equal(6, Cat(b, ActionCategory.Pass));
        Assert.Equal(5, Cat(b, ActionCategory.SetPiece));
        Assert.Equal(3, Cat(b, ActionCategory.Foul));
        Assert.Equal(1, Cat(b, ActionCategory.Tackle));
        Assert.Equal(1, Cat(b, ActionCategory.Interception));
        Assert.Equal(1, Cat(b, ActionCategory.Keeper));
        Assert.Equal(1, Cat(b, ActionCategory.Dribble));
        Assert.Equal(0, Cat(b, ActionCategory.Clearance));
        Assert.Equal(0, Cat(b, ActionCategory.BadTouch));
        Assert.Equal(5, b.ByType["pass"]);
        Assert.Equal(3, b.ByType["foul"]);
        Assert.Equal(1, b.ByType["cross"]);
        Assert.Equal(6, b.ByType["shot"]);
        Assert.Equal(1, b.ByType["shot_penalty"]);
        Assert.Equal(1, b.ByType["corner_unspecified"]);
        Assert.Equal(24, b.ByType.Count);
        Assert.False(b.GeneralByCode.ContainsKey("CORNER"));
        Assert.Equal(1, b.GeneralByCode["ATTACK"]);
        Assert.Single(b.GeneralByCode);
        Assert.Equal(1, b.UnmappedByType["weird_type"]);
        Assert.Equal(1, b.ButtonMissingByCode["GHOST"]);
    }

    [Fact]
    public void Home_first_half_per_player_with_a_no_player_group()
    {
        var home = Result.ByTeam(Half(1))[0];
        Assert.Equal(28, home.Stats.EventCount);
        Assert.Equal(["Hanna", "Hugo"], home.Players.Take(2).Select(p => p.DisplayName.Value));
        var h1 = home.Players[0].Stats;
        var h2 = home.Players[1].Stats;
        var none = home.Players[2];
        Assert.False(none.PlayerId.IsKnown);
        Assert.Equal(3, home.Players.Count);
        Assert.Equal(16, h1.EventCount);
        Assert.Equal(8, h2.EventCount);
        Assert.Equal(4, none.Stats.EventCount);
        Assert.Equal(28, home.Players.Sum(p => p.Stats.EventCount));

        Assert.Equal(4, h1.Shots.Total);
        Assert.Equal(2, h1.Shots.Goals);
        Assert.Equal(1, h1.Shots.OnTarget);
        Assert.Equal(1, h1.Shots.OutcomeUnknown);
        Assert.Equal(6, h1.Passes.Total);
        Assert.Equal(5, h1.Passes.Successful);
        Assert.Equal(1, h1.Passes.NotSuccessful);
        Assert.Equal(5.0 / 6.0, h1.Passes.SuccessRate.Value, 12);
        Assert.Equal(1, h1.Fouls.Yellow);
        Assert.Equal(1, h1.Fouls.OtherOutcome);
        Assert.Equal(1, h1.SetPieces["freekick_crossed"]);
        Assert.Equal(1, h1.UnmappedByType["weird_type"]);
        Assert.Equal(1, h1.ButtonMissingByCode["GHOST"]);

        Assert.Equal(2, h2.Shots.Total);
        Assert.Equal(1, h2.Shots.Saved);
        Assert.Equal(1, h2.Shots.OffTarget);
        Assert.Equal(2, h2.Passes.Total);
        Assert.Equal(0, h2.Passes.Successful);
        Assert.Equal(1, h2.Passes.NotSuccessful);
        Assert.Equal(0.0, h2.Passes.SuccessRate.Value, 12);
        Assert.Equal(1, h2.SetPieces["corner_unspecified"]);
        Assert.Empty(h2.GeneralByCode);

        Assert.Equal(1, none.Stats.Shots.Blocked);
        Assert.Equal(1, none.Stats.SetPieces["goalkick"]);
        Assert.Equal(1, none.Stats.GeneralByCode["ATTACK"]);
    }

    [Fact]
    public void Away_first_half_counts()
    {
        var b = S(Half(1), Is(Away));
        Assert.Equal(14, b.EventCount);
        Assert.Equal(3, b.Shots.Total);
        Assert.Equal(1, b.Shots.Goals);
        Assert.Equal(1, b.Shots.Saved);
        Assert.Equal(1, b.Shots.OffTarget);
        Assert.Equal(4, b.Passes.Total);
        Assert.Equal(0.75, b.Passes.SuccessRate.Value, 12);
        Assert.Equal(2, b.Fouls.Total);
        Assert.Equal(1, b.Fouls.Yellow);
        Assert.Equal(1, b.Fouls.Red);
        Assert.Equal(1, b.SetPieces["freekick_short"]);
        Assert.Equal(1, b.SetPieces["shot_freekick"]);
        Assert.Equal(1, b.SetPieces["freekick_unspecified"]);
        Assert.Equal(3, Cat(b, ActionCategory.Shot));
        Assert.Equal(3, Cat(b, ActionCategory.Pass));
        Assert.Equal(2, Cat(b, ActionCategory.SetPiece));
        Assert.Equal(1, Cat(b, ActionCategory.Clearance));
        Assert.Equal(1, Cat(b, ActionCategory.BadTouch));
        Assert.Equal(1, Cat(b, ActionCategory.Keeper));
        Assert.Equal(1, Cat(b, ActionCategory.Dribble));

        var away = Result.ByTeam(Half(1))[1];
        Assert.Equal(["Anna", "Axel"], away.Players.Take(2).Select(p => p.DisplayName.Value));
        Assert.Equal([7, 6, 1], away.Players.Select(p => p.Stats.EventCount));
    }

    [Fact]
    public void Second_half_counts()
    {
        var home = S(Half(2), Is(Home));
        Assert.Equal(9, home.EventCount);
        Assert.Equal(3, home.Shots.Total);
        Assert.Equal(1, home.Shots.Blocked);
        Assert.Equal(1, home.Shots.Goals);
        Assert.Equal(1, home.Shots.Other);
        Assert.Equal(3, home.Passes.Total);
        Assert.Equal(2, home.Passes.Successful);
        Assert.Equal(1, home.Passes.NotSuccessful);
        Assert.Equal(1, home.SetPieces["corner_short"]);
        Assert.Equal(1, home.Fouls.Red);
        Assert.Equal(1, Cat(home, ActionCategory.Tackle));
        Assert.Equal(1, Cat(home, ActionCategory.Keeper));

        var away = S(Half(2), Is(Away));
        Assert.Equal(6, away.EventCount);
        Assert.Equal(2, away.Shots.Total);
        Assert.Equal(1, away.Shots.OnTarget);
        Assert.Equal(1, away.Shots.NoGoalUnspecified);
        Assert.Equal(2, away.Passes.Total);
        Assert.Equal(1, away.Passes.Successful);
        Assert.Equal(0, away.Passes.NotSuccessful);
        Assert.Equal(1, away.Passes.Other);
        Assert.Equal(1.0, away.Passes.SuccessRate.Value, 12);
        Assert.Equal(1, away.SetPieces["throw_in"]);
        Assert.Equal(1, Cat(away, ActionCategory.Keeper));
    }

    [Fact]
    public void Unknown_team_and_unknown_half_groups()
    {
        var ut = S(team: Selector.UnknownOnly<Guid>());
        Assert.Equal(3, ut.EventCount);
        Assert.Equal(1, ut.Shots.Goals);
        Assert.Equal(1, ut.Passes.Successful);
        Assert.Equal(1, ut.Fouls.OutcomeUnknown);
        Assert.Equal(2, S(Half(1), Selector.UnknownOnly<Guid>()).EventCount);
        Assert.Equal(1, S(Half(2), Selector.UnknownOnly<Guid>()).EventCount);

        var unknownHalfHome = S(Selector.UnknownOnly<int>(), Is(Home));
        Assert.Equal(2, unknownHalfHome.EventCount);
        Assert.Equal(1, unknownHalfHome.Shots.OffTarget);
        Assert.Equal(1, unknownHalfHome.Passes.Successful);
        Assert.Equal(1, unknownHalfHome.SetPieces["shot_penalty"]);
        Assert.Equal(1, S(Selector.UnknownOnly<int>(), Is(Away)).Shots.Saved);
    }

    [Fact]
    public void A_filter_on_a_named_player_never_picks_up_the_no_player_group()
    {
        Assert.Equal(16, S(Half(1), Is(Home), Is(H1)).EventCount);
        Assert.Equal(4, S(Half(1), Is(Home), Selector.UnknownOnly<Guid>()).EventCount);
    }

    [Fact]
    public void Every_regrouping_adds_up_to_the_total()
    {
        Assert.Equal(63, Result.ByPeriod().Sum(g => g.Stats.EventCount));
        Assert.Equal(63, Result.ByTeam(default).Sum(g => g.Stats.EventCount));
        foreach (var half in new[] { Half(1), Half(2), Selector.UnknownOnly<int>() })
        {
            var teams = Result.ByTeam(half);
            Assert.Equal(S(half).EventCount, teams.Sum(t => t.Stats.EventCount));
            foreach (var t in teams) Assert.Equal(t.Stats.EventCount, t.Players.Sum(p => p.Stats.EventCount));
        }
    }

    [Fact]
    public void Rows_are_ordered_by_video_then_frame_and_carry_labels_time_and_classification()
    {
        var rows = Result.Rows;
        var videoOrder = rows.Select(r => r.VideoId).Distinct().ToList();
        Assert.Equal([V1, V2, V3], videoOrder);
        foreach (var g in rows.GroupBy(r => r.VideoId)) Assert.Equal(g.Select(r => r.Frame).Order(), g.Select(r => r.Frame));
        Assert.Equal(G(1053), rows[^1].EventId);

        var pass = rows.Single(r => r.EventId == G(1008));
        Assert.Equal(SyntheticMatch.F1(8), pass.Frame);
        Assert.Equal(12.0, pass.VideoSeconds.Value, 12);
        Assert.Equal(1, pass.PeriodIndex.Value);
        Assert.Equal("00:08", pass.PeriodClock.Value);
        Assert.Equal("Home", pass.TeamName.Value);
        Assert.Equal("Hanna", pass.PlayerName.Value);
        Assert.Equal("pass", pass.Code);
        Assert.Equal("th-pass", pass.LabelTh.Value);
        Assert.Equal("en-pass", pass.LabelEn.Value);
        Assert.Equal("pass", pass.SpadlType.Value);
        Assert.Equal(EventClassification.Mapped, pass.Classification);
        Assert.Equal(ActionCategory.Pass, pass.Category);
        Assert.Equal("success", pass.Outcome.Value);
        Assert.Equal(Source.Human, pass.Source);
        Assert.Equal(TimeQuality.VideoTagged, pass.TimeQuality.Value);

        var second = rows.Single(r => r.EventId == G(1041));
        Assert.Equal(2, second.PeriodIndex.Value);
        Assert.Equal("00:41", second.PeriodClock.Value);
        Assert.Equal(F2Seconds(41), second.VideoSeconds.Value, 12);

        var attack = rows.Single(r => r.EventId == G(1023));
        Assert.Equal(EventClassification.General, attack.Classification);
        Assert.Null(attack.Category);
        Assert.Equal(UnknownReason.NotApplicable, attack.SpadlType.Reason);
        Assert.Equal(SyntheticMatch.F1(30), attack.EndFrame);

        var corner = rows.Single(r => r.EventId == G(1022));
        Assert.Equal(UnknownReason.Ambiguous, corner.SpadlType.Reason);
        Assert.Equal(EventClassification.Mapped, corner.Classification);
        Assert.Equal(ActionCategory.SetPiece, corner.Category);
        Assert.Equal("corner_unspecified", corner.ActionKind.Value);
        var freeKick = rows.Single(r => r.EventId == G(1059));
        Assert.Equal(EventClassification.Mapped, freeKick.Classification);
        Assert.Equal("freekick_unspecified", freeKick.ActionKind.Value);
        Assert.Equal("pass", pass.ActionKind.Value);
        Assert.False(attack.ActionKind.IsKnown);

        var weird = rows.Single(r => r.EventId == G(1055));
        Assert.Equal(EventClassification.UnmappedSpadl, weird.Classification);
        Assert.Equal("weird_type", weird.SpadlType.Value);

        var ghost = rows.Single(r => r.EventId == G(1056));
        Assert.Equal(EventClassification.ButtonMissing, ghost.Classification);
        Assert.Equal(UnknownReason.MissingData, ghost.LabelTh.Reason);

        var noTeam = rows.Single(r => r.EventId == G(1049));
        Assert.Equal(UnknownReason.NotTagged, noTeam.TeamName.Reason);
        Assert.Equal(UnknownReason.NotTagged, noTeam.PlayerName.Reason);

        var noHalf = rows.Single(r => r.EventId == G(1053));
        Assert.False(noHalf.PeriodIndex.IsKnown);
        Assert.False(noHalf.PeriodClock.IsKnown);
        Assert.False(noHalf.VideoSeconds.IsKnown);
    }

    private static double F2Seconds(int t) => SyntheticMatch.F2(t) / 25.0;

    [Fact]
    public void Shot_map_has_one_entry_per_shot_with_raw_and_turned_positions()
    {
        Assert.Equal(18, Result.Shots.Count);
        Assert.Equal(S().Shots.Total, Result.Shots.Count);

        var pen = Result.Shots.Single(s => s.EventId == G(1007));
        Assert.Equal("shot_penalty", pen.SpadlType);
        Assert.Equal(ShotOutcomeClass.Goal, pen.OutcomeClass);
        Assert.Equal(new PitchPoint(94, 34), pen.Location.Raw.Value);
        Assert.Equal(new PitchPoint(94, 34), pen.Location.AttackLeftToRight.Value);
        Assert.Equal(11.0, pen.DistanceMetres.Value, 9);
        Assert.Equal(0.6424100014274463, pen.AngleRadians.Value, 9);
        Assert.Equal(SyntheticMatch.F1(7), pen.Frame);
        Assert.Equal(1, pen.PeriodIndex.Value);
        Assert.Equal(Home, pen.TeamId.Value);
        Assert.Equal(H1, pen.PlayerId.Value);

        // away attacks G1 in half 1: raw (10,34) turns to (95,34)
        var away = Result.Shots.Single(s => s.EventId == G(1024));
        Assert.Equal(new PitchPoint(10, 34), away.Location.Raw.Value);
        Assert.Equal(new PitchPoint(95, 34), away.Location.AttackLeftToRight.Value);
        Assert.Equal(10.0, away.DistanceMetres.Value, 9);
        Assert.Equal(2 * Math.Atan(3.66 / 10), away.AngleRadians.Value, 9);

        // home attacks G1 in half 2: raw (20,30) turns to (85,38)
        var h2 = Result.Shots.Single(s => s.EventId == G(1037));
        Assert.Equal(new PitchPoint(85, 38), h2.Location.AttackLeftToRight.Value);
        Assert.Equal(Math.Sqrt(20 * 20 + 4 * 4), h2.DistanceMetres.Value, 9);
        Assert.Equal(ShotOutcomeClass.Blocked, h2.OutcomeClass);

        var missed = Result.Shots.Single(s => s.EventId == G(1054));
        Assert.Equal(ShotOutcomeClass.OffTarget, missed.OutcomeClass);
        Assert.False(missed.PeriodIndex.IsKnown);
        Assert.False(missed.Location.AttackLeftToRight.IsKnown);
        Assert.False(missed.DistanceMetres.IsKnown);

        var noTeam = Result.Shots.Single(s => s.EventId == G(1050));
        Assert.Equal(new PitchPoint(10, 10), noTeam.Location.Raw.Value);
        Assert.Equal(UnknownReason.NotTagged, noTeam.Location.AttackLeftToRight.Reason);
        Assert.Equal(UnknownReason.NotTagged, noTeam.DistanceMetres.Reason);
        Assert.Equal(UnknownReason.NotTagged, noTeam.AngleRadians.Reason);

        var noOutcome = Result.Shots.Single(s => s.EventId == G(1006));
        Assert.Equal(ShotOutcomeClass.OutcomeUnknown, noOutcome.OutcomeClass);
        Assert.False(noOutcome.Outcome.IsKnown);
    }

    [Fact]
    public void Xg_is_unknown_not_applicable_for_every_shot()
    {
        Assert.All(Result.Shots, s => Assert.Equal(UnknownReason.NotApplicable, s.Xg.Reason));
    }

    [Fact]
    public void A_model_that_is_given_receives_the_features_of_each_shot()
    {
        var seen = new List<XgFeatures>();
        var model = new RecordingModel(seen);
        var result = TagStatsCalculator.Compute(SyntheticMatch.Input(), model);
        Assert.Equal(18, seen.Count);
        Assert.Equal(18, result.Shots.Count(s => s.Xg.IsKnown && s.Xg.Value == 0.5));
        Assert.Equal(2, seen.Count(f => f.IsPenalty));
        Assert.Single(seen, f => f.IsDirectFreeKick);
        Assert.Equal(11.0, seen.Single(f => f.IsPenalty && f.DistanceMetres.IsKnown).DistanceMetres.Value, 9);
        Assert.Equal(15, seen.Count(f => f.DistanceMetres.IsKnown));
    }

    [Fact]
    public void Pass_map_has_one_entry_per_pass_and_the_network_is_unknown_not_tagged()
    {
        Assert.Equal(19, Result.Passes.Count);
        Assert.Equal(S().Passes.Total, Result.Passes.Count);
        Assert.Equal(19, Result.PassNetwork.PassCount);
        Assert.False(Result.PassNetwork.Edges.IsKnown);
        Assert.Equal(UnknownReason.NotTagged, Result.PassNetwork.Edges.Reason);

        var p = Result.Passes.Single(x => x.EventId == G(1027));
        Assert.Equal(A1, p.PasserId.Value);
        Assert.Equal(new PitchPoint(60, 30), p.Start.Raw.Value);
        Assert.Equal(new PitchPoint(45, 38), p.Start.AttackLeftToRight.Value);
        Assert.Equal(new PitchPoint(55, 38), p.End.AttackLeftToRight.Value);
        Assert.True(p.Success.Value);

        Assert.False(Result.Passes.Single(x => x.EventId == G(1010)).Success.Value);
        Assert.False(Result.Passes.Single(x => x.EventId == G(1011)).Success.IsKnown);
        Assert.Equal("corner_crossed", Result.Passes.Single(x => x.EventId == G(1013)).SpadlType);
        Assert.Equal("freekick_short", Result.Passes.Single(x => x.EventId == G(1030)).SpadlType);
        Assert.Equal("cross", Result.Passes.Single(x => x.EventId == G(1012)).SpadlType);
        Assert.Equal("freekick_crossed", Result.Passes.Single(x => x.EventId == G(1060)).SpadlType);
        Assert.True(Result.Passes.Single(x => x.EventId == G(1060)).Success.Value);
        Assert.False(Result.Passes.Single(x => x.EventId == G(1065)).Success.Value);
        var other = Result.Passes.Single(x => x.EventId == G(1064)).Success;
        Assert.False(other.IsKnown);
        Assert.Equal(UnknownReason.Ambiguous, other.Reason);
        Assert.DoesNotContain(Result.Passes, x => x.EventId == G(1014));
        Assert.DoesNotContain(Result.Passes, x => x.EventId == G(1022));
        Assert.DoesNotContain(Result.Passes, x => x.EventId == G(1059));
        Assert.DoesNotContain(Result.Shots, x => x.EventId == G(1022) || x.EventId == G(1059));
    }

    private sealed class RecordingModel(List<XgFeatures> seen) : IXgModel
    {
        public string Name => "recording";

        public Known<double> Estimate(XgFeatures features)
        {
            seen.Add(features);
            return Known.Of(0.5);
        }
    }
}
