namespace Sptb.Analytics.Tagging;

/// <summary>How a <see cref="Selector{T}"/> chooses.</summary>
public enum SelectorKind
{
    /// <summary>Everything.</summary>
    Any = 0,

    /// <summary>Only the given value.</summary>
    Is = 1,

    /// <summary>Only the events whose value is unknown (the UNKNOWN group).</summary>
    UnknownOnly = 2,
}

/// <summary>A filter on one dimension (period, team or player). <c>default</c> is <see cref="SelectorKind.Any"/>.</summary>
/// <typeparam name="T">The key type.</typeparam>
/// <param name="Kind">How to choose.</param>
/// <param name="Value">The wanted value when <paramref name="Kind"/> is <see cref="SelectorKind.Is"/>.</param>
public readonly record struct Selector<T>(SelectorKind Kind, T? Value)
    where T : struct
{
    internal bool Matches(T? key) => Kind switch
    {
        SelectorKind.Any => true,
        SelectorKind.Is => key is not null && EqualityComparer<T>.Default.Equals(key.Value, Value.GetValueOrDefault()),
        _ => key is null,
    };
}

/// <summary>Builders for <see cref="Selector{T}"/>.</summary>
public static class Selector
{
    /// <summary>Everything.</summary>
    /// <typeparam name="T">The key type.</typeparam>
    /// <returns>A selector that matches all.</returns>
    public static Selector<T> Any<T>()
        where T : struct => default;

    /// <summary>Only one value.</summary>
    /// <typeparam name="T">The key type.</typeparam>
    /// <param name="value">The wanted value.</param>
    /// <returns>A selector that matches that value.</returns>
    public static Selector<T> Is<T>(T value)
        where T : struct => new(SelectorKind.Is, value);

    /// <summary>Only the unknown group (unknown half, unknown team, or no player named).</summary>
    /// <typeparam name="T">The key type.</typeparam>
    /// <returns>A selector that matches the unknown group.</returns>
    public static Selector<T> UnknownOnly<T>()
        where T : struct => new(SelectorKind.UnknownOnly, null);
}

/// <summary>A filter over half, team and player.</summary>
/// <param name="Period">The half (period index).</param>
/// <param name="Team">The team id.</param>
/// <param name="Player">The player id (UnknownOnly = no player named).</param>
public sealed record TagStatsFilter(Selector<int> Period, Selector<Guid> Team, Selector<Guid> Player)
{
    /// <summary>Everything.</summary>
    public static TagStatsFilter All { get; } = new(default, default, default);
}
