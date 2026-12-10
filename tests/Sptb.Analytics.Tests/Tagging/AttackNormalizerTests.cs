using Sptb.Analytics.Tagging;
using Sptb.Domain;
using Xunit;
using static Sptb.Analytics.Tests.Tagging.TagFixtures;

namespace Sptb.Analytics.Tests.Tagging;

/// <summary>T20a item 5 and acceptance 4 and 5: turning to "attacking left to right", and shot distance and angle against hand-computed values.</summary>
public sealed class AttackNormalizerTests
{
    [Fact]
    public void Toward_g2_keeps_the_point()
    {
        var n = AttackNormalizer.Normalize(P(30, 20), K(PlayDirection.TowardG2), K(105.0), K(68.0));
        Assert.Equal(new PitchPoint(30, 20), n.Value);
    }

    [Fact]
    public void Toward_g2_does_not_need_the_pitch_size()
    {
        var n = AttackNormalizer.Normalize(P(30, 20), K(PlayDirection.TowardG2), U<double>(), U<double>());
        Assert.Equal(new PitchPoint(30, 20), n.Value);
    }

    [Fact]
    public void Toward_g1_turns_to_L_minus_x_and_W_minus_y()
    {
        var n = AttackNormalizer.Normalize(P(30, 20), K(PlayDirection.TowardG1), K(105.0), K(68.0));
        Assert.Equal(new PitchPoint(75, 48), n.Value);
    }

    [Fact]
    public void Toward_g1_keeps_points_outside_the_pitch_as_real_data()
    {
        var n = AttackNormalizer.Normalize(P(-2, 70), K(PlayDirection.TowardG1), K(105.0), K(68.0));
        Assert.Equal(new PitchPoint(107, -2), n.Value);
    }

    [Fact]
    public void Unknown_direction_gives_unknown_not_tagged()
    {
        var n = AttackNormalizer.Normalize(P(30, 20), U<PlayDirection>(UnknownReason.Ambiguous), K(105.0), K(68.0));
        Assert.False(n.IsKnown);
        Assert.Equal(UnknownReason.NotTagged, n.Reason);
    }

    [Fact]
    public void Toward_g1_with_unknown_pitch_size_is_unknown()
    {
        Assert.False(AttackNormalizer.Normalize(P(30, 20), K(PlayDirection.TowardG1), U<double>(), K(68.0)).IsKnown);
        Assert.False(AttackNormalizer.Normalize(P(30, 20), K(PlayDirection.TowardG1), K(105.0), U<double>()).IsKnown);
    }

    [Fact]
    public void Toward_g1_with_unknown_pitch_size_passes_on_the_reason_of_the_pitch_size()
    {
        var p = P(30, 20);
        Assert.Equal(UnknownReason.NoCalibration, AttackNormalizer.Normalize(p, K(PlayDirection.TowardG1), U<double>(UnknownReason.NoCalibration), K(68.0)).Reason);
        Assert.Equal(UnknownReason.Ambiguous, AttackNormalizer.Normalize(p, K(PlayDirection.TowardG1), K(105.0), U<double>(UnknownReason.Ambiguous)).Reason);
        // when both are unknown the length is named first
        Assert.Equal(UnknownReason.NoCalibration, AttackNormalizer.Normalize(p, K(PlayDirection.TowardG1), U<double>(UnknownReason.NoCalibration), U<double>(UnknownReason.Ambiguous)).Reason);
        // an unknown direction is still NotTagged, whatever the pitch says
        Assert.Equal(UnknownReason.NotTagged, AttackNormalizer.Normalize(p, U<PlayDirection>(), U<double>(UnknownReason.NoCalibration), K(68.0)).Reason);
        // measuring a turned point with an unknown pitch size also names the pitch reason
        var (d, a) = ShotGeometry.Measure(P(90, 30), U<double>(UnknownReason.NoCalibration), K(68.0));
        Assert.Equal(UnknownReason.NoCalibration, d.Reason);
        Assert.Equal(UnknownReason.NoCalibration, a.Reason);
    }

    [Fact]
    public void Unknown_point_stays_unknown_with_its_own_reason()
    {
        var n = AttackNormalizer.Normalize(U<PitchPoint>(UnknownReason.NotObserved), K(PlayDirection.TowardG1), K(105.0), K(68.0));
        Assert.Equal(UnknownReason.NotObserved, n.Reason);
    }

    [Fact]
    public void Pair_returns_raw_and_turned_without_changing_the_raw()
    {
        var raw = P(30, 20);
        var pair = AttackNormalizer.Pair(raw, K(PlayDirection.TowardG1), K(105.0), K(68.0));
        Assert.Equal(raw, pair.Raw);
        Assert.Equal(new PitchPoint(75, 48), pair.AttackLeftToRight.Value);
    }

    [Fact]
    public void Turning_twice_gives_the_original_point()
    {
        var once = AttackNormalizer.Normalize(P(12.5, 7.25), K(PlayDirection.TowardG1), K(105.0), K(68.0));
        var twice = AttackNormalizer.Normalize(once, K(PlayDirection.TowardG1), K(105.0), K(68.0));
        Assert.Equal(new PitchPoint(12.5, 7.25), twice.Value);
    }

    // The five hand-computed points of acceptance 5 (L = 105, W = 68, goal centre (105, 34), posts at Y = 34 -+ 3.66).
    // Distance is Pythagoras; the angle is atan2(|cross|, dot) of the two post vectors; values below were worked out on paper:
    //   front (100,34): 2 atan(3.66/5);  penalty spot (94,34): 2 atan(3.66/11);  corner (105,0): on the goal line outside the posts = 0;
    //   halfway (52.5,34): 2 atan(3.66/52.5);  outside the post (104,25): vectors (1,5.34) and (1,12.66): cross 7.32, dot 68.6044.
    [Theory]
    [InlineData(100, 34, 5.0, 1.2637624630824709)]
    [InlineData(94, 34, 11.0, 0.6424100014274463)]
    [InlineData(105, 0, 34.0, 0.0)]
    [InlineData(52.5, 34, 52.5, 0.13920334974246565)]
    [InlineData(104, 25, 9.055385138137417, 0.10629653150819884)]
    public void Distance_and_angle_match_the_hand_values(double x, double y, double distance, double angle)
    {
        var (d, a) = ShotGeometry.Measure(P(x, y), K(105.0), K(68.0));
        Assert.Equal(distance, d.Value, 9);
        Assert.Equal(angle, a.Value, 9);
    }

    [Fact]
    public void Angle_is_the_closed_form_two_atan_in_front_of_goal()
    {
        foreach (var dist in new[] { 3.0, 5.0, 11.0, 20.0 })
        {
            var a = ShotGeometry.GoalAngle(new PitchPoint(105 - dist, 34), 105, 68);
            Assert.Equal(2 * Math.Atan(3.66 / dist), a, 9);
        }
    }

    [Fact]
    public void Angle_in_the_goal_mouth_on_the_line_is_pi_and_on_a_post_is_zero()
    {
        Assert.Equal(Math.PI, ShotGeometry.GoalAngle(new PitchPoint(105, 34), 105, 68), 9);
        Assert.Equal(0.0, ShotGeometry.GoalAngle(new PitchPoint(105, 34 - 3.66), 105, 68), 9);
    }

    [Fact]
    public void Distance_and_angle_are_unknown_when_the_point_or_the_pitch_is_unknown()
    {
        var (d1, a1) = ShotGeometry.Measure(U<PitchPoint>(UnknownReason.NotTagged), K(105.0), K(68.0));
        Assert.False(d1.IsKnown);
        Assert.False(a1.IsKnown);
        var (d2, a2) = ShotGeometry.Measure(P(90, 30), U<double>(), K(68.0));
        Assert.False(d2.IsKnown);
        Assert.False(a2.IsKnown);
    }
}
