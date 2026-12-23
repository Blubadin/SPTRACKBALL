using System.Globalization;
using System.Reflection;
using Sptb.Analytics.Possession;
using Sptb.Domain;
using Xunit;
using static Sptb.Analytics.Tests.Possession.PossessionFixtures;
using static Sptb.Analytics.Tests.Tagging.TagFixtures;

namespace Sptb.Analytics.Tests.Possession;

public sealed class PossessionOptionsTests
{
    [Fact]
    public void Every_option_is_exported_and_changing_it_changes_the_text()
    {
        var properties = typeof(PossessionOptions).GetProperties(BindingFlags.Public | BindingFlags.Instance).Where(p => p.SetMethod is not null).ToList();
        var defaults = PossessionOptions.Default.ToKeyValues();
        Assert.Equal(properties.Count, defaults.Count);
        foreach (var p in properties)
        {
            var key = string.Concat(p.Name.Select((ch, i) => char.IsUpper(ch) ? (i > 0 ? "_" : string.Empty) + char.ToLowerInvariant(ch) : ch.ToString()));
            var changed = new PossessionOptions();
            var value = p.GetValue(changed)!;
            object other = value switch
            {
                bool b => !b,
                int n => n + 1,
                double d => d + 0.25,
                _ => throw new InvalidOperationException(p.Name),
            };
            p.SetValue(changed, other);
            var before = defaults.Single(kv => kv.Key == key).Value;
            var after = changed.ToKeyValues().Single(kv => kv.Key == key).Value;
            Assert.NotEqual(before, after);
            Assert.Equal(Convert.ToString(other, CultureInfo.InvariantCulture)!.ToLowerInvariant(), after);
        }
    }

    [Fact]
    public void The_defaults_are_the_capsule_values_and_valid()
    {
        PossessionOptions.Default.Validate();
        Assert.Equal(
            ["2", "3", "0.5", "500", "200", "4000", "1000", "true", "true", "0.5", "300"],
            PossessionOptions.Default.ToKeyValues().Select(kv => kv.Value));
    }

    [Fact]
    public void Nonsense_is_refused()
    {
        var d = new PossessionOptions();
        PossessionOptions[] bad =
        [
            d with { AcquireRadiusMetres = 0 },
            d with { AcquireRadiusMetres = double.NaN },
            d with { KeepRadiusMetres = 1.9 },
            d with { KeepRadiusMetres = double.PositiveInfinity },
            d with { ContestMarginMetres = -0.1 },
            d with { MinHoldMs = 0 },
            d with { MaxRunGapMs = -1 },
            d with { MaxLooseCarryMs = -1 },
            d with { ResetAfterUnknownMs = -1 },
            d with { MinKnownFractionForShare = 1.1 },
            d with { MinKnownFractionForShare = double.NaN },
            d with { BinSeconds = 0 },
        ];
        foreach (var o in bad)
        {
            Assert.Throws<ArgumentException>(o.Validate);
            Assert.Throws<ArgumentException>(() => Run(new Scene(5).Build(), o));
        }
    }
}

/// <summary>The rest of the comparison rules.</summary>
public sealed class PossessionComparerRuleTests
{
    private static PossessionReference Ref(long from, long to, Guid team, string by = "person") => new(V1, new FrameSpan(from, to), team, by);

    private static PossessionResult Standard() => Run(new Scene(250).A(0, 99).B(125, 249).Build());

    [Fact]
    public void Codes_must_be_named()
    {
        Assert.Throws<ArgumentException>(() => PossessionComparer.ReferencesFromEvents([], MatchId, []));
        Assert.Throws<ArgumentException>(() => PossessionComparer.ReferencesFromEvents([], MatchId, null!));
    }

    [Fact]
    public void Table_authors_other_teams_and_frames_outside_are_reported()
    {
        var c = PossessionComparer.Compare(Standard(), [Ref(0, 9, Away, "AI (x)"), Ref(5, 9, Away, "person"), Ref(240, 259, Away, "person"), Ref(0, 9, G(99), "z")]);

        Assert.Equal(["AI (x)", "person", "z"], c.CreatedBy);
        Assert.Equal(1, c.ReferencesOfOtherTeam);
        Assert.Equal(20, c.UsedReferenceFrames);
        Assert.Equal(10, c.FramesOutsideTimeline);
        Assert.Equal(10, c.Table[1].HeldHome);
        Assert.Equal(10, c.Table[1].HeldAway);
        Near(0.5, c.AgreementOverReference);
    }

    [Fact]
    public void A_change_next_to_conflicting_labels_is_uncertain_and_not_paired()
    {
        var c = PossessionComparer.Compare(Standard(), [Ref(0, 129, Home), Ref(120, 249, Away)]);

        Assert.Equal(0, c.Changes.ReferenceChanges);
        Assert.Equal(1, c.Changes.UncertainReferenceChanges);
        Assert.Equal(0, c.Changes.Matched);
        Assert.Equal((0, 1), (c.Changes.Extra, c.Changes.UnmatchedOutsideReference)); // the machine change at 125 sits on conflicting frames
        Assert.Equal(U<double>(UnknownReason.NotObserved), c.Changes.MedianSignedFrames);
    }

    [Fact]
    public void Missed_unknown_time_and_outside_changes_are_told_apart()
    {
        var missed = PossessionComparer.Compare(Standard(), [Ref(0, 49, Home), Ref(50, 99, Away)]);
        Assert.Equal((1, 0, 1, 0, 1), (missed.Changes.ReferenceChanges, missed.Changes.Matched, missed.Changes.Missed, missed.Changes.Extra, missed.Changes.UnmatchedOutsideReference));

        var unknownTime = PossessionComparer.Compare(Run(new Scene(200).A(0, 99).NoBall(100, 109).B(110, 199).Build()), [Ref(0, 99, Home), Ref(100, 199, Away)]);
        Assert.Equal((1, 1, 0, 1), (unknownTime.Changes.MachineChanges, unknownTime.Changes.MachineChangesUnknownTime, unknownTime.Changes.Matched, unknownTime.Changes.Missed));
    }

    [Fact]
    public void The_window_is_inclusive_and_can_be_set()
    {
        PossessionReference[] refs = [Ref(0, 74, Home), Ref(75, 249, Away)]; // machine changes at 125: 50 frames = 2 s late
        Assert.Equal(1, PossessionComparer.Compare(Standard(), refs).Changes.Matched);
        Assert.Equal(0, PossessionComparer.Compare(Standard(), refs, new PossessionCompareOptions { MatchWindowMs = 1960 }).Changes.Matched);
    }

    [Fact]
    public void Without_ball_in_play_there_is_no_agreement_over_the_reference()
    {
        var scene = new Scene(100).A(0, 99);
        scene.InPlay.Clear();
        var c = PossessionComparer.Compare(Run(scene.Build()), [Ref(0, 99, Home)]);

        Assert.Equal(U<double>(UnknownReason.NotTagged), c.AgreementOverReference);
        Assert.Equal(U<double>(UnknownReason.NotTagged), c.AnsweredFraction);
        Near(1.0, c.AgreementWhereKnown);
    }

    [Fact]
    public void Out_of_play_reference_frames_are_in_the_table_only_and_no_change_crosses_them()
    {
        var scene = new Scene(200).A(0, 99).B(120, 199);
        scene.InPlay.Clear();
        scene.InPlay.AddRange([(0, 99), (120, 199)]);
        var c = PossessionComparer.Compare(Run(scene.Build()), [Ref(0, 109, Home), Ref(110, 199, Away)]);

        Assert.Equal(10, c.Table[0].OutOfPlay);
        Assert.Equal(10, c.Table[1].OutOfPlay);
        Assert.Equal((200L, 180L), (c.UsedReferenceFrames, c.InPlayReferenceFrames));
        Near(1.0, c.AgreementOverReference);
        Assert.Equal(0, c.Changes.ReferenceChanges);
    }
}
