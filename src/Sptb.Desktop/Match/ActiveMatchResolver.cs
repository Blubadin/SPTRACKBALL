using Sptb.Domain;
using Sptb.Storage;

namespace Sptb.Desktop.MatchSetup;

/// <summary>
/// The one place that decides which match of a project is "the" match every page works on (T32, S1-1). A real match (made in Match Setup) always wins over the placeholder match
/// that Tag makes when someone tags before setting a match up; among real matches the choice is fixed by title then id (never by list position), so every page picks the same one.
/// </summary>
public static class ActiveMatchResolver
{
    /// <summary>Title of the placeholder match created when an event is tagged before any match exists. Never shown to people.</summary>
    public const string PlaceholderTitle = "__sptb_default_match__";

    /// <summary>The made-up home colour that builds before T33 gave the placeholder team (orange). Kept only to recognise such old placeholder teams; nothing new is made with it (F-33).</summary>
    public static readonly Rgb LegacyPlaceholderHomeKit = new(255, 158, 74);

    /// <summary>The made-up away colour that builds before T33 gave the placeholder team (light blue). See <see cref="LegacyPlaceholderHomeKit"/>.</summary>
    public static readonly Rgb LegacyPlaceholderAwayKit = new(92, 184, 255);

    /// <summary>True for the placeholder match, and for "no match" (null).</summary>
    public static bool IsPlaceholder(Match? match) => match is null || string.Equals(match.Title, PlaceholderTitle, StringComparison.Ordinal);

    /// <summary>
    /// The active match among <paramref name="matches"/>: the first real match by (title, id) in ordinal order; the placeholder only when nothing else exists; null when empty.
    /// The result does not depend on the order of <paramref name="matches"/>.
    /// </summary>
    public static Match? Resolve(IReadOnlyList<Match> matches)
    {
        ArgumentNullException.ThrowIfNull(matches);
        Match? best = null;
        foreach (var match in matches)
        {
            if (best is null || IsBetter(match, best))
            {
                best = match;
            }
        }

        return best;
    }

    /// <summary>The active match of <paramref name="store"/>, or null (call off the UI thread).</summary>
    public static Match? Resolve(ProjectStore store)
    {
        ArgumentNullException.ThrowIfNull(store);
        return Resolve(store.ListMatches());
    }

    /// <summary>
    /// The active match of <paramref name="store"/>; when the project has no match at all, makes the placeholder match (with two placeholder teams) so an event can be tagged at once.
    /// Call off the UI thread.
    /// </summary>
    public static Match EnsureActiveMatch(ProjectStore store, string actor)
    {
        ArgumentNullException.ThrowIfNull(store);
        if (Resolve(store) is { } existing)
        {
            return existing;
        }

        var unknownRgb = Known.Unknown<Rgb>(UnknownReason.NotTagged);
        var home = new Team { Id = Guid.NewGuid(), Name = "Team A", ShortName = "A", KitPrimary = unknownRgb, KitSecondary = unknownRgb, GoalkeeperKit = unknownRgb, IsSavedForReuse = false };
        var away = new Team { Id = Guid.NewGuid(), Name = "Team B", ShortName = "B", KitPrimary = unknownRgb, KitSecondary = unknownRgb, GoalkeeperKit = unknownRgb, IsSavedForReuse = false };
        store.SaveTeam(home, actor);
        store.SaveTeam(away, actor);

        var match = new Match
        {
            Id = Guid.NewGuid(),
            Title = PlaceholderTitle,
            Date = Known.Unknown<DateOnly>(UnknownReason.NotTagged),
            Competition = Known.Unknown<string>(UnknownReason.NotTagged),
            Venue = Known.Unknown<string>(UnknownReason.NotTagged),
            PitchLength = Known.Unknown<double>(UnknownReason.NotTagged),
            PitchWidth = Known.Unknown<double>(UnknownReason.NotTagged),
            HomeTeamId = home.Id,
            AwayTeamId = away.Id,
        };
        store.SaveMatch(match, actor);
        return match;
    }

    private static bool IsBetter(Match candidate, Match current)
    {
        var candidatePlaceholder = IsPlaceholder(candidate);
        var currentPlaceholder = IsPlaceholder(current);
        if (candidatePlaceholder != currentPlaceholder)
        {
            return currentPlaceholder;
        }

        var byTitle = string.CompareOrdinal(candidate.Title, current.Title);
        return byTitle != 0 ? byTitle < 0 : candidate.Id.CompareTo(current.Id) < 0;
    }
}
