using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Sptb.Input;

/// <summary>
/// Reads the first connected Xbox / XInput controller through the Windows library xinput1_4.dll (F-29; a system DLL, no package). While no pad answers, the four slots are
/// scanned at most once a second (asking an empty slot is slow), so a missing pad costs nothing between scans. A machine without the library reads as "no pad", never an error.
/// </summary>
public sealed class XInputGamepadSource : IGamepadSource
{
    private const uint ErrorSuccess = 0;
    private const int SlotCount = 4;
    private static readonly long ScanIntervalTicks = Stopwatch.Frequency;

    /// <summary>After a read of the known pad fails, that slot is asked again at every read for this long before the slots are scanned (a one-off failure must not cost a scan interval).</summary>
    public static readonly TimeSpan RetryWindow = TimeSpan.FromMilliseconds(250);

    private readonly Func<int, GamepadState?> _readSlot;
    private readonly Func<long> _clock;
    private int _slot = -1;
    private int _lostSlot = -1;
    private long _lostSinceTicks;
    private long _lastScanTicks;
    private bool _scannedOnce;
    private bool _unavailable;

    /// <summary>Reads the Windows XInput library.</summary>
    public XInputGamepadSource()
        : this(ReadNative, Stopwatch.GetTimestamp)
    {
    }

    /// <summary>Reads through <paramref name="readSlot"/> (null when the slot has no pad) with <paramref name="clock"/> in <see cref="Stopwatch"/> ticks; used by tests.</summary>
    public XInputGamepadSource(Func<int, GamepadState?> readSlot, Func<long> clock)
    {
        ArgumentNullException.ThrowIfNull(readSlot);
        ArgumentNullException.ThrowIfNull(clock);
        _readSlot = readSlot;
        _clock = clock;
    }

    /// <inheritdoc/>
    public GamepadState Read()
    {
        if (_unavailable) return GamepadState.Disconnected;
        try
        {
            var now = _clock();
            if (_slot >= 0)
            {
                if (_readSlot(_slot) is { } state) return state;
                _lostSlot = _slot;
                _lostSinceTicks = now;
                _slot = -1;
                return GamepadState.Disconnected;
            }

            if (_lostSlot >= 0)
            {
                if ((now - _lostSinceTicks) * 1000 < RetryWindow.TotalMilliseconds * Stopwatch.Frequency)
                {
                    if (_readSlot(_lostSlot) is { } back)
                    {
                        _slot = _lostSlot;
                        _lostSlot = -1;
                        return back;
                    }

                    return GamepadState.Disconnected;
                }

                _lostSlot = -1; // gone for good as far as retrying goes: look at every slot now
                _scannedOnce = false;
            }

            if (_scannedOnce && now - _lastScanTicks < ScanIntervalTicks) return GamepadState.Disconnected;
            _scannedOnce = true;
            _lastScanTicks = now;
            for (var slot = 0; slot < SlotCount; slot++)
            {
                if (_readSlot(slot) is { } found)
                {
                    _slot = slot;
                    return found;
                }
            }
        }
        catch (DllNotFoundException)
        {
            _unavailable = true; // no xinput1_4.dll on this machine: there is no pad
        }
        catch (EntryPointNotFoundException)
        {
            _unavailable = true;
        }

        return GamepadState.Disconnected;
    }

    private static GamepadState? ReadNative(int slot) =>
        NativeMethods.XInputGetState((uint)slot, out var raw) == ErrorSuccess ? Convert(raw) : null;

    private static GamepadState Convert(in NativeMethods.XInputState raw) =>
        GamepadState.FromXInput(
            raw.PacketNumber,
            raw.Gamepad.Buttons,
            raw.Gamepad.LeftTrigger,
            raw.Gamepad.RightTrigger,
            raw.Gamepad.ThumbLX,
            raw.Gamepad.ThumbLY,
            raw.Gamepad.ThumbRX,
            raw.Gamepad.ThumbRY);

    internal static class NativeMethods
    {
        [StructLayout(LayoutKind.Sequential)]
        internal struct XInputGamepad
        {
            public ushort Buttons;
            public byte LeftTrigger;
            public byte RightTrigger;
            public short ThumbLX;
            public short ThumbLY;
            public short ThumbRX;
            public short ThumbRY;
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct XInputState
        {
            public uint PacketNumber;
            public XInputGamepad Gamepad;
        }

        [DllImport("xinput1_4.dll", EntryPoint = "XInputGetState", ExactSpelling = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        internal static extern uint XInputGetState(uint userIndex, out XInputState state);

        [DllImport("winmm.dll", EntryPoint = "timeBeginPeriod", ExactSpelling = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        internal static extern uint TimeBeginPeriod(uint milliseconds);

        [DllImport("winmm.dll", EntryPoint = "timeEndPeriod", ExactSpelling = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        internal static extern uint TimeEndPeriod(uint milliseconds);
    }
}
