namespace Sptb.Input;

/// <summary>What the caller knows about the keyboard focus right now (spec section 1.4).</summary>
/// <param name="IsTextEntryActive">A text box (or any text-entry control) has the keyboard.</param>
/// <param name="IsImeComposing">An input method (IME) is composing text.</param>
/// <param name="IsModalDialogOpen">A modal dialog is open.</param>
public readonly record struct InputState(bool IsTextEntryActive, bool IsImeComposing, bool IsModalDialogOpen)
{
    /// <summary>Nothing blocks commands.</summary>
    public static InputState Idle => new(false, false, false);
}

/// <summary>Timing of a held <see cref="RepeatMode.Repeatable"/> command (spec section 1.4).</summary>
/// <param name="InitialDelayMs">Wait before the first repeat.</param>
/// <param name="IntervalMs">Gap between repeats after that.</param>
public sealed record RepeatTiming(long InitialDelayMs = 350, long IntervalMs = 70);

/// <summary>What the dispatcher decided.</summary>
public enum DispatchStatus
{
    /// <summary>Run the command (first press).</summary>
    Fired = 1,

    /// <summary>Run the command again (a held Repeatable command).</summary>
    Repeated = 2,

    /// <summary>The key of a <see cref="RepeatMode.Hold"/> command was released: stop it.</summary>
    HoldEnded = 3,

    /// <summary>Do nothing; see <see cref="DispatchResult.Reason"/>.</summary>
    Ignored = 4,
}

/// <summary>Why a key did nothing.</summary>
public enum IgnoreReason
{
    /// <summary>It did something.</summary>
    None = 0,

    /// <summary>The key means nothing in this layer.</summary>
    NoBinding = 1,

    /// <summary>Held key (auto-repeat) of a command that does not repeat, or a repeat that is not due yet.</summary>
    AutoRepeat = 2,

    /// <summary>A text box has the keyboard.</summary>
    TextEntry = 3,

    /// <summary>An IME is composing, or the key is an IME key.</summary>
    Ime = 4,

    /// <summary>A modal dialog is open and the layer is not the dialog layer.</summary>
    DialogOpen = 5,

    /// <summary>A key release that ends nothing.</summary>
    KeyUp = 6,
}

/// <summary>Result of one key event.</summary>
/// <param name="Status">What to do.</param>
/// <param name="Command">The command, when there is one.</param>
/// <param name="Reason">Why nothing ran (None when something did).</param>
/// <param name="Handled">True when the key belongs to a command: the UI must mark the key event handled so a focused button does not also react
/// (a WPF button clicks on Space key-up). Also true for an unbound Space outside the dialog layer. False when the key must go on to the focused control (typing, IME, dialog open, other unbound keys).</param>
public readonly record struct DispatchResult(DispatchStatus Status, CommandDefinition? Command, IgnoreReason Reason, bool Handled);

/// <summary>
/// Turns key events into commands for the layer the caller says is current (tagging spec sections 1.4 and 5). Pure logic: the caller passes the time
/// (a monotonic millisecond counter), so it is testable without WPF or timers. Windows sends repeated key-down events while a key is held; a repeat
/// never fires a Once command, and a Repeatable command repeats only when its delay or interval has passed.
/// </summary>
public sealed class KeyDispatcher
{
    private readonly CommandRegistry _registry;
    private readonly RepeatTiming _timing;
    private readonly Dictionary<VirtualKey, Held> _held = [];

    /// <summary>Creates a dispatcher over a registry. Rebinding in the registry takes effect on the next press.</summary>
    public KeyDispatcher(CommandRegistry registry, RepeatTiming? timing = null)
    {
        ArgumentNullException.ThrowIfNull(registry);
        _registry = registry;
        _timing = timing ?? new RepeatTiming();
    }

    /// <summary>A key went down. <paramref name="isRepeat"/> is the OS auto-repeat flag; a second down without a release counts as a repeat too.</summary>
    public DispatchResult KeyDown(VirtualKey key, KeyModifiers modifiers, long timestampMs, CommandLayer layer, InputState state, bool isRepeat)
    {
        if (_held.TryGetValue(key, out var held)) return Repeat(held, timestampMs);

        var chord = new KeyChord(key, modifiers);
        var reason = Suppression(key, layer, state);
        var command = reason == IgnoreReason.None ? _registry.Resolve(layer, chord) : null;
        if (reason == IgnoreReason.None && command is null) reason = IgnoreReason.NoBinding;

        // Space is swallowed even where it means nothing (a WPF button would click on Space key-up), except in a dialog, which owns its own Space.
        var swallow = command is not null || (key == VirtualKey.Space && reason == IgnoreReason.NoBinding && layer != CommandLayer.Dialog);

        if (isRepeat)
        {
            // A repeat whose first press we never saw (focus came back while the key was down): never fire, but do not leak it to a button.
            return new DispatchResult(DispatchStatus.Ignored, null, reason == IgnoreReason.None ? IgnoreReason.AutoRepeat : reason, swallow);
        }

        _held[key] = new Held(command, timestampMs + _timing.InitialDelayMs, reason, swallow);
        return command is null
            ? new DispatchResult(DispatchStatus.Ignored, null, reason, swallow)
            : new DispatchResult(DispatchStatus.Fired, command, IgnoreReason.None, true);
    }

    /// <summary>A key was released. Ends a Hold command; always forgets the key so the next press fires again.</summary>
    public DispatchResult KeyUp(VirtualKey key)
    {
        if (!_held.Remove(key, out var held)) return new DispatchResult(DispatchStatus.Ignored, null, IgnoreReason.KeyUp, false);
        if (held.Command is { Repeat: RepeatMode.Hold } hold) return new DispatchResult(DispatchStatus.HoldEnded, hold, IgnoreReason.None, true);
        return new DispatchResult(DispatchStatus.Ignored, held.Command, IgnoreReason.KeyUp, held.Handled);
    }

    /// <summary>The window lost focus or a dialog opened: forget every held key and return the Hold commands that must stop.</summary>
    public IReadOnlyList<CommandDefinition> ReleaseAll()
    {
        var ended = _held.Values.Where(h => h.Command is { Repeat: RepeatMode.Hold }).Select(h => h.Command!).ToArray();
        _held.Clear();
        return ended;
    }

    private DispatchResult Repeat(Held held, long now)
    {
        if (held.Command is null) return new DispatchResult(DispatchStatus.Ignored, null, held.Reason, held.Handled);
        if (held.Command.Repeat == RepeatMode.Repeatable && now >= held.NextRepeatAtMs)
        {
            held.NextRepeatAtMs = now + _timing.IntervalMs;
            return new DispatchResult(DispatchStatus.Repeated, held.Command, IgnoreReason.None, true);
        }

        return new DispatchResult(DispatchStatus.Ignored, held.Command, IgnoreReason.AutoRepeat, true);
    }

    private static IgnoreReason Suppression(VirtualKey key, CommandLayer layer, InputState state)
    {
        if (key == VirtualKey.ProcessKey || state.IsImeComposing) return IgnoreReason.Ime;
        if (state.IsTextEntryActive) return IgnoreReason.TextEntry;
        if (state.IsModalDialogOpen && layer != CommandLayer.Dialog) return IgnoreReason.DialogOpen;
        return IgnoreReason.None;
    }

    private sealed class Held(CommandDefinition? command, long nextRepeatAtMs, IgnoreReason reason, bool handled)
    {
        public CommandDefinition? Command { get; } = command;

        public long NextRepeatAtMs { get; set; } = nextRepeatAtMs;

        public IgnoreReason Reason { get; } = reason;

        public bool Handled { get; } = handled;
    }
}
