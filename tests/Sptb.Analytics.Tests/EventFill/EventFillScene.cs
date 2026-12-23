using System.Globalization;
using System.Text;
using Sptb.Analytics.EventFill;
using Sptb.Domain;
using Xunit;

namespace Sptb.Analytics.Tests.EventFill;

/// <summary>A small hand-made scene: one video, two teams, confirmed and unconfirmed tracks, ball and track points in metres.</summary>
internal sealed class Scene
{
    public static readonly VideoId V1 = VideoId.Parse(new string('a', 64));
    public static readonly VideoId V2 = VideoId.Parse(new string('b', 64));
    public static readonly Guid TemplateId = G(900);
    public static readonly Guid MatchId = G(1);
    public static readonly Guid Home = G(10);
    public static readonly Guid Away = G(11);
    public static readonly Guid H1 = G(21);
    public static readonly Guid H2 = G(22);
    public static readonly Guid H3 = G(23);
    public static readonly Guid H4 = G(24);
    public static readonly Guid A1 = G(31);

    public Video Video { get; set; } = VideoOf(25, 1);

    public List<Event> Events { get; } = [];

    public Dictionary<EventButtonKey, CodeButton> Buttons { get; } = new() { [new(TemplateId, 1, "PASS")] = Button(false) };

    public List<BallPoint> Balls { get; } = [];

    public List<Track> Tracks { get; } = [];

    public List<TrackPoint> Points { get; } = [];

    public List<Player> Players { get; } = [PlayerOf(H1, Home), PlayerOf(H2, Home), PlayerOf(H3, Home), PlayerOf(H4, Home), PlayerOf(A1, Away)];

    public EventFillOptions Options { get; set; } = new();

    public HashSet<Guid> Requested { get; } = [];

    public bool Recompute { get; set; }

    public static Guid G(int n) => new(n, 0, 0, new byte[8]);

    public static Known<T> K<T>(T v) => Known.Of(v);

    public static Known<T> U<T>(UnknownReason r = UnknownReason.NotTagged) => Known.Unknown<T>(r);

    public static Video VideoOf(int num, int den, long frames = 1000, bool cfr = true) => new()
    {
        Id = V1,
        OriginalPath = "x.mp4",
        Width = 1920,
        Height = 1080,
        FrameCount = frames,
        FrameRateNum = num,
        FrameRateDen = den,
        IsConstantFrameRate = cfr,
        DurationTicks = 1,
        TimeBaseNum = 1,
        TimeBaseDen = 12800,
        PtsSha256 = new string('1', 64),
    };

    public static CodeButton Button(bool requiresLocation, string code = "PASS", ButtonKind kind = ButtonKind.Instant) => new()
    {
        TemplateId = TemplateId,
        Code = code,
        LabelTh = "th",
        LabelEn = "en",
        Kind = kind,
        LeadMs = 0,
        LagMs = 0,
        RequiresLocation = requiresLocation,
        AllowsEndLocation = false,
        Outcomes = [],
        Descriptors = [],
        SpadlType = U<string>(),
        Hotkey = null,
        PadBinding = null,
    };

    public static Player PlayerOf(Guid id, Guid team) => new() { Id = id, TeamId = team, DisplayName = "p", ShirtNumber = U<int>(), Position = U<string>() };

    public static Event NewEvent(long press = 100, int id = 500) => new()
    {
        Id = G(id),
        CommandId = G(id + 10000),
        MatchId = MatchId,
        VideoId = V1,
        TemplateId = TemplateId,
        TemplateVersion = 1,
        Code = "PASS",
        Span = FrameSpan.Instant(press),
        TeamId = K(Home),
        PlayerId = U<Guid>(),
        Location = U<PitchPoint>(),
        EndLocation = U<PitchPoint>(UnknownReason.NotApplicable),
        Outcome = U<string>(),
        Descriptors = new Dictionary<string, string>(),
        TimeQuality = K(TimeQuality.VideoTagged),
        LocationSource = U<Source>(),
        LocationTrackId = U<Guid>(UnknownReason.NotApplicable),
        LocationFrame = U<long>(UnknownReason.NotApplicable),
        LocationConfidence = U<double>(UnknownReason.NotApplicable),
        Source = Source.Human,
        Confidence = U<double>(UnknownReason.NotApplicable),
        CreatedBy = "test",
        CreatedAt = new DateTimeOffset(2026, 12, 2, 10, 0, 0, TimeSpan.Zero),
    };

    public Event Add(Event e)
    {
        Events.Add(e);
        return e;
    }

    /// <summary>A track with a confirmed player (identity set by a person).</summary>
    public Guid Confirmed(int n, Guid player, Guid? team = null, TrackRole role = TrackRole.Player) =>
        AddTrack(n, K(player), K(team ?? Players.Single(p => p.Id == player).TeamId), Source.Human, K(role));

    /// <summary>A track nobody identified.</summary>
    public Guid Unnamed(int n, Guid? team = null, Source identity = Source.Cv, Known<TrackRole>? role = null) =>
        AddTrack(n, U<Guid>(), team is { } t ? K(t) : U<Guid>(), identity, role ?? K(TrackRole.Player));

    public Guid AddTrack(int n, Known<Guid> player, Known<Guid> team, Source identity, Known<TrackRole> role, bool deleted = false, VideoId? video = null)
    {
        Tracks.Add(new Track
        {
            Id = G(100 + n),
            VideoId = video ?? V1,
            CvRunId = null,
            CvTrackId = null,
            IsPinned = false,
            NeedsReview = false,
            Role = role,
            TeamId = team,
            TeamConfidence = U<double>(),
            KitColourLab = U<LabColour>(),
            PlayerId = player,
            IdentitySource = identity,
            Source = Source.Cv,
            Confidence = U<double>(),
            IsDeleted = deleted,
        });
        return G(100 + n);
    }

    public static BallPoint BallAt(long frame, double x, double y, double? confidence = 0.8, Source source = Source.Cv) => new()
    {
        VideoId = V1,
        Frame = frame,
        State = K(BallState.Visible),
        Image = K(new ImagePoint(1, 1)),
        Pitch = K(new PitchPoint(x, y)),
        Source = source,
        Confidence = confidence is { } c ? K(c) : U<double>(UnknownReason.MissingData),
    };

    /// <summary>The ball at (10, 20) in frames from..to.</summary>
    public void Ball(long from, long to, double x = 10, double y = 20, double? confidence = 0.8, Source source = Source.Cv)
    {
        for (var f = from; f <= to; f++) Balls.Add(BallAt(f, x, y, confidence, source));
    }

    public static TrackPoint PointAt(Guid track, long frame, double x, double y, double? confidence = 0.9, Source source = Source.Cv) => new()
    {
        TrackId = track,
        Frame = frame,
        BBox = new ImageBox(0, 0, 1, 1),
        Foot = new ImagePoint(1, 1),
        Pitch = K(new PitchPoint(x, y)),
        InPitch = K(true),
        Source = source,
        Confidence = confidence is { } c ? K(c) : U<double>(UnknownReason.MissingData),
    };

    /// <summary>The track at (10 + dx, 20 + dy) in frames from..to.</summary>
    public void Near(Guid track, long from, long to, double dx = 0.5, double dy = 0, double? confidence = 0.9, Source source = Source.Cv)
    {
        for (var f = from; f <= to; f++) Points.Add(PointAt(track, f, 10 + dx, 20 + dy, confidence, source));
    }

    public EventFillInput Input() => new()
    {
        Video = Video,
        Events = Events,
        Buttons = Buttons,
        Ball = Balls,
        Tracks = Tracks,
        TrackPoints = Points,
        Players = Players,
        Options = Options,
        PersonRequested = Requested,
        Recompute = Recompute,
    };

    public EventFillPlan Plan() => EventLocationPlanner.Plan(Input());

    public EventFillResult One() => Assert.Single(Plan().Events);

    /// <summary>Everything a plan says, as text, so that two plans can be compared by value.</summary>
    public static string Text(EventFillPlan plan)
    {
        var text = new StringBuilder();
        foreach (var r in plan.Events)
        {
            text.Append(CultureInfo.InvariantCulture, $"{r.Event.Id}|{r.Outcome}|{r.Method}|{r.Location}|{r.Track?.Id}|{r.Frame}|{r.Confidence}|{r.BallSource}|{r.Reason}|{r.Diagnostic}|{r.Skip}\n");
            foreach (var s in r.Suggestions) text.Append(s).Append('\n');
            foreach (var s in r.TracksNeedingIdentity) text.Append(s).Append('\n');
        }

        foreach (var (k, v) in plan.Summary.Filled.OrderBy(p => p.Key)) text.Append(CultureInfo.InvariantCulture, $"filled {k} {v}\n");
        foreach (var (k, v) in plan.Summary.Unknown.OrderBy(p => p.Key)) text.Append(CultureInfo.InvariantCulture, $"unknown {k} {v}\n");
        foreach (var (k, v) in plan.Summary.UnknownByDiagnostic.OrderBy(p => p.Key)) text.Append(CultureInfo.InvariantCulture, $"diag {k} {v}\n");
        foreach (var (k, v) in plan.Summary.Skipped.OrderBy(p => p.Key)) text.Append(CultureInfo.InvariantCulture, $"skip {k} {v}\n");
        return text.ToString();
    }
}
