using System.Globalization;
using System.Text;
using Microsoft.Data.Sqlite;
using Sptb.Analytics.EventFill;
using Sptb.Domain;

namespace Sptb.Storage.Tests;

/// <summary>
/// A project with a synthetic CV run that went through the same steps as the app: import, pitch positions of tracks and ball, the pitch claim and a person confirming track 1 as player H1.
/// The ball is at (10, 20) in frames 0..199; track 1 is 0.5 m away, track 2 is 40 m away. <see cref="ToItems"/> is the mapping from a plan to a command that T19b will need.
/// </summary>
internal sealed class EventLocationRig : IDisposable
{
    public const string Actor = Kit.Actor;
    public static readonly Guid Template = Guid.Parse("00000000-0000-0000-0000-000000000e01");
    public static readonly Guid H1 = Guid.Parse("00000000-0000-0000-0000-0000000000c1");
    public static readonly Guid H2 = Guid.Parse("00000000-0000-0000-0000-0000000000c2");
    public static readonly Guid A1 = Guid.Parse("00000000-0000-0000-0000-0000000000d1");
    public static readonly double BallConfidence = 0.7f;
    public static readonly PitchPoint BallSpot = new(10, 20);
    public const string Fingerprint = "cccccccccccccccccccccccccccccccccccccccccccccccccccccccccccccccc";

    private readonly TempFolder _temp = new();

    public string Path => _temp.File("events.sptb");

    public ProjectStore Store { get; private set; } = null!;

    public Guid Track1 { get; private set; }

    public Guid Track2 { get; private set; }

    public static async Task<EventLocationRig> CreateAsync(bool claimPitch = true)
    {
        var rig = new EventLocationRig();
        rig.Store = ProjectStore.Create(rig.Path);
        var store = rig.Store;
        Kit.Seed(store);
        store.SaveTemplate(new CodeTemplate { Id = Template, Name = "Events", Level = TemplateLevel.Custom, Version = 1 }, [Button("PASS", false), Button("SHOT", true)], Actor);
        store.SaveTemplate(new CodeTemplate { Id = Template, Name = "Events", Level = TemplateLevel.Custom, Version = 2 }, [Button("PASS", true)], Actor);
        foreach (var (id, team) in new[] { (H1, Kit.Home), (H2, Kit.Home), (A1, Kit.Away) })
        {
            store.SavePlayer(new Player { Id = id, TeamId = team, DisplayName = "p", ShirtNumber = Known.Unknown<int>(UnknownReason.NotTagged), Position = Known.Unknown<string>(UnknownReason.NotTagged) }, Actor);
        }

        var run = new CvRunBuilder
        {
            Tracks = [.. CvRunBuilder.Walk(1, 0, 199, 100, 200), .. CvRunBuilder.Walk(2, 0, 199, 900, 400)],
            Teams = [new TeamRow(1, "player", "a"), new TeamRow(2, "player", "b")],
            Ball = [.. Enumerable.Range(0, 200).Select(f => new BallRow(f, "visible", 500 + f, 300))],
            RowsPerPart = 500,
        };
        await store.ImportCvRunAsync(Kit.Verified(), await run.WriteAsync(rig._temp.File("run")), new CvTeamMapping(Known.Of(Kit.Home), Known.Of(Kit.Away)), Actor);
        var tracks = store.ListTracks(Kit.VideoId);
        rig.Track1 = tracks.Single(t => t.CvTrackId == 1).Id;
        rig.Track2 = tracks.Single(t => t.CvTrackId == 2).Id;

        var revision = store.GetTrackDataRevision(Kit.VideoId);
        var points = store.ListTrackPointsInRange(Kit.VideoId, 0, 199);
        store.UpdatePitchPositions(Kit.VideoId, [.. points.Select(p => new PitchUpdate(p.TrackId, p.Frame, p.Foot, Known.Of(new PitchPoint(p.TrackId == rig.Track1 ? 10.5 : 50, 20)), Known.Of(true)))]);
        store.UpdateBallPitchPositions(Kit.VideoId, [.. store.ListBallPoints(Kit.VideoId).Select(b => new BallPitchUpdate(b.Frame, b.Image.Value, Known.Of(BallSpot)))]);
        if (claimPitch && !store.CompletePitchProjection(Kit.VideoId, Fingerprint, points.Count, revision, Actor)) throw new InvalidOperationException("claim refused");
        store.SetTrackIdentity(rig.Track1, Known.Of(TrackRole.Player), Known.Of(Kit.Home), Known.Of(H1), Actor);
        return rig;
    }

    public static CodeButton Button(string code, bool requiresLocation) => new()
    {
        TemplateId = Template,
        Code = code,
        LabelTh = code,
        LabelEn = code,
        Kind = ButtonKind.Instant,
        LeadMs = 0,
        LagMs = 0,
        RequiresLocation = requiresLocation,
        AllowsEndLocation = false,
        Outcomes = [],
        Descriptors = [],
        SpadlType = Known.Unknown<string>(UnknownReason.NotTagged),
        Hotkey = null,
        PadBinding = null,
    };

    /// <summary>Creates an event (frame 100 has the ball; frame 600 has no CV data) and returns it as stored.</summary>
    public Event Add(long frame = 100, string code = "PASS", int version = 1, Func<Event, Event>? change = null)
    {
        var e = Kit.Event(frame: frame) with { TemplateId = Template, TemplateVersion = version, Code = code };
        e = change?.Invoke(e) ?? e;
        Store.CreateEvent(Kit.Create(e));
        return Store.GetEvent(e.Id)!;
    }

    public Event Get(Event e) => Store.GetEvent(e.Id)!;

    public void Reopen()
    {
        Store.Dispose();
        Store = ProjectStore.Open(Path);
    }

    public EventFillPlan Plan(IEnumerable<Event> events, bool recompute = false, IEnumerable<Guid>? requested = null, EventFillOptions? options = null)
    {
        var list = events.Select(Get).ToList();
        var buttons = new Dictionary<EventButtonKey, CodeButton>();
        foreach (var e in list)
        {
            if (Store.GetButton(e.TemplateId, e.TemplateVersion, e.Code) is { } b) buttons[new(e.TemplateId, e.TemplateVersion, e.Code)] = b;
        }

        var tracks = Store.ListTracks(Kit.VideoId);
        return EventLocationPlanner.Plan(new EventFillInput
        {
            Video = Store.GetVideo(Kit.VideoId)!,
            Events = list,
            Buttons = buttons,
            Ball = Store.ListBallPoints(Kit.VideoId),
            Tracks = tracks,
            TrackPoints = Store.ListTrackPointsInRange(Kit.VideoId, 0, Kit.FrameCount - 1),
            Players = [.. Store.ListPlayers(Kit.Home), .. Store.ListPlayers(Kit.Away)],
            Recompute = recompute,
            PersonRequested = (requested ?? []).ToHashSet(),
            Options = options ?? new(),
        });
    }

    public static IReadOnlyList<EventLocationItem> ToItems(EventFillPlan plan, IEnumerable<Guid>? requested = null)
    {
        var asked = (requested ?? []).ToHashSet();
        return
        [
            .. plan.Events.Where(r => r.Outcome != EventFillOutcome.Skipped).Select(r => new EventLocationItem
            {
                EventAsRead = r.Event,
                RequestedByPerson = asked.Contains(r.Event.Id),
                Fill = r.Outcome == EventFillOutcome.Filled
                    ? new EventLocationFill(r.Method == EventFillMethod.Ball ? EventLocationMethod.Ball : EventLocationMethod.Player, r.Location!.Value, r.Track!, r.TrackPosition!.Value, r.Frame!.Value, r.Confidence!.Value)
                    : null,
                UnknownReason = r.Outcome == EventFillOutcome.Unknown ? r.Reason : null,
                LocationTrackAsRead = r.PreviousTrack,
            }),
        ];
    }

    public ApplyEventLocationsCommand Command(IReadOnlyList<EventLocationItem> items, bool recompute = false, Guid? commandId = null) =>
        new(commandId ?? Guid.NewGuid(), Guid.NewGuid(), Actor, Kit.VideoId, Store.GetTrackDataRevision(Kit.VideoId),
            Store.GetPitchProjection(Kit.VideoId)?.Fingerprint ?? Fingerprint, recompute, items);

    public ApplyEventLocationsCommand Command(params Event[] events) => Command(ToItems(Plan(events)));

    /// <summary>Every column of every event.</summary>
    public string Dump() => Query("select * from events order by id");

    /// <summary>Every column of every event except the five location fields (nine columns of value and reason).</summary>
    public string DumpWithoutLocation() => Query(
        "select id, command_id, match_id, video_id, template_id, template_version, code, span_start, span_end, team_id, team_id_unk, player_id, player_id_unk, end_loc_x, end_loc_y, end_loc_unk, "
        + "outcome, outcome_unk, descriptors_json, time_quality, time_quality_unk, source, confidence, confidence_unk, created_by, created_at, is_deleted from events order by id");

    public int AuditCount => Store.ListAudit().Count;

    public string Query(string sql)
    {
        using var raw = new SqliteConnection($"Data Source={Path};Mode=ReadOnly;Pooling=False");
        raw.Open();
        using var command = raw.CreateCommand();
#pragma warning disable CA2100 // test code: constant SQL
        command.CommandText = sql;
#pragma warning restore CA2100
        using var reader = command.ExecuteReader();
        var text = new StringBuilder();
        while (reader.Read())
        {
            for (var i = 0; i < reader.FieldCount; i++) text.Append(reader.IsDBNull(i) ? "~" : Convert.ToString(reader.GetValue(i), CultureInfo.InvariantCulture)).Append('|');
            text.Append('\n');
        }

        return text.ToString();
    }

    public void Execute(string sql)
    {
        using var raw = new SqliteConnection($"Data Source={Path};Pooling=False");
        raw.Open();
        using var command = raw.CreateCommand();
#pragma warning disable CA2100 // test code
        command.CommandText = sql;
#pragma warning restore CA2100
        command.ExecuteNonQuery();
    }

    public void Dispose()
    {
        Store.Dispose();
        _temp.Dispose();
    }
}
