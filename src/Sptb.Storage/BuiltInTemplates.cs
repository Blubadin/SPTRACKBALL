using Sptb.Domain;

namespace Sptb.Storage;

/// <summary>A built-in template and its buttons in panel order.</summary>
/// <param name="Template">The template row.</param>
/// <param name="Buttons">Buttons in panel order (page 1 is the first <see cref="BuiltInTemplates.PageSize"/>).</param>
public sealed record BuiltInTemplate(CodeTemplate Template, IReadOnlyList<CodeButton> Buttons);

/// <summary>
/// The three built-in templates of the tagging spec section 2 (Basic 8, Standard 20, Research = SPADL in two pages) as data. They are put into a project by
/// <see cref="ProjectStore.EnsureBuiltInTemplates"/>. Ids are fixed so every project holds the same template under the same id (an event stores id and version).
/// Lead and lag are milliseconds (spec section 6). The Hotkey and PadBinding text of a button is the registry's default for that button's slot on its page.
/// </summary>
public static class BuiltInTemplates
{
    /// <summary>Buttons per page: the pad has 20 event slots.</summary>
    public const int PageSize = 20;

    /// <summary>Default lead before the event for clips (ms).</summary>
    public const int DefaultLeadMs = 5000;

    /// <summary>Default lag after the event for clips (ms).</summary>
    public const int DefaultLagMs = 3000;

    /// <summary>Id of Basic (8 buttons).</summary>
    public static readonly Guid BasicId = new("5b7b0001-0000-4000-8000-000000000001");

    /// <summary>Id of Standard (20 buttons).</summary>
    public static readonly Guid StandardId = new("5b7b0001-0000-4000-8000-000000000002");

    /// <summary>Id of Research (SPADL, 22 buttons in two pages).</summary>
    public static readonly Guid ResearchId = new("5b7b0001-0000-4000-8000-000000000003");

    private static readonly string[] SpadlResults = ["success", "fail", "offside", "owngoal", "yellow_card", "red_card"];

    private static readonly string[] BodyParts = ["foot", "head", "other"];

    private static readonly string[] None = [];

    /// <summary>Marker for a button whose SPADL action could be more than one (corner crossed or short, free kick crossed or short): stored as Unknown(Ambiguous).</summary>
    private const string Ambiguous = "?";

    /// <summary>Basic, Standard and Research, in that order. A fresh copy on every call (no array is shared between calls or between buttons), so a caller cannot change what the next caller sees.</summary>
    public static IReadOnlyList<BuiltInTemplate> Definitions => Build();

    /// <summary>True when the id is one of the built-in ids.</summary>
    public static bool IsBuiltInId(Guid id) => id == BasicId || id == StandardId || id == ResearchId;

    private static List<BuiltInTemplate> Build()
    {
        var basic = BasicButtons();
        var standard = basic.Concat(StandardExtraButtons()).ToList();
        return
        [
            Make(BasicId, "Basic", TemplateLevel.Basic, basic),
            Make(StandardId, "Standard", TemplateLevel.Standard, standard),
            Make(ResearchId, "Research (SPADL)", TemplateLevel.Research, ResearchButtons()),
        ];
    }

    private static BuiltInTemplate Make(Guid id, string name, TemplateLevel level, List<ButtonSpec> specs) => new(
        new CodeTemplate { Id = id, Name = name, Level = level, Version = 1 },
        specs.Select((s, i) => s.ToButton(id, i)).ToArray());

    private static List<ButtonSpec> BasicButtons() =>
    [
        new("SHOT", "ยิง", "Shot", ButtonKind.Instant, true, ["goal", "on_target", "off_target", "blocked"], "shot"),
        new("CORNER", "เตะมุม", "Corner", ButtonKind.Instant, true, None, Ambiguous),
        new("FREE_KICK", "ฟรีคิก", "Free kick", ButtonKind.Instant, true, None, Ambiguous),
        new("THROW_IN", "ทุ่ม", "Throw-in", ButtonKind.Instant, true, None, "throw_in"),
        new("FOUL", "ฟาวล์", "Foul", ButtonKind.Instant, true, ["no_card", "yellow", "red"], "foul"),
        new("BALL_WON", "แย่งบอลได้", "Ball won", ButtonKind.Instant, false, None, null),
        new("BALL_LOST", "เสียบอล", "Ball lost", ButtonKind.Instant, false, None, null),
        new("ATTACK", "ช่วงบุก", "Attack", ButtonKind.Duration, false, ["ends_in_shot", "ends_in_loss", "ends_out"], null),
    ];

    private static List<ButtonSpec> StandardExtraButtons() =>
    [
        new("PASS", "ส่ง", "Pass", ButtonKind.Instant, false, ["success", "fail"], "pass"),
        new("CROSS", "เปิด", "Cross", ButtonKind.Instant, false, ["success", "fail"], "cross"),
        new("DRIBBLE", "เลี้ยงผ่าน", "Dribble past", ButtonKind.Instant, false, ["success", "fail"], "take_on"),
        new("TACKLE", "แท็กเกิล", "Tackle", ButtonKind.Instant, false, ["success", "fail"], "tackle"),
        new("INTERCEPTION", "ตัดบอล", "Interception", ButtonKind.Instant, false, None, "interception"),
        new("CLEARANCE", "สกัด", "Clearance", ButtonKind.Instant, false, None, "clearance"),
        new("SAVE", "โกล์เซฟ", "Save", ButtonKind.Instant, false, None, "keeper_save"),
        new("GOAL_KICK", "เตะจากประตู", "Goal kick", ButtonKind.Instant, true, None, "goalkick"),
        new("PENALTY", "จุดโทษ", "Penalty", ButtonKind.Instant, true, ["goal", "saved", "missed"], "shot_penalty"),
        new("OFFSIDE", "ล้ำหน้า", "Offside", ButtonKind.Instant, false, None, null),
        new("PRESS", "ช่วงเพรส", "Press", ButtonKind.Duration, false, ["won", "not_won"], null),
        new("COUNTER", "ช่วงสวนกลับ", "Counter-attack", ButtonKind.Duration, false, ["ends_in_shot", "ends_in_loss"], null),
    ];

    /// <summary>The 22 SPADL action types; the first 20 are page 1, the last 2 are page 2. A location is tapped for set pieces and every kind of shot.</summary>
    private static List<ButtonSpec> ResearchButtons()
    {
        (string Code, string Th, string En, bool Located)[] actions =
        [
            ("pass", "ส่ง", "Pass", false),
            ("cross", "เปิด", "Cross", false),
            ("throw_in", "ทุ่ม", "Throw-in", true),
            ("freekick_crossed", "ฟรีคิกเปิด", "Free kick crossed", true),
            ("freekick_short", "ฟรีคิกสั้น", "Free kick short", true),
            ("corner_crossed", "เตะมุมเปิด", "Corner crossed", true),
            ("corner_short", "เตะมุมสั้น", "Corner short", true),
            ("take_on", "เลี้ยงผ่าน", "Take-on", false),
            ("foul", "ฟาวล์", "Foul", false),
            ("tackle", "แท็กเกิล", "Tackle", false),
            ("interception", "ตัดบอล", "Interception", false),
            ("shot", "ยิง", "Shot", true),
            ("shot_penalty", "ยิงจุดโทษ", "Penalty shot", true),
            ("shot_freekick", "ยิงฟรีคิก", "Free-kick shot", true),
            ("keeper_save", "โกล์เซฟ", "Keeper save", false),
            ("keeper_claim", "โกล์จับบอล", "Keeper claim", false),
            ("keeper_punch", "โกล์ปัดบอล", "Keeper punch", false),
            ("keeper_pick_up", "โกล์เก็บบอล", "Keeper pick-up", false),
            ("clearance", "สกัด", "Clearance", false),
            ("bad_touch", "ควบคุมพลาด", "Bad touch", false),
            ("dribble", "เลี้ยงบอล", "Dribble", false),
            ("goalkick", "เตะจากประตู", "Goal kick", true),
        ];
        return actions.Select(a => new ButtonSpec(a.Code, a.Th, a.En, ButtonKind.Instant, a.Located, SpadlResults, a.Code, BodyParts)).ToList();
    }

    /// <summary>Default keyboard key text of slot 1 to 20: 1-5, 6-0, Shift+1-5, Shift+6-0. Cross-checked against the registry by a test in Sptb.Input.Tests.</summary>
    internal static string SlotHotkey(int slot)
    {
        var group = (slot - 1) / 5;
        var pos = (slot - 1) % 5;
        var digit = (group % 2 == 0 ? pos + 1 : (pos + 6) % 10).ToString(System.Globalization.CultureInfo.InvariantCulture);
        return group >= 2 ? "Shift+" + digit : digit;
    }

    /// <summary>Default pad text of slot 1 to 20: A B X Y RB, with LB+ / View+ / Menu+ for the next groups.</summary>
    internal static string SlotPad(int slot)
    {
        string[] prefix = ["", "LB+", "View+", "Menu+"];
        string[] face = ["A", "B", "X", "Y", "RB"];
        return prefix[(slot - 1) / 5] + face[(slot - 1) % 5];
    }

    private sealed record ButtonSpec(string Code, string LabelTh, string LabelEn, ButtonKind Kind, bool Located, string[] Outcomes, string? Spadl, string[]? Descriptors = null)
    {
        public CodeButton ToButton(Guid templateId, int index)
        {
            var slot = index % PageSize + 1;
            return new CodeButton
            {
                TemplateId = templateId,
                Code = Code,
                LabelTh = LabelTh,
                LabelEn = LabelEn,
                Kind = Kind,
                LeadMs = DefaultLeadMs,
                LagMs = DefaultLagMs,
                RequiresLocation = Located,
                AllowsEndLocation = false,
                Outcomes = Outcomes.ToArray(),
                Descriptors = (Descriptors ?? None).ToArray(),
                SpadlType = Spadl switch
                {
                    null => Known.Unknown<string>(UnknownReason.NotApplicable),
                    Ambiguous => Known.Unknown<string>(UnknownReason.Ambiguous),
                    _ => Known.Of(Spadl),
                },
                Hotkey = SlotHotkey(slot),
                PadBinding = SlotPad(slot),
            };
        }
    }
}
