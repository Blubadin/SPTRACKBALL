using Sptb.Analytics.Possession;
using Sptb.Analytics.Tracking;
using Sptb.Domain;
using Xunit;
using static Sptb.Analytics.Tests.Possession.PossessionFixtures;
using static Sptb.Analytics.Tests.Tagging.TagFixtures;
using static Sptb.Analytics.Tests.Tracking.TrackFixtures;

namespace Sptb.Analytics.Tests.Possession;

/// <summary>Acceptance 3 (part 2): every reason of capsule §2 items 1, 3 and 4. Thirty frames; A is 1 m from the ball and frame 5 is spoiled.</summary>
public sealed class PossessionCauseTests
{
    private static PossessionInput Base() => new Scene(30).A(0, 29).Build();

    private static void Spoiled(PossessionInput input, UnknownReason reason, PossessionUnknownCause cause, PossessionOptions? options = null)
    {
        var r = Run(input, options);
        Assert.Equal($"A[0..4] unknown:{reason}[5..5] A[6..29]", Text(r));
        Assert.Equal([new PossessionReasonCount(reason, 1)], r.Total.Coverage.UnknownByReason);
        Assert.Equal([new PossessionCauseCount(cause, 1)], r.Total.Coverage.UnknownByCause);
    }

    private static PossessionInput BallAt5(Func<BallPoint, BallPoint?> change)
    {
        var input = Base();
        return input with { BallPoints = [.. input.BallPoints.Select(b => b.Frame == 5 ? change(b) : b).OfType<BallPoint>()] };
    }

    /// <summary>Changes the home player's point of frame 5.</summary>
    private static PossessionInput PlayerAt5(Func<TrackPoint, IEnumerable<TrackPoint>> change)
    {
        var input = Base();
        var home = input.Tracks[0];
        return input with { Tracks = [With(home.Track, [.. home.Points.SelectMany(p => p.Frame == 5 ? change(p) : [p])]), input.Tracks[1]] };
    }

    /// <summary>Adds a third person who has one point, at frame 5.</summary>
    private static PossessionInput Third(double metres, Known<Guid> team, Known<TrackRole>? role = null)
    {
        var input = Base();
        var t = MakeTrack(3, team: team, role: role);
        return input with { Tracks = [.. input.Tracks, With(t, [Pt(t, 5, P(Scene.BallX, Scene.BallY + metres))])] };
    }

    [Fact]
    public void No_ball_row() => Spoiled(BallAt5(_ => null), UnknownReason.NotObserved, PossessionUnknownCause.BallNoRow);

    [Fact]
    public void Two_ball_rows()
    {
        var input = Base();
        Spoiled(input with { BallPoints = [.. input.BallPoints, Ball(5)] }, UnknownReason.Ambiguous, PossessionUnknownCause.BallDuplicate);
    }

    [Fact]
    public void Ball_state_unknown_keeps_its_reason() => Spoiled(
        BallAt5(b => b with { State = U<BallState>(UnknownReason.LowConfidence) }), UnknownReason.LowConfidence, PossessionUnknownCause.BallNotDetected);

    [Fact]
    public void Ball_not_visible() => Spoiled(BallAt5(b => b with { State = K(BallState.NotVisible) }), UnknownReason.NotObserved, PossessionUnknownCause.BallNotVisible);

    [Fact]
    public void Ball_without_pitch_position_keeps_its_reason() => Spoiled(
        BallAt5(b => b with { Pitch = U<PitchPoint>(UnknownReason.NoCalibration) }), UnknownReason.NoCalibration, PossessionUnknownCause.BallNoPitch);

    [Fact]
    public void Ball_position_not_finite() => Spoiled(BallAt5(b => b with { Pitch = P(double.NaN, 1) }), UnknownReason.Ambiguous, PossessionUnknownCause.BallNotFinite);

    [Fact]
    public void Interpolated_ball_switched_off() => Spoiled(
        BallAt5(b => b with { Source = Source.Interpolated }), UnknownReason.NotObserved, PossessionUnknownCause.BallInterpolatedNotUsed,
        new PossessionOptions { UseInterpolatedBall = false });

    [Fact]
    public void Interpolated_ball_used_is_counted_apart()
    {
        var r = Run(BallAt5(b => b with { Source = Source.Interpolated }));

        Assert.Equal("A[0..29]", Text(r));
        Assert.Equal(1, r.Total.Coverage.BallInterpolatedFrames);
        Assert.Equal(30, r.Total.Coverage.BallUsableFrames);
        Assert.Equal(1, r.Total.Teams[0].InterpolatedFrames);
        Assert.Equal(1, r.Timeline[0].InterpolatedFrames);
    }

    [Fact]
    public void Interpolated_player_used_is_counted_apart()
    {
        var r = Run(PlayerAt5(p => [p with { Source = Source.Interpolated }]));

        Assert.Equal(1, r.Total.Teams[0].InterpolatedFrames);
        Assert.Equal(0, r.Total.Coverage.BallInterpolatedFrames);
    }

    [Fact]
    public void Interpolated_player_switched_off_is_unknown_not_skipped() => Spoiled(
        PlayerAt5(p => [p with { Source = Source.Interpolated }]), UnknownReason.Ambiguous, PossessionUnknownCause.PersonInterpolatedNotUsed,
        new PossessionOptions { UseInterpolatedPlayers = false });

    [Fact]
    public void Player_without_pitch_position() => Spoiled(
        PlayerAt5(p => [p with { Pitch = U<PitchPoint>() }]), UnknownReason.Ambiguous, PossessionUnknownCause.PersonPositionUnusable);

    [Fact]
    public void Player_position_not_finite() => Spoiled(
        PlayerAt5(p => [p with { Pitch = P(double.PositiveInfinity, 1) }]), UnknownReason.Ambiguous, PossessionUnknownCause.PersonPositionUnusable);

    [Fact]
    public void Player_with_two_points_in_a_frame() => Spoiled(PlayerAt5(p => [p, p]), UnknownReason.Ambiguous, PossessionUnknownCause.PersonDuplicatePoint);

    [Fact]
    public void One_confirmed_player_in_two_tracks_at_once()
    {
        var input = Base();
        var home = input.Tracks[0].Track with { PlayerId = K(H1) };
        var other = MakeTrack(3, team: K(Home), player: K(H1));
        input = input with { Tracks = [With(home, input.Tracks[0].Points), input.Tracks[1], With(other, [Pt(other, 5, P(10, 10))])] };

        Spoiled(input, UnknownReason.Ambiguous, PossessionUnknownCause.PersonDuplicatePoint);
    }

    [Fact]
    public void Nobody_has_a_position()
    {
        var input = new Scene(30).A(0, 29).Build();
        input = input with { Tracks = [.. input.Tracks.Select(t => t with { Points = [.. t.Points.Where(p => p.Frame != 5)] })] };

        Spoiled(input, UnknownReason.NotObserved, PossessionUnknownCause.NoPersonPosition);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void A_person_of_unknown_team_or_role_nearest_to_the_ball_blocks_the_frame(bool otherTeam, bool unknownRole)
    {
        var team = otherTeam ? K(G(99)) : unknownRole ? K(Home) : U<Guid>();
        var input = Third(0.5, team, unknownRole ? U<TrackRole>() : null);

        Spoiled(input, UnknownReason.Ambiguous, PossessionUnknownCause.UnidentifiedPersonNearBall);
        Assert.Equal(1, Run(input).Diagnostics.TracksUnidentified);
    }

    [Fact]
    public void A_person_of_unknown_team_just_behind_the_nearest_blocks_the_frame() =>
        Spoiled(Third(1.5, U<Guid>()), UnknownReason.Ambiguous, PossessionUnknownCause.UnidentifiedPersonNearBall);

    [Fact]
    public void A_person_of_unknown_team_farther_than_the_margin_does_not_matter() => Assert.Equal("A[0..29]", Text(Run(Third(1.6, U<Guid>()))));

    [Fact]
    public void Counted_at_10_and_unknown_at_10_3_metres_is_loose()
    {
        var input = new Scene(10).A(0, 9, 10.0).Build();
        var t = MakeTrack(3, team: U<Guid>());
        input = input with { Tracks = [.. input.Tracks, With(t, Stand(t, 0, 10, Scene.BallX, Scene.BallY + 10.3))] };

        Assert.Equal("loose[0..9]", Text(Run(input)));
    }

    [Fact]
    public void A_referee_nearest_to_the_ball_has_no_effect()
    {
        var input = Third(0.1, U<Guid>(), K(TrackRole.Referee));
        var r = Run(input);

        Assert.Equal("A[0..29]", Text(r));
        Assert.Equal(1, r.Diagnostics.TracksExcludedRole);
    }

    [Fact]
    public void Unknown_pitch_size_makes_everything_unknown_no_calibration()
    {
        var r = Run(Base() with { Match = MakeMatch(U<double>(UnknownReason.NotTagged)) });

        Assert.Equal("unknown:NoCalibration[0..29]", Text(r));
        Assert.Equal(PossessionUnknownCause.PitchSizeUnknown, Assert.Single(r.Total.Coverage.UnknownByCause).Cause);
    }
}
