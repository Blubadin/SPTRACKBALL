using Sptb.Analytics.Possession;
using Sptb.Analytics.Tracking;
using Sptb.Domain;
using Xunit;
using static Sptb.Analytics.Tests.Possession.PossessionFixtures;
using static Sptb.Analytics.Tests.Tagging.TagFixtures;
using static Sptb.Analytics.Tests.Tracking.TrackFixtures;

namespace Sptb.Analytics.Tests.Possession;

/// <summary>Cases found by the review.</summary>
public sealed class PossessionReviewTests
{
    private static PossessionReference Ref(long from, long to, Guid team) => new(V1, new FrameSpan(from, to), team, "person");

    private static Period Part(int index, VideoId video, Known<long> end) => MakePeriod(index, video, K(0L), end);

    /// <summary>100 frames on V1 with the home player at the ball and 100 frames on V2 with the away player at it.</summary>
    private static PossessionInput TwoVideos(int secondHalfIndex = 2, IReadOnlyList<Video>? videos = null, Known<long>? secondEnd = null, IReadOnlyList<BallInPlay>? inPlay = null)
    {
        var home = MakeTrack(1, team: K(Home));
        var away = MakeTrack(2, team: K(Away), video: V2);
        return MakeInput(
            [With(home, Stand(home, 0, 100, 49, 34)), With(away, Stand(away, 0, 100, 51, 34))],
            [.. Enumerable.Range(0, 100).Select(f => Ball(f)), .. Enumerable.Range(0, 100).Select(f => Ball(f, V2))],
            inPlay ?? [Play(1, 0, 99), Play(2, 0, 99, V2)],
            [Part(1, V1, K(99L)), Part(secondHalfIndex, V2, secondEnd ?? K(99L))],
            videos);
    }

    [Theory]
    [InlineData(false, 25, UnknownReason.NotApplicable)]
    [InlineData(true, 0, UnknownReason.MissingData)]
    public void A1_no_share_when_frames_of_the_unit_are_on_an_unusable_video(bool constant, int num, UnknownReason reason)
    {
        var videos = new[] { MakeVideo(V1), MakeVideo(V2) with { IsConstantFrameRate = constant, FrameRateNum = num } };
        var r = Run(TwoVideos(videos: videos));

        Assert.Equal(U<double>(reason), Share(r.Total, 0));
        Assert.Equal(U<double>(reason), Share(r.Total, 1));
        Assert.Equal(U<double>(reason), Share(r.Periods[1].Summary, 0));
        Near(1.0, Share(r.Periods[0].Summary, 0));

        // without ball in play the earlier reason wins
        Assert.Equal(U<double>(UnknownReason.NotTagged), Share(Run(TwoVideos(videos: videos, inPlay: [Play(1, 0, 99)])).Total, 0));
    }

    [Fact]
    public void A2_a_change_on_the_first_frame_of_a_window_is_not_extra()
    {
        var input = new Scene(250).A(0, 99).B(125, 249).Build() with { Filter = new PossessionFilter { Window = new TrackTimeWindow(V1, new FrameSpan(125, 249)) } };
        var c = PossessionComparer.Compare(Run(input), [Ref(0, 124, Home), Ref(125, 249, Away)]);

        Assert.Equal((1, 0, 1), (c.Changes.MachineChanges, c.Changes.Extra, c.Changes.UnmatchedOutsideReference));
    }

    [Fact]
    public void A2_a_change_inside_a_stretch_labelled_for_one_team_is_extra()
    {
        var c = PossessionComparer.Compare(Run(new Scene(250).A(0, 99).B(125, 249).Build()), [Ref(0, 249, Home)]);

        Assert.Equal((1, 0), (c.Changes.Extra, c.Changes.UnmatchedOutsideReference));
    }

    [Fact]
    public void A3_a_change_near_an_uncertain_label_change_is_not_extra()
    {
        var c = PossessionComparer.Compare(Run(new Scene(250).A(0, 99).B(125, 249).Build()), [Ref(0, 120, Home), Ref(100, 249, Away)]);

        Assert.Equal((1, 0, 1), (c.Changes.UncertainReferenceChanges, c.Changes.Extra, c.Changes.UnmatchedOutsideReference));
    }

    [Fact]
    public void A4_a_half_with_a_part_of_unknown_end_has_no_share()
    {
        var r = Run(TwoVideos(secondHalfIndex: 1, secondEnd: U<long>()));

        var half = Assert.Single(r.Periods);
        Assert.Equal(U<double>(UnknownReason.NotTagged), Share(half.Summary, 0));
        Assert.Equal(U<double>(UnknownReason.NotTagged), Share(r.Total, 0));
    }

    [Fact]
    public void A5_no_ball_is_counted_usable_without_a_pitch_size()
    {
        var input = new Scene(30).A(0, 29).Build() with { Match = MakeMatch(U<double>()) };
        var r = Run(input with { BallPoints = [.. input.BallPoints.Select(b => b with { Source = Source.Interpolated })] });

        Assert.Equal((0L, 0L), (r.Total.Coverage.BallUsableFrames, r.Total.Coverage.BallInterpolatedFrames));
    }

    [Fact]
    public void A5_no_ball_is_counted_usable_on_an_unusable_video()
    {
        var r = Run(TwoVideos(videos: [MakeVideo(V1), MakeVideo(V2) with { IsConstantFrameRate = false }]));

        Assert.Equal(100, r.Total.Coverage.BallUsableFrames);
        Assert.Equal(0, r.Periods[1].Summary.Coverage.BallUsableFrames);
    }
}
