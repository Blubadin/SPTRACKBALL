using Sptb.Analytics.Tagging;
using Sptb.Analytics.Tracking;
using Sptb.Domain;
using Xunit;
using static Sptb.Analytics.Tests.Tagging.TagFixtures;
using static Sptb.Analytics.Tests.Tracking.TrackFixtures;

namespace Sptb.Analytics.Tests.Tracking;

/// <summary>T21a acceptance 2 and 3: the team shape (width, length, hull, defensive line, lines) on formations with known answers.</summary>
public sealed class TrackTeamShapeTests
{
    /// <summary>Goalkeeper plus 10 outfield players; the hull of the outfield players is the hexagon (20,10) (45,8) (70,25) (70,43) (45,60) (20,58) with area 2125.</summary>
    private static readonly (double X, double Y)[] Outfield =
    [
        (20, 10), (20, 25), (20, 43), (20, 58),
        (45, 8), (45, 24), (45, 44), (45, 60),
        (70, 25), (70, 43),
    ];

    private static readonly (double X, double Y) Keeper = (3, 34);

    private static List<TrackWithPoints> Team(Guid team, VideoId video, bool mirrored, int outfieldCount = 10, bool withKeeper = true, int startId = 1, int frames = 100)
    {
        var list = new List<TrackWithPoints>();
        (double X, double Y) Place((double X, double Y) p) => mirrored ? (105 - p.X, 68 - p.Y) : p;
        for (var i = 0; i < outfieldCount; i++)
        {
            var t = MakeTrack(startId + i, team: K(team), video: video);
            var (x, y) = Place(Outfield[i]);
            list.Add(With(t, Stand(t, 0, frames, x, y)));
        }

        if (withKeeper)
        {
            var k = MakeTrack(startId + 20, team: K(team), role: K(TrackRole.Goalkeeper), video: video);
            var (x, y) = Place(Keeper);
            list.Add(With(k, Stand(k, 0, frames, x, y)));
        }

        return list;
    }

    private static TeamShapeSeries HomeShape(TrackStatsResult r) => r.TeamShapes.Single(s => s.TeamId == Home);

    [Fact]
    public void A_formation_gives_its_width_length_hull_defensive_line_and_lines()
    {
        var result = Compute(Input(Team(Home, V1, mirrored: false)));
        var series = HomeShape(result);
        Assert.Equal(4, series.Samples.Count); // frames 0, 25, 50, 75 of the 100 frames
        Assert.Equal([0L, 25, 50, 75], series.Samples.Select(s => s.Frame));
        Assert.Equal([0.0, 1.0, 2.0, 3.0], series.Samples.Select(s => s.Seconds));
        var s0 = series.Samples[0];
        Assert.Equal(10, s0.PlayersUsed); // the goalkeeper is left out by default
        Assert.Equal(1, s0.Period.Value);
        Assert.Equal(52.0, s0.Width.Value, 6);
        Assert.Equal(50.0, s0.Length.Value, 6);
        Assert.Equal(2125.0, s0.HullAreaSquareMetres.Value, 5);
        Assert.Equal(20.0, s0.DefensiveLineHeight.Value, 6); // home attacks G2: its goal line is X = 0, the rearmost outfield player is at 20
        Assert.Equal([20.0, 45.0, 70.0], s0.LineMeansX.Value.Select(v => Math.Round(v, 6)));
        Assert.Equal([25.0, 25.0], s0.LineSpacings.Value.Select(v => Math.Round(v, 6)));
        Assert.Equal(4, series.Summary.Instants);
        Assert.Equal(4, series.Summary.InstantsKnown);
        Assert.Equal(52.0, series.Summary.MeanWidth.Value, 6);
        Assert.Equal(2125.0, series.Summary.MeanHullAreaSquareMetres.Value, 5);
        Assert.Equal(20.0, series.Summary.MeanDefensiveLineHeight.Value, 6);
    }

    [Fact]
    public void The_same_formation_in_the_half_where_the_team_attacks_the_other_way_gives_the_same_numbers()
    {
        var result = Compute(Input(Team(Home, V2, mirrored: true)));
        var s0 = HomeShape(result).Samples[0];
        Assert.Equal(2, s0.Period.Value);
        Assert.Equal(52.0, s0.Width.Value, 6);
        Assert.Equal(50.0, s0.Length.Value, 6);
        Assert.Equal(2125.0, s0.HullAreaSquareMetres.Value, 5);
        Assert.Equal(20.0, s0.DefensiveLineHeight.Value, 6);
        Assert.Equal([20.0, 45.0, 70.0], s0.LineMeansX.Value.Select(v => Math.Round(v, 6)));
    }

    [Fact]
    public void Fewer_players_than_the_minimum_make_the_whole_shape_unknown_not_a_smaller_shape()
    {
        var result = Compute(Input(Team(Home, V1, mirrored: false, outfieldCount: 7)));
        var s0 = HomeShape(result).Samples[0];
        Assert.Equal(7, s0.PlayersUsed);
        Assert.False(s0.Width.IsKnown);
        Assert.Equal(UnknownReason.NotObserved, s0.Width.Reason);
        Assert.False(s0.Length.IsKnown);
        Assert.False(s0.HullAreaSquareMetres.IsKnown);
        Assert.False(s0.DefensiveLineHeight.IsKnown);
        Assert.False(s0.LineMeansX.IsKnown);
        Assert.Equal(4, HomeShape(result).Summary.Instants);
        Assert.Equal(0, HomeShape(result).Summary.InstantsKnown);
        Assert.False(HomeShape(result).Summary.MeanWidth.IsKnown);
    }

    [Fact]
    public void Eight_players_are_enough_with_the_default_and_the_minimum_is_a_parameter()
    {
        var eight = Compute(Input(Team(Home, V1, mirrored: false, outfieldCount: 8)));
        Assert.True(HomeShape(eight).Samples[0].Width.IsKnown);
        var strict = Compute(Input(Team(Home, V1, mirrored: false, outfieldCount: 8)), new TrackStatsOptions { MinPlayersForShape = 9 });
        Assert.False(HomeShape(strict).Samples[0].Width.IsKnown);
    }

    [Fact]
    public void The_goalkeeper_counts_in_the_shape_only_when_the_option_says_so_and_never_in_the_defensive_line()
    {
        var withKeeper = Compute(Input(Team(Home, V1, mirrored: false)), new TrackStatsOptions { ShapeIncludesGoalkeeper = true });
        var s0 = HomeShape(withKeeper).Samples[0];
        Assert.Equal(11, s0.PlayersUsed);
        Assert.Equal(52.0, s0.Width.Value, 6); // y from 8 to 60 (the keeper at y = 34 is inside)
        Assert.Equal(67.0, s0.Length.Value, 6); // x from 3 to 70
        Assert.Equal(20.0, s0.DefensiveLineHeight.Value, 6); // still the rearmost outfield player
    }

    [Fact]
    public void An_unknown_attacking_direction_leaves_width_and_length_but_not_the_defensive_line()
    {
        var directions = new[] { Dir(1, Home, U<PlayDirection>()), Dir(1, Away, K(PlayDirection.TowardG1)) };
        var result = Compute(Input(Team(Home, V1, mirrored: false), directions: directions));
        var s0 = HomeShape(result).Samples[0];
        Assert.Equal(52.0, s0.Width.Value, 6);
        Assert.Equal(2125.0, s0.HullAreaSquareMetres.Value, 5);
        Assert.False(s0.DefensiveLineHeight.IsKnown);
        Assert.Equal(UnknownReason.NotTagged, s0.DefensiveLineHeight.Reason);
        Assert.False(s0.LineMeansX.IsKnown);
        Assert.Equal(UnknownReason.NotTagged, s0.LineMeansX.Reason);
    }

    [Fact]
    public void Each_team_has_its_own_series()
    {
        var tracks = Team(Home, V1, mirrored: false);
        tracks.AddRange(Team(Away, V1, mirrored: true, startId: 100)); // away attacks G1 in half 1, so its own goal is at X = 105
        var result = Compute(Input(tracks));
        Assert.Equal(2, result.TeamShapes.Count);
        Assert.Equal([Home, Away], result.TeamShapes.Select(s => s.TeamId));
        var away = result.TeamShapes.Single(s => s.TeamId == Away).Samples[0];
        Assert.Equal(20.0, away.DefensiveLineHeight.Value, 6);
        Assert.Equal(52.0, away.Width.Value, 6);
    }

    [Fact]
    public void A_player_missing_at_one_instant_is_not_filled_in_from_the_next_frame()
    {
        var tracks = Team(Home, V1, mirrored: false, outfieldCount: 8);
        // remove the frame-25 point of one outfield player: at that instant only 7 are seen
        var first = tracks[0];
        var pts = first.Points.Where(p => p.Frame != 25).ToList();
        tracks[0] = With(first.Track, pts);
        var series = HomeShape(Compute(Input(tracks)));
        Assert.Equal(7, series.Samples.Single(s => s.Frame == 25).PlayersUsed);
        Assert.False(series.Samples.Single(s => s.Frame == 25).Width.IsKnown);
        Assert.True(series.Samples.Single(s => s.Frame == 0).Width.IsKnown);
    }

    [Fact]
    public void The_interval_between_instants_is_a_parameter()
    {
        var result = Compute(Input(Team(Home, V1, mirrored: false, frames: 200)), new TrackStatsOptions { ShapeIntervalSeconds = 2 });
        Assert.Equal([0L, 50, 100, 150], HomeShape(result).Samples.Select(s => s.Frame));
    }

    [Fact]
    public void The_player_filter_does_not_shrink_the_team_shape_but_the_team_and_period_filters_do()
    {
        var tracks = Team(Home, V1, mirrored: false);
        tracks.AddRange(Team(Away, V1, mirrored: true, startId: 100));
        var one = Compute(Input(tracks, new TrackStatsFilter { Player = Selector.Is(G(12345)) }));
        Assert.Empty(one.Subjects);
        Assert.True(HomeShape(one).Samples[0].Width.IsKnown);
        var awayOnly = Compute(Input(tracks, new TrackStatsFilter { Team = Selector.Is(Away) }));
        Assert.Equal([Away], awayOnly.TeamShapes.Select(s => s.TeamId));
        var half2 = Compute(Input(tracks, new TrackStatsFilter { Period = Selector.Is(2) }));
        Assert.NotEmpty(half2.TeamShapes);
        Assert.All(half2.TeamShapes, s => Assert.Empty(s.Samples));
    }

    [Fact]
    public void A_moving_team_changes_its_shape_over_time()
    {
        var list = new List<TrackWithPoints>();
        for (var i = 0; i < 10; i++)
        {
            var t = MakeTrack(1 + i);
            // the whole team moves 2 m/s toward G2 while keeping its shape: width stays, defensive line height grows 2 m per second
            var (x, y) = Outfield[i];
            list.Add(With(t, Points(t, 0, 100, f => (x + 2.0 * f / Fps, y))));
        }

        var series = HomeShape(Compute(Input(list)));
        Assert.Equal(20.0, series.Samples[0].DefensiveLineHeight.Value, 4);
        Assert.Equal(22.0, series.Samples[1].DefensiveLineHeight.Value, 4);
        Assert.Equal(26.0, series.Samples[3].DefensiveLineHeight.Value, 4);
        Assert.All(series.Samples, s => Assert.Equal(52.0, s.Width.Value, 4));
    }
}
