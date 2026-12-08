using Sptb.Domain;
using Xunit;

namespace Sptb.Storage.Tests;

/// <summary>Red-first tests for T10 Storage filter query helpers and EditEvent Code updates.</summary>
public sealed class TimelineFilterAndEditTests
{
    [Fact]
    public void EditEvent_updates_code_and_undo_redo_restores_original_code()
    {
        using var temp = new TempFolder();
        using var store = ProjectStore.Create(temp.File("edit-code.sptb"));
        Kit.Seed(store);
        store.EnsureBuiltInTemplates(Kit.Actor);

        var e = Kit.Event(frame: 120) with { TemplateId = BuiltInTemplates.BasicId, TemplateVersion = 1, Code = "SHOT" };
        store.CreateEvent(Kit.Create(e));

        store.EditEvent(new EditEventCommand(Guid.NewGuid(), Guid.NewGuid(), Kit.Actor, e with { Code = "PASS", TemplateId = BuiltInTemplates.StandardId, TemplateVersion = 1 }));
        var edited = store.GetEvent(e.Id)!;
        Assert.Equal("PASS", edited.Code);
        Assert.Equal(BuiltInTemplates.StandardId, edited.TemplateId);

        store.Undo(Guid.NewGuid(), Kit.Actor);
        var undone = store.GetEvent(e.Id)!;
        Assert.Equal("SHOT", undone.Code);
        Assert.Equal(BuiltInTemplates.BasicId, undone.TemplateId);

        store.Redo(Guid.NewGuid(), Kit.Actor);
        Assert.Equal("PASS", store.GetEvent(e.Id)!.Code);
    }

    [Fact]
    public void ListEvents_with_filter_filters_by_code_team_player_outcome_period_and_missing_without_mutating()
    {
        using var temp = new TempFolder();
        using var store = ProjectStore.Create(temp.File("filter.sptb"));
        Kit.Seed(store);
        store.EnsureBuiltInTemplates(Kit.Actor);

        var pHome = new Player { Id = Guid.NewGuid(), TeamId = Kit.Home, DisplayName = "Somchai", ShirtNumber = Known.Of(9), Position = Known.Of("FW") };
        var pAway = new Player { Id = Guid.NewGuid(), TeamId = Kit.Away, DisplayName = "Boon", ShirtNumber = Known.Of(7), Position = Known.Of("MF") };
        store.SavePlayer(pHome, Kit.Actor);
        store.SavePlayer(pAway, Kit.Actor);
        store.SavePeriod(new Period { MatchId = Kit.MatchId, Index = 1, VideoId = Kit.VideoId, Span = new KnownFrameSpan(Known.Of(0L), Known.Of(499L)) }, Kit.Actor);
        store.SavePeriod(new Period { MatchId = Kit.MatchId, Index = 2, VideoId = Kit.VideoId, Span = new KnownFrameSpan(Known.Of(500L), Known.Of(999L)) }, Kit.Actor);

        // e1: SHOT (RequiresLocation=true, has Location=Unknown => Missing!), Home, pHome, goal, Period 1
        var e1 = Kit.Event(frame: 100) with
        {
            TemplateId = BuiltInTemplates.BasicId,
            TemplateVersion = 1,
            Code = "SHOT",
            TeamId = Known.Of(Kit.Home),
            PlayerId = Known.Of(pHome.Id),
            Outcome = Known.Of("goal"),
            Location = Known.Unknown<PitchPoint>(UnknownReason.NotTagged),
        };
        // e2: BALL_WON (RequiresLocation=false, no outcomes => NOT Missing), Away, pAway, Unknown outcome, Period 2
        var e2 = Kit.Event(frame: 600) with
        {
            TemplateId = BuiltInTemplates.BasicId,
            TemplateVersion = 1,
            Code = "BALL_WON",
            TeamId = Known.Of(Kit.Away),
            PlayerId = Known.Of(pAway.Id),
            Outcome = Known.Unknown<string>(UnknownReason.NotApplicable),
            Location = Known.Unknown<PitchPoint>(UnknownReason.NotApplicable),
        };
        // e3: ATTACK (RequiresLocation=false, has outcomes, Outcome=Unknown => Missing!), Unassigned team, Period 2
        var e3 = Kit.Event(frame: 700) with
        {
            TemplateId = BuiltInTemplates.BasicId,
            TemplateVersion = 1,
            Code = "ATTACK",
            Span = new FrameSpan(700, 750),
            TeamId = Known.Unknown<Guid>(UnknownReason.NotTagged),
            PlayerId = Known.Unknown<Guid>(UnknownReason.NotTagged),
            Outcome = Known.Unknown<string>(UnknownReason.NotTagged),
            Location = Known.Unknown<PitchPoint>(UnknownReason.NotApplicable),
        };

        store.CreateEvent(Kit.Create(e1));
        store.CreateEvent(Kit.Create(e2));
        store.CreateEvent(Kit.Create(e3));
        var auditCountBefore = store.ListAudit().Count;

        Assert.Equal([e1.Id], store.ListEvents(Kit.MatchId, new EventQueryFilter { Code = "SHOT" }).Select(x => x.Id));
        Assert.Equal([e2.Id], store.ListEvents(Kit.MatchId, new EventQueryFilter { TeamId = Kit.Away }).Select(x => x.Id));
        Assert.Equal([e3.Id], store.ListEvents(Kit.MatchId, new EventQueryFilter { UnassignedTeamOnly = true }).Select(x => x.Id));
        Assert.Equal([e1.Id], store.ListEvents(Kit.MatchId, new EventQueryFilter { PlayerId = pHome.Id }).Select(x => x.Id));
        Assert.Equal([e1.Id], store.ListEvents(Kit.MatchId, new EventQueryFilter { Outcome = "goal" }).Select(x => x.Id));
        Assert.Equal([e1.Id], store.ListEvents(Kit.MatchId, new EventQueryFilter { PeriodIndex = 1 }).Select(x => x.Id));
        Assert.Equal([e2.Id, e3.Id], store.ListEvents(Kit.MatchId, new EventQueryFilter { PeriodIndex = 2 }).Select(x => x.Id));
        Assert.Equal([e1.Id, e3.Id], store.ListEvents(Kit.MatchId, new EventQueryFilter { MissingOnly = true }).Select(x => x.Id));
        Assert.Equal([e3.Id], store.ListEvents(Kit.MatchId, new EventQueryFilter { PeriodIndex = 2, MissingOnly = true }).Select(x => x.Id));

        // Filter queries never mutate data or audit log
        Assert.Equal(auditCountBefore, store.ListAudit().Count);
        Assert.Equal(3, store.ListEvents(Kit.MatchId).Count);
    }
}
