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

    private int _slot = -1;
    private long _lastScanTicks;
    private bool _scannedOnce;
    private bool _unavailable;

    /// <inheritdoc/>
    public GamepadState Read()
    {
        if (_unavailable) return GamepadState.Disconnected;
        try
        {
            if (_slot >= 0)
            {
                if (NativeMethods.XInputGetState((uint)_slot, out var raw) == ErrorSuccess) return Convert(raw);
                _slot = -1;
                _lastScanTicks = Stopwatch.GetTimestamp();
                _scannedOnce = true;
                return GamepadState.Disconnected;
            }

            var now = Stopwatch.GetTimestamp();
            if (_scannedOnce && now - _lastScanTicks < ScanIntervalTicks) return GamepadState.Disconnected;
            _scannedOnce = true;
            _lastScanTicks = now;
            for (var slot = 0; slot < SlotCount; slot++)
            {
                if (NativeMethods.XInputGetState((uint)slot, out var raw) == ErrorSuccess)
                {
                    _slot = slot;
                    return Convert(raw);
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
