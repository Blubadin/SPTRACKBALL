using System.Collections.ObjectModel;
using Sptb.Domain;

namespace Sptb.Analytics.Tagging;

/// <summary>Where the result of a shot falls. The text of the outcome is mapped here and nowhere else.</summary>
public enum ShotOutcomeClass
{
    /// <summary>goal (or SPADL success).</summary>
    Goal = 1,

    /// <summary>on_target (not a goal, not saved).</summary>
    OnTarget = 2,

    /// <summary>saved.</summary>
    Saved = 3,

    /// <summary>off_target or missed.</summary>
    OffTarget = 4,

    /// <summary>blocked.</summary>
    Blocked = 5,

    /// <summary>SPADL fail or offside: no goal, but whether it was on target is not tagged.</summary>
    NoGoalUnspecified = 6,

    /// <summary>An outcome that is tagged but not one of the above (owngoal, a card, or text this version does not know).</summary>
    Other = 7,

    /// <summary>No outcome tagged (UNKNOWN).</summary>
    OutcomeUnknown = 8,
}

/// <summary>Shot counts. <see cref="OnTargetTotal"/> is goals + on target + saved.</summary>
public sealed record ShotStats
{
    /// <summary>All shots (shot, shot_penalty, shot_freekick).</summary>
    public required int Total { get; init; }

    /// <summary>Goals.</summary>
    public required int Goals { get; init; }

    /// <summary>On target, not saved and not a goal.</summary>
    public required int OnTarget { get; init; }

    /// <summary>Saved.</summary>
    public required int Saved { get; init; }

    /// <summary>Off target or missed.</summary>
    public required int OffTarget { get; init; }

    /// <summary>Blocked.</summary>
    public required int Blocked { get; init; }

    /// <summary>No goal, on-target status not tagged.</summary>
    public required int NoGoalUnspecified { get; init; }

    /// <summary>Other tagged outcome.</summary>
    public required int Other { get; init; }

    /// <summary>Outcome not tagged.</summary>
    public required int OutcomeUnknown { get; init; }

    /// <summary>Goals + on target + saved.</summary>
    public int OnTargetTotal => Goals + OnTarget + Saved;
}

/// <summary>
/// Pass counts: <see cref="Total"/> = <see cref="Successful"/> + <see cref="NotSuccessful"/> + <see cref="Other"/> + <see cref="OutcomeUnknown"/>. The success rate uses only
/// successful and failed passes; the passes of the other two buckets are reported next to it.
/// </summary>
public sealed record PassStats
{
    /// <summary>All passes (pass, cross, and set pieces that are passes).</summary>
    public required int Total { get; init; }

    /// <summary>Outcome success.</summary>
    public required int Successful { get; init; }

    /// <summary>Outcome fail or offside (offside counts as a failure, per SPADL).</summary>
    public required int NotSuccessful { get; init; }

    /// <summary>Outcome tagged but neither success nor a failure (for example a SPADL card result or text this version does not know). Not a failed pass, and left out of the success rate.</summary>
    public required int Other { get; init; }

    /// <summary>Outcome not tagged.</summary>
    public required int OutcomeUnknown { get; init; }

    /// <summary>Successful / (Successful + NotSuccessful). UNKNOWN(NotTagged) when no pass has a known outcome, UNKNOWN(NotApplicable) when there is no pass.</summary>
    public Known<double> SuccessRate =>
        Successful + NotSuccessful > 0
            ? Known.Of((double)Successful / (Successful + NotSuccessful))
            : Known.Unknown<double>(Total > 0 ? UnknownReason.NotTagged : UnknownReason.NotApplicable);
}

/// <summary>Foul counts; cards come from the outcome (yellow, yellow_card, red, red_card).</summary>
public sealed record FoulStats
{
    /// <summary>All fouls.</summary>
    public required int Total { get; init; }

    /// <summary>Outcome no_card.</summary>
    public required int NoCard { get; init; }

    /// <summary>Yellow cards.</summary>
    public required int Yellow { get; init; }

    /// <summary>Red cards.</summary>
    public required int Red { get; init; }

    /// <summary>Another tagged outcome (for example SPADL success or fail), not read as a card or no card.</summary>
    public required int OtherOutcome { get; init; }

    /// <summary>Outcome not tagged.</summary>
    public required int OutcomeUnknown { get; init; }
}

/// <summary>
/// The counts of one group of events. Every event is in exactly one of: a mapped SPADL category (<see cref="ByCategory"/>), a button without a SPADL type
/// (<see cref="GeneralByCode"/>), a SPADL type missing from the map (<see cref="UnmappedByType"/>), or a button that could not be found (<see cref="ButtonMissingByCode"/>).
/// </summary>
public sealed record StatsBlock
{
    /// <summary>All events in the group; equals the sum of the four partitions above.</summary>
    public required int EventCount { get; init; }

    /// <summary>Events per exclusive category (every category is listed, zeros included).</summary>
    public required IReadOnlyDictionary<ActionCategory, int> ByCategory { get; init; }

    /// <summary>Events per kind: the 22 SPADL types plus corner_unspecified and freekick_unspecified (every kind is listed, zeros included).</summary>
    public required IReadOnlyDictionary<string, int> ByType { get; init; }

    /// <summary>Events of buttons without a SPADL type, counted by the code of the button (ordinal order).</summary>
    public required IReadOnlyDictionary<string, int> GeneralByCode { get; init; }

    /// <summary>Events of a button whose SPADL type is not in the map, counted by type.</summary>
    public required IReadOnlyDictionary<string, int> UnmappedByType { get; init; }

    /// <summary>Events whose button was not found in the template version the event names, counted by event code.</summary>
    public required IReadOnlyDictionary<string, int> ButtonMissingByCode { get; init; }

    /// <summary>Set pieces per type (throw_in, freekick_*, corner_*, goalkick, shot_penalty, shot_freekick, plus corner_unspecified and freekick_unspecified for buttons that do not say which kind); all types listed.</summary>
    public required IReadOnlyDictionary<string, int> SetPieces { get; init; }

    /// <summary>Shots.</summary>
    public required ShotStats Shots { get; init; }

    /// <summary>Passes.</summary>
    public required PassStats Passes { get; init; }

    /// <summary>Fouls.</summary>
    public required FoulStats Fouls { get; init; }
}

internal sealed class StatsAccumulator
{
    private static readonly ActionCategory[] Categories = Enum.GetValues<ActionCategory>();

    public int Events;

    public readonly Dictionary<ActionCategory, int> Category = Categories.ToDictionary(c => c, _ => 0);
    public readonly Dictionary<string, int> ByType = SpadlTypeMap.Kinds.ToDictionary(r => r.Type, _ => 0, StringComparer.Ordinal);
    public readonly Dictionary<string, int> General = new(StringComparer.Ordinal);
    public readonly Dictionary<string, int> Unmapped = new(StringComparer.Ordinal);
    public readonly Dictionary<string, int> ButtonMissing = new(StringComparer.Ordinal);
    public readonly Dictionary<string, int> SetPieces = SpadlTypeMap.SetPieceTypes.ToDictionary(t => t, _ => 0, StringComparer.Ordinal);
    public readonly Dictionary<ShotOutcomeClass, int> ShotClasses = Enum.GetValues<ShotOutcomeClass>().ToDictionary(c => c, _ => 0);
    public int PassOk;
    public int PassNot;
    public int PassOther;
    public int PassUnknown;
    public int FoulNoCard;
    public int FoulYellow;
    public int FoulRed;
    public int FoulOther;
    public int FoulUnknown;

    public void AddMapped(SpadlTypeInfo info, Known<string> outcome)
    {
        Events++;
        Category[info.Category]++;
        ByType[info.Type]++;
        if (info.IsSetPiece) SetPieces[info.Type]++;
        if (info.IsShot) ShotClasses[OutcomeText.ClassifyShot(outcome)]++;
        if (info.IsPass)
        {
            switch (OutcomeText.ClassifyPass(outcome))
            {
                case PassOutcomeClass.Success: PassOk++; break;
                case PassOutcomeClass.Failed: PassNot++; break;
                case PassOutcomeClass.Other: PassOther++; break;
                default: PassUnknown++; break;
            }
        }

        if (info.Category == ActionCategory.Foul) AddFoul(outcome);
    }

    public void AddGeneral(string code)
    {
        Events++;
        Bump(General, code);
    }

    public void AddUnmapped(string type)
    {
        Events++;
        Bump(Unmapped, type);
    }

    public void AddButtonMissing(string code)
    {
        Events++;
        Bump(ButtonMissing, code);
    }

    public void Add(StatsAccumulator other)
    {
        Events += other.Events;
        foreach (var kv in other.Category) Category[kv.Key] += kv.Value;
        foreach (var kv in other.ByType) ByType[kv.Key] += kv.Value;
        foreach (var kv in other.SetPieces) SetPieces[kv.Key] += kv.Value;
        foreach (var kv in other.ShotClasses) ShotClasses[kv.Key] += kv.Value;
        foreach (var kv in other.General) Bump(General, kv.Key, kv.Value);
        foreach (var kv in other.Unmapped) Bump(Unmapped, kv.Key, kv.Value);
        foreach (var kv in other.ButtonMissing) Bump(ButtonMissing, kv.Key, kv.Value);
        PassOk += other.PassOk;
        PassNot += other.PassNot;
        PassOther += other.PassOther;
        PassUnknown += other.PassUnknown;
        FoulNoCard += other.FoulNoCard;
        FoulYellow += other.FoulYellow;
        FoulRed += other.FoulRed;
        FoulOther += other.FoulOther;
        FoulUnknown += other.FoulUnknown;
    }

    public StatsBlock Build()
    {
        var shots = ShotClasses.Values.Sum();
        var fouls = Category[ActionCategory.Foul];
        return new StatsBlock
        {
            EventCount = Events,
            ByCategory = Sorted(Category),
            ByType = Sorted(ByType),
            GeneralByCode = Sorted(General),
            UnmappedByType = Sorted(Unmapped),
            ButtonMissingByCode = Sorted(ButtonMissing),
            SetPieces = Sorted(SetPieces),
            Shots = new ShotStats
            {
                Total = shots,
                Goals = ShotClasses[ShotOutcomeClass.Goal],
                OnTarget = ShotClasses[ShotOutcomeClass.OnTarget],
                Saved = ShotClasses[ShotOutcomeClass.Saved],
                OffTarget = ShotClasses[ShotOutcomeClass.OffTarget],
                Blocked = ShotClasses[ShotOutcomeClass.Blocked],
                NoGoalUnspecified = ShotClasses[ShotOutcomeClass.NoGoalUnspecified],
                Other = ShotClasses[ShotOutcomeClass.Other],
                OutcomeUnknown = ShotClasses[ShotOutcomeClass.OutcomeUnknown],
            },
            Passes = new PassStats { Total = PassOk + PassNot + PassOther + PassUnknown, Successful = PassOk, NotSuccessful = PassNot, Other = PassOther, OutcomeUnknown = PassUnknown },
            Fouls = new FoulStats { Total = fouls, NoCard = FoulNoCard, Yellow = FoulYellow, Red = FoulRed, OtherOutcome = FoulOther, OutcomeUnknown = FoulUnknown },
        };
    }

    private void AddFoul(Known<string> outcome)
    {
        if (!outcome.TryGetValue(out var o)) FoulUnknown++;
        else if (o is "yellow" or "yellow_card") FoulYellow++;
        else if (o is "red" or "red_card") FoulRed++;
        else if (string.Equals(o, "no_card", StringComparison.Ordinal)) FoulNoCard++;
        else FoulOther++;
    }

    private static void Bump(Dictionary<string, int> d, string key, int by = 1) => d[key] = d.GetValueOrDefault(key) + by;

    private static ReadOnlyDictionary<TKey, int> Sorted<TKey>(Dictionary<TKey, int> d)
        where TKey : notnull =>
        new(new SortedDictionary<TKey, int>(d, typeof(TKey) == typeof(string) ? (IComparer<TKey>)(object)StringComparer.Ordinal : Comparer<TKey>.Default));
}

internal enum PassOutcomeClass
{
    Success,
    Failed,
    Other,
    Unknown,
}

internal static class OutcomeText
{
    /// <summary>success is a completed pass; fail and offside are failed passes (SPADL); any other tagged text is neither, so it is not counted as a failure.</summary>
    public static PassOutcomeClass ClassifyPass(Known<string> outcome)
    {
        if (!outcome.TryGetValue(out var o)) return PassOutcomeClass.Unknown;
        return o switch
        {
            "success" => PassOutcomeClass.Success,
            "fail" or "offside" => PassOutcomeClass.Failed,
            _ => PassOutcomeClass.Other,
        };
    }

    public static ShotOutcomeClass ClassifyShot(Known<string> outcome)
    {
        if (!outcome.TryGetValue(out var o)) return ShotOutcomeClass.OutcomeUnknown;
        return o switch
        {
            // SPADL convention: a shot whose result is "success" is a goal (fail = no goal). The Research template uses the SPADL results.
            "goal" or "success" => ShotOutcomeClass.Goal,
            "on_target" => ShotOutcomeClass.OnTarget,
            "saved" => ShotOutcomeClass.Saved,
            "off_target" or "missed" => ShotOutcomeClass.OffTarget,
            "blocked" => ShotOutcomeClass.Blocked,
            "fail" or "offside" => ShotOutcomeClass.NoGoalUnspecified,
            _ => ShotOutcomeClass.Other,
        };
    }
}
