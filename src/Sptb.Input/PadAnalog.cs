namespace Sptb.Input;

/// <summary>Pressure to playback mapping for the sticks and triggers (tagging spec section 5: scrub speed follows the push, LT slows from 1x to 0.25x).</summary>
public static class PadAnalog
{
    /// <summary>The slowest speed LT reaches when pushed all the way.</summary>
    public const double SlowestSpeed = 0.25;

    /// <summary>
    /// The slow-motion speed for LT pressed to <paramref name="pressure"/> (0 to 1): 1x at 0 down to 0.25x at 1, snapped to the nearest speed the player offers that is not
    /// above 1x. With nothing at or below 1x on offer the slowest offered speed is used; with nothing offered, 1x.
    /// </summary>
    public static double SlowSpeed(double pressure, IReadOnlyList<double> availableSpeeds)
    {
        ArgumentNullException.ThrowIfNull(availableSpeeds);
        var p = double.IsFinite(pressure) ? Math.Clamp(pressure, 0.0, 1.0) : 0.0;
        var target = 1.0 - ((1.0 - SlowestSpeed) * p);
        var candidates = availableSpeeds.Where(s => double.IsFinite(s) && s > 0 && s <= 1.0 + 1e-9).ToList();
        if (candidates.Count == 0)
        {
            var slowest = availableSpeeds.Where(s => double.IsFinite(s) && s > 0).DefaultIfEmpty(1.0).Min();
            return slowest;
        }

        return candidates.MinBy(s => Math.Abs(s - target));
    }
}

/// <summary>
/// Turns a held scrub stick into whole frames to step. The rate is the video's frame rate times 0.25 (light push) up to 4 (full push), growing with the square of the push.
/// Fractions carry over, and steps are handed out at most every <see cref="MinIntervalMs"/>, so a fast player is not asked for a seek on every reading.
/// </summary>
public sealed class PadScrubber
{
    /// <summary>The slowest rate, as a multiple of the frame rate, for the lightest push.</summary>
    public const double MinRate = 0.25;

    /// <summary>The fastest rate, as a multiple of the frame rate, for a full push.</summary>
    public const double MaxRate = 4.0;

    private bool _started;
    private int _direction;
    private long _lastMs;
    private long _lastStepMs;
    private double _carry;

    /// <summary>The shortest time between two steps handed out.</summary>
    public long MinIntervalMs { get; init; } = 33;

    /// <summary>Frames to step now: positive forward, negative back, 0 for none. <paramref name="signedPressure"/> is -1 to 1 (the sign is the direction).</summary>
    public int Advance(double signedPressure, long nowMs, double framesPerSecond)
    {
        if (!double.IsFinite(signedPressure) || !double.IsFinite(framesPerSecond) || framesPerSecond <= 0) return 0;
        var direction = Math.Sign(signedPressure);
        if (direction == 0) return 0;
        var pressure = Math.Clamp(Math.Abs(signedPressure), 0.0, 1.0);

        if (!_started || direction != _direction)
        {
            _started = true;
            _direction = direction;
            _lastMs = nowMs;
            _lastStepMs = nowMs;
            _carry = 0;
            return direction; // a push starts with one frame at once, like a key press
        }

        var dtSeconds = Math.Max(0, nowMs - _lastMs) / 1000.0;
        _lastMs = nowMs;
        _carry += direction * framesPerSecond * (MinRate + ((MaxRate - MinRate) * pressure * pressure)) * dtSeconds;
        if (nowMs - _lastStepMs < MinIntervalMs) return 0;

        var whole = (int)Math.Truncate(_carry);
        if (whole == 0) return 0;
        _carry -= whole;
        _lastStepMs = nowMs;
        return whole;
    }

    /// <summary>Forgets the position in the push (call when the stick is released).</summary>
    public void Reset()
    {
        _started = false;
        _direction = 0;
        _carry = 0;
    }
}
