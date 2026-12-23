using Sptb.Analytics.Possession;
using Sptb.Domain;
using Xunit;
using static Sptb.Analytics.Tests.Possession.PossessionFixtures;
using static Sptb.Analytics.Tests.Tagging.TagFixtures;

namespace Sptb.Analytics.Tests.Possession;

/// <summary>Acceptance 3 (part 1): the worked UNKNOWN cases.</summary>
public sealed class PossessionUnknownTests
{
    [Fact]
    public void Unknown_for_25_frames_keeps_the_holder_and_carries_after_it()
    {
        var r = Run(new Scene(200).A(0, 99).NoBall(100, 124).B(150, 199).Build());

        Assert.Equal("A[0..99] unknown:NotObserved[100..124] A[125..149] B[150..199]", Text(r));
        Assert.Equal(25, r.Timeline[2].CarriedFrames);
        Assert.Equal(K(150L), Assert.Single(r.Changes).ChangeFrame);
    }

    [Fact]
    public void Unknown_for_26_frames_forgets_the_holder_and_the_change_time_is_unknown()
    {
        var r = Run(new Scene(200).A(0, 99).NoBall(100, 125).B(150, 199).Build());

        Assert.Equal("A[0..99] unknown:NotObserved[100..125] unknown:Ambiguous[126..149] B[150..199]", Text(r));
        var change = Assert.Single(r.Changes);
        Assert.Equal(150, change.NewTeamFrame);
        Assert.Equal(U<long>(UnknownReason.NotObserved), change.ChangeFrame);
        Assert.Contains(r.Total.Coverage.UnknownByCause, c => c.Cause == PossessionUnknownCause.NoHolderAfterUnknown && c.Frames == 24);
    }

    [Fact]
    public void Without_ball_in_play_there_is_a_timeline_and_seconds_but_no_percentage()
    {
        var scene = new Scene(100).A(0, 99);
        scene.InPlay.Clear();
        var r = Run(scene.Build());

        Assert.Equal("A[0..99]", Text(r));
        Assert.Equal(U<double>(UnknownReason.NotTagged), Share(r.Total, 0));
        Assert.False(r.Total.BallInPlayKnown);
        Near(4.0, r.Total.Teams[0].Seconds);
    }
}
