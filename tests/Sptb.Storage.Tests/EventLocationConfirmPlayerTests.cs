using Sptb.Domain;
using Xunit;
using Rig = Sptb.Storage.Tests.EventLocationRig;

namespace Sptb.Storage.Tests;

/// <summary>T19a: a person confirms the player of one event (F-11).</summary>
public sealed class EventLocationConfirmPlayerTests
{
    private static ConfirmEventPlayerCommand Confirm(Event e, Guid player, Guid? team = null) => new(Guid.NewGuid(), Guid.NewGuid(), Rig.Actor, e.Id, player, team);

    private static void Refused(Rig rig, ConfirmEventPlayerCommand command, string code)
    {
        var (dump, audit) = (rig.Dump(), rig.AuditCount);
        Assert.Equal(code, Assert.Throws<StorageException>(() => rig.Store.ConfirmEventPlayer(command)).Code);
        Assert.Equal((dump, audit), (rig.Dump(), rig.AuditCount));
    }

    [Fact]
    public async Task Confirming_sets_only_the_player_and_can_be_undone_and_redone()
    {
        using var rig = await Rig.CreateAsync();
        var e = rig.Add();
        rig.Store.ApplyEventLocations(rig.Command(e));
        var before = rig.Get(e);
        var dump = rig.Dump();
        var command = Confirm(before, Rig.H1);

        Assert.Equal(CommandOutcome.Applied, rig.Store.ConfirmEventPlayer(command));
        Assert.Equal(CommandOutcome.Duplicate, rig.Store.ConfirmEventPlayer(command));

        var after = rig.Get(e);
        Assert.Equal(Known.Of(Rig.H1), after.PlayerId);
        Assert.Equal(
            (before.TeamId, before.Location, before.LocationSource, before.LocationTrackId, before.LocationFrame, before.LocationConfidence),
            (after.TeamId, after.Location, after.LocationSource, after.LocationTrackId, after.LocationFrame, after.LocationConfidence));
        Assert.Equal("ConfirmEventPlayer", rig.Store.ListAudit()[^1].Command);
        var confirmed = rig.Dump();
        rig.Store.Undo(Guid.NewGuid(), Rig.Actor);
        Assert.Equal(dump, rig.Dump());
        rig.Store.Redo(Guid.NewGuid(), Rig.Actor);
        Assert.Equal(confirmed, rig.Dump());
    }

    [Fact]
    public async Task It_refuses_a_wrong_player_event_or_team()
    {
        using var rig = await Rig.CreateAsync();
        var e = rig.Add();
        var deleted = rig.Add(frame: 120);
        rig.Store.DeleteEvent(new DeleteEventCommand(Guid.NewGuid(), Guid.NewGuid(), Rig.Actor, deleted.Id));
        var tagged = rig.Add(change: x => x with { PlayerId = Known.Of(Rig.H2) });
        var noTeam = rig.Add(change: x => x with { TeamId = Known.Unknown<Guid>(UnknownReason.NotTagged) });
        var stranger = Guid.NewGuid();
        var otherTeam = Guid.NewGuid();
        rig.Store.SaveTeam(Kit.Team(otherTeam, "Third Town"), Rig.Actor);
        rig.Store.SavePlayer(new Player { Id = stranger, TeamId = otherTeam, DisplayName = "s", ShirtNumber = Known.Of(9), Position = Known.Of("FW") }, Rig.Actor);

        Refused(rig, Confirm(e with { Id = Guid.NewGuid() }, Rig.H1), StorageErrorCodes.NotFound);
        Refused(rig, Confirm(deleted, Rig.H1), StorageErrorCodes.EventDeleted);
        Refused(rig, Confirm(tagged, Rig.H1), StorageErrorCodes.InvalidValue);
        Refused(rig, Confirm(e, Guid.NewGuid()), StorageErrorCodes.NotFound);
        Refused(rig, Confirm(e, Rig.A1), StorageErrorCodes.TrackPlayerTeamMismatch);
        Refused(rig, Confirm(e, Rig.H1, Kit.Away), StorageErrorCodes.TrackPlayerTeamMismatch);
        Refused(rig, Confirm(noTeam, Rig.H1), StorageErrorCodes.TrackPlayerNeedsTeam);
        Refused(rig, Confirm(noTeam, Rig.H1, Kit.Away), StorageErrorCodes.TrackPlayerTeamMismatch);
        Refused(rig, Confirm(noTeam, stranger, otherTeam), StorageErrorCodes.TrackPlayerTeamMismatch);
    }

    [Fact]
    public async Task An_event_without_a_team_takes_the_team_the_person_confirmed()
    {
        using var rig = await Rig.CreateAsync();
        var e = rig.Add(change: x => x with { TeamId = Known.Unknown<Guid>(UnknownReason.NotTagged) });
        var dump = rig.Dump();

        rig.Store.ConfirmEventPlayer(Confirm(e, Rig.A1, Kit.Away));

        var after = rig.Get(e);
        Assert.Equal((Known.Of(Rig.A1), Known.Of(Kit.Away)), (after.PlayerId, after.TeamId));
        rig.Store.Undo(Guid.NewGuid(), Rig.Actor);
        Assert.Equal(dump, rig.Dump());
    }
}
