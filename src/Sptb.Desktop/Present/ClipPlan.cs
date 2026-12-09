using Sptb.Domain;
using Sptb.Storage;

namespace Sptb.Desktop.Present;

/// <summary>Why an event has no clip (T11). The page names the reason; it never guesses a range.</summary>
public enum ClipPlanProblem
{
    /// <summary>The event has a clip.</summary>
    None = 0,

    /// <summary>The event is not in the project (a playlist item that points at nothing).</summary>
    EventMissing,

    /// <summary>The event was deleted. The playlist keeps the item and says so (T11a).</summary>
    EventDeleted,

    /// <summary>The video of the event is not bound to this project, so frame rate and length are UNKNOWN.</summary>
    VideoNotInProject,

    /// <summary>The event starts after the last frame of its video.</summary>
    OutsideVideo,
}

/// <summary>The clip of one event, or the reason there is none.</summary>
/// <param name="Problem"><see cref="ClipPlanProblem.None"/> when <see cref="Range"/> is set.</param>
/// <param name="Range">The frames of the clip; null when there is a problem.</param>
/// <param name="Timing">The video's frame count and exact rational frame rate; null when the video is not bound.</param>
/// <param name="LeadMs">Lead of the event's button in milliseconds.</param>
/// <param name="LagMs">Lag of the event's button in milliseconds.</param>
/// <param name="UsedDefaultLeadLag">True when the button of the event was not found, so the spec's default lead and lag (tagging spec section 6) were used.</param>
public sealed record ClipPlan(ClipPlanProblem Problem, ClipRange? Range, ClipVideoTiming? Timing, int LeadMs, int LagMs, bool UsedDefaultLeadLag)
{
    /// <summary>True when the event has a clip.</summary>
    public bool IsPlayable => Problem == ClipPlanProblem.None && Range is not null;
}

/// <summary>
/// The clip of an event from what is stored: its button's lead/lag (the version the event was tagged with), its video's exact rate and length, and
/// <see cref="ClipPlanner"/> (rounded out to whole frames, cut to the video). The stored <see cref="Event.Span"/> is never changed.
/// </summary>
public static class ClipPlanBuilder
{
    /// <summary>Plans the clip of <paramref name="ev"/>.</summary>
    /// <param name="ev">The newest stored event, or null when it is gone.</param>
    /// <param name="button">The button definition the event was tagged with (template, version, code); null when it cannot be found.</param>
    /// <param name="video">The event's video as bound to the project; null when it is not bound.</param>
    public static ClipPlan Plan(Event? ev, CodeButton? button, Domain.Video? video)
    {
        var lead = button?.LeadMs ?? BuiltInTemplates.DefaultLeadMs;
        var lag = button?.LagMs ?? BuiltInTemplates.DefaultLagMs;
        var usedDefault = button is null;
        if (ev is null)
        {
            return new ClipPlan(ClipPlanProblem.EventMissing, null, null, lead, lag, usedDefault);
        }

        if (ev.IsDeleted)
        {
            return new ClipPlan(ClipPlanProblem.EventDeleted, null, video is null ? null : ClipVideoTiming.From(video), lead, lag, usedDefault);
        }

        if (video is null)
        {
            return new ClipPlan(ClipPlanProblem.VideoNotInProject, null, null, lead, lag, usedDefault);
        }

        var timing = ClipVideoTiming.From(video);
        return ClipPlanner.TryPlan(ev.Span, lead, lag, timing, out var range) && range is not null
            ? new ClipPlan(ClipPlanProblem.None, range, timing, lead, lag, usedDefault)
            : new ClipPlan(ClipPlanProblem.OutsideVideo, null, timing, lead, lag, usedDefault);
    }
}
