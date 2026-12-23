using Sptb.Analytics.RingOverlay;
using Sptb.Domain;
using Xunit;
using static Sptb.Analytics.Tests.Tagging.TagFixtures;
using static Sptb.Analytics.Tests.Tracking.TrackFixtures;

namespace Sptb.Analytics.Tests.RingOverlay;

/// <summary>T40a: which kind of ring a track gets. No colour is chosen here.</summary>
public sealed class RingDisplayTests
{
    [Theory]
    [InlineData(TrackRole.Player)]
    [InlineData(TrackRole.Goalkeeper)]
    public void A_known_team_is_shown(TrackRole role)
    {
        var d = RingDisplay.Choose(MakeTrack(1, team: K(Away), role: K(role)), false);
        Assert.Equal(RingDisplayKind.Team, d.Kind);
        Assert.Equal(K(Away), d.TeamId);
        Assert.False(d.IsSelected);
    }

    [Fact]
    public void A_known_team_with_an_unknown_role_is_shown()
    {
        var d = RingDisplay.Choose(MakeTrack(1, team: K(Home), role: U<TrackRole>()), false);
        Assert.Equal(RingDisplayKind.Team, d.Kind);
        Assert.Equal(K(Home), d.TeamId);
    }

    [Fact]
    public void A_referee_is_a_referee_even_with_a_team()
    {
        var d = RingDisplay.Choose(MakeTrack(1, team: K(Home), role: K(TrackRole.Referee)), false);
        Assert.Equal(RingDisplayKind.Referee, d.Kind);
        Assert.Equal(U<Guid>(UnknownReason.NotApplicable), d.TeamId);
    }

    [Fact]
    public void Someone_else_is_unknown_even_with_a_team()
    {
        var d = RingDisplay.Choose(MakeTrack(1, team: K(Home), role: K(TrackRole.Other)), false);
        Assert.Equal(RingDisplayKind.Unknown, d.Kind);
        Assert.Equal(U<Guid>(UnknownReason.NotApplicable), d.TeamId);
    }

    [Theory]
    [InlineData(UnknownReason.NotTagged)]
    [InlineData(UnknownReason.LowConfidence)]
    public void An_unknown_team_is_unknown_and_keeps_its_reason(UnknownReason reason)
    {
        var d = RingDisplay.Choose(MakeTrack(1, team: U<Guid>(reason)), false);
        Assert.Equal(RingDisplayKind.Unknown, d.Kind);
        Assert.Equal(U<Guid>(reason), d.TeamId);
        var referee = RingDisplay.Choose(MakeTrack(1, team: U<Guid>(reason), role: K(TrackRole.Referee)), false);
        Assert.Equal(U<Guid>(reason), referee.TeamId);
    }

    [Theory]
    [InlineData(CvTeamLabel.A)]
    [InlineData(CvTeamLabel.B)]
    [InlineData(CvTeamLabel.None)]
    public void The_cv_colour_group_is_never_turned_into_a_team_or_a_referee(CvTeamLabel label)
    {
        var track = MakeTrack(1, team: U<Guid>(), role: U<TrackRole>()) with { CvTeamLabel = K(label) };
        Assert.Equal(RingDisplayKind.Unknown, RingDisplay.Choose(track, false).Kind);
    }

    [Fact]
    public void Selection_is_a_flag_beside_the_kind()
    {
        var team = RingDisplay.Choose(MakeTrack(1, team: K(Home)), true);
        Assert.Equal((RingDisplayKind.Team, K(Home), true), (team.Kind, team.TeamId, team.IsSelected));
        var referee = RingDisplay.Choose(MakeTrack(1, role: K(TrackRole.Referee)), true);
        Assert.Equal((RingDisplayKind.Referee, true), (referee.Kind, referee.IsSelected));
        var unknown = RingDisplay.Choose(MakeTrack(1, team: U<Guid>()), true);
        Assert.Equal((RingDisplayKind.Unknown, true), (unknown.Kind, unknown.IsSelected));
    }
}
