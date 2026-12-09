using System.Collections.Concurrent;
using System.Diagnostics;

namespace Sptb.Input;

/// <summary>
/// Reads an <see cref="IGamepadSource"/> about 120 times a second on its own thread and queues a <see cref="GamepadSnapshot"/> whenever the state changes (and a steady stream
/// while a control is held, so repeats and scrubbing keep running). The UI thread is told with <c>signal</c> and takes the snapshots with <see cref="Drain"/>; this thread
/// never touches the UI. A pad that disappears for less than <see cref="DisconnectGraceMs"/> is not reported as unplugged.
/// </summary>
public sealed class GamepadPoller : IDisposable
{
    /// <summary>While a control is held and nothing changes, a snapshot is still queued this often (milliseconds).</summary>
    public const int KeepAliveMs = 16;

    private readonly IGamepadSource _source;
    private readonly Action _signal;
    private readonly long _intervalTicks;
    private readonly ConcurrentQueue<GamepadSnapshot> _queue = new();
    private readonly CancellationTokenSource _stop = new();
    private Thread? _thread;
    private int _signalled;
    private int _disposed;
    private volatile Exception? _fault;

    /// <summary>Creates a poller. <paramref name="signal"/> is called on the polling thread when snapshots are waiting; it must only hand work to the UI thread.</summary>
    public GamepadPoller(IGamepadSource source, Action signal, int pollHz = 120, int disconnectGraceMs = 100)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(signal);
        ArgumentOutOfRangeException.ThrowIfLessThan(pollHz, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(disconnectGraceMs, 0);
        _source = source;
        _signal = signal;
        _intervalTicks = Stopwatch.Frequency / pollHz;
        DisconnectGraceMs = disconnectGraceMs;
    }

    /// <summary>How long a missing pad must stay missing before it counts as unplugged.</summary>
    public int DisconnectGraceMs { get; }

    /// <summary>The exception that stopped the polling thread, or null.</summary>
    public Exception? Fault => _fault;

    /// <summary>Starts the polling thread (once).</summary>
    public void Start()
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
        if (Interlocked.CompareExchange(ref _thread, new Thread(Run) { IsBackground = true, Name = "SPTRACKBALL gamepad poll", Priority = ThreadPriority.AboveNormal }, null) is not null)
        {
            return;
        }

        _thread!.Start();
    }

    /// <summary>Hands every waiting snapshot to <paramref name="consume"/>, oldest first, and re-arms the signal.</summary>
    public void Drain(Action<GamepadSnapshot> consume)
    {
        ArgumentNullException.ThrowIfNull(consume);
        try
        {
            while (_queue.TryDequeue(out var snapshot)) consume(snapshot);
        }
        finally
        {
            // Re-arm even when consume threw, or no later reading would ever tell the UI thread again.
            Volatile.Write(ref _signalled, 0);
            if (!_queue.IsEmpty) Notify(); // something arrived between the last dequeue and the re-arm
        }
    }

    /// <summary>Stops the polling thread.</summary>
    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
        _stop.Cancel();
        var thread = _thread;
        if (thread is not null && thread != Thread.CurrentThread) thread.Join(TimeSpan.FromSeconds(2));
        _stop.Dispose();
    }

    private void Notify()
    {
        if (Interlocked.Exchange(ref _signalled, 1) == 0) _signal();
    }

    private void Run()
    {
        var raisedResolution = false;
        try
        {
            if (OperatingSystem.IsWindows())
            {
                // The default timer tick is 15.6 ms; without this a sleep of 1 ms would make a 120 Hz loop run at 64 Hz.
                raisedResolution = XInputGamepadSource.NativeMethods.TimeBeginPeriod(1) == 0;
            }

            Loop();
        }
#pragma warning disable CA1031 // Thread boundary: a failing source must stop this thread and be reported through Fault, never crash the whole program.
        catch (Exception error)
#pragma warning restore CA1031
        {
            _fault = error;
        }
        finally
        {
            if (raisedResolution) _ = XInputGamepadSource.NativeMethods.TimeEndPeriod(1);
        }
    }

    /// <summary>The state without what only noise changes: no packet number, sticks and triggers near rest read as 0, the rest rounded to 0.02 steps.</summary>
    internal static GamepadState Settle(GamepadState state)
    {
        if (!state.IsConnected) return state;
        return state with
        {
            PacketNumber = 0,
            LeftTrigger = SettleAxis(state.LeftTrigger, 0.05),
            RightTrigger = SettleAxis(state.RightTrigger, 0.05),
            LeftX = SettleAxis(state.LeftX, 0.10),
            LeftY = SettleAxis(state.LeftY, 0.10),
            RightX = SettleAxis(state.RightX, 0.10),
            RightY = SettleAxis(state.RightY, 0.10),
        };
    }

    private static double SettleAxis(double value, double rest) => Math.Abs(value) < rest ? 0.0 : Math.Round(value / 0.02) * 0.02;

    private void Loop()
    {
        var token = _stop.Token;
        var graceTicks = Stopwatch.Frequency * DisconnectGraceMs / 1000;
        GamepadState? last = null;
        GamepadState lastSettled = default;
        long lastQueuedTicks = 0;
        long missingSinceTicks = 0;
        var missing = false;
        var next = Stopwatch.GetTimestamp();
        while (!token.IsCancellationRequested)
        {
            var read = _source.Read();
            var now = Stopwatch.GetTimestamp();

            // A pad that was there and vanished is reported only when it stays away for the grace period; until then the last good state stands.
            var state = read;
            if (!read.IsConnected && last is { IsConnected: true })
            {
                if (!missing)
                {
                    missing = true;
                    missingSinceTicks = now;
                }

                if (now - missingSinceTicks < graceTicks) state = last.Value;
            }
            else
            {
                missing = false;
            }

            // "Changed" compares what matters: noise at rest (packet number, a stick wobbling inside the dead area) must not wake the UI thread 120 times a second.
            var settled = Settle(state);
            var changed = last is null || settled != lastSettled;
            var keepAlive = state.IsActive && (now - lastQueuedTicks) * 1000 / Stopwatch.Frequency >= KeepAliveMs && _queue.IsEmpty;
            if (changed || keepAlive)
            {
                _queue.Enqueue(new GamepadSnapshot(state, now * 1000 / Stopwatch.Frequency, now));
                lastQueuedTicks = now;
                Notify();
            }

            last = state;
            lastSettled = settled;
            next += _intervalTicks;
            if (next < now - (_intervalTicks * 4)) next = now; // fell far behind (sleep, debugger): do not rush to catch up
            while (Stopwatch.GetTimestamp() < next && !token.IsCancellationRequested) Thread.Sleep(1);
        }
    }
}
