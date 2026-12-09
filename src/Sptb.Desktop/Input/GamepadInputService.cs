using System.Windows.Threading;
using Sptb.Desktop.Pages;
using Sptb.Desktop.Present;
using Sptb.Input;

namespace Sptb.Desktop.Input;

/// <summary>
/// Glue between the controllers and the pages (T09, T34). For each of up to two controllers a polling thread (<see cref="GamepadPoller"/>) reads the pad about 120 times a second and
/// never blocks the UI; each reading that matters is handed to the UI thread, where that controller's own <see cref="PadDispatcher"/> (its own latches, hold buttons and pressure state, so
/// two people pressing at once never disturb each other) turns it into commands for the layer the page on screen is in. The Tag page runs them with the controller's number (its team
/// and draft player); the Present page runs its own few. Commands never run while the window is not active (a system dialog has the focus), a text box has the keyboard, the window is
/// closing, or the page on screen is neither Tag nor Present.
/// </summary>
public sealed class GamepadInputService : IDisposable
{
    private sealed class Lane(int index, PadDispatcher dispatcher)
    {
        public int Index { get; } = index;

        public PadDispatcher Dispatcher { get; } = dispatcher;

        public GamepadPoller? Poller { get; set; }

        public PadHold LastHold { get; set; }

        public bool WasConnected { get; set; }
    }

    private readonly TagPageViewModel _tag;
    private readonly PresentPageViewModel? _present;
    private readonly Func<bool> _isTagPageCurrent;
    private readonly Func<bool> _isPresentPageCurrent;
    private readonly Func<bool> _isWindowActive;
    private readonly Func<bool> _isTextEntryActive;
    private readonly Lane[] _lanes;
    private Dispatcher? _ui;
    private bool _disposed;

    /// <summary>Creates the service. The function arguments are read on the UI thread for every reading.</summary>
    public GamepadInputService(
        TagPageViewModel tag,
        Func<bool> isTagPageCurrent,
        Func<bool> isWindowActive,
        Func<bool> isTextEntryActive,
        PadSettings? settings = null,
        PresentPageViewModel? present = null,
        Func<bool>? isPresentPageCurrent = null)
    {
        ArgumentNullException.ThrowIfNull(tag);
        ArgumentNullException.ThrowIfNull(isTagPageCurrent);
        ArgumentNullException.ThrowIfNull(isWindowActive);
        ArgumentNullException.ThrowIfNull(isTextEntryActive);
        _tag = tag;
        _present = present;
        _isTagPageCurrent = isTagPageCurrent;
        _isPresentPageCurrent = isPresentPageCurrent ?? (() => false);
        _isWindowActive = isWindowActive;
        _isTextEntryActive = isTextEntryActive;
        _lanes = [new Lane(0, new PadDispatcher(tag.Registry, settings)), new Lane(1, new PadDispatcher(tag.Registry, settings))];
    }

    /// <summary>Whether the window may receive pad input: it is the active window and not disabled (the window is disabled while it closes and saves, T32).</summary>
    public static bool WindowAllowsInput(System.Windows.Window window)
    {
        ArgumentNullException.ThrowIfNull(window);
        return window.IsActive && window.IsEnabled;
    }

    /// <summary>True while a controller is connected.</summary>
    public bool IsConnected => _lanes.Any(l => l.Dispatcher.IsConnected);

    /// <summary>True while controller <paramref name="lane"/> (0 or 1) is connected.</summary>
    public bool IsLaneConnected(int lane) => _lanes[lane].Dispatcher.IsConnected;

    /// <summary>The first polling thread's fault, or null (a thread stops on a fault; the keyboard and mouse keep working).</summary>
    public Exception? PollFault => _lanes.Select(l => l.Poller?.Fault).FirstOrDefault(f => f is not null);

    /// <summary>Starts reading <paramref name="source"/> as the only controller on its own thread; commands are run on <paramref name="dispatcher"/>'s thread.</summary>
    public void StartPolling(IGamepadSource source, Dispatcher dispatcher) => StartPolling(source, null, dispatcher);

    /// <summary>Starts reading controller 1 from <paramref name="first"/> and, when given, controller 2 from <paramref name="second"/>, each on its own thread.</summary>
    public void StartPolling(IGamepadSource first, IGamepadSource? second, Dispatcher dispatcher)
    {
        ArgumentNullException.ThrowIfNull(first);
        ArgumentNullException.ThrowIfNull(dispatcher);
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_lanes[0].Poller is not null) return;
        _ui = dispatcher;
        Start(_lanes[0], first);
        if (second is not null) Start(_lanes[1], second);
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        foreach (var lane in _lanes) lane.Poller?.Dispose();
    }

    /// <summary>Runs one reading of controller 1 on the calling (UI) thread: the whole path from state to command, without the thread (tests call this with a fake pad).</summary>
    internal void Process(GamepadSnapshot snapshot) => Process(0, snapshot);

    /// <summary>Runs one reading of controller <paramref name="laneIndex"/> (0 or 1) on the calling (UI) thread.</summary>
    internal void Process(int laneIndex, GamepadSnapshot snapshot)
    {
        if (_disposed) return;
        var lane = _lanes[laneIndex];
        var tagShown = _isTagPageCurrent();
        var presentShown = !tagShown && _present is not null && _isPresentPageCurrent();
        CommandLayer? layer = _tag.IsShutdownStarted
            ? null
            : tagShown ? _tag.PadLayer : presentShown ? CommandLayer.Present : null;
        var context = new PadContext(layer, _isWindowActive(), _isTextEntryActive(), IsImeComposing: false);

        // The gamepad settings wait for a button: the dispatchers then only watch for the binding and run nothing.
        var capturing = tagShown && _tag.IsPadCaptureActive;
        lane.Dispatcher.CaptureMode = capturing;
        var results = lane.Dispatcher.Update(snapshot.State, snapshot.TimestampMs, snapshot.TimestampTicks, context);
        var connected = lane.Dispatcher.IsConnected;
        if (connected && !lane.WasConnected) _tag.OnGamepadConnectionChanged(lane.Index, true);
        foreach (var result in results)
        {
            // The Present page only sees its own commands (plus the end of a scrub it started); what Tag was running when the page changed ends on Tag.
            if (result.Command.Id.StartsWith("present.", StringComparison.Ordinal)) _present?.HandlePadResult(lane.Index, result);
            else _tag.HandlePadResult(lane.Index, result);
        }

        if (capturing && lane.Dispatcher.TakeCapturedChord() is { } chord) _tag.OnPadChordCaptured(lane.Index, chord);

        // A lost pad is reported after its running commands were ended, so the video is paused for good (when no other pad is left).
        if (!connected && lane.WasConnected) _tag.OnGamepadConnectionChanged(lane.Index, false, tagShown);
        lane.WasConnected = connected;

        if (lane.Dispatcher.CurrentHold != lane.LastHold)
        {
            lane.LastHold = lane.Dispatcher.CurrentHold;
            _tag.OnPadHoldChanged(lane.Index, lane.LastHold);
        }
    }

    private void Start(Lane lane, IGamepadSource source)
    {
        lane.Poller = new GamepadPoller(source, () => OnSnapshotsWaiting(lane));
        lane.Poller.Start();
    }

    private void OnSnapshotsWaiting(Lane lane)
    {
        // Polling thread: hand over to the UI thread and nothing else. Normal priority runs before rendering, so the highlight is painted right after the command.
        var ui = _ui;
        if (ui is null || _disposed) return;
        try
        {
            _ = ui.BeginInvoke(DispatcherPriority.Normal, new Action(() => DrainOnUiThread(lane)));
        }
        catch (InvalidOperationException)
        {
            // The dispatcher is shutting down: nothing is left to tag.
        }
    }

    private void DrainOnUiThread(Lane lane)
    {
        if (_disposed) return;
        lane.Poller?.Drain(snapshot => Process(lane.Index, snapshot));
    }
}
