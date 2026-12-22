using Sptb.Domain;

namespace Sptb.Analytics.RingOverlay;

/// <summary>Stub.</summary>
public enum RingDisplayKind
{
    /// <summary>Stub.</summary>
    Team = 1,

    /// <summary>Stub.</summary>
    Referee = 2,

    /// <summary>Stub.</summary>
    Unknown = 3,
}

/// <summary>Stub.</summary>
/// <param name="Kind">Stub.</param>
/// <param name="TeamId">Stub.</param>
/// <param name="IsSelected">Stub.</param>
public readonly record struct RingDisplay(RingDisplayKind Kind, Known<Guid> TeamId, bool IsSelected)
{
    /// <summary>Stub.</summary>
    public static RingDisplay Choose(Track track, bool isSelected) => throw new NotImplementedException();
}
