using Sptb.Analytics.EventFill;
using Sptb.Domain;
using Xunit;
using static Sptb.Analytics.Tests.EventFill.Scene;

namespace Sptb.Analytics.Tests.EventFill;

/// <summary>Rules added by capsule T19b part A (F-55, F-60, F-61). The ball is at (10, 20), the press is at frame 100.</summary>
public sealed class EventFillT19bRuleTests
{
    private static void Filled(EventFillResult r, Guid track, long frame)
    {
        Assert.Equal(EventFillOutcome.Filled, r.Outcome);
        Assert.Equal(track, r.Track!.Id);
        Assert.Equal(frame, r.Frame);
    }

    private static void Unknown(EventFillResult r, UnknownReason reason, EventFillDiagnostic diagnostic)
    {
        Assert.Equal(EventFillOutcome.Unknown, r.Outcome);
        Assert.Equal(reason, r.Reason);
        Assert.Equal(diagnostic, r.Diagnostic);
    }

    // ------------------------------------------------------------------ 1: the player a person named wins

    private static (Scene Scene, Guid Tagged) TaggedAndOthers(bool otherConfirmed)
    {
        var s = new Scene();
        s.Ball(60, 112);
        var tagged = s.Confirmed(1, H1);
        var other = otherConfirmed ? s.Confirmed(2, H2) : s.Unnamed(2);
        s.Near(tagged, 70, 75);
        s.Near(other, 90, 95);
        s.Add(NewEvent() with { PlayerId = K(H1) });
        return (s, tagged);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void The_named_player_wins_although_somebody_else_also_had_the_ball(bool otherConfirmed)
    {
        var (s, tagged) = TaggedAndOthers(otherConfirmed);
        Filled(s.One(), tagged, 75);
    }

    [Fact]
    public void A_named_player_without_a_run_is_still_unknown()
    {
        var s = new Scene();
        s.Ball(60, 112);
        s.Near(s.Confirmed(1, H1), 70, 71); // too short to be a run
        s.Near(s.Confirmed(2, H2), 90, 95);
        s.Add(NewEvent() with { PlayerId = K(H1) });

        Unknown(s.One(), UnknownReason.Ambiguous, EventFillDiagnostic.NotTheTaggedPlayer);
    }

    [Fact]
    public void Without_a_named_player_two_persons_are_still_ambiguous()
    {
        var (s, _) = TaggedAndOthers(otherConfirmed: true);
        s.Events[0] = NewEvent();
        Unknown(s.One(), UnknownReason.Ambiguous, EventFillDiagnostic.SeveralPlayers);
    }

    [Fact]
    public void A_named_player_with_the_events_team_wins_over_an_opponent_who_also_had_the_ball()
    {
        var s = new Scene();
        s.Ball(60, 112);
        var tagged = s.Confirmed(1, H1);
        s.Near(tagged, 70, 75);
        s.Near(s.Confirmed(2, A1), 90, 95);
        s.Add(NewEvent() with { PlayerId = K(H1), TeamId = K(Home) });

        Filled(s.One(), tagged, 75);
    }

    [Fact]
    public void A_named_player_of_the_other_team_than_the_event_is_not_chosen()
    {
        var s = new Scene();
        s.Ball(60, 112);
        s.Near(s.Confirmed(1, H1), 70, 75);
        s.Near(s.Confirmed(2, A1), 90, 95);
        s.Add(NewEvent() with { PlayerId = K(A1), TeamId = K(Home) });

        Unknown(s.One(), UnknownReason.Ambiguous, EventFillDiagnostic.NotTheTaggedPlayer);
    }

    // ------------------------------------------------------------------ 2: a contest between the chosen frame and the press

    /// <summary>H1 alone in <paramref name="from"/>..<paramref name="to"/>, H1 and H2 both close in <paramref name="contested"/>.</summary>
    private static (Scene Scene, Guid Track) Contest(long from, long to, long contested, bool named = false)
    {
        var s = new Scene();
        s.Ball(60, 112);
        var one = s.Confirmed(1, H1);
        var two = s.Confirmed(2, H2);
        s.Near(one, from, to);
        s.Near(one, contested, contested);
        s.Near(two, contested, contested, dx: 0.6);
        s.Add(named ? NewEvent() with { PlayerId = K(H1) } : NewEvent());
        return (s, one);
    }

    [Theory]
    [InlineData(80, 85, 95, false)] // chosen before the press, contest in between
    [InlineData(80, 85, 100, false)] // the press frame itself counts
    [InlineData(105, 110, 102, false)] // chosen after the press, contest in between
    [InlineData(105, 110, 100, false)]
    [InlineData(80, 85, 95, true)] // also for the named player
    [InlineData(105, 110, 102, true)]
    public void A_contest_between_the_chosen_frame_and_the_press_is_unknown(long from, long to, long contested, bool named)
    {
        var (s, _) = Contest(from, to, contested, named);
        Unknown(s.One(), UnknownReason.Ambiguous, EventFillDiagnostic.Contested);
    }

    [Theory]
    [InlineData(95, 100, 85, 100)] // contest before the chosen frame
    [InlineData(100, 105, 108, 100)] // contest after it, away from the press
    [InlineData(80, 85, 110, 85)] // contest on the other side of the press
    public void A_contest_that_is_not_in_between_does_not_matter(long from, long to, long contested, long chosen)
    {
        var (s, track) = Contest(from, to, contested);
        Filled(s.One(), track, chosen);
    }

    // ------------------------------------------------------------------ 3: a track point without a pitch position

    private static void NoPosition(Scene s, Guid track, long from, long to)
    {
        for (var f = from; f <= to; f++) s.Points.Add(PointAt(track, f, 0, 0) with { Pitch = U<PitchPoint>(UnknownReason.NoCalibration) });
    }

    [Fact]
    public void A_frame_with_a_track_point_without_a_position_has_no_owner()
    {
        var s = new Scene();
        s.Ball(90, 112);
        var one = s.Confirmed(1, H1);
        s.Near(one, 90, 105);
        NoPosition(s, s.Unnamed(2), 98, 105);
        s.Add(NewEvent());

        Filled(s.One(), one, 97);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void No_run_left_because_of_missing_positions_is_NoCalibration(bool nobodyNear)
    {
        var s = new Scene();
        s.Ball(90, 112);
        s.Near(s.Confirmed(1, H1), 90, 112, dx: nobodyNear ? 8 : 0.5);
        NoPosition(s, s.Unnamed(2), 90, 112);
        s.Add(NewEvent());

        Unknown(s.One(), UnknownReason.NoCalibration, EventFillDiagnostic.NoPitchPosition);
    }

    [Fact]
    public void Referees_and_deleted_tracks_without_a_position_change_nothing()
    {
        var s = new Scene();
        s.Ball(90, 112);
        var one = s.Confirmed(1, H1);
        s.Near(one, 90, 112);
        NoPosition(s, s.Unnamed(2, role: K(TrackRole.Referee)), 90, 112);
        NoPosition(s, s.AddTrack(3, U<Guid>(), U<Guid>(), Source.Cv, K(TrackRole.Player), deleted: true), 90, 112);
        s.Add(NewEvent());

        Filled(s.One(), one, 100);
    }
}
