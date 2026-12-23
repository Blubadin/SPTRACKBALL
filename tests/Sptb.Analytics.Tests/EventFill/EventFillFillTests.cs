using Sptb.Analytics.EventFill;
using Sptb.Domain;
using Xunit;
using static Sptb.Analytics.Tests.EventFill.Scene;

namespace Sptb.Analytics.Tests.EventFill;

/// <summary>T19a acceptance 2: the right location, track, frame and confidence (hand-computed).</summary>
public sealed class EventFillFillTests
{
    private static void Filled(EventFillResult r, Guid track, long frame, double confidence, PitchPoint? location = null)
    {
        Assert.Equal(EventFillOutcome.Filled, r.Outcome);
        Assert.Equal(EventFillMethod.Ball, r.Method);
        Assert.Equal(location ?? new PitchPoint(10, 20), r.Location);
        Assert.Equal(track, r.Track!.Id);
        Assert.Equal(frame, r.Frame);
        Assert.Equal(confidence, r.Confidence);
        Assert.Null(r.Reason);
        Assert.Null(r.Diagnostic);
    }

    [Fact]
    public void One_person_with_the_ball_gives_the_ball_position_at_the_press()
    {
        var s = new Scene();
        var e = s.Add(NewEvent(100));
        var t = s.Confirmed(1, H1);
        s.Ball(90, 105);
        s.Near(t, 90, 105, dx: 1.5);

        var r = s.One();

        Filled(r, t, 100, 0.8); // min(ball 0.8, point 0.9)
        Assert.Same(e, r.Event);
        Assert.Same(s.Tracks[0], r.Track);
        Assert.Equal(Source.Cv, r.BallSource);
        Assert.Equal(1, s.Plan().Summary.Filled[EventFillMethod.Ball]);
    }

    [Fact]
    public void A_ball_or_point_set_by_a_person_counts_as_one_and_the_lower_value_wins()
    {
        var s = new Scene();
        s.Add(NewEvent());
        var t = s.Confirmed(1, H1);
        s.Ball(98, 102, confidence: null, source: Source.Human);
        s.Near(t, 98, 102, confidence: 0.6);
        Filled(s.One(), t, 100, 0.6);

        var other = new Scene();
        other.Add(NewEvent());
        var u = other.Confirmed(1, H1);
        other.Ball(98, 102, confidence: 0.4);
        other.Near(u, 98, 102, confidence: null, source: Source.Human);
        Filled(other.One(), u, 100, 0.4);
    }

    [Fact]
    public void The_plan_carries_the_track_position_and_the_track_of_an_inferred_location()
    {
        var s = new Scene { Recompute = true };
        var t = s.Confirmed(1, H1);
        var old = s.Unnamed(2, role: K(TrackRole.Referee)); // a track that no longer contends is still the one the location points at
        s.Add(NewEvent() with { Location = K(new PitchPoint(1, 1)), LocationSource = K(Source.Inferred), LocationTrackId = K(old) });
        s.Ball(98, 102);
        s.Near(t, 98, 102, dx: 1.5);

        var r = s.One();

        Assert.Equal(new PitchPoint(11.5, 20), r.TrackPosition);
        Assert.Same(s.Tracks[1], r.PreviousTrack);
    }

    [Theory]
    [InlineData(0.35f, true)] // 0.35 stored as float32 is 0.34999999...
    [InlineData(0.349f, false)]
    public void A_ball_confidence_of_035_stored_in_single_precision_is_enough(float stored, bool usable)
    {
        var s = new Scene();
        s.Add(NewEvent());
        var t = s.Confirmed(1, H1);
        s.Ball(98, 102, confidence: (double)stored);
        s.Near(t, 98, 102);

        Assert.Equal(usable ? EventFillOutcome.Filled : EventFillOutcome.Unknown, s.One().Outcome);
    }

    [Fact]
    public void Several_tracks_of_one_player_are_one_person()
    {
        var s = new Scene();
        s.Add(NewEvent(100));
        var first = s.Confirmed(1, H1);
        var second = s.Confirmed(2, H1);
        s.Ball(93, 95);
        s.Near(first, 93, 94, dx: 0.3);
        s.Near(second, 95, 95, dx: 0.4); // the run of three continues on another track
        Filled(s.One(), second, 95, 0.8);

        // Two tracks of the same person in one frame are never a second contender: the nearest is used.
        s.Near(second, 93, 94, dx: 0.35);
        s.Near(first, 95, 95, dx: 0.2);
        Filled(s.One(), first, 95, 0.8);
    }

    [Fact]
    public void A_ball_released_before_the_press_still_gives_the_last_frame_of_that_person()
    {
        var s = new Scene();
        s.Add(NewEvent(100));
        var t = s.Confirmed(1, H1);
        s.Ball(60, 70);
        s.Ball(71, 112, x: 50);
        s.Near(t, 60, 112);

        Filled(s.One(), t, 70, 0.8);
    }

    [Fact]
    public void At_the_same_distance_from_the_press_the_earlier_frame_wins()
    {
        var s = new Scene();
        s.Add(NewEvent(100));
        var t = s.Confirmed(1, H1);
        s.Ball(95, 97);
        s.Ball(103, 105, x: 11);
        s.Near(t, 95, 105);

        Filled(s.One(), t, 97, 0.8);
    }

    [Theory]
    [InlineData(25, 1, 50, 112)]
    [InlineData(30000, 1001, 41, 114)] // floor(59.94) = 59 before, floor(14.985) = 14 after
    public void The_window_is_two_seconds_before_and_half_a_second_after(int num, int den, long first, long last)
    {
        Scene Make(long from, long to)
        {
            var s = new Scene { Video = VideoOf(num, den) };
            s.Add(NewEvent(100));
            var t = s.Confirmed(1, H1);
            s.Ball(from, to);
            s.Near(t, from, to);
            return s;
        }

        Assert.Equal(UnknownReason.NotObserved, Make(first - 10, first - 1).One().Reason);
        Assert.Equal(UnknownReason.NotObserved, Make(last + 1, last + 10).One().Reason);
        Assert.Equal(first + 2, Make(first - 10, first + 2).One().Frame);
        Assert.Equal(last - 2, Make(last - 2, last + 10).One().Frame);
        // one frame of the run outside the window: only two remain
        Assert.Equal(EventFillDiagnostic.PossessionTooShort, Make(first - 5, first + 1).One().Diagnostic);
        Assert.Equal(EventFillDiagnostic.PossessionTooShort, Make(last - 1, last + 5).One().Diagnostic);
    }

    [Fact]
    public void The_window_is_cut_to_the_video()
    {
        var s = new Scene();
        s.Add(NewEvent(5, 500));
        s.Add(NewEvent(999, 501));
        s.Add(NewEvent(1000, 502));
        var t = s.Confirmed(1, H1);
        s.Ball(0, 2);
        s.Near(t, 0, 2);
        s.Ball(997, 1005);
        s.Near(t, 997, 1005);

        var results = s.Plan().Events;

        Filled(results[0], t, 2, 0.8);
        Filled(results[1], t, 999, 0.8);
        Assert.Equal((UnknownReason.MissingData, EventFillDiagnostic.PressOutsideVideo), (results[2].Reason!.Value, results[2].Diagnostic!.Value));
    }

    [Fact]
    public void A_very_high_frame_count_and_window_do_not_overflow()
    {
        var s = new Scene { Video = VideoOf(int.MaxValue, 1, long.MaxValue), Options = new() { BeforeMs = int.MaxValue, AfterMs = int.MaxValue } };
        s.Add(NewEvent(200, 500));
        s.Add(NewEvent(long.MaxValue - 1, 501));
        var t = s.Confirmed(1, H1);
        s.Ball(100, 102);
        s.Near(t, 100, 102);

        var results = s.Plan().Events;

        Filled(results[0], t, 102, 0.8);
        Assert.Equal(UnknownReason.NotObserved, results[1].Reason);
    }

    [Theory]
    [InlineData(false, 25, 1, UnknownReason.NotApplicable, EventFillDiagnostic.NotConstantFrameRate)]
    [InlineData(false, 0, 0, UnknownReason.NotApplicable, EventFillDiagnostic.NotConstantFrameRate)]
    [InlineData(true, 0, 1, UnknownReason.MissingData, EventFillDiagnostic.NoFrameRate)]
    [InlineData(true, 25, 0, UnknownReason.MissingData, EventFillDiagnostic.NoFrameRate)]
    public void Without_a_usable_frame_rate_nothing_is_searched(bool cfr, int num, int den, UnknownReason reason, EventFillDiagnostic diagnostic)
    {
        var s = new Scene { Video = VideoOf(num, den, cfr: cfr) };
        s.Add(NewEvent());
        var t = s.Confirmed(1, H1);
        s.Ball(98, 102);
        s.Near(t, 98, 102, dx: 0.5);

        var r = s.One();

        Assert.Equal((EventFillOutcome.Unknown, reason, diagnostic), (r.Outcome, r.Reason!.Value, r.Diagnostic!.Value));
        Assert.Empty(r.Suggestions);
    }

    [Fact]
    public void A_duration_button_uses_the_start_of_the_span()
    {
        var s = new Scene();
        s.Buttons[new(TemplateId, 1, "PASS")] = Button(false, kind: ButtonKind.Duration);
        s.Add(NewEvent(100) with { Span = new FrameSpan(100, 400) });
        var t = s.Confirmed(1, H1);
        s.Ball(95, 98);
        s.Ball(200, 400, x: 11);
        s.Near(t, 95, 400);

        Filled(s.One(), t, 98, 0.8);
    }

    [Fact]
    public void Exactly_two_metres_half_a_metre_three_frames_and_the_lowest_confidence_count()
    {
        var s = new Scene();
        s.Add(NewEvent());
        var near = s.Confirmed(1, H1);
        var far = s.Confirmed(2, H2);
        // ball (0.1, 0): 2.1 - 0.1 = 2.0 m and 2.6 - 0.1 = 2.5 m (floating point must not matter)
        for (var f = 100; f <= 102; f++)
        {
            s.Balls.Add(BallAt(f, 0.1, 0, confidence: 0.35));
            s.Points.Add(PointAt(near, f, 2.1, 0));
            s.Points.Add(PointAt(far, f, 2.6, 0));
        }

        Filled(s.One(), near, 100, 0.35, new PitchPoint(0.1, 0));
    }

    [Theory]
    [InlineData(2.001, 3, EventFillDiagnostic.NobodyNearBall, null)]
    [InlineData(1.0, 3, EventFillDiagnostic.Contested, 1.49)]
    [InlineData(1.0, 2, EventFillDiagnostic.PossessionTooShort, null)]
    public void Just_past_a_limit_is_not_enough(double distance, int frames, EventFillDiagnostic diagnostic, double? second)
    {
        var s = new Scene();
        s.Add(NewEvent());
        var near = s.Confirmed(1, H1);
        var far = s.Confirmed(2, H2);
        s.Ball(100, 99 + frames);
        s.Near(near, 100, 99 + frames, dx: distance);
        if (second is { } d) s.Near(far, 100, 99 + frames, dx: -d);

        var r = s.One();

        Assert.Equal((UnknownReason.Ambiguous, diagnostic), (r.Reason!.Value, r.Diagnostic!.Value));
    }

    [Fact]
    public void A_gap_in_the_ball_cuts_a_run()
    {
        var s = new Scene();
        s.Add(NewEvent());
        var t = s.Confirmed(1, H1);
        s.Ball(96, 97);
        s.Ball(99, 100);
        s.Near(t, 96, 100);

        Assert.Equal(EventFillDiagnostic.PossessionTooShort, s.One().Diagnostic);
    }

    [Fact]
    public void Referees_other_people_deleted_tracks_and_other_videos_do_not_contend_but_an_unknown_role_does()
    {
        var s = new Scene();
        s.Add(NewEvent());
        var t = s.Confirmed(1, H1);
        var referee = s.Unnamed(2, role: K(TrackRole.Referee));
        var other = s.Unnamed(3, role: K(TrackRole.Other));
        var deleted = s.AddTrack(4, U<Guid>(), U<Guid>(), Source.Cv, K(TrackRole.Player), deleted: true);
        var elsewhere = s.AddTrack(5, U<Guid>(), U<Guid>(), Source.Cv, K(TrackRole.Player), video: V2);
        s.Ball(99, 101);
        s.Near(t, 99, 101, dx: 1);
        foreach (var x in new[] { referee, other, deleted, elsewhere }) s.Near(x, 99, 101, dx: 0.1);
        Filled(s.One(), t, 100, 0.8);

        var unknownRole = s.Unnamed(6, role: U<TrackRole>());
        s.Near(unknownRole, 99, 101, dx: -1);
        Assert.Equal(EventFillDiagnostic.Contested, s.One().Diagnostic);
    }

    [Fact]
    public void The_same_input_in_any_order_and_with_repeated_points_gives_the_same_plan()
    {
        var s = new Scene();
        var a = s.Confirmed(1, H1);
        var b = s.Confirmed(2, H2);
        var c = s.Unnamed(3, Home);
        for (var i = 0; i < 6; i++) s.Add(NewEvent(100 + (i * 30), 500 + i));
        for (var f = 60; f < 300; f++)
        {
            s.Balls.Add(BallAt(f, 10, 20));
            s.Points.Add(PointAt(a, f, 10 + ((f % 40) / 20.0), 20));
            s.Points.Add(PointAt(b, f, 13 - ((f % 50) / 20.0), 20));
            s.Points.Add(PointAt(c, f, 10, 21.2 + ((f % 3) / 10.0)));
        }

        var expected = Text(s.Plan());
        var random = new Random(19);
        for (var round = 0; round < 5; round++)
        {
            Shuffle(s.Events, random);
            Shuffle(s.Balls, random);
            Shuffle(s.Tracks, random);
            Shuffle(s.Points, random);
            Shuffle(s.Players, random);
            s.Points.AddRange(s.Points.Take(40).ToList());
            s.Balls.AddRange(s.Balls.Take(10).ToList());
            Assert.Equal(expected, Text(s.Plan()));
        }

        Assert.Equal(s.Events.OrderBy(e => e.Span.Start).Select(e => e.Id), s.Plan().Events.Select(r => r.Event.Id));

        static void Shuffle<T>(List<T> list, Random random)
        {
            for (var i = list.Count - 1; i > 0; i--)
            {
                var j = random.Next(i + 1);
                (list[i], list[j]) = (list[j], list[i]);
            }
        }
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void Options_must_be_positive_and_finite(int bad)
    {
        foreach (var options in new EventFillOptions[]
                 {
                     new() { BeforeMs = bad }, new() { AfterMs = bad }, new() { MinFrames = bad }, new() { MaxSuggestions = bad }, new() { MinBallConfidence = bad },
                     new() { OwnRadiusMetres = bad }, new() { MarginMetres = bad }, new() { SuggestRadiusMetres = bad }, new() { FallbackSpreadMetres = bad },
                     new() { OwnRadiusMetres = double.NaN }, new() { SuggestRadiusMetres = double.PositiveInfinity },
                 })
        {
            var s = new Scene { Options = options };
            Assert.ThrowsAny<ArgumentException>(() => s.Plan());
        }
    }
}
