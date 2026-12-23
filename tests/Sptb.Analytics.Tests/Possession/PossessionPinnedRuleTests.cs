using Sptb.Analytics.Possession;
using Sptb.Analytics.Tracking;
using Sptb.Domain;
using Xunit;
using static Sptb.Analytics.Tests.Possession.PossessionFixtures;
using static Sptb.Analytics.Tests.Tagging.TagFixtures;
using static Sptb.Analytics.Tests.Tracking.TrackFixtures;

namespace Sptb.Analytics.Tests.Possession;

/// <summary>Rules that the review found no named test for.</summary>
public sealed class PossessionPinnedRuleTests
{
    private static PossessionInput With3(PossessionInput input, Track track, IReadOnlyList<TrackPoint> points) =>
        input with { Tracks = [.. input.Tracks, With(track, points)] };

    private static PossessionReference Ref(long from, long to, Guid team) => new(V1, new FrameSpan(from, to), team, "person");

    [Fact]
    public void A_goalkeeper_holds_the_ball()
    {
        var input = new Scene(30).A(0, 29).Build();
        input = input with { Tracks = [input.Tracks[0] with { Track = input.Tracks[0].Track with { Role = K(TrackRole.Goalkeeper) } }, input.Tracks[1]] };

        Assert.Equal("A[0..29]", Text(Run(input)));
    }

    [Fact]
    public void A_person_of_role_other_next_to_the_ball_has_no_effect()
    {
        var other = MakeTrack(3, team: K(Away), role: K(TrackRole.Other));
        var r = Run(With3(new Scene(30).A(0, 29).Build(), other, Stand(other, 0, 30, Scene.BallX, Scene.BallY + 0.1)));

        Assert.Equal("A[0..29]", Text(r));
        Assert.Equal(1, r.Diagnostics.TracksExcludedRole);
    }

    [Fact]
    public void Two_tracks_of_a_player_not_in_the_roster_with_different_teams_are_unidentified()
    {
        var first = MakeTrack(3, team: K(Home), player: K(G(500)));
        var second = MakeTrack(4, team: K(Away), player: K(G(500)));
        var input = With3(new Scene(30).A(0, 29).Build(), first, [Pt(first, 5, P(Scene.BallX, Scene.BallY + 0.5))]);
        var r = Run(With3(input, second, [Pt(second, 20, P(Scene.BallX, Scene.BallY + 20))]));

        Assert.Equal("A[0..4] unknown:Ambiguous[5..5] A[6..29]", Text(r));
        Assert.Equal(2, r.Diagnostics.TracksUnidentified);
        Assert.Equal(2, r.Diagnostics.PlayerNotInRoster);
    }

    [Fact]
    public void Ball_in_play_of_another_match_is_ignored()
    {
        var none = new Scene(30).A(0, 29);
        none.InPlay.Clear();
        var r = Run(none.Build() with { BallInPlay = [Play(1, 0, 9, matchId: G(2))] });

        Assert.Equal("A[0..29]", Text(r));
        Assert.False(r.Total.BallInPlayKnown);
        Assert.Equal(1, r.Diagnostics.BallInPlaySpansIgnored);
    }

    [Fact]
    public void Periods_of_another_match_are_ignored()
    {
        var input = new Scene(30).A(0, 29).Build();
        var r = Run(input with { Periods = [.. input.Periods, MakePeriod(2, V2, K(0L), K(99L)) with { MatchId = G(2) }] });

        Assert.Equal(30, r.Total.TotalFrames);
        Assert.Single(r.Periods);
        Assert.Equal(0, r.Diagnostics.PeriodsIgnored);
    }

    [Fact]
    public void Ball_in_play_is_not_known_when_only_one_part_of_a_half_has_spans()
    {
        var input = new Scene(30).A(0, 29).Build();
        var r = Run(input with { Periods = [.. input.Periods, MakePeriod(1, V2, K(0L), K(29L))] });

        Assert.False(r.Periods[0].Summary.BallInPlayKnown);
        Assert.Equal(U<double>(UnknownReason.NotTagged), Share(r.Total, 0));
    }

    [Fact]
    public void Known_fraction_and_usable_ball_look_at_in_play_frames_only()
    {
        var scene = new Scene(100).A(0, 39).NoBall(40, 49).NoBall(90, 99);
        scene.InPlay.Clear();
        scene.InPlay.Add((0, 49));
        var r = Run(scene.Build());

        Near(0.8, r.Total.Coverage.KnownFraction); // 40 of 50 in play, not 90 of 100
        Assert.Equal(40, r.Total.Coverage.BallUsableFrames);
    }

    [Fact]
    public void No_held_frame_is_reported_before_too_little_is_known()
    {
        var r = Run(new Scene(100).NoBall(40, 99).Build());

        Near(0.4, r.Total.Coverage.KnownFraction);
        Assert.Equal(U<double>(UnknownReason.NotObserved), Share(r.Total, 0));
    }

    [Fact]
    public void With_two_frame_rates_the_share_is_by_time()
    {
        var home = MakeTrack(1, team: K(Home));
        var away = MakeTrack(2, team: K(Away), video: V2);
        var input = MakeInput(
            [With(home, Stand(home, 0, 100, 49, 34)), With(away, Stand(away, 0, 100, 51, 34))],
            [.. Enumerable.Range(0, 100).Select(f => Ball(f)), .. Enumerable.Range(0, 100).Select(f => Ball(f, V2))],
            [Play(1, 0, 99), Play(2, 0, 99, V2)],
            [MakePeriod(1, V1, K(0L), K(99L)), MakePeriod(2, V2, K(0L), K(99L))],
            [MakeVideo(V1), MakeVideo(V2, 50)]);
        var r = Run(input);

        Assert.Equal((100L, 100L), (r.Total.Teams[0].HeldFrames, r.Total.Teams[1].HeldFrames));
        Near(2.0 / 3, Share(r.Total, 0)); // 4 s against 2 s
    }

    [Theory]
    [InlineData(0, 124, 0)]
    [InlineData(125, 249, 1)]
    [InlineData(126, 249, 0)]
    public void Only_changes_inside_the_window_are_reported(long from, long to, int expected)
    {
        var input = new Scene(250).A(0, 99).B(125, 249).Build() with { Filter = new PossessionFilter { Window = new TrackTimeWindow(V1, new FrameSpan(from, to)) } };
        var r = Run(input);

        Assert.Equal(expected, r.Changes.Count);
        Assert.Equal(expected, r.Total.Changes);
    }

    [Fact]
    public void Only_the_pitch_width_unknown_is_still_no_calibration()
    {
        var r = Run(new Scene(30).A(0, 29).Build() with { Match = MakeMatch(width: U<double>()) });

        Assert.Equal("unknown:NoCalibration[0..29]", Text(r));
    }

    [Fact]
    public void Conflicting_duplicate_video_rows_are_missing_data()
    {
        var r = Run(new Scene(30).A(0, 29).Build() with { Videos = [MakeVideo(V1), MakeVideo(V1, 30)] });

        Assert.Equal([new UnusableVideo(V1, UnknownReason.MissingData)], r.UnusableVideos);
    }

    [Fact]
    public void A_covered_period_is_counted_once_and_skipped_tracks_and_points_are_counted()
    {
        var input = new Scene(30).A(0, 29).Build();
        var elsewhere = MakeTrack(3, team: K(Home), video: V3);
        input = With3(input, elsewhere, Stand(elsewhere, 0, 4, 1, 1));
        input = input with { Tracks = [input.Tracks[0] with { Points = [.. input.Tracks[0].Points, Pt(input.Tracks[0].Track, 500, P(1, 1))] }, .. input.Tracks.Skip(1)] };
        var r = Run(input with { Periods = [.. input.Periods, MakePeriod(2, V1, K(10L), K(19L))] });

        Assert.Equal((0, 1), (r.Diagnostics.PeriodsIgnored, r.Diagnostics.PeriodsOverlapping));
        Assert.Equal((1, 5), (r.Diagnostics.TracksOnVideoWithoutHalf, r.Diagnostics.PointsOutsideHalves));
        Assert.Equal(2, r.Diagnostics.TracksUsed);
    }

    // the changes of this match are at 100 (A to B), 200 (B to A) and 300 (A to B)
    private static PossessionResult ThreeChanges() => Run(new Scene(400).A(0, 99).B(100, 199).A(200, 299).B(300, 399).Build());

    [Fact]
    public void Three_changes_give_the_medians_of_the_errors()
    {
        var c = PossessionComparer.Compare(ThreeChanges(), [Ref(0, 89, Home), Ref(90, 203, Away), Ref(204, 297, Home), Ref(298, 399, Away)]).Changes;

        Assert.Equal(3, c.Matched); // errors +10, -4, +2
        Near(2, c.MedianSignedFrames);
        Near(4, c.MedianAbsoluteFrames);
        Near(0.08, c.MedianSignedSeconds);
        Near(0.16, c.MedianAbsoluteSeconds);
    }

    [Fact]
    public void Two_errors_give_the_mean_of_the_middle_pair()
    {
        var c = PossessionComparer.Compare(ThreeChanges(), [Ref(0, 89, Home), Ref(90, 203, Away), Ref(204, 399, Home)]).Changes;

        Assert.Equal((2, 1), (c.Matched, c.Extra)); // errors +10, -4; the change at 300 is not labelled
        Near(3, c.MedianSignedFrames);
        Near(7, c.MedianAbsoluteFrames);
    }

    [Fact]
    public void The_closest_machine_change_is_paired()
    {
        var r = Run(new Scene(200).A(0, 59).B(60, 79).A(80, 97).B(98, 199).Build()); // A to B at 60 and at 98
        var c = PossessionComparer.Compare(r, [Ref(0, 99, Home), Ref(100, 199, Away)]).Changes;

        Assert.Equal(1, c.Matched);
        Near(-2, c.MedianSignedFrames);
    }

    [Fact]
    public void A_change_in_the_other_direction_is_not_paired()
    {
        var r = Run(new Scene(200).A(0, 99).B(100, 199).Build());
        var c = PossessionComparer.Compare(r, [Ref(0, 99, Away), Ref(100, 199, Home)]).Changes;

        Assert.Equal((1, 0, 1), (c.ReferenceChanges, c.Matched, c.Missed));
    }

    [Fact]
    public void One_machine_change_is_paired_with_one_reference_change_only()
    {
        var r = Run(new Scene(200).A(0, 99).B(100, 199).Build());
        var c = PossessionComparer.Compare(r, [Ref(0, 89, Home), Ref(90, 94, Away), Ref(95, 99, Home), Ref(100, 199, Away)]).Changes;

        Assert.Equal((3, 1, 2), (c.ReferenceChanges, c.Matched, c.Missed));
        Near(0, c.MedianSignedFrames);
    }

    [Fact]
    public void At_29_97_fps_the_error_in_seconds_uses_the_whole_frame_rate()
    {
        var input = new Scene(250).A(0, 99).B(125, 249).Build() with { Videos = [MakeVideo(V1, 30000, 1001)] };
        var c = PossessionComparer.Compare(Run(input), [Ref(0, 114, Home), Ref(115, 249, Away)]).Changes;

        Assert.Equal(1, c.Matched);
        Near(10, c.MedianSignedFrames);
        Near(10.0 * 1001 / 30000, c.MedianSignedSeconds);
        Near(10.0 * 1001 / 30000, c.MedianAbsoluteSeconds);
    }

    [Fact]
    public void Pairing_takes_the_nearest_of_two_reference_changes_in_the_same_direction()
    {
        var r = Run(new Scene(200).A(0, 99).B(100, 199).Build()); // one change, A to B at 100
        var c = PossessionComparer.Compare(r, [Ref(0, 99, Home), Ref(100, 101, Away), Ref(102, 103, Home), Ref(104, 199, Away)]).Changes;

        Assert.Equal((3, 1, 2), (c.ReferenceChanges, c.Matched, c.Missed));
        Near(0, c.MedianSignedFrames);
    }

    [Theory]
    [InlineData(1.5, "contested[0..29]")]
    [InlineData(1.51, "A[0..29]")]
    public void The_contest_margin_includes_exactly_half_a_metre(double other, string expected) =>
        Assert.Equal(expected, Text(Run(new Scene(30).A(0, 29).B(0, 29, other).Build())));

    [Theory]
    [InlineData(3.0, "unknown:Ambiguous[0..29]")]
    [InlineData(3.01, "loose[0..29]")]
    public void An_unidentified_nearest_person_blocks_up_to_exactly_the_keep_radius(double metres, string expected)
    {
        var unknown = MakeTrack(3, team: U<Guid>());
        var input = With3(new Scene(30).A(0, 29, 10).Build(), unknown, Stand(unknown, 0, 30, Scene.BallX, Scene.BallY + metres));

        Assert.Equal(expected, Text(Run(input)));
    }

    [Fact]
    public void Contested_frames_do_not_break_the_keep_radius()
    {
        var r = Run(new Scene(40).A(0, 22).B(20, 22, 1.2).A(23, 39, 2.5).Build());

        Assert.Equal((37L, 3L), (r.Total.Teams[0].DirectFrames, r.Total.Teams[0].CarriedFrames));
    }

    [Theory]
    [InlineData(5, 35)]
    [InlineData(6, 20)]
    public void The_keep_radius_survives_a_gap_of_5_frames_but_not_6(int gap, int direct)
    {
        var from = 20 + gap;
        var r = Run(new Scene(from + 15).A(0, from - 1).B(20, from - 1, 1.2).A(from, from + 14, 2.5).Build());

        Assert.Equal(direct, r.Total.Teams[0].DirectFrames);
    }

    [Fact]
    public void The_keep_radius_is_only_for_the_team_that_was_with_the_ball()
    {
        var r = Run(new Scene(40).A(0, 19).B(20, 39, 2.5).Build());

        Assert.Equal("A[0..39]", Text(r));
        Assert.Equal((0L, 20L), (r.Total.Teams[1].DirectFrames, r.Total.Teams[0].CarriedFrames));
    }

    [Theory]
    [InlineData(true, "A[0..19] contested[20..25]")]
    [InlineData(false, "B[0..19] contested[20..25]")]
    public void An_exact_tie_uses_the_radius_of_the_team_that_still_holds(bool home, string expected)
    {
        var scene = new Scene(26); // 6 tied frames: the keep radius lasts for the run gap of 5 frames
        _ = home ? scene.A(0, 19) : scene.B(0, 19);
        var r = Run(scene.A(20, 25, 2.5).B(20, 25, 2.5).Build(), new PossessionOptions { MaxLooseCarryMs = 0 });

        Assert.Equal(expected, Text(r));
    }
}
