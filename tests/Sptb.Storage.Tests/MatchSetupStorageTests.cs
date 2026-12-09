using Sptb.Domain;
using Xunit;

namespace Sptb.Storage.Tests;

public sealed class MatchSetupStorageTests
{
    [Fact]
    public void ListMatches_and_GetTeam_round_trip_with_unknowns()
    {
        using var temp = new TempFolder();
        var path = temp.File("p.sptb");
        using (var store = ProjectStore.Create(path))
        {
            Assert.Empty(store.ListMatches());
            Assert.Null(store.GetTeam(Kit.Home));

            Kit.Seed(store);
            var secondMatchId = Guid.NewGuid();
            store.SaveMatch(new Match
            {
                Id = secondMatchId,
                Title = "Alpha Match",
                Date = Known.Unknown<DateOnly>(UnknownReason.NotTagged),
                Competition = Known.Unknown<string>(UnknownReason.NotTagged),
                Venue = Known.Unknown<string>(UnknownReason.NotTagged),
                PitchLength = Known.Unknown<double>(UnknownReason.NotTagged),
                PitchWidth = Known.Unknown<double>(UnknownReason.NotTagged),
                HomeTeamId = Kit.Home,
                AwayTeamId = Kit.Away,
            }, Kit.Actor);
        }

        using var reopened = ProjectStore.Open(path);
        var matches = reopened.ListMatches();
        Assert.Equal(2, matches.Count);
        Assert.Equal("Alpha Match", matches[0].Title);
        Assert.Equal(UnknownReason.NotTagged, matches[0].Date.Reason);
        Assert.Equal(UnknownReason.NotTagged, matches[0].PitchLength.Reason);
        Assert.Equal(UnknownReason.NotTagged, matches[0].PitchWidth.Reason);

        var home = reopened.GetTeam(Kit.Home);
        Assert.NotNull(home);
        Assert.Equal("Home United", home.Name);
        Assert.Equal(UnknownReason.NotTagged, home.KitSecondary.Reason);
        Assert.Equal(new Rgb(0, 200, 0), home.GoalkeeperKit.Value);
    }

    [Fact]
    public void DeletePlayer_removes_unreferenced_player_and_refuses_referenced_or_missing()
    {
        using var temp = new TempFolder();
        var path = temp.File("p.sptb");
        var unusedId = Guid.NewGuid();
        var usedId = Guid.NewGuid();

        using var store = ProjectStore.Create(path);
        Kit.Seed(store);
        store.SavePlayer(new Player
        {
            Id = unusedId,
            TeamId = Kit.Home,
            DisplayName = "Unused",
            ShirtNumber = Known.Of(9),
            Position = Known.Of("FW"),
        }, Kit.Actor);
        store.SavePlayer(new Player
        {
            Id = usedId,
            TeamId = Kit.Home,
            DisplayName = "Used",
            ShirtNumber = Known.Of(10),
            Position = Known.Of("MF"),
        }, Kit.Actor);

        var e = Kit.Event() with { PlayerId = Known.Of(usedId) };
        store.CreateEvent(Kit.Create(e));

        store.DeletePlayer(unusedId, Kit.Actor);
        Assert.Single(store.ListPlayers(Kit.Home));
        Assert.Contains(store.ListAudit(), a => a.Command == "DeletePlayer" && a.EntityId == unusedId.ToString("D"));

        Assert.Equal(StorageErrorCodes.NotFound, Assert.Throws<StorageException>(() => store.DeletePlayer(unusedId, Kit.Actor)).Code);
        Assert.Equal(StorageErrorCodes.Constraint, Assert.Throws<StorageException>(() => store.DeletePlayer(usedId, Kit.Actor)).Code);
        Assert.Single(store.ListPlayers(Kit.Home));
    }

    [Fact]
    public void DeletePeriod_removes_period_and_its_attacking_directions()
    {
        using var temp = new TempFolder();
        var path = temp.File("p.sptb");
        using var store = ProjectStore.Create(path);
        Kit.Seed(store);

        store.SavePeriod(new Period
        {
            MatchId = Kit.MatchId,
            Index = 1,
            VideoId = Kit.VideoId,
            Span = new KnownFrameSpan(Known.Of(0L), Known.Of(500L)),
        }, Kit.Actor);
        store.SaveAttackingDirection(new AttackingDirection
        {
            MatchId = Kit.MatchId,
            PeriodIndex = 1,
            TeamId = Kit.Home,
            Direction = Known.Of(PlayDirection.TowardG2),
        }, Kit.Actor);
        store.SaveAttackingDirection(new AttackingDirection
        {
            MatchId = Kit.MatchId,
            PeriodIndex = 1,
            TeamId = Kit.Away,
            Direction = Known.Of(PlayDirection.TowardG1),
        }, Kit.Actor);

        store.DeletePeriod(Kit.MatchId, 1, Kit.Actor);
        Assert.Empty(store.ListPeriods(Kit.MatchId));
        Assert.Empty(store.ListAttackingDirections(Kit.MatchId));
        Assert.Equal(StorageErrorCodes.NotFound, Assert.Throws<StorageException>(() => store.DeletePeriod(Kit.MatchId, 1, Kit.Actor)).Code);
    }

    [Fact]
    public void SaveMatchSetup_commits_atomically_and_rolls_back_on_error()
    {
        using var temp = new TempFolder();
        var path = temp.File("p.sptb");
        var homeId = Guid.NewGuid();
        var awayId = Guid.NewGuid();
        var matchId = Guid.NewGuid();

        using (var store = ProjectStore.Create(path))
        {
            store.BindVideo(Kit.Verified(), @"C:\video\match.mp4", Kit.Actor);

            var home = new Team
            {
                Id = homeId,
                Name = "Home FC",
                ShortName = "HFC",
                KitPrimary = Known.Of(new Rgb(220, 40, 40)),
                KitSecondary = Known.Of(new Rgb(255, 255, 255)),
                GoalkeeperKit = Known.Unknown<Rgb>(UnknownReason.NotTagged),
                IsSavedForReuse = true,
            };
            var away = new Team
            {
                Id = awayId,
                Name = "Away FC",
                ShortName = "AFC",
                KitPrimary = Known.Of(new Rgb(30, 90, 220)),
                KitSecondary = Known.Unknown<Rgb>(UnknownReason.NotTagged),
                GoalkeeperKit = Known.Of(new Rgb(240, 220, 20)),
                IsSavedForReuse = false,
            };
            var match = new Match
            {
                Id = matchId,
                Title = "Derby",
                Date = Known.Unknown<DateOnly>(UnknownReason.NotTagged),
                Competition = Known.Of("University Cup"),
                Venue = Known.Unknown<string>(UnknownReason.NotTagged),
                PitchLength = Known.Unknown<double>(UnknownReason.NotTagged),
                PitchWidth = Known.Unknown<double>(UnknownReason.NotTagged),
                HomeTeamId = homeId,
                AwayTeamId = awayId,
            };
            var players = Enumerable.Range(1, 11)
                .Select(i => new Player
                {
                    Id = Guid.NewGuid(),
                    TeamId = homeId,
                    DisplayName = $"Home {i}",
                    ShirtNumber = Known.Of(i),
                    Position = i == 1 ? Known.Of("GK") : Known.Unknown<string>(UnknownReason.NotTagged),
                })
                .Concat(Enumerable.Range(1, 11).Select(i => new Player
                {
                    Id = Guid.NewGuid(),
                    TeamId = awayId,
                    DisplayName = $"Away {i}",
                    ShirtNumber = Known.Unknown<int>(UnknownReason.NotTagged),
                    Position = Known.Unknown<string>(UnknownReason.NotTagged),
                }))
                .ToList();
            var periods = new[]
            {
                new Period { MatchId = matchId, Index = 1, VideoId = Kit.VideoId, Span = new KnownFrameSpan(Known.Of(0L), Known.Of(499L)) },
                new Period { MatchId = matchId, Index = 2, VideoId = Kit.VideoId, Span = new KnownFrameSpan(Known.Of(500L), Known.Of(999L)) },
            };
            var dirs = new[]
            {
                new AttackingDirection { MatchId = matchId, PeriodIndex = 1, TeamId = homeId, Direction = Known.Of(PlayDirection.TowardG2) },
                new AttackingDirection { MatchId = matchId, PeriodIndex = 1, TeamId = awayId, Direction = Known.Of(PlayDirection.TowardG1) },
                new AttackingDirection { MatchId = matchId, PeriodIndex = 2, TeamId = homeId, Direction = Known.Of(PlayDirection.TowardG1) },
                new AttackingDirection { MatchId = matchId, PeriodIndex = 2, TeamId = awayId, Direction = Known.Of(PlayDirection.TowardG2) },
            };

            store.SaveMatchSetup(new MatchSetupSaveRequest(match, home, away, players, periods, dirs), Kit.Actor);

            // An invalid second save (same team for home and away) must fail and leave the first save intact.
            var badMatch = match with { Id = Guid.NewGuid(), Title = "Bad", AwayTeamId = homeId };
            Assert.Equal(StorageErrorCodes.InvalidValue, Assert.Throws<StorageException>(() =>
                store.SaveMatchSetup(new MatchSetupSaveRequest(badMatch, home, away, players, [], []), Kit.Actor)).Code);
        }

        using var reopened = ProjectStore.Open(path);
        var loaded = Assert.Single(reopened.ListMatches());
        Assert.Equal("Derby", loaded.Title);
        Assert.Equal(UnknownReason.NotTagged, loaded.Date.Reason);
        Assert.Equal(UnknownReason.NotTagged, loaded.PitchLength.Reason);
        Assert.Equal(11, reopened.ListPlayers(homeId).Count);
        Assert.Equal(11, reopened.ListPlayers(awayId).Count);
        Assert.Equal(2, reopened.ListPeriods(matchId).Count);
        Assert.Equal(4, reopened.ListAttackingDirections(matchId).Count);
    }
}
