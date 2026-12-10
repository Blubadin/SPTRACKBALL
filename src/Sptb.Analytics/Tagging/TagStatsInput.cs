using Sptb.Domain;

namespace Sptb.Analytics.Tagging;

/// <summary>
/// Everything the tag statistics need, assembled by the caller (T20b). This library never reads Storage. Events that are soft-deleted or belong to another
/// match are ignored and counted in <see cref="TagStatsDiagnostics"/>.
/// </summary>
public sealed record TagStatsInput
{
    /// <summary>The match (pitch size comes from here).</summary>
    public required Match Match { get; init; }

    /// <summary>Teams of the match.</summary>
    public required IReadOnlyList<Team> Teams { get; init; }

    /// <summary>Players of the match.</summary>
    public required IReadOnlyList<Player> Players { get; init; }

    /// <summary>Periods (halves) of the match.</summary>
    public required IReadOnlyList<Period> Periods { get; init; }

    /// <summary>Attacking direction per team and period.</summary>
    public required IReadOnlyList<AttackingDirection> AttackingDirections { get; init; }

    /// <summary>Videos (frame rate for the clock).</summary>
    public required IReadOnlyList<Video> Videos { get; init; }

    /// <summary>The events to count (normally the non-deleted events of the match).</summary>
    public required IReadOnlyList<Event> Events { get; init; }

    /// <summary>The buttons of each template version, keyed by (TemplateId, TemplateVersion) of the event.</summary>
    public required IReadOnlyDictionary<(Guid TemplateId, int TemplateVersion), IReadOnlyList<CodeButton>> CodeButtons { get; init; }
}
