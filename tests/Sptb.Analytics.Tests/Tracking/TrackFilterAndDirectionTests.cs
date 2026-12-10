using Sptb.Analytics.Tagging;
using Sptb.Analytics.Tracking;
using Sptb.Domain;
using Xunit;
using static Sptb.Analytics.Tests.Tagging.TagFixtures;
using static Sptb.Analytics.Tests.Tracking.TrackFixtures;

namespace Sptb.Analytics.Tests.Tracking;

/// <summary>T21a acceptance 5: attacking direction per half, deleted tracks, referees; plus the filters and the roster rules.</summary>
public sealed class TrackFilterAndDirectionTests
{
    private static TrackStatsInput TwoHalvesOfOnePlayer(IReadOnlyList<AttackingDirection>? directions = null)
    {
        var t1 = MakeTrack(1, player: K(H1), video: V1);
        var t2 = MakeTrack(2, player: K(H1), video: V2);
        // half 1: home attacks G2, stands at (30.5, 20.5). half 2: home attacks G1, stands at (74.5, 47.5) = (30.5, 20.5) turned.
        return Input([With(t1, Stand(t1, 0, 250, 30.5, 20.5)), With(t2, Stand(t2, 0, 250, 74.5, 47.5))], directions: directions);
    }

    [Fact]
    public void A_player_with_two_tracks_on_two_videos_is_one_subject()
    {
        var result = Compute(TwoHalvesOfOnePlayer());
        var s = Assert.Single(result.Subjects);
        Assert.Equal(H1, s.PlayerId);
        Assert.Equal([TrackGuid(1), TrackGuid(2)], s.TrackIds);
        Assert.Equal(Home, s.Team.Value);
    }

    [Fact]
    public void The_second_half_is_turned_so_the_team_still_attacks_left_to_right()
    {
        var s = Compute(TwoHalvesOfOnePlayer()).Subjects[0];
        var p1 = PeriodOf(s, 1);
        var p2 = PeriodOf(s, 2);
        AssertPoint(30.5, 20.5, p1.MeanPositionAttackLeftToRight);
        AssertPoint(30.5, 20.5, p2.MeanPositionAttackLeftToRight);
        AssertPoint(74.5, 47.5, p2.MeanPositionRaw);
        // the same answer as the one function of T20a
        var turned = AttackNormalizer.Normalize(K(new PitchPoint(74.5, 47.5)), K(PlayDirection.TowardG1), K(105.0), K(68.0));
        AssertPoint(turned.Value.X, turned.Value.Y, p2.MeanPositionAttackLeftToRight);
        AssertPoint(30.5, 20.5, s.Total.MeanPositionAttackLeftToRight);
        AssertPoint(52.5, 34, s.Total.MeanPositionRaw);
    }

    [Fact]
    public void The_oriented_heatmap_puts_both_halves_in_the_same_cell_and_the_raw_heatmap_does_not()
    {
        var oriented = Compute(TwoHalvesOfOnePlayer()).Subjects[0].Total.Heatmap.Value;
        Assert.Equal(HeatmapOrientation.AttackLeftToRight, oriented.Orientation);
        Assert.Equal(20.0, oriented.SecondsAt(30, 20), 9);
        var raw = Compute(TwoHalvesOfOnePlayer(), new TrackStatsOptions { HeatmapOrientation = HeatmapOrientation.Raw }).Subjects[0].Total.Heatmap.Value;
        Assert.Equal(10.0, raw.SecondsAt(30, 20), 9);
        Assert.Equal(10.0, raw.SecondsAt(74, 47), 9);
    }

    [Fact]
    public void An_unknown_direction_is_not_guessed_the_seconds_are_counted_apart_and_the_attack_mean_is_unknown()
    {
        var directions = new[]
        {
            Dir(1, Home, K(PlayDirection.TowardG2)),
            Dir(2, Home, U<PlayDirection>()),
        };
        var s = Compute(TwoHalvesOfOnePlayer(directions)).Subjects[0];
        var p2 = PeriodOf(s, 2);
        Assert.False(p2.MeanPositionAttackLeftToRight.IsKnown);
        Assert.Equal(UnknownReason.NotTagged, p2.MeanPositionAttackLeftToRight.Reason);
        AssertPoint(74.5, 47.5, p2.MeanPositionRaw);
        Assert.Equal(10.0, p2.Heatmap.Value.SecondsNotNormalizable, 9);
        Assert.Equal(0.0, p2.Heatmap.Value.SecondsInGrid, 9);
        Assert.False(s.Total.MeanPositionAttackLeftToRight.IsKnown);
        var tm = s.Total.Heatmap.Value;
        Assert.Equal(10.0, tm.SecondsInGrid, 9);
        Assert.Equal(10.0, tm.SecondsNotNormalizable, 9);
        Assert.Equal(s.Total.Coverage.ObservedSeconds, tm.TotalObservedSeconds, 9);
    }

    [Fact]
    public void A_deleted_track_is_not_counted_and_is_reported()
    {
        var kept = MakeTrack(1);
        var gone = MakeTrack(2, deleted: true);
        var result = Compute(Input([With(kept, Stand(kept, 0, 100, 30, 20)), With(gone, Stand(gone, 0, 100, 40, 20))]));
        Assert.Single(result.Subjects);
        Assert.Equal(TrackGuid(1), result.Subjects[0].TrackIds.Single());
        Assert.Equal(1, result.Diagnostics.TracksDeleted);
        Assert.Equal(2, result.Diagnostics.TracksGiven);
        Assert.Equal(1, result.Diagnostics.TracksUsed);
        Assert.Equal(100, result.Teams.First(t => t.TeamId.Value == Home).Total.Coverage.ObservedFrames);
    }

    [Fact]
    public void Referees_are_not_counted_by_default_goalkeepers_are_and_the_filter_can_change_it()
    {
        var player = MakeTrack(1);
        var keeper = MakeTrack(2, role: K(TrackRole.Goalkeeper));
        var referee = MakeTrack(3, team: U<Guid>(), role: K(TrackRole.Referee));
        var other = MakeTrack(4, role: K(TrackRole.Other));
        var unknownRole = MakeTrack(5, role: U<TrackRole>());
        TrackStatsInput Make(TrackStatsFilter? f) => Input(
            [With(player, Stand(player, 0, 50, 30, 20)), With(keeper, Stand(keeper, 0, 50, 5, 34)), With(referee, Stand(referee, 0, 50, 50, 34)), With(other, Stand(other, 0, 50, 60, 34)), With(unknownRole, Stand(unknownRole, 0, 50, 70, 34))],
            f);
        var def = Compute(Make(null));
        Assert.Equal([TrackGuid(1), TrackGuid(2)], def.Subjects.Select(s => s.TrackIds.Single()).Order());
        Assert.Equal(3, def.Diagnostics.TracksExcludedRole);
        Assert.Equal(2, def.Diagnostics.TracksUsed);

        var refs = Compute(Make(new TrackStatsFilter { Roles = [TrackRole.Referee] }));
        Assert.Equal(TrackGuid(3), refs.Subjects.Single().TrackIds.Single());
        Assert.False(refs.Subjects.Single().Team.IsKnown);

        var withUnknown = Compute(Make(new TrackStatsFilter { IncludeUnknownRole = true }));
        Assert.Equal(3, withUnknown.Subjects.Count);
        Assert.Contains(withUnknown.Subjects, s => !s.Role.IsKnown);
    }

    [Fact]
    public void A_confirmed_player_takes_the_roster_team_and_a_disagreeing_track_team_is_reported()
    {
        var t = MakeTrack(1, team: K(Away), player: K(H1));
        var result = Compute(Input([With(t, Stand(t, 0, 50, 30, 20))]));
        Assert.Equal(Home, result.Subjects.Single().Team.Value);
        Assert.Equal(1, result.Diagnostics.PlayerTeamMismatch);
    }

    [Fact]
    public void A_player_not_in_the_roster_keeps_the_track_team_and_is_reported()
    {
        var t = MakeTrack(1, team: K(Away), player: K(G(777)));
        var result = Compute(Input([With(t, Stand(t, 0, 50, 30, 20))]));
        Assert.Equal(Away, result.Subjects.Single().Team.Value);
        Assert.Equal(1, result.Diagnostics.PlayerNotInRoster);
    }

    [Fact]
    public void Two_tracks_of_one_player_that_overlap_in_time_lose_the_overlap_because_nobody_can_say_which_is_right()
    {
        var a = MakeTrack(1, player: K(H1));
        var b = MakeTrack(2, player: K(H1));
        var result = Compute(Input([With(a, Stand(a, 0, 100, 30, 20)), With(b, Stand(b, 50, 100, 30, 20))]));
        var total = result.Subjects.Single().Total;
        Assert.Equal(100, total.Coverage.Dropped.ConflictingFrame); // frames 50..99, two points each
        Assert.Equal(100, total.Coverage.ObservedFrames); // 0..49 and 100..149
        Assert.Equal(1, total.Coverage.GapSplits); // the 50 dropped frames are a 2 s gap
    }

    [Fact]
    public void A_team_adds_up_its_subjects()
    {
        var a = MakeTrack(1);
        var b = MakeTrack(2);
        var c = MakeTrack(3, team: K(Away));
        var result = Compute(Input([With(a, Run(a, 0, 250, 10, 20, 2)), With(b, Run(b, 0, 250, 10, 40, 4)), With(c, Stand(c, 0, 250, 80, 30))]));
        Assert.Equal([Home, Away], result.Teams.Select(t => t.TeamId.Value));
        var home = result.Teams[0];
        Assert.Equal(2, home.SubjectCount);
        var sa = result.Subjects.Single(s => s.TrackIds.Single() == TrackGuid(1)).Total;
        var sb = result.Subjects.Single(s => s.TrackIds.Single() == TrackGuid(2)).Total;
        Assert.Equal(sa.Physical.TotalMetres.Value + sb.Physical.TotalMetres.Value, home.Total.Physical.TotalMetres.Value, 9);
        Assert.Equal(sb.Physical.MaxSpeedKmh.Value, home.Total.Physical.MaxSpeedKmh.Value, 9);
        Assert.Equal(20.0, home.Total.Heatmap.Value.TotalObservedSeconds, 9);
        Assert.Equal(500, home.Total.Coverage.ObservedFrames);
        Assert.Equal(1, result.Teams[1].SubjectCount);
        Assert.False(home.Total.Coverage.FractionOfWindow.IsKnown);
    }

    [Fact]
    public void A_match_team_with_no_tracks_is_listed_with_unknown_not_zero()
    {
        var a = MakeTrack(1);
        var result = Compute(One(a, Stand(a, 0, 50, 30, 20)));
        var away = result.Teams.Single(t => t.TeamId.TryGetValue(out var id) && id == Away);
        Assert.Equal(0, away.SubjectCount);
        Assert.False(away.Total.Physical.TotalMetres.IsKnown);
        Assert.False(away.Total.Heatmap.IsKnown);
    }

    [Fact]
    public void Subjects_with_no_known_team_are_grouped_apart()
    {
        var a = MakeTrack(1, team: U<Guid>());
        var result = Compute(One(a, Stand(a, 0, 50, 30, 20)));
        var unk = result.Teams[^1];
        Assert.False(unk.TeamId.IsKnown);
        Assert.Equal(1, unk.SubjectCount);
    }

    [Fact]
    public void The_team_player_period_and_time_filters_pick_what_they_say()
    {
        var a = MakeTrack(1, player: K(H1));
        var b = MakeTrack(2, player: K(A1), team: K(Away));
        var c = MakeTrack(3);
        var tracks = new[] { With(a, Stand(a, 0, 1000, 30, 20)), With(b, Stand(b, 0, 1000, 80, 20)), With(c, Stand(c, 0, 1000, 40, 20)) };

        var away = Compute(Input(tracks, new TrackStatsFilter { Team = Selector.Is(Away) }));
        Assert.Equal(A1, away.Subjects.Single().PlayerId);

        var h1 = Compute(Input(tracks, new TrackStatsFilter { Player = Selector.Is(H1) }));
        Assert.Equal(H1, h1.Subjects.Single().PlayerId);

        var noPlayer = Compute(Input(tracks, new TrackStatsFilter { Player = Selector.UnknownOnly<Guid>() }));
        Assert.Equal(TrackGuid(3), noPlayer.Subjects.Single().TrackIds.Single());

        var window = Compute(Input(tracks, new TrackStatsFilter { Window = new TrackTimeWindow(V1, new FrameSpan(200, 399)) }));
        Assert.All(window.Subjects, s => Assert.Equal(200, s.Total.Coverage.ObservedFrames));
        Assert.Equal(200, window.Subjects[0].Periods.Single(p => p.Period.IsKnown && p.Period.Value == 1).Coverage.WindowFrames.Value);

        var half2 = Compute(Input(tracks, new TrackStatsFilter { Period = Selector.Is(2) }));
        Assert.All(half2.Subjects, s => Assert.Equal(0, s.Total.Coverage.ObservedFrames));
        Assert.All(half2.Subjects, s => Assert.Equal(2, s.Periods.Single().Period.Value));

        var half1 = Compute(Input(tracks, new TrackStatsFilter { Period = Selector.Is(1) }));
        Assert.All(half1.Subjects, s => Assert.Equal(1000, s.Total.Coverage.ObservedFrames));
    }

    [Fact]
    public void A_window_on_another_video_selects_nothing_of_this_video()
    {
        var a = MakeTrack(1);
        var result = Compute(Input([With(a, Stand(a, 0, 100, 30, 20))], new TrackStatsFilter { Window = new TrackTimeWindow(V2, new FrameSpan(0, 99)) }));
        Assert.Equal(0, result.Subjects.Single().Total.Coverage.ObservedFrames);
    }

    [Fact]
    public void Frames_outside_every_known_half_are_a_group_of_their_own_with_an_unknown_period()
    {
        var a = MakeTrack(1);
        var pts = Stand(a, 0, 100, 30, 20);
        pts.AddRange(Stand(a, 5000, 100, 30, 20)); // half 1 ends at frame 3999
        var s = Compute(One(a, pts)).Subjects[0];
        var outside = s.Periods.Single(p => !p.Period.IsKnown);
        Assert.Equal(UnknownReason.NotTagged, outside.Period.Reason);
        Assert.Equal(100, outside.Coverage.ObservedFrames);
        Assert.False(outside.Coverage.WindowFrames.IsKnown);
        Assert.Equal(200, s.Total.Coverage.ObservedFrames);
        Assert.Equal(100, PeriodOf(s, 1).Coverage.ObservedFrames);
        Assert.True(s.Total.IsTotal);
        Assert.Equal(UnknownReason.NotApplicable, s.Total.Period.Reason);

        var only = Compute(One(a, pts) with { Filter = new TrackStatsFilter { Period = Selector.UnknownOnly<int>() } }).Subjects[0];
        Assert.Equal(100, only.Total.Coverage.ObservedFrames);
    }

    [Fact]
    public void A_period_with_an_unknown_end_cannot_be_used_and_is_reported()
    {
        var a = MakeTrack(1);
        var input = One(a, Stand(a, 0, 100, 30, 20)) with { Periods = [MakePeriod(1, V1, K(0L), U<long>())] };
        var result = Compute(input);
        Assert.Equal(1, result.Diagnostics.PeriodsIgnored);
        Assert.Single(result.Subjects[0].Periods); // only the group outside known halves
        Assert.False(result.Subjects[0].Periods[0].Period.IsKnown);
    }

    [Fact]
    public void Results_do_not_change_the_input()
    {
        var input = TwoHalvesOfOnePlayer();
        var before = Dump(input.Tracks.Select(t => t.Points.Select(p => p.Pitch)).ToList());
        _ = Compute(input);
        Assert.Equal(before, Dump(input.Tracks.Select(t => t.Points.Select(p => p.Pitch)).ToList()));
    }
}
