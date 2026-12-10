namespace Sptb.Analytics.Tagging;

/// <summary>The exclusive group a SPADL type belongs to (every mapped type has exactly one).</summary>
public enum ActionCategory
{
    /// <summary>shot, shot_penalty, shot_freekick.</summary>
    Shot = 1,

    /// <summary>pass, cross.</summary>
    Pass = 2,

    /// <summary>throw_in, freekick_*, corner_*, goalkick.</summary>
    SetPiece = 3,

    /// <summary>foul.</summary>
    Foul = 4,

    /// <summary>tackle.</summary>
    Tackle = 5,

    /// <summary>interception.</summary>
    Interception = 6,

    /// <summary>clearance.</summary>
    Clearance = 7,

    /// <summary>keeper_save, keeper_claim, keeper_punch, keeper_pick_up.</summary>
    Keeper = 8,

    /// <summary>take_on, dribble.</summary>
    Dribble = 9,

    /// <summary>bad_touch.</summary>
    BadTouch = 10,
}

/// <summary>How one SPADL type is grouped. The flags are independent of the exclusive <see cref="Category"/>.</summary>
/// <param name="Type">The SPADL type text.</param>
/// <param name="Category">The exclusive group.</param>
/// <param name="IsShot">Counts in the shot statistics and the shot map.</param>
/// <param name="IsPass">Counts in the pass statistics and the pass map (pass, cross and set pieces that are passes).</param>
/// <param name="IsSetPiece">Counted per type in the set-piece table.</param>
public sealed record SpadlTypeInfo(string Type, ActionCategory Category, bool IsShot, bool IsPass, bool IsSetPiece);

/// <summary>
/// The one table that maps a SPADL type to its group. A test checks that it covers every SPADL type of the three built-in templates, so a new type that
/// is added to a template without a row here makes that test fail.
/// </summary>
public static class SpadlTypeMap
{
    private static readonly SpadlTypeInfo[] Rows =
    [
        new("pass", ActionCategory.Pass, false, true, false),
        new("cross", ActionCategory.Pass, false, true, false),
        new("throw_in", ActionCategory.SetPiece, false, false, true),
        new("freekick_crossed", ActionCategory.SetPiece, false, true, true),
        new("freekick_short", ActionCategory.SetPiece, false, true, true),
        new("corner_crossed", ActionCategory.SetPiece, false, true, true),
        new("corner_short", ActionCategory.SetPiece, false, true, true),
        new("goalkick", ActionCategory.SetPiece, false, false, true),
        new("shot", ActionCategory.Shot, true, false, false),
        new("shot_penalty", ActionCategory.Shot, true, false, true),
        new("shot_freekick", ActionCategory.Shot, true, false, true),
        new("foul", ActionCategory.Foul, false, false, false),
        new("tackle", ActionCategory.Tackle, false, false, false),
        new("interception", ActionCategory.Interception, false, false, false),
        new("clearance", ActionCategory.Clearance, false, false, false),
        new("keeper_save", ActionCategory.Keeper, false, false, false),
        new("keeper_claim", ActionCategory.Keeper, false, false, false),
        new("keeper_punch", ActionCategory.Keeper, false, false, false),
        new("keeper_pick_up", ActionCategory.Keeper, false, false, false),
        new("take_on", ActionCategory.Dribble, false, false, false),
        new("dribble", ActionCategory.Dribble, false, false, false),
        new("bad_touch", ActionCategory.BadTouch, false, false, false),
    ];

    private static readonly Dictionary<string, SpadlTypeInfo> ByName = Rows.ToDictionary(r => r.Type, StringComparer.Ordinal);

    /// <summary>Every mapped type, in a fixed order.</summary>
    public static IReadOnlyList<SpadlTypeInfo> All { get; } = Array.AsReadOnly(Rows.OrderBy(r => r.Type, StringComparer.Ordinal).ToArray());

    /// <summary>The set-piece types in a fixed (ordinal) order.</summary>
    public static IReadOnlyList<string> SetPieceTypes { get; } = Array.AsReadOnly(Rows.Where(r => r.IsSetPiece).Select(r => r.Type).Order(StringComparer.Ordinal).ToArray());

    /// <summary>Looks up a SPADL type (ordinal, case-sensitive).</summary>
    /// <param name="type">The type text of a button.</param>
    /// <param name="info">The row when found.</param>
    /// <returns>True when the type is mapped.</returns>
    public static bool TryGet(string type, out SpadlTypeInfo info)
    {
        if (ByName.TryGetValue(type, out var found))
        {
            info = found;
            return true;
        }

        info = null!;
        return false;
    }
}
