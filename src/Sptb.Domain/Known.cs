namespace Sptb.Domain;

/// <summary>Why a value is not known (domain-v1 §2). Never replaced by 0, an empty string or a default value (MASTER §3 invariant 1).</summary>
public enum UnknownReason
{
    /// <summary>Not visible in the picture.</summary>
    NotObserved = 1,

    /// <summary>A person has not entered it yet.</summary>
    NotTagged = 2,

    /// <summary>The producer was not confident enough to give a value.</summary>
    LowConfidence = 3,

    /// <summary>No valid calibration, so no pitch coordinate.</summary>
    NoCalibration = 4,

    /// <summary>More than one answer fits; none is chosen.</summary>
    Ambiguous = 5,

    /// <summary>The field has no meaning here.</summary>
    NotApplicable = 6,

    /// <summary>Older data, or a producer that did not supply this field.</summary>
    MissingData = 7,
}

/// <summary>Where a value came from (domain-v1 §2).</summary>
public enum Source
{
    /// <summary>Entered or confirmed by a person.</summary>
    Human = 1,

    /// <summary>Produced by the CV process.</summary>
    Cv = 2,

    /// <summary>Filled in by CV across a gap.</summary>
    Interpolated = 3,

    /// <summary>Derived from other data (for example an event location from a track).</summary>
    Inferred = 4,

    /// <summary>Imported from another tool.</summary>
    Imported = 5,
}

/// <summary>
/// A value that may be unknown (domain-v1 §2): either a value or <see cref="UnknownReason"/>. The default instance is
/// <c>Unknown(MissingData)</c>, never a silent default value.
/// </summary>
/// <typeparam name="T">The value type.</typeparam>
public readonly struct Known<T> : IEquatable<Known<T>>
{
    private readonly T _value;
    private readonly UnknownReason _reason;
    private readonly bool _isKnown;

    internal Known(T value)
    {
        _value = value;
        _reason = default;
        _isKnown = true;
    }

    internal Known(UnknownReason reason)
    {
        _value = default!;
        _reason = reason;
        _isKnown = false;
    }

    /// <summary>True when a value is present.</summary>
    public bool IsKnown => _isKnown;

    /// <summary>The value; throws when it is unknown.</summary>
    public T Value => _isKnown ? _value : throw new InvalidOperationException($"The value is unknown ({Reason}).");

    /// <summary>The reason when unknown; null when the value is known.</summary>
    public UnknownReason? Reason => _isKnown ? null : (_reason == default ? UnknownReason.MissingData : _reason);

    /// <summary>Gets the value when known.</summary>
    public bool TryGetValue(out T value)
    {
        value = _value;
        return _isKnown;
    }

    /// <inheritdoc />
    public bool Equals(Known<T> other) =>
        _isKnown == other._isKnown && (_isKnown ? EqualityComparer<T>.Default.Equals(_value, other._value) : Reason == other.Reason);

    /// <inheritdoc />
    public override bool Equals(object? obj) => obj is Known<T> other && Equals(other);

    /// <inheritdoc />
    public override int GetHashCode() => _isKnown ? HashCode.Combine(true, _value) : HashCode.Combine(false, Reason);

    /// <inheritdoc />
    public override string ToString() => _isKnown ? $"{_value}" : $"UNKNOWN({Reason})";

    /// <summary>Equality.</summary>
    public static bool operator ==(Known<T> left, Known<T> right) => left.Equals(right);

    /// <summary>Inequality.</summary>
    public static bool operator !=(Known<T> left, Known<T> right) => !left.Equals(right);
}

/// <summary>Factory for <see cref="Known{T}"/>.</summary>
public static class Known
{
    /// <summary>A known value. A null reference is refused: use <see cref="Unknown{T}"/>.</summary>
    public static Known<T> Of<T>(T value)
    {
        if (value is null) throw new ArgumentNullException(nameof(value), "A known value cannot be null; use Known.Unknown.");
        return new Known<T>(value);
    }

    /// <summary>An unknown value with its reason.</summary>
    public static Known<T> Unknown<T>(UnknownReason reason)
    {
        if (!Enum.IsDefined(reason)) throw new ArgumentOutOfRangeException(nameof(reason));
        return new Known<T>(reason);
    }
}
