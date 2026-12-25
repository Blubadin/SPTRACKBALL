using Sptb.Analytics.EventFill;
using Sptb.Analytics.Projection;
using Sptb.Desktop.MatchSetup;
using Sptb.Domain;
using Sptb.Storage;

namespace Sptb.Desktop.EventFill;

/// <summary>Why nothing can be planned at all (T19b item 10).</summary>
public enum EventFillBlock
{
    /// <summary>No project is open.</summary>
    NoProject = 1,

    /// <summary>No video is open, or the open video is not part of the project.</summary>
    NoVideo = 2,

    /// <summary>The open video has no tagged event.</summary>
    NoEvents = 3,

    /// <summary>No usable calibration for the confirmed pitch size.</summary>
    NoCalibration = 4,

    /// <summary>The pitch positions are not (or not yet) computed for the current calibration.</summary>
    PitchPending = 5,

    /// <summary>The video has no player tracks.</summary>
    NoTracks = 6,

    /// <summary>The video has no ball data.</summary>
    NoBall = 7,
}

/// <summary>A plan with the data needed to show it and to save it. <see cref="Revision"/> and <see cref="Fingerprint"/> were read before the data.</summary>
public sealed record EventFillPreview(
    VideoId VideoId,
    long Revision,
    string Fingerprint,
    EventFillPlan Plan,
    IReadOnlySet<Guid> Requested,
    bool Recompute,
    IReadOnlyDictionary<EventButtonKey, CodeButton> Buttons,
    IReadOnlyList<Player> Players,
    IReadOnlyList<Team> Teams);

/// <summary>Either a preview or the reason there is none.</summary>
public sealed record EventFillLoad(EventFillBlock? Block, EventFillPreview? Preview);

/// <summary>What one write of a preview did. <see cref="Stale"/>: the store found the data changed and wrote nothing.</summary>
public sealed record EventFillSave(bool Stale, int Filled = 0, int Unknown = 0, int Skipped = 0);

/// <summary>Loads the data of a video, plans it, and turns the plan into the write command (T19b item 12). No window needed; call it off the UI thread.</summary>
public static class EventFillService
{
    private const int EventsPerBatch = 25;

    /// <summary>Loads and plans the events of <paramref name="videoId"/>, or only the event <paramref name="only"/>. Writes nothing.</summary>
    public static EventFillLoad Load(ProjectStore? store, VideoId? videoId, IReadOnlySet<Guid> requested, bool recompute, Guid? only = null, CancellationToken cancel = default)
    {
        ArgumentNullException.ThrowIfNull(requested);
        if (store is null) return Blocked(EventFillBlock.NoProject);
        if (videoId is not { } id || store.GetVideo(id) is not { } video) return Blocked(EventFillBlock.NoVideo);

        // Revision first: a change made while the data is read makes the store refuse the save.
        var revision = store.GetTrackDataRevision(id);
        var match = ActiveMatchResolver.Resolve(store.ListMatches());
        var events = match is null ? [] : store.ListEvents(match.Id).Where(e => e.VideoId == id && !e.IsDeleted && (only is null || e.Id == only)).ToList();
        if (match is null || events.Count == 0) return Blocked(EventFillBlock.NoEvents);

        var projector = TrackPitchProjector.Create(store.ListCalibrations(id), match.PitchLength, match.PitchWidth, video.Width, video.Height);
        if (projector.UsableCalibrationCount == 0) return Blocked(EventFillBlock.NoCalibration);
        if (store.GetPitchProjection(id)?.Fingerprint != projector.Fingerprint) return Blocked(EventFillBlock.PitchPending);

        var tracks = store.ListTracks(id);
        if (tracks.Count == 0) return Blocked(EventFillBlock.NoTracks);

        var buttons = new Dictionary<EventButtonKey, CodeButton>();
        foreach (var e in events)
        {
            var key = new EventButtonKey(e.TemplateId, e.TemplateVersion, e.Code);
            if (!buttons.ContainsKey(key) && store.GetButton(e.TemplateId, e.TemplateVersion, e.Code) is { } button) buttons[key] = button;
        }

        var teams = store.ListTeams().Where(t => t.Id == match.HomeTeamId || t.Id == match.AwayTeamId).ToList();
        var players = teams.SelectMany(t => store.ListPlayers(t.Id)).ToList();
        var options = new EventFillOptions();
        var trackIds = tracks.Select(t => t.Id).ToList();
        var plans = new List<EventFillPlan>();
        var searched = false;
        var anyBall = false;

        // A few events at a time: the planner keeps every point it is given, and hundreds of thousands of them at once stall the window in garbage collections.
        foreach (var batch in events.OrderBy(e => e.Span.Start).ThenBy(e => e.Id).Chunk(EventsPerBatch))
        {
            cancel.ThrowIfCancellationRequested();
            var windows = Windows(video, options, batch.Where(e => EventLocationPlanner.Searches(video, buttons, recompute, requested, e)));
            var (ball, points) = store.ReadEventWindows(id, trackIds, windows, cancel);
            searched |= batch.Any(e => EventLocationPlanner.SearchedFrames(video, options, e.Span.Start) is not null);
            anyBall |= ball.Count > 0;
            plans.Add(EventLocationPlanner.Plan(new EventFillInput
            {
                Video = video,
                Events = batch,
                Buttons = buttons,
                Ball = ball,
                Tracks = tracks,
                TrackPoints = points,
                Players = players,
                Options = options,
                PersonRequested = requested,
                Recompute = recompute,
            }));
        }

        if (searched && !anyBall && store.ListBallPoints(id).Count == 0) return Blocked(EventFillBlock.NoBall);
        var plan = EventLocationPlanner.Combine(plans);
        cancel.ThrowIfCancellationRequested();
        return new EventFillLoad(null, new EventFillPreview(id, revision, projector.Fingerprint, plan, requested, recompute, buttons, players, teams));

        static EventFillLoad Blocked(EventFillBlock why) => new(why, null);
    }

    /// <summary>True when saving <paramref name="result"/> would change the stored event.</summary>
    public static bool Changes(EventFillResult result)
    {
        ArgumentNullException.ThrowIfNull(result);
        var e = result.Event;
        return (result.Outcome == EventFillOutcome.Filled
                && (e.Location != Known.Of(result.Location!.Value) || e.LocationSource != Known.Of(Source.Inferred) || e.LocationTrackId != Known.Of(result.Track!.Id)
                    || e.LocationFrame != Known.Of(result.Frame!.Value) || e.LocationConfidence != Known.Of(result.Confidence!.Value)))
               || (result.Outcome == EventFillOutcome.Unknown && (result.Event.LocationSource.IsKnown || result.Event.Location.IsKnown || result.Event.Location.Reason != result.Reason));
    }

    /// <summary>The write command's items: every filled and unknown result of the plan.</summary>
    public static IReadOnlyList<EventLocationItem> ToItems(EventFillPreview preview)
    {
        ArgumentNullException.ThrowIfNull(preview);
        return
        [
            .. preview.Plan.Events.Where(r => r.Outcome != EventFillOutcome.Skipped).Select(r => new EventLocationItem
            {
                EventAsRead = r.Event,
                RequestedByPerson = preview.Requested.Contains(r.Event.Id),
                Fill = r.Outcome == EventFillOutcome.Filled
                    ? new EventLocationFill(r.Method == EventFillMethod.Ball ? EventLocationMethod.Ball : EventLocationMethod.Player,
                        r.Location!.Value, r.Track!, r.TrackPosition!.Value, r.Frame!.Value, r.Confidence!.Value)
                    : null,
                UnknownReason = r.Outcome == EventFillOutcome.Unknown ? r.Reason : null,
                LocationTrackAsRead = r.PreviousTrack,
            }),
        ];
    }

    /// <summary>True when the two previews show the same events with the same results (what the person was asked to save).</summary>
    public static bool SameAsShown(EventFillPreview shown, EventFillPreview now)
    {
        ArgumentNullException.ThrowIfNull(shown);
        ArgumentNullException.ThrowIfNull(now);
        return shown.Plan.Events.Select(Signature).SequenceEqual(now.Plan.Events.Select(Signature));

        static string Signature(EventFillResult r) => string.Join('|',
            r.Event.Id, r.Event.Code, r.Event.Span.Start, r.Event.Span.End, r.Event.TeamId, r.Event.PlayerId, r.Event.Outcome, r.Event.Location, r.Event.LocationSource,
            r.Outcome, r.Method, r.Location, r.Track?.Id, r.Frame, r.Confidence, r.Reason, r.Diagnostic, r.Skip);
    }

    /// <summary><paramref name="shown"/> with the result of one event planned again (<paramref name="one"/>, loaded with <c>only</c>), at the same place.</summary>
    public static EventFillPreview Merge(EventFillPreview shown, EventFillPreview one)
    {
        ArgumentNullException.ThrowIfNull(shown);
        ArgumentNullException.ThrowIfNull(one);
        var result = one.Plan.Events.Single();
        var events = shown.Plan.Events.Select(r => r.Event.Id == result.Event.Id ? result : r).ToList();
        var buttons = new Dictionary<EventButtonKey, CodeButton>(shown.Buttons);
        foreach (var (key, button) in one.Buttons) buttons[key] = button;
        return shown with
        {
            Plan = EventLocationPlanner.Combine([new EventFillPlan(events, shown.Plan.Summary)]),
            Requested = one.Requested,
            Buttons = buttons,
            Players = one.Players,
            Teams = one.Teams,
        };
    }

    /// <summary>Writes the preview as one undo step. Only this needs the page's write queue: the store checks the revision, the claim and every item again.</summary>
    public static EventFillSave Apply(ProjectStore store, EventFillPreview preview, Guid commandId, string actor)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(preview);

        // The store checks the calibration the pitch positions were computed with, not one saved since: compare with the current one here.
        var match = ActiveMatchResolver.Resolve(store.ListMatches());
        if (match is null || store.GetVideo(preview.VideoId) is not { } video
            || TrackPitchProjector.Create(store.ListCalibrations(preview.VideoId), match.PitchLength, match.PitchWidth, video.Width, video.Height).Fingerprint != preview.Fingerprint)
        {
            return new EventFillSave(Stale: true);
        }

        var items = ToItems(preview);
        var result = store.ApplyEventLocations(new ApplyEventLocationsCommand(
            commandId, Guid.NewGuid(), actor, preview.VideoId, preview.Revision, preview.Fingerprint, preview.Recompute, items));
        if (result.Outcome == EventLocationApplyOutcome.Stale) return new EventFillSave(Stale: true);

        var filled = items.Where(i => i.Fill is not null).Select(i => i.EventAsRead.Id).ToHashSet();
        var written = result.Items.Where(i => i.Status == EventLocationItemStatus.Written).ToList();
        return new EventFillSave(false, written.Count(i => filled.Contains(i.EventId)), written.Count(i => !filled.Contains(i.EventId)),
            result.Items.Count(i => i.Status == EventLocationItemStatus.Skipped));
    }

    /// <summary>The frame ranges the planner searches, overlapping ones joined so that no row is read twice.</summary>
    private static List<(long Start, long End)> Windows(Domain.Video video, EventFillOptions options, IEnumerable<Event> events)
    {
        var joined = new List<(long Start, long End)>();
        foreach (var (start, end) in events.Select(e => EventLocationPlanner.SearchedFrames(video, options, e.Span.Start)).OfType<(long Start, long End)>().OrderBy(w => w.Start))
        {
            if (joined.Count > 0 && start <= joined[^1].End + 1) joined[^1] = (joined[^1].Start, Math.Max(joined[^1].End, end));
            else joined.Add((start, end));
        }

        return joined;
    }
}
