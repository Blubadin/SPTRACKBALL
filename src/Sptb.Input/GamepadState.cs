namespace Sptb.Input;

/// <summary>The digital buttons of an XInput controller. The values are the <c>XINPUT_GAMEPAD_*</c> bits of the Windows API (F-29: Xbox / XInput only).</summary>
[Flags]
public enum GamepadButtons : ushort
{
    /// <summary>Nothing pressed.</summary>
    None = 0,

    /// <summary>D-pad up.</summary>
    DPadUp = 0x0001,

    /// <summary>D-pad down.</summary>
    DPadDown = 0x0002,

    /// <summary>D-pad left.</summary>
    DPadLeft = 0x0004,

    /// <summary>D-pad right.</summary>
    DPadRight = 0x0008,

    /// <summary>Menu (Start).</summary>
    Menu = 0x0010,

    /// <summary>View (Back).</summary>
    View = 0x0020,

    /// <summary>Left stick pressed in.</summary>
    LeftStickPress = 0x0040,

    /// <summary>Right stick pressed in.</summary>
    RightStickPress = 0x0080,

    /// <summary>Left bumper (LB).</summary>
    LeftBumper = 0x0100,

    /// <summary>Right bumper (RB).</summary>
    RightBumper = 0x0200,

    /// <summary>A.</summary>
    A = 0x1000,

    /// <summary>B.</summary>
    B = 0x2000,

    /// <summary>X.</summary>
    X = 0x4000,

    /// <summary>Y.</summary>
    Y = 0x8000,
}

/// <summary>
/// One reading of the controller, already scaled: triggers 0 to 1, stick axes -1 to 1 (X: right is positive, Y: up is positive; the sign convention of XInput).
/// Nothing here is filtered; the dead zone and thresholds are applied by <see cref="PadDispatcher"/>.
/// </summary>
/// <param name="IsConnected">False when no controller answers. All other fields are then neutral.</param>
/// <param name="PacketNumber">The XInput packet number (changes when the state changes; 0 for a fake pad that does not count).</param>
/// <param name="Buttons">Digital buttons held.</param>
/// <param name="LeftTrigger">Left trigger (LT), 0 to 1.</param>
/// <param name="RightTrigger">Right trigger (RT), 0 to 1.</param>
/// <param name="LeftX">Left stick X.</param>
/// <param name="LeftY">Left stick Y (up is positive).</param>
/// <param name="RightX">Right stick X.</param>
/// <param name="RightY">Right stick Y (up is positive).</param>
public readonly record struct GamepadState(
    bool IsConnected,
    uint PacketNumber,
    GamepadButtons Buttons,
    double LeftTrigger,
    double RightTrigger,
    double LeftX,
    double LeftY,
    double RightX,
    double RightY)
{
    /// <summary>No controller.</summary>
    public static GamepadState Disconnected => default;

    /// <summary>A connected controller with nothing pressed.</summary>
    public static GamepadState Neutral => new(true, 0, GamepadButtons.None, 0, 0, 0, 0, 0, 0);

    /// <summary>True when a button, a trigger or a stick is clearly away from rest (used to decide whether a held pad needs a steady stream of readings).</summary>
    public bool IsActive =>
        IsConnected
        && (Buttons != GamepadButtons.None
            || LeftTrigger > 0.05 || RightTrigger > 0.05
            || Math.Abs(LeftX) > 0.1 || Math.Abs(LeftY) > 0.1 || Math.Abs(RightX) > 0.1 || Math.Abs(RightY) > 0.1);

    /// <summary>Scales the raw XInput values (buttons, 0 to 255 triggers, -32768 to 32767 sticks) to a state.</summary>
    public static GamepadState FromXInput(uint packetNumber, ushort buttons, byte leftTrigger, byte rightTrigger, short thumbLX, short thumbLY, short thumbRX, short thumbRY) =>
        new(
            true,
            packetNumber,
            (GamepadButtons)buttons,
            leftTrigger / 255.0,
            rightTrigger / 255.0,
            Axis(thumbLX),
            Axis(thumbLY),
            Axis(thumbRX),
            Axis(thumbRY));

    private static double Axis(short raw) => Math.Max(-1.0, raw / 32767.0);
}

/// <summary>Reads the controller. Called only from the polling thread, so an implementation need not be thread-safe, but it must not block for long.</summary>
public interface IGamepadSource
{
    /// <summary>Reads the controller now. Returns <see cref="GamepadState.Disconnected"/> when none is connected; never throws for a missing device.</summary>
    GamepadState Read();
}

/// <summary>One reading handed from the polling thread to the UI thread, with the time it was taken.</summary>
/// <param name="State">The reading.</param>
/// <param name="TimestampMs">A monotonic millisecond counter (repeat and scrub timing).</param>
/// <param name="TimestampTicks"><see cref="System.Diagnostics.Stopwatch.GetTimestamp"/> when it was taken (latency is measured from here).</param>
public readonly record struct GamepadSnapshot(GamepadState State, long TimestampMs, long TimestampTicks);
