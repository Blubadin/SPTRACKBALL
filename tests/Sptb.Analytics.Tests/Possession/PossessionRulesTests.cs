using Sptb.Analytics.Possession;
using Sptb.Domain;
using Xunit;
using static Sptb.Analytics.Tests.Possession.PossessionFixtures;
using static Sptb.Analytics.Tests.Tagging.TagFixtures;

namespace Sptb.Analytics.Tests.Possession;

/// <summary>Acceptance 2: the worked frame numbers of the capsule.</summary>
public sealed class PossessionRulesTests
{
    [Fact]
    public void The_new_team_owns_from_the_first_frame_of_its_run()
    {
        var r = Run(new Scene(250).A(0, 99).B(125, 249).Build());

        Assert.Equal("A[0..124] B[125..249]", Text(r));
        Assert.Equal(100, r.Timeline[0].DirectFrames);
        Assert.Equal(25, r.Timeline[0].CarriedFrames);
        var change = Assert.Single(r.Changes);
        Assert.Equal(125, change.NewTeamFrame);
        Assert.Equal(K(125L), change.ChangeFrame);
        Assert.Equal(99, change.LastEvidenceFrame);
        Assert.Equal((Home, Away), (change.From, change.To));
        Near(0.5, Share(r.Total, 0));
        Near(0.5, Share(r.Total, 1));
    }

    [Fact]
    public void A_touch_of_12_frames_does_not_change_the_holder()
    {
        var r = Run(new Scene(200).A(0, 99).B(100, 111).A(112, 199).Build());

        Assert.Equal("A[0..199]", Text(r));
        Assert.Empty(r.Changes);
        Assert.Equal(12, r.Timeline[0].CarriedFrames);
    }

    [Fact]
    public void A_touch_of_13_frames_changes_the_holder_twice()
    {
        var r = Run(new Scene(200).A(0, 99).B(100, 112).A(113, 199).Build());

        Assert.Equal("A[0..99] B[100..112] A[113..199]", Text(r));
        Assert.Equal([100L, 113L], r.Changes.Select(c => c.NewTeamFrame));
    }

    [Fact]
    public void Two_radii_2m_starts_3m_keeps_301_is_loose_and_25_does_not_restart()
    {
        var scene = new Scene(80).A(0, 19, 2.0).A(20, 39, 3.0).A(40, 40, 3.01).A(41, 59, 2.5).A(60, 79, 2.0);
        var r = Run(scene.Build(), new PossessionOptions { MaxLooseCarryMs = 0 });

        Assert.Equal("A[0..39] loose[40..59] A[60..79]", Text(r));
    }

    [Theory]
    [InlineData(100, "A[0..199]")]
    [InlineData(101, "A[0..99] loose[100..200]")]
    public void A_loose_gap_of_100_frames_is_carried_and_101_is_loose(int gap, string expected)
    {
        var r = Run(new Scene(100 + gap).A(0, 99).Build());
        var text = Text(r);
        if (gap == 100) Assert.Equal("A[0..199]", text);
        else Assert.Equal(expected, text);
        if (gap == 100) Assert.Equal(100, r.Timeline[0].CarriedFrames);
    }

    [Fact]
    public void Alternating_every_frame_after_A_holds_never_changes_the_holder()
    {
        var scene = new Scene(200).A(0, 99);
        for (var f = 100; f < 200; f++) _ = f % 2 == 0 ? scene.B(f, f) : scene.A(f, f);
        var r = Run(scene.Build());

        Assert.Equal("A[0..199]", Text(r));
        Assert.Empty(r.Changes);
    }

    [Fact]
    public void Two_teammates_passing_give_one_interval()
    {
        var input = new Scene(100).A(0, 39).Build();
        var mate = Tracking.TrackFixtures.MakeTrack(3, team: K(Home));
        input = input with
        {
            Tracks = [.. input.Tracks, Tracking.TrackFixtures.With(mate, Tracking.TrackFixtures.Stand(mate, 50, 50, Scene.BallX, Scene.BallY + 1))],
        };
        var r = Run(input);

        Assert.Equal("A[0..99]", Text(r));
        Assert.Equal(Tracking.TrackFixtures.TrackGuid(1), r.Timeline[0].FirstEvidenceTrack.Value);
    }

    [Fact]
    public void Exactly_equal_distances_of_two_teams_are_contested()
    {
        var r = Run(new Scene(50).A(0, 49, 1.5).B(0, 49, 1.5).Build());

        Assert.Equal("contested[0..49]", Text(r));
    }
}
