namespace Sptb.Input;

/// <summary>The mode a command is read in (spec section 5). The same key can mean different things in different layers.</summary>
public enum CommandLayer
{
    /// <summary>Normal tagging.</summary>
    Normal = 1,

    /// <summary>The outcome picker after an event button (spec section 3).</summary>
    OutcomePicker = 2,

    /// <summary>The mini pitch for tapping a location (spec section 4).</summary>
    MiniPitch = 3,

    /// <summary>A dialog.</summary>
    Dialog = 4,

    /// <summary>The Present page (T34): watching and picking clips. Never creates an event.</summary>
    Present = 5,
}

/// <summary>What holding the key does (spec section 1.4).</summary>
public enum RepeatMode
{
    /// <summary>Fires once per press; holding does not repeat (edge guard).</summary>
    Once = 1,

    /// <summary>Fires on press, then repeats after the initial delay (350 ms) and then every interval (70 ms).</summary>
    Repeatable = 2,

    /// <summary>Starts on press and ends on release (continuous scrub; pressure is the speed on the pad).</summary>
    Hold = 3,
}

/// <summary>One command of the registry. Immutable; the keys currently bound live in <see cref="CommandRegistry"/>.</summary>
/// <param name="Id">Stable id such as <c>event.01</c>.</param>
/// <param name="NameTh">Thai name (key hints and the pad map read it from here).</param>
/// <param name="NameEn">English name.</param>
/// <param name="Layers">Layers the command is active in.</param>
/// <param name="Repeat">Behaviour when the key is held.</param>
/// <param name="EventSlot">1 to 20 for the event buttons of the current page; null otherwise.</param>
/// <param name="DefaultKeys">Keyboard keys at the start, in slot order.</param>
/// <param name="Pad">Pad binding from the spec table (T09 reads the pad; the data lives here).</param>
/// <param name="PadPressure">True when the pad control is read as pressure (how far it is pushed), not only as pressed: scrub speed and slow motion (spec section 5).</param>
public sealed record CommandDefinition(
    string Id,
    string NameTh,
    string NameEn,
    IReadOnlyList<CommandLayer> Layers,
    RepeatMode Repeat,
    int? EventSlot,
    IReadOnlyList<KeyChord> DefaultKeys,
    PadChord? Pad,
    bool PadPressure = false);
