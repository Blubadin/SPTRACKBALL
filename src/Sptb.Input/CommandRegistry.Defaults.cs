namespace Sptb.Input;

public sealed partial class CommandRegistry
{
    private const CommandLayer N = CommandLayer.Normal;
    private const CommandLayer P = CommandLayer.OutcomePicker;
    private const CommandLayer M = CommandLayer.MiniPitch;
    private const CommandLayer D = CommandLayer.Dialog;
    private const CommandLayer R = CommandLayer.Present;

    /// <summary>Keys that produce the digits 1 to 5, then 6 to 0 (the keyboard number row has 0 after 9).</summary>
    private static readonly VirtualKey[] DigitRow =
    [
        VirtualKey.D1, VirtualKey.D2, VirtualKey.D3, VirtualKey.D4, VirtualKey.D5,
        VirtualKey.D6, VirtualKey.D7, VirtualKey.D8, VirtualKey.D9, VirtualKey.D0,
    ];

    private static readonly PadControl[] FaceButtons = [PadControl.A, PadControl.B, PadControl.X, PadControl.Y, PadControl.RightBumper];

    private static readonly PadHold[] EventGroupHold = [PadHold.None, PadHold.LeftBumper, PadHold.View, PadHold.Menu];

    /// <summary>The default key of event slot 1 to 20 (spec section 5): 1-5, 6-0, Shift+1-5, Shift+6-0.</summary>
    internal static KeyChord EventKey(int slot)
    {
        var group = (slot - 1) / 5;
        var pos = (slot - 1) % 5;
        return new KeyChord(DigitRow[(group % 2) * 5 + pos], group >= 2 ? KeyModifiers.Shift : KeyModifiers.None);
    }

    /// <summary>The default pad binding of event slot 1 to 20: A B X Y RB, with LB / View / Menu held for the next three groups.</summary>
    internal static PadChord EventPad(int slot) => new(EventGroupHold[(slot - 1) / 5], FaceButtons[(slot - 1) % 5]);

    private static List<CommandDefinition> DefaultCommands()
    {
        var list = new List<CommandDefinition>();

        for (var slot = 1; slot <= 20; slot++)
        {
            list.Add(new CommandDefinition($"event.{slot:D2}", $"เหตุการณ์ {slot}", $"Event {slot}", [N, P], RepeatMode.Once, slot, [EventKey(slot)], EventPad(slot)));
        }

        list.Add(Cmd("page.next", "ชุดปุ่มถัดไป", "Next button page", [N], VirtualKey.F2, Pad(PadHold.View | PadHold.Menu, PadControl.None)));
        list.Add(Cmd("team.a", "ทีม A", "Team A", [N], VirtualKey.Q, Pad(PadControl.DPadLeft)));
        list.Add(Cmd("team.b", "ทีม B", "Team B", [N], VirtualKey.W, Pad(PadControl.DPadRight)));
        list.Add(Cmd("player.next", "ผู้เล่นถัดไป", "Next player", [N], VirtualKey.S, Pad(PadControl.DPadDown)));
        list.Add(Cmd("player.prev", "ผู้เล่นก่อนหน้า", "Previous player", [N], VirtualKey.A, Pad(PadControl.DPadUp)));
        list.Add(Cmd("player.clear", "ล้างผู้เล่น", "Clear player", [N], VirtualKey.D, Pad(PadControl.LeftStickPress)));

        list.Add(Cmd("outcome.cycle.up", "วนผลขึ้น", "Outcome up", [P], VirtualKey.E, Pad(PadControl.DPadUp)));
        list.Add(Cmd("outcome.cycle.down", "วนผลลง", "Outcome down", [P], new KeyChord(VirtualKey.E, KeyModifiers.Shift), Pad(PadControl.DPadDown)));
        list.Add(Cmd("outcome.confirm", "ยืนยันผลทันที", "Confirm outcome", [P], VirtualKey.Enter, Pad(PadControl.DPadRight)));
        list.Add(Cmd("outcome.unknown", "ผลเป็นไม่รู้", "Outcome unknown", [P], VirtualKey.Back, Pad(PadControl.DPadLeft)));

        list.Add(Cmd("location.confirm", "ยืนยันตำแหน่ง", "Confirm location", [M], VirtualKey.Enter, Pad(PadControl.A)));
        list.Add(Cmd("location.skip", "ข้ามตำแหน่ง", "Skip location", [M], VirtualKey.Escape, Pad(PadControl.B)));
        list.Add(Cmd("location.move.left", "เลื่อนเคอร์เซอร์ซ้าย", "Cursor left", [M], VirtualKey.Left, Pad(PadControl.LeftStickLeft), RepeatMode.Repeatable,
            keys: [new KeyChord(VirtualKey.Left), new KeyChord(VirtualKey.Left, KeyModifiers.Shift)]));
        list.Add(Cmd("location.move.right", "เลื่อนเคอร์เซอร์ขวา", "Cursor right", [M], VirtualKey.Right, Pad(PadControl.LeftStickRight), RepeatMode.Repeatable,
            keys: [new KeyChord(VirtualKey.Right), new KeyChord(VirtualKey.Right, KeyModifiers.Shift)]));
        list.Add(Cmd("location.move.up", "เลื่อนเคอร์เซอร์ขึ้น", "Cursor up", [M], VirtualKey.Up, Pad(PadControl.LeftStickUp), RepeatMode.Repeatable,
            keys: [new KeyChord(VirtualKey.Up), new KeyChord(VirtualKey.Up, KeyModifiers.Shift)]));
        list.Add(Cmd("location.move.down", "เลื่อนเคอร์เซอร์ลง", "Cursor down", [M], VirtualKey.Down, Pad(PadControl.LeftStickDown), RepeatMode.Repeatable,
            keys: [new KeyChord(VirtualKey.Down), new KeyChord(VirtualKey.Down, KeyModifiers.Shift)]));

        list.Add(Cmd("playback.toggle", "เล่น / หยุด", "Play / pause", [N], VirtualKey.Space, Pad(PadControl.RightTrigger)));
        list.Add(Cmd("scrub.back", "เลื่อนวิดีโอถอยหลัง (ค้าง)", "Scrub back (hold)", [N], VirtualKey.J, Pad(PadControl.LeftStickLeft), RepeatMode.Hold, padPressure: true));
        list.Add(Cmd("scrub.forward", "เลื่อนวิดีโอไปหน้า (ค้าง)", "Scrub forward (hold)", [N], VirtualKey.L, Pad(PadControl.LeftStickRight), RepeatMode.Hold, padPressure: true));
        list.Add(Cmd("step.back", "ถอยหลังหนึ่งเฟรม", "Step back one frame", [N], VirtualKey.OemComma, Pad(PadControl.RightStickLeft), RepeatMode.Repeatable));
        list.Add(Cmd("step.forward", "เดินหน้าหนึ่งเฟรม", "Step forward one frame", [N], VirtualKey.OemPeriod, Pad(PadControl.RightStickRight), RepeatMode.Repeatable));
        list.Add(Cmd("seek.back5", "ย้อน 5 วินาที", "Back 5 seconds", [N], new KeyChord(VirtualKey.J, KeyModifiers.Shift), Pad(PadHold.LeftBumper, PadControl.DPadLeft)));
        list.Add(Cmd("seek.forward5", "เดินหน้า 5 วินาที", "Forward 5 seconds", [N], new KeyChord(VirtualKey.L, KeyModifiers.Shift), Pad(PadHold.LeftBumper, PadControl.DPadRight)));
        list.Add(Cmd("speed.slow", "ชะลอวิดีโอ", "Slow down", [N], VirtualKey.Oem4, Pad(PadControl.LeftTrigger), padPressure: true));
        list.Add(Cmd("speed.fast", "เร่งวิดีโอ", "Speed up", [N], VirtualKey.Oem6, Pad(PadControl.RightStickUp)));
        list.Add(Cmd("speed.normal", "ความเร็วปกติ 1×", "Normal speed 1x", [N], VirtualKey.Oem5, Pad(PadControl.RightStickDown)));
        list.Add(Cmd("undo", "ย้อนกลับ (Undo)", "Undo", [N], new KeyChord(VirtualKey.Z, KeyModifiers.Control), Pad(PadControl.RightStickPress)));
        list.Add(Cmd("redo", "ทำซ้ำ (Redo)", "Redo", [N], new KeyChord(VirtualKey.Y, KeyModifiers.Control), Pad(PadHold.LeftBumper, PadControl.RightStickPress)));
        list.Add(Cmd("events.list", "เปิดรายการ Event ล่าสุด", "Open recent events", [N], VirtualKey.H, Pad(PadHold.View, PadControl.DPadUp)));
        list.Add(Cmd("overlay.toggle", "แสดง/ซ่อนผังปุ่มบนจอ", "Show / hide button map", [N], new KeyChord(VirtualKey.Oem2, KeyModifiers.Control), Pad(PadHold.Menu, PadControl.DPadUp)));

        list.Add(Cmd("dialog.ok", "ตกลง", "OK", [D], VirtualKey.Enter, Pad(PadControl.A)));
        list.Add(Cmd("dialog.cancel", "ยกเลิก", "Cancel", [D], VirtualKey.Escape, Pad(PadControl.B)));
        list.Add(Cmd("dialog.move.left", "เลื่อนตัวเลือกซ้าย", "Option left", [D], VirtualKey.Left, Pad(PadControl.DPadLeft), RepeatMode.Repeatable));
        list.Add(Cmd("dialog.move.right", "เลื่อนตัวเลือกขวา", "Option right", [D], VirtualKey.Right, Pad(PadControl.DPadRight), RepeatMode.Repeatable));
        list.Add(Cmd("dialog.move.up", "เลื่อนตัวเลือกขึ้น", "Option up", [D], VirtualKey.Up, Pad(PadControl.DPadUp), RepeatMode.Repeatable, keys: [new KeyChord(VirtualKey.Up), new KeyChord(VirtualKey.Tab, KeyModifiers.Shift)]));
        list.Add(Cmd("dialog.move.down", "เลื่อนตัวเลือกลง", "Option down", [D], VirtualKey.Down, Pad(PadControl.DPadDown), RepeatMode.Repeatable, keys: [new KeyChord(VirtualKey.Down), new KeyChord(VirtualKey.Tab)]));

        // T34: the Present page. Pad only: the page has no keyboard layer, so these commands carry no keyboard key. None of them creates or edits an event.
        list.Add(Present("present.play.toggle", "เล่น / หยุดคลิป", "Play / pause clip", Pad(PadControl.A)));
        list.Add(Present("present.clip.prev", "คลิปก่อนหน้า", "Previous clip", Pad(PadControl.DPadLeft)));
        list.Add(Present("present.clip.next", "คลิปถัดไป", "Next clip", Pad(PadControl.DPadRight)));
        list.Add(Present("present.select.up", "เลือกรายการขึ้น", "Select up", Pad(PadControl.DPadUp), RepeatMode.Repeatable));
        list.Add(Present("present.select.down", "เลือกรายการลง", "Select down", Pad(PadControl.DPadDown), RepeatMode.Repeatable));
        list.Add(Present("present.scrub.back", "เลื่อนวิดีโอถอยหลัง (ค้าง)", "Scrub back (hold)", Pad(PadControl.LeftStickLeft), RepeatMode.Hold, padPressure: true));
        list.Add(Present("present.scrub.forward", "เลื่อนวิดีโอไปหน้า (ค้าง)", "Scrub forward (hold)", Pad(PadControl.LeftStickRight), RepeatMode.Hold, padPressure: true));
        list.Add(Present("present.add", "เพิ่มคลิปที่เลือกเข้าเพลย์ลิสต์", "Add selected clip to playlist", Pad(PadControl.X)));
        return list;
    }

    private static CommandDefinition Present(string id, string th, string en, PadChord pad, RepeatMode repeat = RepeatMode.Once, bool padPressure = false) =>
        new(id, th, en, [R], repeat, null, [], pad, padPressure);

    private static PadChord Pad(PadControl control) => new(PadHold.None, control);

    private static PadChord Pad(PadHold hold, PadControl control) => new(hold, control);

    private static CommandDefinition Cmd(string id, string th, string en, CommandLayer[] layers, VirtualKey key, PadChord pad, RepeatMode repeat = RepeatMode.Once,
        KeyChord[]? keys = null, bool padPressure = false) =>
        new(id, th, en, layers, repeat, null, keys ?? [new KeyChord(key)], pad, padPressure);

    private static CommandDefinition Cmd(string id, string th, string en, CommandLayer[] layers, KeyChord chord, PadChord pad, RepeatMode repeat = RepeatMode.Once) =>
        new(id, th, en, layers, repeat, null, [chord], pad);
}
