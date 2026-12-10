using System.Globalization;
using System.Reflection;
using System.Text;
using Sptb.Analytics.Tagging;
using Sptb.Domain;

namespace Sptb.Analytics.Tests.Tagging;

/// <summary>Builders for tag-statistics tests. SPADL type lists are copies of BuiltInTemplates (tests do not reference Sptb.Storage).</summary>
internal static class TagFixtures
{
    /// <summary>SPADL types of the Basic template (SpadlType is Known).</summary>
    public static readonly string[] BasicSpadl = ["shot", "throw_in", "foul"];

    /// <summary>SPADL types of the Standard template (Basic plus the extra buttons).</summary>
    public static readonly string[] StandardSpadl = [.. BasicSpadl, "pass", "cross", "take_on", "tackle", "interception", "clearance", "keeper_save", "goalkick", "shot_penalty"];

    /// <summary>SPADL types of the Research template: the 22 SPADL actions.</summary>
    public static readonly string[] ResearchSpadl =
    [
        "pass", "cross", "throw_in", "freekick_crossed", "freekick_short", "corner_crossed", "corner_short", "take_on", "foul", "tackle", "interception",
        "shot", "shot_penalty", "shot_freekick", "keeper_save", "keeper_claim", "keeper_punch", "keeper_pick_up", "clearance", "bad_touch", "dribble", "goalkick",
    ];

    public static readonly Guid TemplateId = G(900);
    public static readonly Guid MatchId = G(1);
    public static readonly Guid Home = G(10);
    public static readonly Guid Away = G(11);
    public static readonly Guid H1 = G(21);
    public static readonly Guid H2 = G(22);
    public static readonly Guid A1 = G(31);
    public static readonly Guid A2 = G(32);
    public static readonly VideoId V1 = VideoId.Parse(new string('a', 64));
    public static readonly VideoId V2 = VideoId.Parse(new string('b', 64));
    public static readonly VideoId V3 = VideoId.Parse(new string('c', 64));

    public static Guid G(int n) => new(n, 0, 0, new byte[8]);

    public static Known<T> K<T>(T v) => Known.Of(v);

    public static Known<T> U<T>(UnknownReason r = UnknownReason.NotTagged) => Known.Unknown<T>(r);

    public static Known<PitchPoint> P(double x, double y) => Known.Of(new PitchPoint(x, y));

    public static CodeButton Button(string code, Known<string> spadl) => new()
    {
        TemplateId = TemplateId,
        Code = code,
        LabelTh = "th-" + code,
        LabelEn = "en-" + code,
        Kind = ButtonKind.Instant,
        LeadMs = 5000,
        LagMs = 3000,
        RequiresLocation = false,
        AllowsEndLocation = false,
        Outcomes = [],
        Descriptors = [],
        SpadlType = spadl,
        Hotkey = null,
        PadBinding = null,
    };

    /// <summary>One button per mapped SPADL type (Code = type), plus CORNER and FREE_KICK (ambiguous SPADL), ATTACK (none) and WEIRD (a type that is not in the map).</summary>
    public static List<CodeButton> Buttons()
    {
        var list = SpadlTypeMap.All.Select(i => Button(i.Type, K(i.Type))).ToList();
        list.Add(Button("CORNER", U<string>(UnknownReason.Ambiguous)));
        list.Add(Button("FREE_KICK", U<string>(UnknownReason.Ambiguous)));
        list.Add(Button("ATTACK", U<string>(UnknownReason.NotApplicable)));
        list.Add(Button("WEIRD", K("weird_type")));
        return list;
    }

    public static Event Ev(
        int n,
        VideoId video,
        long frame,
        string code,
        Known<Guid> team,
        Known<Guid> player,
        Known<string> outcome,
        Known<PitchPoint>? loc = null,
        Known<PitchPoint>? end = null,
        long? endFrame = null,
        IReadOnlyDictionary<string, string>? descriptors = null,
        int templateVersion = 1,
        Guid? matchId = null,
        bool deleted = false) => new()
        {
            Id = G(1000 + n),
            CommandId = G(5000 + n),
            MatchId = matchId ?? MatchId,
            VideoId = video,
            TemplateId = TemplateId,
            TemplateVersion = templateVersion,
            Code = code,
            Span = new FrameSpan(frame, endFrame ?? frame),
            TeamId = team,
            PlayerId = player,
            Location = loc ?? U<PitchPoint>(),
            EndLocation = end ?? U<PitchPoint>(),
            Outcome = outcome,
            Descriptors = descriptors ?? new Dictionary<string, string>(),
            TimeQuality = K(TimeQuality.VideoTagged),
            LocationSource = U<Source>(),
            LocationTrackId = U<Guid>(),
            LocationFrame = U<long>(),
            LocationConfidence = U<double>(),
            Source = Source.Human,
            Confidence = U<double>(),
            CreatedBy = "test",
            CreatedAt = new DateTimeOffset(2026, 12, 10, 0, 0, 0, TimeSpan.Zero),
            IsDeleted = deleted,
        };

    public static Team MakeTeam(Guid id, string name) => new()
    {
        Id = id,
        Name = name,
        ShortName = name,
        KitPrimary = U<Rgb>(),
        KitSecondary = U<Rgb>(),
        GoalkeeperKit = U<Rgb>(),
        IsSavedForReuse = false,
    };

    public static Player MakePlayer(Guid id, Guid team, string name) => new() { Id = id, TeamId = team, DisplayName = name, ShirtNumber = U<int>(), Position = U<string>() };

    public static Video MakeVideo(VideoId id, int num = 25, int den = 1) => new()
    {
        Id = id,
        OriginalPath = "x.mp4",
        Width = 1920,
        Height = 1080,
        FrameCount = 100000,
        FrameRateNum = num,
        FrameRateDen = den,
        IsConstantFrameRate = true,
        DurationTicks = 0,
        TimeBaseNum = 1,
        TimeBaseDen = num,
        PtsSha256 = new string('0', 64),
    };

    public static Period MakePeriod(int index, VideoId video, Known<long> start, Known<long> end) => new()
    {
        MatchId = MatchId,
        Index = index,
        VideoId = video,
        Span = new KnownFrameSpan(start, end),
    };

    public static AttackingDirection Dir(int period, Guid team, Known<PlayDirection> d) => new() { MatchId = MatchId, PeriodIndex = period, TeamId = team, Direction = d };

    public static Match MakeMatch(Known<double>? length = null, Known<double>? width = null) => new()
    {
        Id = MatchId,
        Title = "m",
        Date = U<DateOnly>(),
        Competition = U<string>(),
        Venue = U<string>(),
        PitchLength = length ?? K(105.0),
        PitchWidth = width ?? K(68.0),
        HomeTeamId = Home,
        AwayTeamId = Away,
    };

    /// <summary>Standard setup: pitch 105 x 68, 25 fps videos, half 1 = V1 [100..4599], half 2 = V2 [50..4549]; home attacks G2 in half 1 and G1 in half 2, away the opposite.</summary>
    public static TagStatsInput Input(IReadOnlyList<Event> events, Known<double>? length = null, Known<double>? width = null, IReadOnlyList<CodeButton>? buttons = null) => new()
    {
        Match = MakeMatch(length, width),
        Teams = [MakeTeam(Home, "Home"), MakeTeam(Away, "Away")],
        Players = [MakePlayer(H1, Home, "Hanna"), MakePlayer(H2, Home, "Hugo"), MakePlayer(A1, Away, "Anna"), MakePlayer(A2, Away, "Axel")],
        Periods = [MakePeriod(1, V1, K(100L), K(4599L)), MakePeriod(2, V2, K(50L), K(4549L))],
        AttackingDirections =
        [
            Dir(1, Home, K(PlayDirection.TowardG2)),
            Dir(1, Away, K(PlayDirection.TowardG1)),
            Dir(2, Home, K(PlayDirection.TowardG1)),
            Dir(2, Away, K(PlayDirection.TowardG2)),
        ],
        Videos = [MakeVideo(V1), MakeVideo(V2)],
        Events = events,
        CodeButtons = new Dictionary<(Guid TemplateId, int TemplateVersion), IReadOnlyList<CodeButton>> { [(TemplateId, 1)] = buttons ?? Buttons() },
    };

    /// <summary>A text dump of any object graph (properties by name, Known as text, dictionaries and lists in their order) used to compare results value by value.</summary>
    public static string Dump(object? o)
    {
        var sb = new StringBuilder();
        Write(sb, o);
        return sb.ToString();
    }

    private static void Write(StringBuilder sb, object? o)
    {
        switch (o)
        {
            case null: sb.Append("null"); return;
            case string s: sb.Append('"').Append(s).Append('"'); return;
            case double d: sb.Append(d.ToString("R", CultureInfo.InvariantCulture)); return;
            case IFormattable f when o.GetType().IsPrimitive || o is Guid || o is DateTimeOffset || o is DateOnly: sb.Append(f.ToString(null, CultureInfo.InvariantCulture)); return;
            case bool b: sb.Append(b); return;
            case Enum e: sb.Append(e); return;
            case VideoId v: sb.Append(v.ToString()); return;
        }

        var type = o.GetType();
        if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(Known<>))
        {
            var isKnown = (bool)type.GetProperty("IsKnown")!.GetValue(o)!;
            if (isKnown)
            {
                sb.Append("K(");
                Write(sb, type.GetProperty("Value")!.GetValue(o));
                sb.Append(')');
            }
            else
            {
                sb.Append("U(").Append(type.GetProperty("Reason")!.GetValue(o)).Append(')');
            }

            return;
        }

        if (o is System.Collections.IEnumerable items)
        {
            sb.Append('[');
            foreach (var item in items)
            {
                Write(sb, item);
                sb.Append(';');
            }

            sb.Append(']');
            return;
        }

        sb.Append(type.Name).Append('{');
        foreach (var p in type.GetProperties(BindingFlags.Public | BindingFlags.Instance).Where(p => p.GetIndexParameters().Length == 0).OrderBy(p => p.Name, StringComparer.Ordinal))
        {
            sb.Append(p.Name).Append('=');
            Write(sb, p.GetValue(o));
            sb.Append(',');
        }

        sb.Append('}');
    }
}
