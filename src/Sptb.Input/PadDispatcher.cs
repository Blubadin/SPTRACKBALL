namespace Sptb.Input;

/// <summary>What the caller knows about the program right now (tagging spec section 1.4 and capsule T09 item 5).</summary>
/// <param name="Layer">The layer the Tag page is in, or null when the Tag page is not the current page (nothing may fire).</param>
/// <param name="WindowActive">The program window has the focus (false while another window, such as a system dialog, has it).</param>
/// <param name="IsTextEntryActive">A text box has the keyboard.</param>
/// <param name="IsImeComposing">An input method (IME) is composing text.</param>
public readonly record struct PadContext(CommandLayer? Layer, bool WindowActive, bool IsTextEntryActive, bool IsImeComposing)
{
    /// <summary>The pad may not fire commands: no Tag page, the window is not active, or somebody is typing (the dialog layer is the one exception to typing).</summary>
    public bool Blocks => Layer is null || !WindowActive || ((IsTextEntryActive || IsImeComposing) && Layer != CommandLayer.Dialog);
}

/// <summary>What happened to a command.</summary>
public enum PadDispatchKind
{
    /// <summary>The control went down: run the command once.</summary>
    Fired = 1,

    /// <summary>A held <see cref="RepeatMode.Repeatable"/> control: run it again.</summary>
    Repeated = 2,

    /// <summary>A pressure command (scrub, slow motion) is held: its value now. Sent for every reading while the control stays down, the first time on the press.</summary>
    Analog = 3,

    /// <summary>A pressure command ended (the control was released, the pad was unplugged, input was blocked or the layer changed).</summary>
    Ended = 4,
}

/// <summary>One thing the pad asks for.</summary>
/// <param name="Kind">What happened.</param>
/// <param name="Command">The command.</param>
/// <param name="Control">The control that caused it.</param>
/// <param name="Pressure">0 to 1: how far the control is pushed after the dead zone (1 for a button). Meaningful for <see cref="PadDispatchKind.Analog"/>.</param>
/// <param name="TimestampMs">Monotonic milliseconds of the reading that caused it.</param>
/// <param name="TimestampTicks">Stopwatch ticks of that reading.</param>
public readonly record struct PadDispatchResult(PadDispatchKind Kind, CommandDefinition Command, PadControl Control, double Pressure, long TimestampMs, long TimestampTicks);

/// <summary>
/// Turns controller readings into commands for the layer the caller says is current (tagging spec sections 1 and 5). Pure logic with the time passed in, so it is testable
/// with a fake pad and no WPF. Not thread-safe: call it from one thread (the UI thread).
/// </summary>
/// <remarks>
/// Rules: a command fires when its control goes down (an edge), never while it stays down, except <see cref="RepeatMode.Repeatable"/> ones (350 ms, then every 70 ms) and
/// pressure commands (<see cref="CommandDefinition.PadPressure"/> or <see cref="RepeatMode.Hold"/>), which report <see cref="PadDispatchKind.Analog"/> on every reading and
/// <see cref="PadDispatchKind.Ended"/> when released. LB / View / Menu held change what the other controls mean; released without another control they do nothing, and View plus
/// Menu together is its own command. A control that is down when the pad appears, or when input stops being blocked, is ignored until it is released.
/// </remarks>
public sealed class PadDispatcher
{
    private static readonly int ControlCount = (int)Enum.GetValues<PadControl>().Max() + 1;
    private static readonly PadControl[] HoldControls = [PadControl.LeftBumper, PadControl.View, PadControl.Menu];

    private readonly CommandRegistry _registry;
    private readonly PadSettings _settings;
    private readonly RepeatTiming _timing;
    private readonly Dictionary<(CommandLayer Layer, PadChord Chord), CommandDefinition> _lookup = [];
    private readonly bool[] _raw = new bool[ControlCount];
    private readonly bool[] _rawPrev = new bool[ControlCount];
    private readonly bool[] _effective = new bool[ControlCount];
    private readonly bool[] _prevEffective = new bool[ControlCount];
    private readonly bool[] _latched = new bool[ControlCount];
    private readonly bool[] _holdUsed = new bool[ControlCount];
    private readonly double[] _pressure = new double[ControlCount];
    private readonly Dictionary<PadControl, ActiveBinding> _active = [];
    private readonly List<PadControl> _scratch = [];
    private readonly List<PadDispatchResult> _results = [];
    private StickDirection _left;
    private StickDirection _right;
    private bool _connected;
    private PadHold _hold;
    private int _padRevision = -1;
    private bool _captureMode;
    private PadChord? _captured;

    /// <summary>Creates a dispatcher over a registry. It follows the pad bindings of the registry: when the user changes them (<see cref="CommandRegistry.PadRevision"/>) the next reading uses the new ones.</summary>
    public PadDispatcher(CommandRegistry registry, PadSettings? settings = null, RepeatTiming? timing = null)
    {
        ArgumentNullException.ThrowIfNull(registry);
        _registry = registry;
        _settings = settings ?? PadSettings.Default;
        if (_settings.Validate() is { } problem) throw new ArgumentException(problem, nameof(settings));
        _timing = timing ?? new RepeatTiming();
        RebuildLookup();
    }

    /// <summary>
    /// While true the dispatcher runs no command: it only watches for the next binding the person makes (a control, with the hold buttons held at that moment, or two hold buttons
    /// together) for the pad settings (T34). Read it with <see cref="TakeCapturedChord"/>. Turning it on ends whatever pressure command was running.
    /// </summary>
    public bool CaptureMode
    {
        get => _captureMode;
        set
        {
            if (_captureMode == value) return;
            _captureMode = value;
            _captured = null;
            _pendingEnds = true;
        }
    }

    /// <summary>The binding captured since the last call (null when none): in <see cref="CaptureMode"/> the first control that went down, with the hold buttons held then.</summary>
    public PadChord? TakeCapturedChord()
    {
        var chord = _captured;
        _captured = null;
        return chord;
    }

    private bool _pendingEnds;

    private void RebuildLookup()
    {
        _lookup.Clear();
        foreach (var command in _registry.Commands)
        {
            if (_registry.PadOf(command.Id) is not { } chord) continue;
            foreach (var layer in command.Layers) _lookup.TryAdd((layer, chord), command);
        }

        _padRevision = _registry.PadRevision;
    }

    /// <summary>True while the last reading was from a connected pad.</summary>
    public bool IsConnected => _connected;

    /// <summary>The hold buttons (LB / View / Menu) held now and counted (a button held when the pad was plugged in, or pressed while input was blocked, is not counted).</summary>
    public PadHold CurrentHold => _hold;

    /// <summary>Processes one reading and returns what to run, in order. The list is reused by the next call: use it before calling again.</summary>
    public IReadOnlyList<PadDispatchResult> Update(in GamepadState state, long timestampMs, long timestampTicks, PadContext context)
    {
        _results.Clear();
        if (_padRevision != _registry.PadRevision)
        {
            // The user changed the pad bindings: what is running under the old ones ends, and a control that is down is not a press of the new binding.
            EndAllActive(timestampMs, timestampTicks);
            RebuildLookup();
        }

        if (_pendingEnds)
        {
            _pendingEnds = false;
            EndAllActive(timestampMs, timestampTicks);
        }

        if (!state.IsConnected)
        {
            Disconnect(timestampMs, timestampTicks);
            return _results;
        }

        var justConnected = !_connected;
        _connected = true;
        ComputeRaw(state);
        for (var i = 0; i < ControlCount; i++)
        {
            if (justConnected && _raw[i]) _latched[i] = true;
            if (_latched[i] && !_raw[i]) _latched[i] = false;
            _effective[i] = _raw[i] && !_latched[i];
        }

        Array.Copy(_raw, _rawPrev, ControlCount);

        if (context.Blocks || context.Layer is not { } layer)
        {
            // Whatever is down now was not pressed while input counted: it must be let go before it can fire.
            for (var i = 0; i < ControlCount; i++)
            {
                if (_effective[i]) _latched[i] = true;
                _effective[i] = false;
            }

            EndAllActive(timestampMs, timestampTicks);
            Array.Clear(_holdUsed);
            Array.Clear(_prevEffective);
            _hold = PadHold.None;
            return _results;
        }

        _hold = HoldOf(_effective);
        foreach (var hold in HoldControls)
        {
            if (!_effective[(int)hold]) _holdUsed[(int)hold] = false;
        }

        UpdateActive(layer, timestampMs, timestampTicks);
        var newHold = false;
        for (var i = 1; i < ControlCount; i++)
        {
            if (!_effective[i] || _prevEffective[i]) continue;
            var control = (PadControl)i;
            if (Array.IndexOf(HoldControls, control) >= 0)
            {
                newHold = true;
                continue;
            }

            // Another control was pressed: the hold buttons that are down have been used and will not start a command on their own.
            foreach (var hold in HoldControls)
            {
                if (_effective[(int)hold]) _holdUsed[(int)hold] = true;
            }

            if (_captureMode)
            {
                _captured ??= new PadChord(_hold, control);
            }
            else if (_lookup.TryGetValue((layer, new PadChord(_hold, control)), out var command))
            {
                Begin(command, control, timestampMs, timestampTicks);
            }
        }

        if (_captureMode && newHold && BitCount(_hold) >= 2 && !AnyHoldUsed())
        {
            _captured ??= new PadChord(_hold, PadControl.None);
            foreach (var hold in HoldControls)
            {
                if (_effective[(int)hold]) _holdUsed[(int)hold] = true;
            }
        }
        else if (!_captureMode && newHold && BitCount(_hold) >= 2 && !AnyHoldUsed() && _lookup.TryGetValue((layer, new PadChord(_hold, PadControl.None)), out var combo))
        {
            _results.Add(new PadDispatchResult(PadDispatchKind.Fired, combo, PadControl.None, 1.0, timestampMs, timestampTicks));
            foreach (var hold in HoldControls)
            {
                if (_effective[(int)hold]) _holdUsed[(int)hold] = true;
            }
        }

        Array.Copy(_effective, _prevEffective, ControlCount);
        return _results;
    }

    private void Begin(CommandDefinition command, PadControl control, long ms, long ticks)
    {
        if (command.PadPressure || command.Repeat == RepeatMode.Hold)
        {
            _active[control] = new ActiveBinding(command, analog: true, nextRepeatAtMs: 0);
            _results.Add(new PadDispatchResult(PadDispatchKind.Analog, command, control, _pressure[(int)control], ms, ticks));
            return;
        }

        _results.Add(new PadDispatchResult(PadDispatchKind.Fired, command, control, _pressure[(int)control], ms, ticks));
        if (command.Repeat == RepeatMode.Repeatable)
        {
            _active[control] = new ActiveBinding(command, analog: false, nextRepeatAtMs: ms + _timing.InitialDelayMs);
        }
    }

    /// <summary>Ends what no longer applies (control released, layer changed), then reports the pressure of the pressure commands and the repeats that are due.</summary>
    private void UpdateActive(CommandLayer layer, long ms, long ticks)
    {
        if (_active.Count == 0) return;
        _scratch.Clear();
        _scratch.AddRange(_active.Keys);
        foreach (var control in _scratch)
        {
            var active = _active[control];
            if (!_effective[(int)control] || !active.Command.Layers.Contains(layer))
            {
                _active.Remove(control);
                if (active.Analog) _results.Add(new PadDispatchResult(PadDispatchKind.Ended, active.Command, control, 0, ms, ticks));
                continue;
            }

            if (active.Analog)
            {
                _results.Add(new PadDispatchResult(PadDispatchKind.Analog, active.Command, control, _pressure[(int)control], ms, ticks));
            }
            else if (ms >= active.NextRepeatAtMs)
            {
                active.NextRepeatAtMs = ms + _timing.IntervalMs;
                _results.Add(new PadDispatchResult(PadDispatchKind.Repeated, active.Command, control, _pressure[(int)control], ms, ticks));
            }
        }
    }

    private void EndAllActive(long ms, long ticks)
    {
        foreach (var (control, active) in _active)
        {
            if (active.Analog) _results.Add(new PadDispatchResult(PadDispatchKind.Ended, active.Command, control, 0, ms, ticks));
        }

        _active.Clear();
    }

    private void Disconnect(long ms, long ticks)
    {
        if (!_connected) return;
        EndAllActive(ms, ticks);
        Array.Clear(_raw);
        Array.Clear(_rawPrev);
        Array.Clear(_effective);
        Array.Clear(_prevEffective);
        Array.Clear(_latched);
        Array.Clear(_holdUsed);
        Array.Clear(_pressure);
        _left = StickDirection.None;
        _right = StickDirection.None;
        _hold = PadHold.None;
        _connected = false;
    }

    private void ComputeRaw(in GamepadState state)
    {
        Array.Clear(_raw);
        Array.Clear(_pressure);
        var b = state.Buttons;
        Button(b, GamepadButtons.A, PadControl.A);
        Button(b, GamepadButtons.B, PadControl.B);
        Button(b, GamepadButtons.X, PadControl.X);
        Button(b, GamepadButtons.Y, PadControl.Y);
        Button(b, GamepadButtons.LeftBumper, PadControl.LeftBumper);
        Button(b, GamepadButtons.RightBumper, PadControl.RightBumper);
        Button(b, GamepadButtons.View, PadControl.View);
        Button(b, GamepadButtons.Menu, PadControl.Menu);
        Button(b, GamepadButtons.DPadUp, PadControl.DPadUp);
        Button(b, GamepadButtons.DPadDown, PadControl.DPadDown);
        Button(b, GamepadButtons.DPadLeft, PadControl.DPadLeft);
        Button(b, GamepadButtons.DPadRight, PadControl.DPadRight);
        Button(b, GamepadButtons.LeftStickPress, PadControl.LeftStickPress);
        Button(b, GamepadButtons.RightStickPress, PadControl.RightStickPress);
        Trigger(state.LeftTrigger, PadControl.LeftTrigger);
        Trigger(state.RightTrigger, PadControl.RightTrigger);
        _left = Stick(_left, state.LeftX, state.LeftY, PadControl.LeftStickLeft, PadControl.LeftStickRight, PadControl.LeftStickUp, PadControl.LeftStickDown);
        _right = Stick(_right, state.RightX, state.RightY, PadControl.RightStickLeft, PadControl.RightStickRight, PadControl.RightStickUp, PadControl.RightStickDown);
    }

    private void Button(GamepadButtons all, GamepadButtons flag, PadControl control)
    {
        if (!all.HasFlag(flag)) return;
        _raw[(int)control] = true;
        _pressure[(int)control] = 1.0;
    }

    private void Trigger(double value, PadControl control)
    {
        var wasDown = _rawPrev[(int)control];
        var down = wasDown ? value >= _settings.TriggerRelease : value >= _settings.TriggerPress;
        if (!down) return;
        _raw[(int)control] = true;
        _pressure[(int)control] = Math.Clamp((value - _settings.TriggerPress) / (1.0 - _settings.TriggerPress), 0.0, 1.0); // 0 at the press point, 1 at the full stroke
    }

    /// <summary>Near a diagonal a stick keeps its direction until the other axis is this much stronger (otherwise jitter flips it at every reading).</summary>
    private const double DirectionMargin = 0.15;

    private StickDirection Stick(StickDirection current, double x, double y, PadControl left, PadControl right, PadControl up, PadControl down)
    {
        var (candidate, candidateValue) = Math.Abs(x) >= Math.Abs(y)
            ? (x < 0 ? StickDirection.Left : StickDirection.Right, Math.Abs(x))
            : (y > 0 ? StickDirection.Up : StickDirection.Down, Math.Abs(y));
        var currentValue = current switch
        {
            StickDirection.Left => Math.Max(0.0, -x),
            StickDirection.Right => Math.Max(0.0, x),
            StickDirection.Up => Math.Max(0.0, y),
            StickDirection.Down => Math.Max(0.0, -y),
            _ => 0.0,
        };

        StickDirection next;
        double value;
        if (current != StickDirection.None && currentValue >= _settings.StickRelease && (candidate == current || candidateValue < _settings.Activation || candidateValue - currentValue < DirectionMargin))
        {
            (next, value) = (current, currentValue);
        }
        else if (candidateValue >= _settings.Activation)
        {
            (next, value) = (candidate, candidateValue);
        }
        else
        {
            return StickDirection.None;
        }

        var control = next switch
        {
            StickDirection.Left => left,
            StickDirection.Right => right,
            StickDirection.Up => up,
            _ => down,
        };
        _raw[(int)control] = true;
        _pressure[(int)control] = Math.Clamp((value - _settings.Deadzone) / (1.0 - _settings.Deadzone), 0.0, 1.0);
        return next;
    }

    private static PadHold HoldOf(bool[] down)
    {
        var hold = PadHold.None;
        if (down[(int)PadControl.LeftBumper]) hold |= PadHold.LeftBumper;
        if (down[(int)PadControl.View]) hold |= PadHold.View;
        if (down[(int)PadControl.Menu]) hold |= PadHold.Menu;
        return hold;
    }

    private bool AnyHoldUsed() => HoldControls.Any(h => _effective[(int)h] && _holdUsed[(int)h]);

    private static int BitCount(PadHold hold) => System.Numerics.BitOperations.PopCount((uint)hold);

    private enum StickDirection
    {
        None = 0,
        Left,
        Right,
        Up,
        Down,
    }

    private sealed class ActiveBinding(CommandDefinition command, bool analog, long nextRepeatAtMs)
    {
        public CommandDefinition Command { get; } = command;

        public bool Analog { get; } = analog;

        public long NextRepeatAtMs { get; set; } = nextRepeatAtMs;
    }
}
