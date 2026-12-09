namespace Sptb.Input;

/// <summary>
/// Thresholds for reading the controller (tagging spec section 5: deadzone 0.18, activation 0.35, trigger press 0.50 / release 0.30; values from v2, to be re-measured on real pads).
/// A stick direction counts as pressed from <see cref="Activation"/> and is released below <see cref="Activation"/> minus <see cref="StickHysteresis"/>; a trigger is pressed from
/// <see cref="TriggerPress"/> and released below <see cref="TriggerRelease"/>. The dead zone is where an analog stick reads zero (scrub speed starts from there).
/// </summary>
/// <param name="Deadzone">Stick values below this read as 0 for the analog (pressure) use.</param>
/// <param name="Activation">A stick direction is pressed from this value.</param>
/// <param name="StickHysteresis">A stick direction is released this far below <paramref name="Activation"/>.</param>
/// <param name="TriggerPress">A trigger is pressed from this value.</param>
/// <param name="TriggerRelease">A trigger is released below this value.</param>
public sealed record PadSettings(
    double Deadzone = 0.18,
    double Activation = 0.35,
    double StickHysteresis = 0.08,
    double TriggerPress = 0.50,
    double TriggerRelease = 0.30)
{
    /// <summary>The values of the spec.</summary>
    public static PadSettings Default { get; } = new();

    /// <summary>The stick value below which a pressed direction is released.</summary>
    public double StickRelease => Activation - StickHysteresis;

    /// <summary>Checks the numbers make sense (finite, 0 to 1, in the right order). Returns null when valid, else the English reason.</summary>
    public string? Validate()
    {
        if (!AllUnit(Deadzone, Activation, StickHysteresis, TriggerPress, TriggerRelease)) return "Every pad setting must be a number from 0 to 1.";
        if (Activation <= Deadzone) return "Activation must be larger than the dead zone.";
        if (StickHysteresis < 0 || StickRelease < Deadzone) return "Stick release (activation minus hysteresis) must not be below the dead zone.";
        if (TriggerRelease >= TriggerPress) return "Trigger release must be below trigger press.";
        if (TriggerPress <= 0) return "Trigger press must be above 0.";
        return null;
    }

    private static bool AllUnit(params double[] values) => values.All(v => double.IsFinite(v) && v is >= 0 and <= 1);
}
