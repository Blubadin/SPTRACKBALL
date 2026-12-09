using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Sptb.Input;

/// <summary>
/// Shares the four XInput slots between the readers of two controllers (T34): a slot belongs to one reader at a time, and reader 1 (the second controller) only starts looking
/// for a pad once reader 0 (the first) has one, so the first pad plugged in is always controller 1. Thread-safe: each reader runs on its own polling thread.
/// </summary>
public sealed class XInputSlotClaims
{
    private readonly Lock _gate = new();
    private readonly int[] _owner = [-1, -1, -1, -1];
    private readonly bool[] _active = [false, false];

    /// <summary>True while at least one reader has a pad that answers. While it is true a reader that lost its pad keeps its slot reserved; when it turns false the reservations are given up.</summary>
    public bool AnyActive
    {
        get
        {
            lock (_gate) return _active.Contains(true);
        }
    }

    /// <summary>True when <paramref name="slot"/> is held (reserved) by <paramref name="reader"/>.</summary>
    public bool IsHeldBy(int slot, int reader)
    {
        lock (_gate) return _owner[slot] == reader;
    }

    /// <summary>Tells the claims whether the reader has a pad that answers now.</summary>
    public void SetActive(int reader, bool active)
    {
        lock (_gate)
        {
            if (reader < _active.Length) _active[reader] = active;
        }
    }

    /// <summary>True when <paramref name="slot"/> is held by a reader other than <paramref name="reader"/>.</summary>
    public bool IsTakenByOther(int slot, int reader)
    {
        lock (_gate) return _owner[slot] is var owner && owner >= 0 && owner != reader;
    }

    /// <summary>True when the reader may look for a pad: reader 0 always, reader 1 only while reader 0 holds a slot.</summary>
    public bool MayScan(int reader)
    {
        lock (_gate) return reader == 0 || _owner.Contains(reader - 1);
    }

    /// <summary>Takes the slot for the reader. False when another reader holds it. The reader gives up any slot it held before.</summary>
    public bool TryClaim(int slot, int reader)
    {
        lock (_gate)
        {
            if (_owner[slot] >= 0 && _owner[slot] != reader) return false;
            for (var i = 0; i < _owner.Length; i++)
            {
                if (_owner[i] == reader) _owner[i] = -1;
            }

            _owner[slot] = reader;
            return true;
        }
    }

    /// <summary>The reader gives up its slot.</summary>
    public void Release(int reader)
    {
        lock (_gate)
        {
            if (reader < _active.Length) _active[reader] = false;
            for (var i = 0; i < _owner.Length; i++)
            {
                if (_owner[i] == reader) _owner[i] = -1;
            }
        }
    }
}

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
    private readonly XInputSlotClaims? _claims;
    private readonly int _reader;
    private int _slot = -1;
    private int _lostSlot = -1;
    private int _reservedSlot = -1;
    private long _lostSinceTicks;
    private long _lastScanTicks;
    private bool _scannedOnce;
    private bool _unavailable;

    /// <summary>Reads the Windows XInput library.</summary>
    public XInputGamepadSource()
        : this(ReadNative, Stopwatch.GetTimestamp)
    {
    }

    /// <summary>The readers of the first and second controller (T34), sharing the four slots: the first pad found is controller 1, the next one controller 2.</summary>
    public static (XInputGamepadSource First, XInputGamepadSource Second) CreatePair()
    {
        var claims = new XInputSlotClaims();
        return (new XInputGamepadSource(ReadNative, Stopwatch.GetTimestamp, claims, 0), new XInputGamepadSource(ReadNative, Stopwatch.GetTimestamp, claims, 1));
    }

    /// <summary>Reads through <paramref name="readSlot"/> (null when the slot has no pad) with <paramref name="clock"/> in <see cref="Stopwatch"/> ticks; used by tests.</summary>
    public XInputGamepadSource(Func<int, GamepadState?> readSlot, Func<long> clock)
        : this(readSlot, clock, null, 0)
    {
    }

    /// <summary>Like the constructor above, as reader <paramref name="reader"/> (0 or 1) of the slots in <paramref name="claims"/> (null: this reader has the four slots to itself).</summary>
    public XInputGamepadSource(Func<int, GamepadState?> readSlot, Func<long> clock, XInputSlotClaims? claims, int reader)
    {
        ArgumentNullException.ThrowIfNull(readSlot);
        ArgumentNullException.ThrowIfNull(clock);
        ArgumentOutOfRangeException.ThrowIfNegative(reader);
        _readSlot = readSlot;
        _clock = clock;
        _claims = claims;
        _reader = reader;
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
                _claims?.SetActive(_reader, false);
                return GamepadState.Disconnected;
            }

            if (_lostSlot >= 0)
            {
                if ((now - _lostSinceTicks) * 1000 < RetryWindow.TotalMilliseconds * Stopwatch.Frequency)
                {
                    if (_readSlot(_lostSlot) is { } back && (_claims is null || _claims.TryClaim(_lostSlot, _reader)))
                    {
                        _slot = _lostSlot;
                        _lostSlot = -1;
                        _claims?.SetActive(_reader, true);
                        return back;
                    }

                    return GamepadState.Disconnected;
                }

                // Gone for good as far as the quick retry goes. While the other pad still works this one keeps its slot reserved (so the pad that comes back there is the same
                // controller, with the same team); with no pad working the reservation is given up below. Either way the slots are looked at again now.
                _reservedSlot = _claims is null ? -1 : _lostSlot;
                _lostSlot = -1;
                _scannedOnce = false;
            }

            if (_reservedSlot >= 0 && _claims is { AnyActive: false })
            {
                _claims.Release(_reader);
                _reservedSlot = -1;
                _scannedOnce = false;
            }

            if (_claims is not null && !_claims.MayScan(_reader)) return GamepadState.Disconnected;
            if (_scannedOnce && now - _lastScanTicks < ScanIntervalTicks) return GamepadState.Disconnected;
            _scannedOnce = true;
            _lastScanTicks = now;
            for (var i = 0; i < SlotCount; i++)
            {
                var slot = _reservedSlot >= 0 ? (_reservedSlot + i) % SlotCount : i; // the reserved slot first, so a stranger in a lower slot does not win over the pad that was here
                if (_claims?.IsTakenByOther(slot, _reader) == true) continue;
                if (_readSlot(slot) is { } found && (_claims is null || _claims.TryClaim(slot, _reader)))
                {
                    _slot = slot;
                    _reservedSlot = -1;
                    _claims?.SetActive(_reader, true);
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
