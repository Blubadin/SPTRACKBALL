using Sptb.Input;
using Xunit;

namespace Sptb.Input.Tests;

/// <summary>T08a acceptance 3 (part): changing a key, with the three answers to a clash.</summary>
public sealed class RebindTests
{
    private static readonly KeyChord Q = new(VirtualKey.Q);
    private static readonly KeyChord D1 = new(VirtualKey.D1);

    [Fact]
    public void A_free_key_is_applied_at_once()
    {
        var registry = CommandRegistry.CreateDefault();
        var attempt = registry.TryRebindKey("team.a", 0, new KeyChord(VirtualKey.F5));
        Assert.Equal(RebindStatus.Applied, attempt.Status);
        Assert.Equal(["F5"], registry.KeysOf("team.a").Select(k => k.Label));
        Assert.Equal("team.a", registry.Resolve(CommandLayer.Normal, new KeyChord(VirtualKey.F5))?.Id);
        Assert.Null(registry.Resolve(CommandLayer.Normal, Q));
        Assert.Empty(registry.FindKeyConflicts());
    }

    [Fact]
    public void The_same_key_in_a_layer_that_is_not_shared_is_not_a_clash()
    {
        var registry = CommandRegistry.CreateDefault();
        // outcome.confirm lives only in the outcome picker; Esc is used only in the mini pitch and dialog layers.
        var attempt = registry.TryRebindKey("outcome.confirm", 0, new KeyChord(VirtualKey.Escape));
        Assert.Equal(RebindStatus.Applied, attempt.Status);
        Assert.Empty(registry.FindKeyConflicts());
    }

    [Fact]
    public void A_clash_is_reported_and_nothing_changes_until_the_caller_answers()
    {
        var registry = CommandRegistry.CreateDefault();
        var before = registry.Revision;
        var attempt = registry.TryRebindKey("team.a", 0, D1);
        Assert.Equal(RebindStatus.Conflict, attempt.Status);
        var clash = Assert.Single(attempt.Conflicts);
        Assert.Equal("event.01", clash.CommandId);
        Assert.Equal(0, clash.Slot);
        Assert.True(attempt.CanSwap);
        Assert.Equal(before, registry.Revision);
        Assert.Equal(["Q"], registry.KeysOf("team.a").Select(k => k.Label));
        Assert.Equal(["1"], registry.KeysOf("event.01").Select(k => k.Label));
    }

    [Fact]
    public void Swap_gives_the_other_command_the_old_key()
    {
        var registry = CommandRegistry.CreateDefault();
        var attempt = registry.TryRebindKey("team.a", 0, D1);
        var result = registry.Resolve(attempt, RebindChoice.Swap);
        Assert.Equal(RebindStatus.Applied, result.Status);
        Assert.Equal(["1"], registry.KeysOf("team.a").Select(k => k.Label));
        Assert.Equal(["Q"], registry.KeysOf("event.01").Select(k => k.Label));
        Assert.Equal("event.01", registry.Resolve(CommandLayer.OutcomePicker, Q)?.Id);
        Assert.Empty(registry.FindKeyConflicts());
    }

    [Fact]
    public void Replace_takes_the_key_and_leaves_the_other_command_without_it()
    {
        var registry = CommandRegistry.CreateDefault();
        var attempt = registry.TryRebindKey("team.a", 0, D1);
        var result = registry.Resolve(attempt, RebindChoice.Replace);
        Assert.Equal(RebindStatus.Applied, result.Status);
        Assert.Equal(["1"], registry.KeysOf("team.a").Select(k => k.Label));
        Assert.Empty(registry.KeysOf("event.01"));
        Assert.Contains("event.01", registry.UnboundCommandIds);
        Assert.Equal("team.a", registry.Resolve(CommandLayer.Normal, D1)?.Id);
        Assert.Empty(registry.FindKeyConflicts());
    }

    [Fact]
    public void Cancel_changes_nothing()
    {
        var registry = CommandRegistry.CreateDefault();
        var before = registry.Revision;
        var attempt = registry.TryRebindKey("team.a", 0, D1);
        var result = registry.Resolve(attempt, RebindChoice.Cancel);
        Assert.Equal(RebindStatus.Cancelled, result.Status);
        Assert.Equal(before, registry.Revision);
        Assert.Equal(["Q"], registry.KeysOf("team.a").Select(k => k.Label));
        Assert.Equal(["1"], registry.KeysOf("event.01").Select(k => k.Label));
    }

    private static CommandDefinition Def(string id, CommandLayer[] layers, VirtualKey key, PadControl pad) =>
        new(id, "ไทย-" + id, "EN-" + id, layers, RepeatMode.Once, null, [new KeyChord(key)], new PadChord(PadHold.None, pad));

    [Fact]
    public void Swap_is_refused_when_the_old_key_would_clash_for_the_other_command_in_a_layer_it_alone_lives_in()
    {
        const CommandLayer N = CommandLayer.Normal;
        const CommandLayer P = CommandLayer.OutcomePicker;
        // x is in Normal with A. y is in Normal + Picker with B. z is in Picker with A (no clash with x: different layer).
        var custom = CommandRegistry.Create(
        [
            Def("x", [N], VirtualKey.A, PadControl.A),
            Def("y", [N, P], VirtualKey.B, PadControl.B),
            Def("z", [P], VirtualKey.A, PadControl.X),
        ]);
        Assert.Empty(custom.FindKeyConflicts());
        var attempt = custom.TryRebindKey("x", 0, new KeyChord(VirtualKey.B));
        Assert.Equal(RebindStatus.Conflict, attempt.Status);
        Assert.True(attempt.CanSwap);
        // Swap would hand A to y in Normal + Picker, where z already holds A: refused, nothing changes.
        var refused = custom.Resolve(attempt, RebindChoice.Swap);
        Assert.Equal(RebindStatus.Rejected, refused.Status);
        Assert.Equal(["A"], custom.KeysOf("x").Select(k => k.Label));
        Assert.Equal(["B"], custom.KeysOf("y").Select(k => k.Label));
        Assert.Empty(custom.FindKeyConflicts());
        // Replace still works.
        Assert.Equal(RebindStatus.Applied, custom.Resolve(attempt, RebindChoice.Replace).Status);
        Assert.Empty(custom.FindKeyConflicts());
        Assert.Empty(custom.KeysOf("y"));
    }

    [Fact]
    public void Swap_is_not_offered_when_more_than_one_command_clashes()
    {
        const CommandLayer N = CommandLayer.Normal;
        const CommandLayer M = CommandLayer.MiniPitch;
        // x lives in Normal + MiniPitch; y (Normal) and z (MiniPitch) both hold F, so moving x to F clashes with two commands.
        var custom = CommandRegistry.Create(
        [
            Def("x", [N, M], VirtualKey.A, PadControl.A),
            Def("y", [N], VirtualKey.F, PadControl.B),
            Def("z", [M], VirtualKey.F, PadControl.X),
        ]);
        var both = custom.TryRebindKey("x", 0, new KeyChord(VirtualKey.F));
        Assert.Equal(RebindStatus.Conflict, both.Status);
        Assert.Equal(2, both.Conflicts.Count);
        Assert.False(both.CanSwap);
        Assert.Equal(RebindStatus.Rejected, custom.Resolve(both, RebindChoice.Swap).Status);
        Assert.Equal(["A"], custom.KeysOf("x").Select(k => k.Label));
        Assert.Equal(RebindStatus.Applied, custom.Resolve(both, RebindChoice.Replace).Status);
        Assert.Empty(custom.FindKeyConflicts());
        Assert.Empty(custom.KeysOf("y"));
        Assert.Empty(custom.KeysOf("z"));
    }

    [Fact]
    public void Keys_that_cannot_be_bound_are_invalid()
    {
        var registry = CommandRegistry.CreateDefault();
        Assert.Equal(RebindStatus.Invalid, registry.TryRebindKey("team.a", 0, new KeyChord(VirtualKey.None)).Status);
        Assert.Equal(RebindStatus.Invalid, registry.TryRebindKey("team.a", 0, new KeyChord(VirtualKey.Shift)).Status);
        Assert.Equal(RebindStatus.Invalid, registry.TryRebindKey("team.a", 0, new KeyChord(VirtualKey.ProcessKey)).Status);
        Assert.Equal(RebindStatus.Invalid, registry.TryRebindKey("team.a", 0, new KeyChord((VirtualKey)9999)).Status);
        Assert.Equal(RebindStatus.Invalid, registry.TryRebindKey("nope", 0, Q).Status);
        Assert.Equal(RebindStatus.Invalid, registry.TryRebindKey("team.a", 5, Q).Status);
        Assert.Equal(["Q"], registry.KeysOf("team.a").Select(k => k.Label));
    }

    [Fact]
    public void The_same_key_twice_on_one_command_is_invalid()
    {
        var registry = CommandRegistry.CreateDefault();
        var attempt = registry.TryRebindKey("dialog.move.down", 0, new KeyChord(VirtualKey.Tab));
        Assert.Equal(RebindStatus.Invalid, attempt.Status);
    }

    [Fact]
    public void An_answer_to_an_old_attempt_is_refused_after_the_table_changed()
    {
        var registry = CommandRegistry.CreateDefault();
        var attempt = registry.TryRebindKey("team.a", 0, D1);
        Assert.Equal(RebindStatus.Applied, registry.TryRebindKey("team.b", 0, new KeyChord(VirtualKey.F6)).Status);
        var result = registry.Resolve(attempt, RebindChoice.Replace);
        Assert.Equal(RebindStatus.Rejected, result.Status);
        Assert.Equal(["Q"], registry.KeysOf("team.a").Select(k => k.Label));
    }

    [Fact]
    public void An_extra_key_can_be_added_in_the_slot_after_the_last_and_reset_restores_the_defaults()
    {
        var registry = CommandRegistry.CreateDefault();
        Assert.Equal(RebindStatus.Applied, registry.TryRebindKey("team.a", 1, new KeyChord(VirtualKey.F7)).Status);
        Assert.Equal(["Q", "F7"], registry.KeysOf("team.a").Select(k => k.Label));
        Assert.Equal(RebindStatus.Applied, registry.TryRebindKey("event.01", 0, new KeyChord(VirtualKey.F8)).Status);
        registry.ResetToDefaults();
        Assert.Equal(["Q"], registry.KeysOf("team.a").Select(k => k.Label));
        Assert.Equal(["1"], registry.KeysOf("event.01").Select(k => k.Label));
        Assert.Empty(registry.UnboundCommandIds);
    }

    [Fact]
    public void Swap_an_extra_slot_has_nothing_to_give_back()
    {
        var registry = CommandRegistry.CreateDefault();
        var attempt = registry.TryRebindKey("team.a", 1, D1);
        Assert.Equal(RebindStatus.Conflict, attempt.Status);
        Assert.False(attempt.CanSwap);
    }

    [Fact]
    public void Exporting_and_applying_key_overrides_preserves_rebinds_and_unbound_commands()
    {
        var source = CommandRegistry.CreateDefault();
        Assert.Equal(RebindStatus.Applied, source.TryRebindKey("team.a", 0, new KeyChord(VirtualKey.F5)).Status);
        var clash = source.TryRebindKey("team.b", 0, D1);
        Assert.Equal(RebindStatus.Applied, source.Resolve(clash, RebindChoice.Replace).Status);

        var exported = source.ExportKeyOverrides();
        Assert.Equal(3, exported.Count);
        Assert.Equal(["F5"], exported["team.a"].Select(k => k.Label));
        Assert.Equal(["1"], exported["team.b"].Select(k => k.Label));
        Assert.Empty(exported["event.01"]);

        // event.01 was left unbound by Replace, so it must also be recorded in overrides.
        Assert.Equal(RebindStatus.Applied, source.TryRebindKey("team.b", 0, new KeyChord(VirtualKey.F6)).Status);
        var exportedWithUnbound = source.ExportKeyOverrides();
        Assert.Empty(exportedWithUnbound["event.01"]);

        var restored = CommandRegistry.CreateDefault();
        Assert.True(restored.ApplyKeyOverrides(exportedWithUnbound));
        Assert.Equal(["F5"], restored.KeysOf("team.a").Select(k => k.Label));
        Assert.Equal(["F6"], restored.KeysOf("team.b").Select(k => k.Label));
        Assert.Empty(restored.KeysOf("event.01"));
        Assert.Contains("event.01", restored.UnboundCommandIds);
        Assert.Empty(restored.FindKeyConflicts());
    }

    [Fact]
    public void Conflicting_key_overrides_are_rejected_without_changing_the_registry()
    {
        var registry = CommandRegistry.CreateDefault();
        var beforeRevision = registry.Revision;
        var conflicting = new Dictionary<string, IReadOnlyList<KeyChord>>
        {
            ["team.a"] = [new KeyChord(VirtualKey.F5)],
            ["team.b"] = [new KeyChord(VirtualKey.F5)],
        };
        Assert.False(registry.ApplyKeyOverrides(conflicting));
        Assert.Equal(beforeRevision, registry.Revision);
        Assert.Equal(["Q"], registry.KeysOf("team.a").Select(k => k.Label));
        Assert.Equal(["W"], registry.KeysOf("team.b").Select(k => k.Label));
    }
}
