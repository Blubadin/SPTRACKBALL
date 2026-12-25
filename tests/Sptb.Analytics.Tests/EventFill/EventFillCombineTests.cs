using Sptb.Analytics.EventFill;
using Xunit;
using static Sptb.Analytics.Tests.EventFill.Scene;

namespace Sptb.Analytics.Tests.EventFill;

/// <summary>T19b: planning events in groups gives the same plan as planning them at once.</summary>
public sealed class EventFillCombineTests
{
    [Fact]
    public void Joined_groups_equal_one_plan()
    {
        var s = new Scene();
        s.Ball(60, 320);
        s.Near(s.Confirmed(1, H1), 60, 320);
        s.Add(NewEvent(100));
        s.Add(NewEvent(200) with { PlayerId = K(H2) });
        s.Add(NewEvent(300));
        var input = s.Input();

        var whole = EventLocationPlanner.Plan(input);
        var joined = EventLocationPlanner.Combine(input.Events.Select(e => EventLocationPlanner.Plan(input with { Events = [e] })));

        Assert.Equal(
            whole.Events.Select(r => (r.Event.Id, r.Outcome, r.Frame, r.Diagnostic)),
            joined.Events.Select(r => (r.Event.Id, r.Outcome, r.Frame, r.Diagnostic)));
        Assert.Equal(whole.Summary.Filled, joined.Summary.Filled);
        Assert.Equal(whole.Summary.UnknownByDiagnostic, joined.Summary.UnknownByDiagnostic);
    }
}
