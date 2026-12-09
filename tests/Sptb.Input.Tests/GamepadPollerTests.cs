using System.Collections.Concurrent;
using System.Diagnostics;
using Sptb.Input;
using Xunit;
using Xunit.Abstractions;

namespace Sptb.Input.Tests;

/// <summary>T09: the polling thread reads about 120 times a second, queues only what matters, tells the UI thread, and survives a flaky pad.</summary>
public sealed class GamepadPollerTests(ITestOutputHelper output)
{
    private sealed class ScriptedSource : IGamepadSource
    {
        private volatile object _state = GamepadState.Neutral;
        private long _reads;

        public GamepadState State
        {
            get => (GamepadState)_state;
            set => _state = value;
        }

        public long Reads => Interlocked.Read(ref _reads);

        public Exception? Throw { get; set; }

        public GamepadState Read()
        {
            Interlocked.Increment(ref _reads);
            if (Throw is { } error) throw error;
            return State;
        }
    }

    private sealed class Rig : IDisposable
    {
        private readonly ConcurrentQueue<GamepadSnapshot> _seen = new();
        private int _signals;

        public Rig(int disconnectGraceMs = 100, int pollHz = 120)
        {
            Source = new ScriptedSource();
            Poller = new GamepadPoller(Source, () => Interlocked.Increment(ref _signals), pollHz, disconnectGraceMs);
        }

        public ScriptedSource Source { get; }

        public GamepadPoller Poller { get; }

        public int Signals => Volatile.Read(ref _signals);

        public List<GamepadSnapshot> Drain()
        {
            var list = new List<GamepadSnapshot>();
            Poller.Drain(list.Add);
            return list;
        }

        public void Dispose() => Poller.Dispose();
    }

    private static bool WaitUntil(Func<bool> condition, int timeoutMs = 3000)
    {
        var sw = Stopwatch.StartNew();
        while (sw.ElapsedMilliseconds < timeoutMs)
        {
            if (condition()) return true;
            Thread.Sleep(2);
        }

        return condition();
    }

    [Fact]
    public void The_first_reading_is_queued_and_an_idle_pad_adds_nothing_more()
    {
        using var rig = new Rig();
        rig.Poller.Start();
        Assert.True(WaitUntil(() => rig.Signals > 0));
        var first = rig.Drain();
        Assert.Single(first);
        Assert.True(first[0].State.IsConnected);
        Thread.Sleep(300);
        Assert.Empty(rig.Drain());
    }

    [Fact]
    public void A_change_is_queued_with_its_time_and_the_ui_is_told_again_after_each_drain()
    {
        using var rig = new Rig();
        rig.Poller.Start();
        Assert.True(WaitUntil(() => rig.Signals > 0));
        rig.Drain();
        var signalsBefore = rig.Signals;

        var before = Stopwatch.GetTimestamp();
        rig.Source.State = PadHarness.Pressed(GamepadButtons.A);
        Assert.True(WaitUntil(() => rig.Signals > signalsBefore));
        var after = Stopwatch.GetTimestamp();

        var snapshots = rig.Drain();
        Assert.Contains(snapshots, s => s.State.Buttons == GamepadButtons.A);
        var pressed = snapshots.First(s => s.State.Buttons == GamepadButtons.A);
        Assert.InRange(pressed.TimestampTicks, before, after);

        // The UI thread drains again whenever it is told; a held button keeps telling it, so keep draining until the release shows up (a stale signal may be pending).
        rig.Source.State = GamepadState.Neutral;
        var seenRelease = false;
        Assert.True(WaitUntil(() =>
        {
            seenRelease |= rig.Drain().Any(s => s.State.Buttons == GamepadButtons.None);
            return seenRelease;
        }));
    }

    [Fact]
    public void A_held_control_keeps_a_steady_stream_so_repeats_and_scrubbing_keep_running()
    {
        using var rig = new Rig();
        rig.Poller.Start();
        Assert.True(WaitUntil(() => rig.Signals > 0));
        rig.Drain();
        rig.Source.State = PadHarness.Stick(leftX: 1.0);
        var count = 0;
        var sw = Stopwatch.StartNew();
        while (sw.ElapsedMilliseconds < 500)
        {
            count += rig.Drain().Count;
            Thread.Sleep(5);
        }

        count += rig.Drain().Count;
        output.WriteLine($"held stick: {count} snapshots in 500 ms");
        Assert.InRange(count, 10, 80);
    }

    [Fact]
    public void The_pad_is_read_about_120_times_a_second()
    {
        using var rig = new Rig();
        rig.Poller.Start();
        Assert.True(WaitUntil(() => rig.Source.Reads > 3));
        var start = rig.Source.Reads;
        var sw = Stopwatch.StartNew();
        Thread.Sleep(1000);
        var reads = rig.Source.Reads - start;
        output.WriteLine($"polling rate: {reads / sw.Elapsed.TotalSeconds:F1} Hz");
        Assert.InRange(reads, 60, 160);
    }

    [Fact]
    public void A_pad_that_vanishes_for_a_moment_is_not_reported_as_unplugged_but_a_lasting_loss_is()
    {
        using var rig = new Rig(disconnectGraceMs: 150);
        rig.Poller.Start();
        Assert.True(WaitUntil(() => rig.Signals > 0));
        rig.Drain();

        rig.Source.State = GamepadState.Disconnected;
        Thread.Sleep(40);
        rig.Source.State = GamepadState.Neutral;
        Thread.Sleep(100);
        Assert.DoesNotContain(rig.Drain(), s => !s.State.IsConnected);

        rig.Source.State = GamepadState.Disconnected;
        Assert.True(WaitUntil(() => rig.Drain().Any(s => !s.State.IsConnected), 2000));
        rig.Source.State = PadHarness.Pressed(GamepadButtons.A);
        Assert.True(WaitUntil(() => rig.Drain().Any(s => s.State.IsConnected && s.State.Buttons == GamepadButtons.A), 2000));
    }

    [Fact]
    public void A_source_that_throws_stops_the_thread_and_records_the_fault_without_crashing_the_process()
    {
        using var rig = new Rig();
        rig.Source.Throw = new InvalidOperationException("boom");
        rig.Poller.Start();
        Assert.True(WaitUntil(() => rig.Poller.Fault is not null));
        Assert.Equal("boom", rig.Poller.Fault!.Message);
        var reads = rig.Source.Reads;
        Thread.Sleep(100);
        Assert.Equal(reads, rig.Source.Reads);
    }

    [Fact]
    public void Dispose_stops_reading_and_can_be_called_twice()
    {
        var rig = new Rig();
        rig.Poller.Start();
        Assert.True(WaitUntil(() => rig.Source.Reads > 3));
        rig.Dispose();
        var reads = rig.Source.Reads;
        Thread.Sleep(100);
        Assert.Equal(reads, rig.Source.Reads);
        rig.Dispose();
    }

    [Fact]
    public void Starting_twice_does_not_start_two_threads()
    {
        using var rig = new Rig();
        rig.Poller.Start();
        rig.Poller.Start();
        Assert.True(WaitUntil(() => rig.Source.Reads > 3));
        var start = rig.Source.Reads;
        Thread.Sleep(500);
        Assert.InRange(rig.Source.Reads - start, 20, 100);
    }

    // ---------- R1: stick noise at rest, a throwing consumer ----------

    [Fact]
    public async Task Noise_at_rest_with_a_changing_packet_number_queues_nothing_after_the_first_reading()
    {
        using var rig = new Rig();
        rig.Poller.Start();
        await Task.Delay(100);
        _ = rig.Drain();
        var packet = 0u;
        var sw = Stopwatch.StartNew();
        while (sw.ElapsedMilliseconds < 400)
        {
            packet++;
            var wobble = (packet % 2 == 0 ? 0.02 : -0.02);
            rig.Source.State = GamepadState.Neutral with { PacketNumber = packet, LeftX = wobble, LeftY = -wobble, RightX = wobble / 2, LeftTrigger = 0.01 };
            await Task.Delay(2);
        }

        var queued = rig.Drain();
        output.WriteLine($"queued while resting with noise: {queued.Count}");
        Assert.True(queued.Count <= 1, $"{queued.Count} snapshots for pure noise");

        rig.Source.State = GamepadState.Neutral with { LeftX = 0.6 };
        await Task.Delay(100);
        Assert.NotEmpty(rig.Drain()); // a real push is still reported
    }

    [Fact]
    public async Task A_consumer_that_throws_does_not_leave_the_signal_stuck()
    {
        using var rig = new Rig();
        rig.Poller.Start();
        await Task.Delay(100);
        Assert.Throws<InvalidOperationException>(() => rig.Poller.Drain(_ => throw new InvalidOperationException("boom")));
        var before = rig.Signals;
        rig.Source.State = GamepadState.Neutral with { Buttons = GamepadButtons.A };
        await Task.Delay(100);
        Assert.True(rig.Signals > before, "no new signal after a consumer threw");
    }
}
