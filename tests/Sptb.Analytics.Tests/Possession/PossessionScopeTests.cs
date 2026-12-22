using Sptb.Analytics.Possession;
using Sptb.Analytics.Tagging;
using Sptb.Analytics.Tracking;
using Sptb.Domain;
using Xunit;
using static Sptb.Analytics.Tests.Possession.PossessionFixtures;
using static Sptb.Analytics.Tests.Tagging.TagFixtures;
using static Sptb.Analytics.Tests.Tracking.TrackFixtures;

namespace Sptb.Analytics.Tests.Possession;

/// <summary>Acceptance 4 and 5, and the rules around them.</summary>
public sealed class PossessionScopeTests
{
    [Fact]
    public void One_loose_frame_keeps_the_run_but_the_next_frame_needs_the_acquire_radius()
    {
        // 7 frames at 1 m, one loose, then 6 more: 13 frames of evidence, so the run is confirmed
        var kept = Run(new Scene(14).A(0, 6).A(8, 13).Build());
        Assert.Equal(13, kept.Total.Teams[0].DirectFrames);

        var after = Run(new Scene(14).A(0, 6).A(8, 13, 2.5).Build());
        Assert.Equal("loose[0..13]", Text(after));
    }

    [Fact]
    public void Gap_frames_do_not_count_towards_the_minimum_hold()
    {
        // 6 + 6 frames of evidence with a gap of 5: 17 frames long but only 12 of evidence
        Assert.Equal("loose[0..16]", Text(Run(new Scene(17).A(0, 5).A(11, 16).Build())));
        Assert.Equal("A[0..17]", Text(Run(new Scene(18).A(0, 6).A(12, 17).Build())));
    }

    [Fact]
    public void A_gap_longer_than_the_run_gap_starts_a_new_run() =>
        Assert.Equal("loose[0..17]", Text(Run(new Scene(18).A(0, 5).A(12, 17).Build())));

    [Fact]
    public void A_short_touch_of_the_other_team_inside_an_over_long_gap_is_loose_and_the_holder_resumes()
    {
        var r = Run(new Scene(250).A(0, 99).B(150, 154).A(220, 249).Build());

        Assert.Equal("A[0..99] loose[100..219] A[220..249]", Text(r));
        Assert.Empty(r.Changes);
        Assert.Equal(U<Guid>(UnknownReason.NotObserved), r.Timeline[1].FirstEvidenceTrack);
    }

    [Fact]
    public void A_short_unknown_just_before_the_new_team_gives_an_unknown_change_time()
    {
        var r = Run(new Scene(200).A(0, 99).NoBall(100, 109).B(110, 199).Build());

        var change = Assert.Single(r.Changes);
        Assert.Equal(110, change.NewTeamFrame);
        Assert.Equal(U<long>(UnknownReason.NotObserved), change.ChangeFrame);
        Assert.Equal(1, r.Total.ChangesWithUnknownTime);
    }

    [Fact]
    public void Intervals_report_evidence_and_never_a_confidence()
    {
        var i = Run(new Scene(125).A(0, 99).Build()).Timeline[0];

        Assert.Equal(U<double>(UnknownReason.NotApplicable), i.Confidence);
        Assert.Equal(0.8, i.EvidenceFraction, 12);
        Assert.Equal(Tracking.TrackFixtures.TrackGuid(1), i.FirstEvidenceTrack.Value);
    }

    [Fact]
    public void The_holder_does_not_cross_a_dead_ball()
    {
        var scene = new Scene(200).A(0, 99).B(150, 199);
        scene.InPlay.Clear();
        scene.InPlay.AddRange([(0, 99), (120, 199)]);
        var r = Run(scene.Build());

        Assert.Equal("A[0..99] out[100..119] loose[120..149] B[150..199]", Text(r));
        Assert.Empty(r.Changes);
        Assert.Equal(20, r.Total.OutOfPlayFrames);
        Assert.Equal(180, r.Total.InPlayFrames);
    }

    [Fact]
    public void Touching_and_overlapping_in_play_spans_are_joined()
    {
        var scene = new Scene(200).A(0, 99);
        scene.InPlay.Clear();
        scene.InPlay.AddRange([(100, 199), (0, 60), (50, 99)]);

        Assert.Equal("A[0..199]", Text(Run(scene.Build())));
    }

    private static PossessionInput TwoHalves(IReadOnlyList<BallInPlay>? inPlay = null, Known<long>? secondEnd = null)
    {
        var home = MakeTrack(1, team: K(Home));
        var away = MakeTrack(2, team: K(Away), video: V2);
        return MakeInput(
            [With(home, Stand(home, 0, 100, 49, 34)), With(away, Stand(away, 0, 100, 51, 34))],
            [.. Enumerable.Range(0, 100).Select(f => Ball(f)), .. Enumerable.Range(0, 100).Select(f => Ball(f, V2))],
            inPlay ?? [Play(1, 0, 99), Play(2, 0, 99, V2)],
            [MakePeriod(1, V1, K(0L), K(99L)), MakePeriod(2, V2, K(0L), secondEnd ?? K(99L))]);
    }

    [Fact]
    public void Two_halves_in_two_videos_are_never_mixed()
    {
        var r = Run(TwoHalves());

        Assert.Equal("A[0..99] B[0..99]", Text(r));
        Assert.Equal([V1, V2], r.Timeline.Select(i => i.Video));
        Assert.Empty(r.Changes);
        Near(0.5, Share(r.Total, 0));
        Near(1.0, Share(r.Periods[0].Summary, 0));
        Near(1.0, Share(r.Periods[1].Summary, 1));
    }

    [Fact]
    public void One_half_without_ball_in_play_removes_the_total_percentage_only()
    {
        var r = Run(TwoHalves([Play(1, 0, 99)]));

        Assert.Equal(U<double>(UnknownReason.NotTagged), Share(r.Total, 0));
        Near(1.0, Share(r.Periods[0].Summary, 0));
        Assert.Equal(U<double>(UnknownReason.NotTagged), Share(r.Periods[1].Summary, 0));
        Assert.Equal(U<double>(UnknownReason.NotTagged), r.Total.Coverage.KnownFraction);
    }

    [Fact]
    public void A_half_with_an_unknown_end_removes_the_total_percentage_only_when_it_is_in_the_filter()
    {
        var input = TwoHalves(secondEnd: U<long>());
        var r = Run(input);

        Assert.Equal(1, r.Diagnostics.PeriodsIgnored);
        Assert.Equal(U<double>(UnknownReason.NotTagged), Share(r.Total, 0));
        Near(1.0, Share(r.Periods[0].Summary, 0));
        Near(1.0, Share(Run(input with { Filter = new PossessionFilter { Period = Selector.Is(1) } }).Total, 0));
        Near(1.0, Share(Run(input with { Filter = new PossessionFilter { Window = new TrackTimeWindow(V1, new FrameSpan(0, 99)) } }).Total, 0));
    }

    [Fact]
    public void The_reasons_for_no_percentage_are_checked_in_order()
    {
        var nothing = new Scene(100);
        Assert.Equal(U<double>(UnknownReason.NotObserved), Share(Run(nothing.Build()).Total, 0));

        var mostlyUnknown = new Scene(100).A(0, 39).NoBall(40, 99);
        var r = Run(mostlyUnknown.Build());
        Near(0.4, r.Total.Coverage.KnownFraction);
        Assert.Equal(U<double>(UnknownReason.LowConfidence), Share(r.Total, 0));
        Near(1.0, Share(Run(mostlyUnknown.Build(), new PossessionOptions { MinKnownFractionForShare = 0.4 }).Total, 0));

        mostlyUnknown.InPlay.Clear();
        Assert.Equal(U<double>(UnknownReason.NotTagged), Share(Run(mostlyUnknown.Build()).Total, 0));
    }

    [Fact]
    public void Deleted_tracks_are_not_counted()
    {
        var input = new Scene(50).A(0, 49).Build();
        input = input with { Tracks = [input.Tracks[0] with { Track = input.Tracks[0].Track with { IsDeleted = true } }, input.Tracks[1]] };
        var r = Run(input);

        Assert.Equal("loose[0..49]", Text(r));
        Assert.Equal(1, r.Diagnostics.TracksDeleted);
    }

    [Fact]
    public void The_team_of_the_confirmed_player_wins_over_the_team_of_the_track()
    {
        var input = new Scene(50).A(0, 49).Build();
        input = input with { Tracks = [input.Tracks[0] with { Track = input.Tracks[0].Track with { PlayerId = K(A1) } }, input.Tracks[1]] };
        var r = Run(input);

        Assert.Equal("B[0..49]", Text(r));
        Assert.Equal(1, r.Diagnostics.PlayerTeamMismatch);
    }

    [Fact]
    public void Points_of_another_track_are_ignored_and_counted()
    {
        var input = new Scene(50).A(0, 49).Build();
        var stray = Pt(MakeTrack(9), 3, P(1, 1));
        input = input with { Tracks = [input.Tracks[0] with { Points = [.. input.Tracks[0].Points, stray] }, input.Tracks[1]] };
        var r = Run(input);

        Assert.Equal("A[0..49]", Text(r));
        Assert.Equal(1, r.Diagnostics.PointsOfOtherTrack);
    }

    [Fact]
    public void A_later_period_overlapping_an_earlier_one_is_clipped()
    {
        var input = new Scene(100).A(0, 99).Build();
        input = input with { Periods = [MakePeriod(2, V1, K(40L), K(99L)), MakePeriod(1, V1, K(0L), K(59L))] };
        var r = Run(input);

        Assert.Equal("A[0..59] A[60..99]", Text(r));
        Assert.Equal([1, 2], r.Timeline.Select(i => i.Period));
        Assert.Equal(1, r.Diagnostics.PeriodsOverlapping);
        Assert.Equal(100, r.Total.TotalFrames);
    }

    [Fact]
    public void Absurdly_long_periods_are_refused()
    {
        var input = new Scene(10).Build() with { Periods = [MakePeriod(1, V1, K(0L), K(60_000_000L))] };

        Assert.Throws<ArgumentException>(() => Run(input));
    }

    [Fact]
    public void Ball_rows_and_spans_outside_every_half_are_counted()
    {
        var input = new Scene(10).A(0, 9).Build();
        input = input with { BallPoints = [.. input.BallPoints, Ball(500), Ball(0, V3)], BallInPlay = [.. input.BallInPlay, Play(5, 100, 200)] };
        var r = Run(input);

        Assert.Equal(2, r.Diagnostics.BallRowsIgnored);
        Assert.Equal(1, r.Diagnostics.BallInPlaySpansIgnored);
    }

    [Theory]
    [InlineData(false, 25, 1, UnknownReason.NotApplicable)]
    [InlineData(true, 0, 1, UnknownReason.MissingData)]
    [InlineData(true, 25, 0, UnknownReason.MissingData)]
    public void A_video_without_a_usable_frame_rate_is_listed_and_unknown(bool constant, int num, int den, UnknownReason reason)
    {
        var input = TwoHalves() with { Videos = [MakeVideo(V1), MakeVideo(V2) with { IsConstantFrameRate = constant, FrameRateNum = num, FrameRateDen = den }] };
        var r = Run(input);

        Assert.Equal($"A[0..99] unknown:{reason}[0..99]", Text(r));
        Assert.Equal([new UnusableVideo(V2, reason)], r.UnusableVideos);
        Assert.Equal(U<double>(reason), r.Total.UnknownSeconds);
        Assert.Equal(U<double>(reason), r.Total.TotalSeconds);
        Near(4.0, r.Periods[0].Summary.TotalSeconds);
        Assert.All(r.Bins, b => Assert.Equal(V1, b.Video));
        Assert.Equal([V1], r.Videos.Select(v => v.Video));
    }

    [Fact]
    public void A_video_that_is_not_in_the_list_is_missing_data()
    {
        var r = Run(TwoHalves() with { Videos = [MakeVideo(V1)] });

        Assert.Equal([new UnusableVideo(V2, UnknownReason.MissingData)], r.UnusableVideos);
    }

    [Fact]
    public void Frame_counts_are_rounded_up_at_25_and_29_97_fps()
    {
        var clock25 = Run(new Scene(10).Build()).Videos[0];
        Assert.Equal((13, 5, 100, 25, 7500), (clock25.MinHoldFrames, clock25.MaxRunGapFrames, clock25.MaxLooseCarryFrames, clock25.ResetAfterUnknownFrames, clock25.BinFrames));

        var clock = Run(new Scene(10).Build() with { Videos = [MakeVideo(V1, 30000, 1001)] }).Videos[0];
        Assert.Equal((15, 6, 120, 30, 8992), (clock.MinHoldFrames, clock.MaxRunGapFrames, clock.MaxLooseCarryFrames, clock.ResetAfterUnknownFrames, clock.BinFrames));
    }

    [Fact]
    public void At_29_97_fps_the_15th_frame_confirms_a_run()
    {
        PossessionInput At(int frames) => new Scene(30).A(0, frames - 1).Build() with { Videos = [MakeVideo(V1, 30000, 1001)] };

        Assert.Equal("loose[0..29]", Text(Run(At(14))));
        Assert.Equal("A[0..29]", Text(Run(At(15))));
    }

    [Fact]
    public void Bins_start_at_each_part_and_add_up_to_the_halves()
    {
        var options = new PossessionOptions { BinSeconds = 3 };
        var r = Run(new Scene(250).A(0, 99).B(125, 249).Build(), options);

        Assert.Equal(["[0..74]", "[75..149]", "[150..224]", "[225..249]"], r.Bins.Select(b => b.Span.ToString()));
        Assert.Equal([0, 1, 2, 3], r.Bins.Select(b => b.Index));
        Assert.Equal(250, r.Bins.Sum(b => b.Summary.TotalFrames));
        Assert.Equal(125, r.Bins.Sum(b => b.Summary.Teams[0].HeldFrames));
        Assert.Equal(1, r.Bins.Sum(b => b.Summary.Changes));
        Assert.Equal(1, r.Bins[1].Summary.Changes);

        var clipped = Run(new Scene(250).A(0, 99).B(125, 249).Build() with { Filter = new PossessionFilter { Window = new TrackTimeWindow(V1, new FrameSpan(100, 160)) } }, options);
        Assert.Equal(["[100..149]", "[150..160]"], clipped.Bins.Select(b => b.Span.ToString()));
        Assert.Equal([1, 2], clipped.Bins.Select(b => b.Index));
    }

    [Fact]
    public void A_time_window_never_changes_what_a_frame_is()
    {
        var input = new Scene(300).A(0, 99).NoBall(100, 130).B(150, 160).A(170, 179).B(260, 299).Build();
        var whole = Run(input);
        foreach (var (lo, hi) in new[] { (0L, 0L), (50L, 140L), (125L, 125L), (131L, 210L), (200L, 299L) })
        {
            var part = Run(input with { Filter = new PossessionFilter { Window = new TrackTimeWindow(V1, new FrameSpan(lo, hi)) } });
            Assert.Equal(hi - lo + 1, part.Total.TotalFrames);
            for (var f = lo; f <= hi; f++)
            {
                Assert.Equal(Name(whole, whole.StateAt(V1, f)!), Name(part, part.StateAt(V1, f)!));
            }

            Assert.Null(part.StateAt(V1, hi + 1));
        }
    }

    [Fact]
    public void A_window_on_another_video_or_an_unmatched_half_gives_nothing()
    {
        var r = Run(TwoHalves() with { Filter = new PossessionFilter { Period = Selector.Is(3) } });

        Assert.Empty(r.Timeline);
        Assert.Equal(0, r.Total.TotalFrames);
        Assert.Equal(U<double>(UnknownReason.NotObserved), Share(r.Total, 0));
    }
}
