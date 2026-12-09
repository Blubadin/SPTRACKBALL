using Sptb.Input;

namespace Sptb.Input.Tests;

/// <summary>A fake pad driver for <see cref="PadDispatcher"/>: builds readings, keeps the clock and the context, and returns what each reading did.</summary>
internal sealed class PadHarness
{
    private long _ms = 1000;

    /// <summary>Creates the harness. By default the pad is plugged in and resting (one neutral reading already seen); pass <paramref name="connected"/> false to start with no reading.</summary>
    public PadHarness(CommandRegistry? registry = null, PadSettings? settings = null, bool connected = true)
    {
        Registry = registry ?? CommandRegistry.CreateDefault();
        Dispatcher = new PadDispatcher(Registry, settings);
        if (connected) Step(GamepadState.Neutral);
    }

    public CommandRegistry Registry { get; }

    public PadDispatcher Dispatcher { get; }

    public CommandLayer? Layer { get; set; } = CommandLayer.Normal;

    public bool WindowActive { get; set; } = true;

    public bool TextEntry { get; set; }

    public long Ms => _ms;

    public PadContext Context => new(Layer, WindowActive, TextEntry, false);

    /// <summary>Feeds one reading <paramref name="advanceMs"/> after the previous one.</summary>
    public List<PadDispatchResult> Step(GamepadState state, long advanceMs = 8)
    {
        _ms += advanceMs;
        return [.. Dispatcher.Update(state, _ms, _ms * 10_000, Context)];
    }

    /// <summary>Feeds the same reading every <paramref name="stepMs"/> for <paramref name="durationMs"/> and returns everything it did.</summary>
    public List<PadDispatchResult> Hold(GamepadState state, long durationMs, long stepMs = 8)
    {
        var all = new List<PadDispatchResult>();
        for (long t = 0; t < durationMs; t += stepMs)
        {
            all.AddRange(Step(state, stepMs));
        }

        return all;
    }

    public static GamepadState Pressed(GamepadButtons buttons) => GamepadState.Neutral with { Buttons = buttons };

    public static GamepadState Stick(double leftX = 0, double leftY = 0, double rightX = 0, double rightY = 0, GamepadButtons buttons = GamepadButtons.None) =>
        GamepadState.Neutral with { LeftX = leftX, LeftY = leftY, RightX = rightX, RightY = rightY, Buttons = buttons };

    public static GamepadState Triggers(double left = 0, double right = 0, GamepadButtons buttons = GamepadButtons.None) =>
        GamepadState.Neutral with { LeftTrigger = left, RightTrigger = right, Buttons = buttons };

    /// <summary>The ids of the commands that fired or repeated.</summary>
    public static string[] FiredIds(IEnumerable<PadDispatchResult> results) =>
        [.. results.Where(r => r.Kind is PadDispatchKind.Fired or PadDispatchKind.Repeated).Select(r => r.Command.Id)];

    /// <summary>The ids of the commands that fired once (not repeats).</summary>
    public static string[] FirstFiredIds(IEnumerable<PadDispatchResult> results) =>
        [.. results.Where(r => r.Kind == PadDispatchKind.Fired).Select(r => r.Command.Id)];

    /// <summary>Releases everything.</summary>
    public List<PadDispatchResult> Release() => Step(GamepadState.Neutral);

    /// <summary>
    /// Presses a spec label such as <c>LB+A</c>, <c>View+Menu</c>, <c>LStickLeft</c> or <c>RT</c> in the order a person would (holds first, one per reading), keeps it down for
    /// <paramref name="holdMs"/>, and returns the results of the press (not of the release). The state is left pressed; call <see cref="Release"/> to let go.
    /// </summary>
    public List<PadDispatchResult> Press(string label, long holdMs = 24)
    {
        var parts = label.Split('+');
        var holds = parts.Where(IsHoldName).Select(p => p switch { "LB" => GamepadButtons.LeftBumper, "View" => GamepadButtons.View, _ => GamepadButtons.Menu }).ToList();
        var others = parts.Where(p => !IsHoldName(p)).ToList();
        PadControlSpec? control = others.Count == 1 ? PadControlSpec.Parse(others[0]) : null;

        var results = new List<PadDispatchResult>();
        var held = GamepadButtons.None;
        foreach (var hold in holds)
        {
            held |= hold;
            results.AddRange(Step(Pressed(held), 16));
        }

        if (control is { } c)
        {
            results.AddRange(Step(c.Apply(held), 16));
            if (holdMs > 0) results.AddRange(Hold(c.Apply(held), holdMs));
        }

        _lastHeld = held;
        return results;
    }

    private static bool IsHoldName(string name) => name is "LB" or "View" or "Menu";

    private GamepadButtons _lastHeld;

    /// <summary>The last pressed label, released control first then the holds, one reading each. Returns everything the releases did.</summary>
    public List<PadDispatchResult> ReleaseLast()
    {
        var results = new List<PadDispatchResult>();
        results.AddRange(Step(Pressed(_lastHeld), 16));
        results.AddRange(Release());
        _lastHeld = GamepadButtons.None;
        return results;
    }
}

/// <summary>A pad control from a spec label.</summary>
internal readonly record struct PadControlSpec(GamepadButtons Button, int Trigger, int StickSide, double X, double Y)
{
    public static PadControlSpec Parse(string name) => name switch
    {
        "A" => new(GamepadButtons.A, 0, 0, 0, 0),
        "B" => new(GamepadButtons.B, 0, 0, 0, 0),
        "X" => new(GamepadButtons.X, 0, 0, 0, 0),
        "Y" => new(GamepadButtons.Y, 0, 0, 0, 0),
        "RB" => new(GamepadButtons.RightBumper, 0, 0, 0, 0),
        "DPadUp" => new(GamepadButtons.DPadUp, 0, 0, 0, 0),
        "DPadDown" => new(GamepadButtons.DPadDown, 0, 0, 0, 0),
        "DPadLeft" => new(GamepadButtons.DPadLeft, 0, 0, 0, 0),
        "DPadRight" => new(GamepadButtons.DPadRight, 0, 0, 0, 0),
        "LStickPress" => new(GamepadButtons.LeftStickPress, 0, 0, 0, 0),
        "RStickPress" => new(GamepadButtons.RightStickPress, 0, 0, 0, 0),
        "LT" => new(GamepadButtons.None, 1, 0, 0, 0),
        "RT" => new(GamepadButtons.None, 2, 0, 0, 0),
        "LStickLeft" => new(GamepadButtons.None, 0, 1, -1, 0),
        "LStickRight" => new(GamepadButtons.None, 0, 1, 1, 0),
        "LStickUp" => new(GamepadButtons.None, 0, 1, 0, 1),
        "LStickDown" => new(GamepadButtons.None, 0, 1, 0, -1),
        "RStickLeft" => new(GamepadButtons.None, 0, 2, -1, 0),
        "RStickRight" => new(GamepadButtons.None, 0, 2, 1, 0),
        "RStickUp" => new(GamepadButtons.None, 0, 2, 0, 1),
        "RStickDown" => new(GamepadButtons.None, 0, 2, 0, -1),
        _ => throw new ArgumentException($"Unknown pad control {name}.", nameof(name)),
    };

    /// <summary>The reading with this control fully pushed on top of the held buttons.</summary>
    public GamepadState Apply(GamepadButtons held)
    {
        var state = PadHarness.Pressed(held | Button);
        if (Trigger == 1) state = state with { LeftTrigger = 1.0 };
        if (Trigger == 2) state = state with { RightTrigger = 1.0 };
        if (StickSide == 1) state = state with { LeftX = X, LeftY = Y };
        if (StickSide == 2) state = state with { RightX = X, RightY = Y };
        return state;
    }
}
