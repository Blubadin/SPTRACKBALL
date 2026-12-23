using Sptb.Analytics.EventFill;
using Sptb.Domain;
using Xunit;
using static Sptb.Analytics.Tests.EventFill.Scene;

namespace Sptb.Analytics.Tests.EventFill;

/// <summary>The fallback to the tagged player's foot position: off by default (F-08 speaks of the ball, Blue has not decided).</summary>
public sealed class EventFillFallbackTests
{
    private static readonly EventFillOptions On = new() { AllowPlayerFallback = true };

    /// <summary>A tagged player with a confirmed track and no ball at all.</summary>
    private static Scene Make(out Guid track, EventFillOptions? options = null, Event? e = null)
    {
        var s = new Scene { Options = options ?? On };
        s.Add(e ?? (NewEvent() with { PlayerId = K(H1) }));
        track = s.Confirmed(1, H1);
        return s;
    }

    [Fact]
    public void It_is_off_by_default()
    {
        Assert.False(new EventFillOptions().AllowPlayerFallback);
        var s = Make(out var t, new EventFillOptions());
        s.Near(t, 95, 105);

        var r = s.One();

        Assert.Equal((EventFillOutcome.Unknown, UnknownReason.NotObserved), (r.Outcome, r.Reason!.Value));
        Assert.Null(r.Method);
        s.Options = On;
        Assert.Equal(EventFillMethod.Player, s.One().Method); // the same scene would fall back when it is on
    }

    [Fact]
    public void The_default_never_produces_a_player_location_whatever_the_data()
    {
        var random = new Random(1908);
        var wouldHave = 0;
        for (var round = 0; round < 300; round++)
        {
            var s = Make(out var t, new EventFillOptions());
            var other = s.Confirmed(2, H2);
            for (var f = 50; f <= 112; f++)
            {
                if (random.Next(3) == 0) s.Balls.Add(BallAt(f, random.Next(8, 14), 20, random.Next(2) == 0 ? 0.1 : 0.9));
                if (round % 2 == 0) s.Balls.Clear();
                if (random.Next(2) == 0) s.Points.Add(PointAt(t, f, 10 + (random.NextDouble() / 2), 20));
                if (random.Next(2) == 0) s.Points.Add(PointAt(other, f, 12, 20));
            }

            Assert.All(s.Plan().Events, r => Assert.NotEqual(EventFillMethod.Player, r.Method));
            s.Options = On;
            if (s.One().Method == EventFillMethod.Player) wouldHave++;
        }

        Assert.True(wouldHave > 50, $"the sweep must contain cases that fall back when on ({wouldHave})");
    }

    [Fact]
    public void It_takes_the_foot_position_nearest_to_the_press()
    {
        var s = Make(out var t);
        s.Points.Add(PointAt(t, 99, 11, 20, 0.7));
        s.Points.Add(PointAt(t, 101, 12, 20, 0.6));
        s.Points.Add(PointAt(t, 80, 10, 20));

        var r = s.One();

        Assert.Equal((EventFillOutcome.Filled, EventFillMethod.Player), (r.Outcome, r.Method!.Value));
        Assert.Equal(new PitchPoint(11, 20), r.Location); // tie 99 / 101: earlier
        Assert.Equal((99L, 0.7, t), (r.Frame!.Value, r.Confidence!.Value, r.Track!.Id));
        Assert.Null(r.BallSource);
        Assert.Equal(1, s.Plan().Summary.Filled[EventFillMethod.Player]);
    }

    [Fact]
    public void It_refuses_a_player_who_moved_too_far_or_has_no_position()
    {
        var s = Make(out var t);
        s.Points.Add(PointAt(t, 100, 10, 20));
        s.Points.Add(PointAt(t, 60, 13, 20));
        Assert.Equal(EventFillMethod.Player, s.One().Method); // exactly 3.0 m
        s.Points.Add(PointAt(t, 61, 13.01, 20));
        Assert.Equal((UnknownReason.Ambiguous, EventFillDiagnostic.FallbackSpread), (s.One().Reason!.Value, s.One().Diagnostic!.Value));

        var u = Make(out var v);
        u.Points.Add(PointAt(v, 100, 10, 20));
        u.Points.Add(PointAt(v, 101, 10, 20) with { Pitch = U<PitchPoint>(UnknownReason.NoCalibration) });
        Assert.Equal((UnknownReason.NoCalibration, EventFillDiagnostic.NoPitchPosition), (u.One().Reason!.Value, u.One().Diagnostic!.Value));

        var w = Make(out var x);
        w.Points.Add(PointAt(x, 100, 10, 20, confidence: null));
        Assert.Equal((UnknownReason.MissingData, EventFillDiagnostic.NoTrackConfidence), (w.One().Reason!.Value, w.One().Diagnostic!.Value));
    }

    [Fact]
    public void Without_points_or_a_confirmed_track_the_ball_reason_stays()
    {
        var s = Make(out _);
        Assert.Equal((UnknownReason.NotObserved, EventFillDiagnostic.BallNotSeen), (s.One().Reason!.Value, s.One().Diagnostic!.Value));

        var u = new Scene { Options = On };
        u.Add(NewEvent() with { PlayerId = K(H1) });
        var t = u.AddTrack(1, K(H1), K(Home), Source.Cv, K(TrackRole.Player));
        u.Near(t, 98, 102);
        Assert.Equal(EventFillDiagnostic.BallNotSeen, u.One().Diagnostic);
    }

    [Fact]
    public void It_needs_an_event_tagged_by_a_person_with_a_player_and_no_usable_ball()
    {
        var imported = Make(out var t, e: NewEvent() with { PlayerId = K(H1), Source = Source.Imported });
        imported.Near(t, 98, 102);
        Assert.Equal(EventFillOutcome.Unknown, imported.One().Outcome);

        var anonymous = Make(out var a, e: NewEvent());
        anonymous.Near(a, 98, 102);
        Assert.Equal(EventFillOutcome.Unknown, anonymous.One().Outcome);

        var withBall = Make(out var b);
        withBall.Near(b, 98, 102);
        withBall.Ball(100, 100, x: 40); // one usable ball frame, far away
        Assert.Equal(EventFillOutcome.Unknown, withBall.One().Outcome);

        var otherTeam = Make(out var c, e: NewEvent() with { PlayerId = K(H1), TeamId = K(Away) });
        otherTeam.Near(c, 98, 102);
        Assert.Equal((UnknownReason.Ambiguous, EventFillDiagnostic.FallbackOtherTeam), (otherTeam.One().Reason!.Value, otherTeam.One().Diagnostic!.Value));
    }
}
