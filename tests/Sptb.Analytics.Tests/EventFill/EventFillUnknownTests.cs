using Sptb.Analytics.EventFill;
using Sptb.Domain;
using Xunit;
using static Sptb.Analytics.Tests.EventFill.Scene;

namespace Sptb.Analytics.Tests.EventFill;

/// <summary>T19a acceptance 3 and 4: no guessing, and a person always wins.</summary>
public sealed class EventFillUnknownTests
{
    private static void Unknown(EventFillResult r, UnknownReason reason, EventFillDiagnostic diagnostic)
    {
        Assert.Equal(EventFillOutcome.Unknown, r.Outcome);
        Assert.Equal(reason, r.Reason);
        Assert.Equal(diagnostic, r.Diagnostic);
        Assert.Null(r.Location);
        Assert.Null(r.Track);
        Assert.Null(r.Frame);
        Assert.Null(r.Confidence);
        Assert.Null(r.Method);
    }

    private static Scene WithPlayer(out Guid track)
    {
        var s = new Scene();
        s.Add(NewEvent());
        track = s.Confirmed(1, H1);
        s.Near(track, 90, 110);
        return s;
    }

    [Fact]
    public void No_ball_rows_or_an_invisible_ball_is_NotObserved()
    {
        var s = WithPlayer(out _);
        Unknown(s.One(), UnknownReason.NotObserved, EventFillDiagnostic.BallNotSeen);

        s.Balls.Add(BallAt(100, 10, 20) with { State = K(BallState.NotVisible) });
        s.Balls.Add(BallAt(101, 10, 20) with { State = U<BallState>(UnknownReason.NotObserved) });
        Unknown(s.One(), UnknownReason.NotObserved, EventFillDiagnostic.BallNotSeen);
    }

    [Fact]
    public void A_ball_without_a_pitch_position_is_NoCalibration()
    {
        var s = WithPlayer(out _);
        for (var f = 98; f <= 102; f++) s.Balls.Add(BallAt(f, 10, 20) with { Pitch = U<PitchPoint>(UnknownReason.NoCalibration) });
        Unknown(s.One(), UnknownReason.NoCalibration, EventFillDiagnostic.NoPitchPosition);
    }

    [Fact]
    public void A_weak_ball_is_LowConfidence_and_an_unknown_confidence_is_MissingData()
    {
        var s = WithPlayer(out _);
        s.Ball(98, 102, confidence: null);
        Unknown(s.One(), UnknownReason.MissingData, EventFillDiagnostic.NoBallConfidence);

        s.Balls.Add(BallAt(103, 10, 20, confidence: 0.34));
        Unknown(s.One(), UnknownReason.LowConfidence, EventFillDiagnostic.LowBallConfidence);
    }

    [Fact]
    public void Two_different_rows_for_one_ball_frame_are_Ambiguous()
    {
        var s = WithPlayer(out _);
        s.Balls.Add(BallAt(100, 10, 20));
        s.Balls.Add(BallAt(100, 12, 20));
        Unknown(s.One(), UnknownReason.Ambiguous, EventFillDiagnostic.ConflictingBallRows);
    }

    [Fact]
    public void Two_different_rows_for_one_track_and_frame_leave_that_frame_without_owner()
    {
        var s = WithPlayer(out var t);
        s.Ball(99, 101);
        s.Points.Add(PointAt(t, 100, 40, 40));
        Unknown(s.One(), UnknownReason.Ambiguous, EventFillDiagnostic.ConflictingTrackRows);
    }

    [Fact]
    public void A_conflicting_track_beside_a_clear_person_still_leaves_the_frame_without_owner()
    {
        var s = WithPlayer(out _);
        var other = s.Unnamed(2);
        s.Ball(99, 101);
        s.Near(other, 99, 101, dx: 0.1);
        for (var f = 99; f <= 101; f++) s.Points.Add(PointAt(other, f, 40, 40));
        Unknown(s.One(), UnknownReason.Ambiguous, EventFillDiagnostic.ConflictingTrackRows);
    }

    [Theory]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    public void A_position_that_is_not_a_number_is_no_position(double bad)
    {
        var ball = WithPlayer(out _);
        for (var f = 99; f <= 101; f++) ball.Balls.Add(BallAt(f, bad, 20));
        Unknown(ball.One(), UnknownReason.NoCalibration, EventFillDiagnostic.NoPitchPosition);

        // a track point like that leaves the frame without an owner (T19b, F-55): that person could be the one with the ball
        var point = WithPlayer(out _);
        var other = point.Unnamed(2);
        point.Ball(99, 101);
        for (var f = 99; f <= 101; f++) point.Points.Add(PointAt(other, f, bad, 20));
        Unknown(point.One(), UnknownReason.NoCalibration, EventFillDiagnostic.NoPitchPosition);
    }

    [Fact]
    public void The_ball_of_another_video_is_not_read()
    {
        var s = WithPlayer(out _);
        for (var f = 99; f <= 101; f++) s.Balls.Add(BallAt(f, 10, 20) with { VideoId = V2 });
        Unknown(s.One(), UnknownReason.NotObserved, EventFillDiagnostic.BallNotSeen);

        s.Ball(99, 101, x: 11);
        Assert.Equal(new PitchPoint(11, 20), s.One().Location);
    }

    [Fact]
    public void An_interpolated_ball_is_used_and_reported_as_such()
    {
        var s = WithPlayer(out _);
        s.Ball(99, 101, source: Source.Interpolated);
        var r = s.One();
        Assert.Equal((EventFillOutcome.Filled, Source.Interpolated), (r.Outcome, r.BallSource!.Value));
    }

    [Fact]
    public void Limits_hold_when_the_floating_point_distance_lands_just_outside()
    {
        // 4.4 - 2.4 = 2.0000000000000004 (own radius) and (2.3 - 0.8) - (1.8 - 0.8) = 0.4999999999999998 (margin)
        static Scene Make(double ball, double near, double? second)
        {
            var s = new Scene();
            s.Add(NewEvent());
            var a = s.Confirmed(1, H1);
            var b = s.Confirmed(2, H2);
            for (var f = 99; f <= 101; f++)
            {
                s.Balls.Add(BallAt(f, ball, 0));
                s.Points.Add(PointAt(a, f, near, 0));
                if (second is { } x) s.Points.Add(PointAt(b, f, x, 0));
            }

            return s;
        }

        Assert.Equal(EventFillOutcome.Filled, Make(2.4, 4.4, null).One().Outcome);
        Assert.Equal(EventFillOutcome.Filled, Make(0.8, 1.8, 2.3).One().Outcome);

        // 4.4 - 1.4 = 3.0000000000000004 (suggestion radius)
        Assert.Single(Make(1.4, 4.4, null).One().Suggestions);
    }

    [Fact]
    public void No_track_points_is_MissingData_and_points_without_positions_are_NoCalibration()
    {
        var s = new Scene();
        s.Add(NewEvent());
        var t = s.Confirmed(1, H1);
        s.Ball(98, 102);
        Unknown(s.One(), UnknownReason.MissingData, EventFillDiagnostic.NoTrackData);

        for (var f = 98; f <= 102; f++) s.Points.Add(PointAt(t, f, 10, 20) with { Pitch = U<PitchPoint>(UnknownReason.NoCalibration) });
        Unknown(s.One(), UnknownReason.NoCalibration, EventFillDiagnostic.NoPitchPosition);
    }

    [Fact]
    public void The_nearest_person_without_a_confirmed_name_is_NotTagged()
    {
        var s = new Scene();
        s.Add(NewEvent());
        var t = s.Unnamed(1, Home);
        s.Ball(98, 102);
        s.Near(t, 98, 102);
        Unknown(s.One(), UnknownReason.NotTagged, EventFillDiagnostic.PlayerNotConfirmed);

        // a player id that no person confirmed is not a name either
        var u = new Scene();
        u.Add(NewEvent());
        var v = u.AddTrack(1, K(H1), K(Home), Source.Cv, K(TrackRole.Player));
        u.Ball(98, 102);
        u.Near(v, 98, 102);
        Unknown(u.One(), UnknownReason.NotTagged, EventFillDiagnostic.PlayerNotConfirmed);
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, false)]
    public void The_ball_passing_from_one_person_to_another_is_never_chosen_between(bool firstConfirmed, bool secondConfirmed)
    {
        var s = new Scene();
        s.Add(NewEvent());
        var a = firstConfirmed ? s.Confirmed(1, H1) : s.Unnamed(1);
        var b = secondConfirmed ? s.Confirmed(2, H2) : s.Unnamed(2);
        s.Ball(90, 94);
        s.Near(a, 90, 94);
        s.Ball(95, 99, x: 30);
        for (var f = 95; f <= 99; f++) s.Points.Add(PointAt(b, f, 30, 20));
        Unknown(s.One(), UnknownReason.Ambiguous, EventFillDiagnostic.SeveralPlayers);
    }

    [Fact]
    public void A_track_point_without_confidence_is_MissingData_and_no_other_frame_is_taken()
    {
        var s = new Scene();
        s.Add(NewEvent());
        var t = s.Confirmed(1, H1);
        s.Ball(90, 100);
        s.Near(t, 90, 99);
        s.Near(t, 100, 100, confidence: null);
        Unknown(s.One(), UnknownReason.MissingData, EventFillDiagnostic.NoTrackConfidence);
    }

    [Fact]
    public void Only_a_certain_other_team_is_cut()
    {
        Scene Make(Action<Scene> addOther, bool eventTeamKnown = true)
        {
            var s = new Scene();
            s.Add(eventTeamKnown ? NewEvent() : NewEvent() with { TeamId = U<Guid>() });
            var a = s.Confirmed(1, H1);
            s.Ball(90, 94);
            s.Near(a, 90, 94);
            addOther(s);
            s.Ball(95, 99, x: 30);
            for (var f = 95; f <= 99; f++) s.Points.Add(PointAt(G(102), f, 30, 20));
            return s;
        }

        Assert.Equal(94, Make(s => s.Confirmed(2, A1)).One().Frame); // roster team is away
        Assert.Equal(94, Make(s => s.Unnamed(2, Away, Source.Human)).One().Frame); // a person set the team of the unnamed track
        Unknown(Make(s => s.Confirmed(2, A1), eventTeamKnown: false).One(), UnknownReason.Ambiguous, EventFillDiagnostic.SeveralPlayers);
        Unknown(Make(s => s.Unnamed(2, Away)).One(), UnknownReason.Ambiguous, EventFillDiagnostic.SeveralPlayers); // CV colour is never certain
        Unknown(Make(s => s.Confirmed(2, A1, team: Home)).One(), UnknownReason.Ambiguous, EventFillDiagnostic.SeveralPlayers); // a person's track team disagrees with the roster
    }

    [Fact]
    public void Only_the_other_team_is_Ambiguous()
    {
        var s = new Scene();
        s.Add(NewEvent());
        var t = s.Confirmed(1, A1);
        s.Ball(98, 102);
        s.Near(t, 98, 102);
        Unknown(s.One(), UnknownReason.Ambiguous, EventFillDiagnostic.OnlyOtherTeam);
    }

    [Fact]
    public void Another_player_than_the_tagged_one_is_Ambiguous()
    {
        var s = new Scene();
        s.Add(NewEvent() with { PlayerId = K(H2) });
        var t = s.Confirmed(1, H1);
        s.Ball(98, 102);
        s.Near(t, 98, 102);
        Unknown(s.One(), UnknownReason.Ambiguous, EventFillDiagnostic.NotTheTaggedPlayer);
    }

    [Fact]
    public void Events_that_are_not_to_be_filled_are_skipped_with_their_reason()
    {
        var s = new Scene { };
        var t = s.Confirmed(1, H1);
        s.Ball(98, 102);
        s.Near(t, 98, 102);
        var tapped = K(new PitchPoint(1, 2));
        s.Add(NewEvent(100, 501) with { VideoId = V2, IsDeleted = true });
        s.Add(NewEvent(100, 502) with { IsDeleted = true });
        s.Add(NewEvent(100, 503) with { Location = tapped, LocationSource = K(Source.Human) });
        s.Add(NewEvent(100, 504) with { LocationSource = K(Source.Human) }); // a person said there is none
        s.Add(NewEvent(100, 505) with { Location = tapped, LocationSource = U<Source>(UnknownReason.MissingData) });
        s.Add(NewEvent(100, 506) with { Location = tapped, LocationSource = K(Source.Inferred) });
        s.Add(NewEvent(100, 507) with { Code = "NOPE" });
        s.Add(NewEvent(100, 508) with { Code = "SHOT" });
        s.Buttons[new(TemplateId, 1, "SHOT")] = Button(true, "SHOT");

        var plan = s.Plan();

        Assert.All(plan.Events, r => Assert.Equal(EventFillOutcome.Skipped, r.Outcome));
        Assert.All(plan.Events, r => Assert.Null(r.Location));
        Assert.Equal(
            [
                EventSkipReason.OtherVideo, EventSkipReason.Deleted, EventSkipReason.HumanLocation, EventSkipReason.HumanLocation, EventSkipReason.LocationOfUnknownSource,
                EventSkipReason.AlreadyInferred, EventSkipReason.ButtonNotFound, EventSkipReason.RequiresLocation,
            ],
            plan.Events.Select(r => r.Skip!.Value));
        Assert.Equal(2, plan.Summary.Skipped[EventSkipReason.HumanLocation]);
        Assert.Empty(plan.Summary.Filled);
        Assert.Empty(plan.Summary.Unknown);

        // Recompute opens only the Inferred one; a request opens only the button that needs a tap.
        s.Recompute = true;
        foreach (var e in s.Events) s.Requested.Add(e.Id);
        var again = s.Plan();
        Assert.Equal([506, 508], again.Events.Where(r => r.Outcome == EventFillOutcome.Filled).Select(r => (int)BitConverter.ToInt32(r.Event.Id.ToByteArray(), 0)));
    }

    [Fact]
    public void RequiresLocation_is_read_by_template_version()
    {
        var s = new Scene();
        var t = s.Confirmed(1, H1);
        s.Ball(98, 102);
        s.Near(t, 98, 102);
        s.Buttons[new(TemplateId, 2, "PASS")] = Button(true);
        s.Add(NewEvent(100, 501));
        s.Add(NewEvent(100, 502) with { TemplateVersion = 2 });
        s.Add(NewEvent(100, 503) with { TemplateVersion = 3 });

        var results = s.Plan().Events;

        Assert.Equal(EventFillOutcome.Filled, results[0].Outcome);
        Assert.Equal(EventSkipReason.RequiresLocation, results[1].Skip);
        Assert.Equal(EventSkipReason.ButtonNotFound, results[2].Skip);
    }

    [Fact]
    public void The_summary_counts_reasons_and_diagnostics()
    {
        var s = new Scene();
        s.Add(NewEvent(100, 501));
        s.Add(NewEvent(100, 502));
        s.Add(NewEvent(500, 503));
        var t = s.Unnamed(1);
        s.Ball(98, 102);
        s.Near(t, 98, 102);

        var summary = s.Plan().Summary;

        Assert.Equal(2, summary.Unknown[UnknownReason.NotTagged]);
        Assert.Equal(1, summary.Unknown[UnknownReason.NotObserved]);
        Assert.Equal(2, summary.UnknownByDiagnostic[EventFillDiagnostic.PlayerNotConfirmed]);
        Assert.Equal(1, summary.UnknownByDiagnostic[EventFillDiagnostic.BallNotSeen]);
    }
}
