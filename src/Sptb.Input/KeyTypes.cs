namespace Sptb.Input;

/// <summary>
/// Windows virtual-key codes (the numbers of <c>VK_*</c>). Bindings use these, not characters, so the same physical key works on an English and a Thai
/// Kedmanee keyboard. This type does not depend on WPF: the UI converts <c>KeyInterop.VirtualKeyFromKey</c> to it.
/// </summary>
public enum VirtualKey
{
    /// <summary>No key.</summary>
    None = 0,
    Back = 0x08,
    Tab = 0x09,
    Enter = 0x0D,
    /// <summary>Shift by itself (cannot be bound).</summary>
    Shift = 0x10,
    /// <summary>Ctrl by itself (cannot be bound).</summary>
    Control = 0x11,
    /// <summary>Alt by itself (cannot be bound).</summary>
    Alt = 0x12,
    Escape = 0x1B,
    Space = 0x20,
    PageUp = 0x21,
    PageDown = 0x22,
    End = 0x23,
    Home = 0x24,
    Left = 0x25,
    Up = 0x26,
    Right = 0x27,
    Down = 0x28,
    Insert = 0x2D,
    Delete = 0x2E,
    D0 = 0x30,
    D1 = 0x31,
    D2 = 0x32,
    D3 = 0x33,
    D4 = 0x34,
    D5 = 0x35,
    D6 = 0x36,
    D7 = 0x37,
    D8 = 0x38,
    D9 = 0x39,
    A = 0x41,
    B = 0x42,
    C = 0x43,
    D = 0x44,
    E = 0x45,
    F = 0x46,
    G = 0x47,
    H = 0x48,
    I = 0x49,
    J = 0x4A,
    K = 0x4B,
    L = 0x4C,
    M = 0x4D,
    N = 0x4E,
    O = 0x4F,
    P = 0x50,
    Q = 0x51,
    R = 0x52,
    S = 0x53,
    T = 0x54,
    U = 0x55,
    V = 0x56,
    W = 0x57,
    X = 0x58,
    Y = 0x59,
    Z = 0x5A,
    LeftWindows = 0x5B,
    RightWindows = 0x5C,
    NumPad0 = 0x60,
    NumPad1 = 0x61,
    NumPad2 = 0x62,
    NumPad3 = 0x63,
    NumPad4 = 0x64,
    NumPad5 = 0x65,
    NumPad6 = 0x66,
    NumPad7 = 0x67,
    NumPad8 = 0x68,
    NumPad9 = 0x69,
    F1 = 0x70,
    F2 = 0x71,
    F3 = 0x72,
    F4 = 0x73,
    F5 = 0x74,
    F6 = 0x75,
    F7 = 0x76,
    F8 = 0x77,
    F9 = 0x78,
    F10 = 0x79,
    F11 = 0x7A,
    F12 = 0x7B,
    LeftShift = 0xA0,
    RightShift = 0xA1,
    LeftControl = 0xA2,
    RightControl = 0xA3,
    LeftAlt = 0xA4,
    RightAlt = 0xA5,
    /// <summary>The ; key on a US layout.</summary>
    Oem1 = 0xBA,
    OemPlus = 0xBB,
    OemComma = 0xBC,
    OemMinus = 0xBD,
    OemPeriod = 0xBE,
    /// <summary>The / key on a US layout.</summary>
    Oem2 = 0xBF,
    /// <summary>The backtick key on a US layout.</summary>
    Oem3 = 0xC0,
    /// <summary>The [ key on a US layout.</summary>
    Oem4 = 0xDB,
    /// <summary>The backslash key on a US layout.</summary>
    Oem5 = 0xDC,
    /// <summary>The ] key on a US layout.</summary>
    Oem6 = 0xDD,
    /// <summary>The apostrophe key on a US layout.</summary>
    Oem7 = 0xDE,
    /// <summary>Key swallowed by an input method (IME). Never a command.</summary>
    ProcessKey = 0xE5,
}

/// <summary>Modifier keys held with a key.</summary>
[Flags]
public enum KeyModifiers
{
    /// <summary>No modifier.</summary>
    None = 0,

    /// <summary>Shift.</summary>
    Shift = 1,

    /// <summary>Ctrl.</summary>
    Control = 2,

    /// <summary>Alt.</summary>
    Alt = 4,
}

/// <summary>A key plus modifiers. Matching is exact: Shift+1 is not 1.</summary>
/// <param name="Key">The virtual key.</param>
/// <param name="Modifiers">The modifiers held.</param>
public readonly record struct KeyChord(VirtualKey Key, KeyModifiers Modifiers = KeyModifiers.None)
{
    /// <summary>Stable text such as <c>Ctrl+Z</c>, <c>Shift+1</c>, <c>F2</c> (shown on key hints, stored in template buttons).</summary>
    public string Label
    {
        get
        {
            var parts = new List<string>(4);
            if (Modifiers.HasFlag(KeyModifiers.Control)) parts.Add("Ctrl");
            if (Modifiers.HasFlag(KeyModifiers.Shift)) parts.Add("Shift");
            if (Modifiers.HasFlag(KeyModifiers.Alt)) parts.Add("Alt");
            parts.Add(KeyName(Key));
            return string.Join('+', parts);
        }
    }

    /// <summary>True for a key that can be bound: a defined key that is not a modifier or an IME key.</summary>
    public bool IsBindable =>
        Key != VirtualKey.None && Enum.IsDefined(Key) && !IsModifierOnly(Key) && Key != VirtualKey.ProcessKey;

    internal static bool IsModifierOnly(VirtualKey key) => key is VirtualKey.Shift or VirtualKey.Control or VirtualKey.Alt
        or VirtualKey.LeftShift or VirtualKey.RightShift or VirtualKey.LeftControl or VirtualKey.RightControl or VirtualKey.LeftAlt or VirtualKey.RightAlt
        or VirtualKey.LeftWindows or VirtualKey.RightWindows;

    private static string KeyName(VirtualKey key) => key switch
    {
        >= VirtualKey.D0 and <= VirtualKey.D9 => ((char)('0' + (key - VirtualKey.D0))).ToString(),
        >= VirtualKey.A and <= VirtualKey.Z => ((char)('A' + (key - VirtualKey.A))).ToString(),
        >= VirtualKey.NumPad0 and <= VirtualKey.NumPad9 => "Num" + (char)('0' + (key - VirtualKey.NumPad0)),
        VirtualKey.Escape => "Esc",
        VirtualKey.Back => "Backspace",
        VirtualKey.OemComma => ",",
        VirtualKey.OemPeriod => ".",
        VirtualKey.OemPlus => "=",
        VirtualKey.OemMinus => "-",
        VirtualKey.Oem1 => ";",
        VirtualKey.Oem2 => "/",
        VirtualKey.Oem3 => "`",
        VirtualKey.Oem4 => "[",
        VirtualKey.Oem5 => "\\",
        VirtualKey.Oem6 => "]",
        VirtualKey.Oem7 => "'",
        _ => key.ToString(),
    };
}

/// <summary>A controller button or stick direction (XInput names; F-29). Reading the pad is T09; this is only the data of the table.</summary>
public enum PadControl
{
    /// <summary>No control (used when a chord is only a combination of hold buttons).</summary>
    None = 0,
    A,
    B,
    X,
    Y,
    LeftBumper,
    RightBumper,
    View,
    Menu,
    DPadUp,
    DPadDown,
    DPadLeft,
    DPadRight,
    LeftStickPress,
    RightStickPress,
    LeftTrigger,
    RightTrigger,
    LeftStickLeft,
    LeftStickRight,
    LeftStickUp,
    LeftStickDown,
    RightStickLeft,
    RightStickRight,
    RightStickUp,
    RightStickDown,
}

/// <summary>Buttons held to change what the next control means (spec section 5, "ลำดับการกดซ้อน").</summary>
[Flags]
public enum PadHold
{
    /// <summary>Nothing held.</summary>
    None = 0,

    /// <summary>Left bumper (LB).</summary>
    LeftBumper = 1,

    /// <summary>View button.</summary>
    View = 2,

    /// <summary>Menu button.</summary>
    Menu = 4,
}

/// <summary>A pad binding: hold buttons plus one control. Data only; T09 reads the pad.</summary>
/// <param name="Hold">Buttons held.</param>
/// <param name="Control">The control pressed or moved.</param>
public readonly record struct PadChord(PadHold Hold, PadControl Control)
{
    /// <summary>Stable text such as <c>A</c>, <c>LB+A</c>, <c>View+Menu</c>.</summary>
    public string Label
    {
        get
        {
            var parts = new List<string>(3);
            if (Hold.HasFlag(PadHold.LeftBumper)) parts.Add("LB");
            if (Hold.HasFlag(PadHold.View)) parts.Add("View");
            if (Hold.HasFlag(PadHold.Menu)) parts.Add("Menu");
            if (Control != PadControl.None) parts.Add(ControlName(Control));
            return string.Join('+', parts);
        }
    }

    /// <summary>
    /// True when the pad can really produce this binding (T34): a control other than the hold buttons themselves (LB, View and Menu are held to change what the next control
    /// means, so on their own they start nothing), or at least two hold buttons together (such as View+Menu).
    /// </summary>
    public bool IsBindable
    {
        get
        {
            if (Control is PadControl.LeftBumper or PadControl.View or PadControl.Menu) return false;
            if (Control == PadControl.None) return System.Numerics.BitOperations.PopCount((uint)Hold) >= 2;
            return true;
        }
    }

    /// <summary>Reads the text of <see cref="Label"/> back (<c>A</c>, <c>LB+A</c>, <c>View+Menu</c>, <c>LStickLeft</c>). Returns false for anything else, and for a chord that is not <see cref="IsBindable"/>.</summary>
    public static bool TryParse(string? text, out PadChord chord)
    {
        chord = default;
        if (string.IsNullOrWhiteSpace(text)) return false;
        var hold = PadHold.None;
        var control = PadControl.None;
        var parts = text.Split('+');
        for (var i = 0; i < parts.Length; i++)
        {
            var part = parts[i].Trim();
            var holdPart = part switch { "LB" => PadHold.LeftBumper, "View" => PadHold.View, "Menu" => PadHold.Menu, _ => PadHold.None };
            if (holdPart != PadHold.None)
            {
                if (hold.HasFlag(holdPart)) return false;
                hold |= holdPart;
                continue;
            }

            if (i != parts.Length - 1 || !TryControl(part, out control)) return false;
        }

        var candidate = new PadChord(hold, control);
        if (!candidate.IsBindable) return false;
        chord = candidate;
        return true;
    }

    private static bool TryControl(string name, out PadControl control)
    {
        foreach (var candidate in Enum.GetValues<PadControl>())
        {
            if (candidate is PadControl.None or PadControl.LeftBumper or PadControl.View or PadControl.Menu) continue;
            if (string.Equals(ControlName(candidate), name, StringComparison.Ordinal))
            {
                control = candidate;
                return true;
            }
        }

        control = PadControl.None;
        return false;
    }

    private static string ControlName(PadControl control) => control switch
    {
        PadControl.LeftBumper => "LB",
        PadControl.RightBumper => "RB",
        PadControl.LeftStickPress => "LStickPress",
        PadControl.RightStickPress => "RStickPress",
        PadControl.LeftTrigger => "LT",
        PadControl.RightTrigger => "RT",
        PadControl.LeftStickLeft => "LStickLeft",
        PadControl.LeftStickRight => "LStickRight",
        PadControl.LeftStickUp => "LStickUp",
        PadControl.LeftStickDown => "LStickDown",
        PadControl.RightStickLeft => "RStickLeft",
        PadControl.RightStickRight => "RStickRight",
        PadControl.RightStickUp => "RStickUp",
        PadControl.RightStickDown => "RStickDown",
        _ => control.ToString(),
    };
}
