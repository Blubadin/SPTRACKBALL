using System.Windows.Threading;
using Sptb.Desktop.Pages;
using Sptb.Input;

namespace Sptb.Desktop.Input;

/// <summary>
/// Glue between the controller and the Tag page (T09). A polling thread (<see cref="GamepadPoller"/>) reads the pad about 120 times a second and never blocks the UI; each
/// reading that matters is handed to the UI thread, where <see cref="PadDispatcher"/> turns it into commands for the layer the Tag page is in and the Tag page runs them.
/// Commands never run while the window is not active (a system dialog has the focus), a text box has the keyboard, or the Tag page is not the page on screen.
/// </summary>
public sealed class GamepadInputService : IDisposable
{
    private readonly TagPageViewModel _tag;
    private readonly Func<bool> _isTagPageCurrent;
    private readonly Func<bool> _isWindowActive;
    private readonly Func<bool> _isTextEntryActive;
    private readonly PadDispatcher _dispatcher;
    private GamepadPoller? _poller;
    private Dispatcher? _ui;
    private PadHold _lastHold;
    private bool _wasConnected;
    private bool _disposed;

    /// <summary>Creates the service. The function arguments are read on the UI thread for every reading.</summary>
    public GamepadInputService(TagPageViewModel tag, Func<bool> isTagPageCurrent, Func<bool> isWindowActive, Func<bool> isTextEntryActive, PadSettings? settings = null)
    {
        ArgumentNullException.ThrowIfNull(tag);
        ArgumentNullException.ThrowIfNull(isTagPageCurrent);
        ArgumentNullException.ThrowIfNull(isWindowActive);
        ArgumentNullException.ThrowIfNull(isTextEntryActive);
        _tag = tag;
        _isTagPageCurrent = isTagPageCurrent;
        _isWindowActive = isWindowActive;
        _isTextEntryActive = isTextEntryActive;
        _dispatcher = new PadDispatcher(tag.Registry, settings);
    }

    /// <summary>Whether the window may receive pad input: it is the active window and not disabled (the window is disabled while it closes and saves, T32).</summary>
    public static bool WindowAllowsInput(System.Windows.Window window)
    {
        ArgumentNullException.ThrowIfNull(window);
        return window.IsActive && window.IsEnabled;
    }

    /// <summary>True while a controller is connected.</summary>
    public bool IsConnected => _dispatcher.IsConnected;

    /// <summary>The polling thread's fault, or null (the thread stops on a fault; the keyboard and mouse keep working).</summary>
    public Exception? PollFault => _poller?.Fault;

    /// <summary>Starts reading <paramref name="source"/> on its own thread; commands are run on <paramref name="dispatcher"/>'s thread.</summary>
    public void StartPolling(IGamepadSource source, Dispatcher dispatcher)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(dispatcher);
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_poller is not null) return;
        _ui = dispatcher;
        _poller = new GamepadPoller(source, OnSnapshotsWaiting);
        _poller.Start();
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _poller?.Dispose();
    }

    /// <summary>Runs one reading on the calling (UI) thread: the whole path from state to command, without the thread (tests call this with a fake pad).</summary>
    internal void Process(GamepadSnapshot snapshot)
    {
        if (_disposed) return;
        var tagShown = _isTagPageCurrent();
        var context = new PadContext(tagShown && !_tag.IsShutdownStarted ? _tag.PadLayer : null, _isWindowActive(), _isTextEntryActive(), IsImeComposing: false);
        var results = _dispatcher.Update(snapshot.State, snapshot.TimestampMs, snapshot.TimestampTicks, context);
        var connected = _dispatcher.IsConnected;
        if (connected && !_wasConnected) _tag.OnGamepadConnectionChanged(true);
        foreach (var result in results) _tag.HandlePadResult(result);

        // A lost pad is reported after its running commands were ended, so the video is paused for good.
        if (!connected && _wasConnected) _tag.OnGamepadConnectionChanged(false, tagShown);
        _wasConnected = connected;

        if (_dispatcher.CurrentHold != _lastHold)
        {
            _lastHold = _dispatcher.CurrentHold;
            _tag.OnPadHoldChanged(_lastHold);
        }
    }

    private void OnSnapshotsWaiting()
    {
        // Polling thread: hand over to the UI thread and nothing else. Normal priority runs before rendering, so the highlight is painted right after the command.
        var ui = _ui;
        if (ui is null || _disposed) return;
        try
        {
            _ = ui.BeginInvoke(DispatcherPriority.Normal, new Action(DrainOnUiThread));
        }
        catch (InvalidOperationException)
        {
            // The dispatcher is shutting down: nothing is left to tag.
        }
    }

    private void DrainOnUiThread()
    {
        if (_disposed) return;
        _poller?.Drain(Process);
    }
}
