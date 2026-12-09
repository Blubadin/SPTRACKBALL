using Sptb.Input;
using Xunit;

namespace Sptb.Input.Tests;

/// <summary>T08a acceptance 2: every row of the tagging spec section 5 is a command with a keyboard key, no clashes inside one layer.</summary>
public sealed class RegistryTests
{
    private const CommandLayer N = CommandLayer.Normal;
    private const CommandLayer P = CommandLayer.OutcomePicker;
    private const CommandLayer M = CommandLayer.MiniPitch;
    private const CommandLayer D = CommandLayer.Dialog;
    private const CommandLayer R = CommandLayer.Present;

    /// <summary>Independent copy of the spec table (section 5): id, layers, keyboard labels, pad label. NOT derived from the registry.</summary>
    public static TheoryData<string, CommandLayer[], string[], string> SpecRows()
    {
        var rows = new TheoryData<string, CommandLayer[], string[], string>();
        string[] digits = ["1", "2", "3", "4", "5", "6", "7", "8", "9", "0"];
        string[] pads = ["A", "B", "X", "Y", "RB"];
        string[] holds = ["", "LB+", "View+", "Menu+"];
        for (var i = 1; i <= 20; i++)
        {
            var group = (i - 1) / 5;
            var pos = (i - 1) % 5;
            var key = group switch
            {
                0 => digits[pos],
                1 => digits[5 + pos],
                2 => "Shift+" + digits[pos],
                _ => "Shift+" + digits[5 + pos],
            };
            rows.Add($"event.{i:D2}", [N, P], [key], holds[group] + pads[pos]);
        }

        rows.Add("page.next", [N], ["F2"], "View+Menu");
        rows.Add("team.a", [N], ["Q"], "DPadLeft");
        rows.Add("team.b", [N], ["W"], "DPadRight");
        rows.Add("player.next", [N], ["S"], "DPadDown");
        rows.Add("player.prev", [N], ["A"], "DPadUp");
        rows.Add("player.clear", [N], ["D"], "LStickPress");
        rows.Add("outcome.cycle.up", [P], ["E"], "DPadUp");
        rows.Add("outcome.cycle.down", [P], ["Shift+E"], "DPadDown");
        rows.Add("outcome.confirm", [P], ["Enter"], "DPadRight");
        rows.Add("outcome.unknown", [P], ["Backspace"], "DPadLeft");
        rows.Add("location.confirm", [M], ["Enter"], "A");
        rows.Add("location.skip", [M], ["Esc"], "B");
        rows.Add("location.move.left", [M], ["Left", "Shift+Left"], "LStickLeft");
        rows.Add("location.move.right", [M], ["Right", "Shift+Right"], "LStickRight");
        rows.Add("location.move.up", [M], ["Up", "Shift+Up"], "LStickUp");
        rows.Add("location.move.down", [M], ["Down", "Shift+Down"], "LStickDown");
        rows.Add("playback.toggle", [N], ["Space"], "RT");
        rows.Add("scrub.back", [N], ["J"], "LStickLeft");
        rows.Add("scrub.forward", [N], ["L"], "LStickRight");
        rows.Add("step.back", [N], [","], "RStickLeft");
        rows.Add("step.forward", [N], ["."], "RStickRight");
        rows.Add("seek.back5", [N], ["Shift+J"], "LB+DPadLeft");
        rows.Add("seek.forward5", [N], ["Shift+L"], "LB+DPadRight");
        rows.Add("speed.slow", [N], ["["], "LT");
        rows.Add("speed.fast", [N], ["]"], "RStickUp");
        rows.Add("speed.normal", [N], ["\\"], "RStickDown");
        rows.Add("undo", [N], ["Ctrl+Z"], "RStickPress");
        rows.Add("redo", [N], ["Ctrl+Y"], "LB+RStickPress");
        rows.Add("events.list", [N], ["H"], "View+DPadUp");
        rows.Add("overlay.toggle", [N], ["Ctrl+/"], "Menu+DPadUp");
        rows.Add("dialog.ok", [D], ["Enter"], "A");
        rows.Add("dialog.cancel", [D], ["Esc"], "B");
        rows.Add("dialog.move.left", [D], ["Left"], "DPadLeft");
        rows.Add("dialog.move.right", [D], ["Right"], "DPadRight");
        rows.Add("dialog.move.up", [D], ["Up", "Shift+Tab"], "DPadUp");
        rows.Add("dialog.move.down", [D], ["Down", "Tab"], "DPadDown");
        return rows;
    }

    /// <summary>Independent copy of the Present rows of the spec (T34, section 5 "หน้านำเสนอ"): id, pad label, repeat mode. The Present page reads the pad only: no keyboard key.</summary>
    public static TheoryData<string, string, RepeatMode> PresentRows() => new()
    {
        { "present.play.toggle", "A", RepeatMode.Once },
        { "present.clip.prev", "DPadLeft", RepeatMode.Once },
        { "present.clip.next", "DPadRight", RepeatMode.Once },
        { "present.select.up", "DPadUp", RepeatMode.Repeatable },
        { "present.select.down", "DPadDown", RepeatMode.Repeatable },
        { "present.scrub.back", "LStickLeft", RepeatMode.Hold },
        { "present.scrub.forward", "LStickRight", RepeatMode.Hold },
        { "present.add", "X", RepeatMode.Once },
    };

    [Theory]
    [MemberData(nameof(PresentRows))]
    public void Every_present_row_is_a_pad_only_command_in_the_present_layer(string id, string pad, RepeatMode repeat)
    {
        var registry = CommandRegistry.CreateDefault();
        Assert.True(registry.TryGet(id, out var command), $"missing command {id}");
        Assert.Equal([R], command!.Layers);
        Assert.Empty(registry.KeysOf(id));
        Assert.True(CommandRegistry.IsPadOnly(command));
        Assert.Equal(pad, command.Pad?.Label);
        Assert.Equal(repeat, command.Repeat);
        Assert.Null(command.EventSlot);
    }

    [Fact]
    public void The_present_layer_has_no_tag_commands_and_the_tag_layers_have_no_present_commands()
    {
        var registry = CommandRegistry.CreateDefault();
        string[] tagPrefixes = ["event.", "team.", "player.", "outcome.", "location.", "undo", "redo", "page.", "events.list"];
        foreach (var command in registry.Commands.Where(c => c.Layers.Contains(R)))
        {
            Assert.StartsWith("present.", command.Id, StringComparison.Ordinal);
            Assert.DoesNotContain(tagPrefixes, p => command.Id.StartsWith(p, StringComparison.Ordinal));
            Assert.Equal([R], command.Layers); // never shared with a tag layer
        }

        Assert.All(registry.Commands.Where(c => c.Id.StartsWith("present.", StringComparison.Ordinal)), c => Assert.Equal([R], c.Layers));
    }

    [Theory]
    [MemberData(nameof(SpecRows))]
    public void Every_spec_row_is_a_command_with_its_layers_keyboard_keys_and_pad_slot(string id, CommandLayer[] layers, string[] keys, string pad)
    {
        var registry = CommandRegistry.CreateDefault();
        Assert.True(registry.TryGet(id, out var command), $"missing command {id}");
        Assert.Equal(layers.OrderBy(x => x), command!.Layers.OrderBy(x => x));
        Assert.Equal(keys, registry.KeysOf(id).Select(k => k.Label));
        Assert.Equal(pad, command.Pad?.Label);
    }

    [Fact]
    public void The_registry_has_exactly_the_spec_commands_and_unique_ids()
    {
        var registry = CommandRegistry.CreateDefault();
        var expected = SpecRows().Select(r => (string)r[0]).Concat(PresentRows().Select(r => (string)r[0])).ToArray();
        Assert.Equal(expected.OrderBy(x => x, StringComparer.Ordinal), registry.Commands.Select(c => c.Id).OrderBy(x => x, StringComparer.Ordinal));
        Assert.Equal(registry.Commands.Count, registry.Commands.Select(c => c.Id).Distinct(StringComparer.Ordinal).Count());
    }

    [Fact]
    public void Every_command_has_a_keyboard_key_and_a_pad_slot_and_names_in_both_languages()
    {
        var registry = CommandRegistry.CreateDefault();
        foreach (var command in registry.Commands)
        {
            if (CommandRegistry.IsPadOnly(command)) Assert.Empty(registry.KeysOf(command.Id)); // the Present page has no keyboard layer (T34)
            else Assert.NotEmpty(registry.KeysOf(command.Id));
            Assert.NotNull(command.Pad);
            Assert.False(string.IsNullOrWhiteSpace(command.NameEn), command.Id);
            Assert.False(string.IsNullOrWhiteSpace(command.NameTh), command.Id);
            Assert.NotEmpty(command.Layers);
        }
    }

    [Fact]
    public void No_two_commands_share_a_keyboard_key_or_a_pad_slot_in_the_same_layer()
    {
        var registry = CommandRegistry.CreateDefault();
        Assert.Empty(registry.FindKeyConflicts());
        Assert.Empty(registry.FindPadConflicts());
    }

    [Fact]
    public void Conflict_detection_finds_a_clash_in_a_shared_layer_but_not_across_layers()
    {
        var clash = CommandRegistry.Create(
        [
            new CommandDefinition("a", "ก", "A", [N, P], RepeatMode.Once, null, [new KeyChord(VirtualKey.Q)], new PadChord(PadHold.None, PadControl.A)),
            new CommandDefinition("b", "ข", "B", [P], RepeatMode.Once, null, [new KeyChord(VirtualKey.Q)], new PadChord(PadHold.None, PadControl.A)),
            new CommandDefinition("c", "ค", "C", [M], RepeatMode.Once, null, [new KeyChord(VirtualKey.Q)], new PadChord(PadHold.None, PadControl.A)),
        ]);
        var conflict = Assert.Single(clash.FindKeyConflicts());
        Assert.Equal(P, conflict.Layer);
        Assert.Equal(["a", "b"], new[] { conflict.FirstCommandId, conflict.SecondCommandId }.OrderBy(x => x, StringComparer.Ordinal));
        Assert.Equal(P, Assert.Single(clash.FindPadConflicts()).Layer);
    }

    [Fact]
    public void The_spec_keys_that_are_easy_to_forget_are_bound()
    {
        var registry = CommandRegistry.CreateDefault();
        Assert.Equal("event.11", registry.Resolve(N, new KeyChord(VirtualKey.D1, KeyModifiers.Shift))?.Id);
        Assert.Equal("event.20", registry.Resolve(P, new KeyChord(VirtualKey.D0, KeyModifiers.Shift))?.Id);
        Assert.Equal("event.10", registry.Resolve(N, new KeyChord(VirtualKey.D0))?.Id);
        Assert.Equal("page.next", registry.Resolve(N, new KeyChord(VirtualKey.F2))?.Id);
        Assert.Null(registry.Resolve(N, new KeyChord(VirtualKey.Tab)));
        Assert.Equal("event.01", registry.Resolve(P, new KeyChord(VirtualKey.D1))?.Id);
        Assert.Null(registry.Resolve(M, new KeyChord(VirtualKey.D1)));
    }

    [Fact]
    public void Keys_are_virtual_key_codes_so_the_Thai_Kedmanee_layout_resolves_the_same_physical_keys()
    {
        // Windows VK constants. The Q key stays VK 0x51 even when the Thai layout prints a Thai letter on it.
        Assert.Equal(0x51, (int)VirtualKey.Q);
        Assert.Equal(0x57, (int)VirtualKey.W);
        Assert.Equal(0x30, (int)VirtualKey.D0);
        Assert.Equal(0x31, (int)VirtualKey.D1);
        Assert.Equal(0x70 + 1, (int)VirtualKey.F2);
        Assert.Equal(0xBC, (int)VirtualKey.OemComma);
        Assert.Equal(0xBE, (int)VirtualKey.OemPeriod);
        Assert.Equal(0xBF, (int)VirtualKey.Oem2);
        Assert.Equal(0xDB, (int)VirtualKey.Oem4);
        Assert.Equal(0xDC, (int)VirtualKey.Oem5);
        Assert.Equal(0xDD, (int)VirtualKey.Oem6);
        Assert.Equal(0xE5, (int)VirtualKey.ProcessKey);
    }

    [Fact]
    public void Chord_labels_are_stable_text()
    {
        Assert.Equal("Ctrl+Shift+Z", new KeyChord(VirtualKey.Z, KeyModifiers.Shift | KeyModifiers.Control).Label);
        Assert.Equal("Alt+F2", new KeyChord(VirtualKey.F2, KeyModifiers.Alt).Label);
        Assert.Equal("LB+A", new PadChord(PadHold.LeftBumper, PadControl.A).Label);
        Assert.Equal("View+Menu", new PadChord(PadHold.View | PadHold.Menu, PadControl.None).Label);
    }

    [Fact]
    public void Repeat_modes_follow_the_spec()
    {
        var registry = CommandRegistry.CreateDefault();
        Assert.Equal(RepeatMode.Repeatable, registry.Get("step.back").Repeat);
        Assert.Equal(RepeatMode.Repeatable, registry.Get("step.forward").Repeat);
        foreach (var id in new[] { "location.move.left", "location.move.right", "location.move.up", "location.move.down",
                     "dialog.move.left", "dialog.move.right", "dialog.move.up", "dialog.move.down" })
        {
            Assert.Equal(RepeatMode.Repeatable, registry.Get(id).Repeat);
        }

        Assert.Equal(RepeatMode.Hold, registry.Get("scrub.back").Repeat);
        Assert.Equal(RepeatMode.Hold, registry.Get("scrub.forward").Repeat);
        Assert.Equal(RepeatMode.Once, registry.Get("event.01").Repeat);
        Assert.Equal(RepeatMode.Once, registry.Get("undo").Repeat);
        Assert.Equal(1, registry.Get("event.01").EventSlot);
        Assert.Equal(20, registry.Get("event.20").EventSlot);
        Assert.Null(registry.Get("undo").EventSlot);
    }
}
