using Sptb.Analytics.Possession;
using Sptb.Domain;
using Xunit;
using static Sptb.Analytics.Tests.Possession.PossessionFixtures;
using static Sptb.Analytics.Tests.Tagging.TagFixtures;

namespace Sptb.Analytics.Tests.Possession;

/// <summary>Acceptance 6: comparison with labels.</summary>
public sealed class PossessionCompareTests
{
    private static PossessionReference Ref(long from, long to, Guid team, string by = "person") => new(V1, new FrameSpan(from, to), team, by);

    private static List<PossessionReference> Truth() => [Ref(0, 124, Home), Ref(125, 249, Away)];

    [Fact]
    public void A_matching_result_agrees_completely()
    {
        var c = PossessionComparer.Compare(Run(new Scene(250).A(0, 99).B(125, 249).Build()), Truth());

        Near(1.0, c.AgreementOverReference);
        Near(1.0, c.AgreementWhereKnown);
        Assert.Equal(1, c.Changes.Matched);
        Near(0, c.Changes.MedianSignedFrames);
    }

    [Fact]
    public void Unknown_frames_count_against_the_first_agreement_only()
    {
        var r = Run(new Scene(250).A(0, 99).NoBall(100, 124).B(125, 249).Build());
        var c = PossessionComparer.Compare(r, Truth());

        Near(0.90, c.AgreementOverReference);
        Near(1.0, c.AgreementWhereKnown);
        Near(0.90, c.AnsweredFraction);
    }

    [Fact]
    public void A_machine_change_10_frames_late_gives_a_median_error_of_plus_10_frames()
    {
        var r = Run(new Scene(250).A(0, 109).B(135, 249).Build());
        var c = PossessionComparer.Compare(r, Truth());

        Assert.Equal(1, c.Changes.Matched);
        Near(10, c.Changes.MedianSignedFrames);
        Near(10, c.Changes.MedianAbsoluteFrames);
        Near(0.4, c.Changes.MedianSignedSeconds);
    }

    [Fact]
    public void Events_that_cannot_be_used_are_skipped_and_counted()
    {
        Event E(int n, long from, long to, Known<Guid> team, bool deleted = false, Source source = Source.Human, string code = "POSSESSION", Guid? match = null) =>
            Ev(n, V1, from, code, team, U<Guid>(), U<string>(), endFrame: to, deleted: deleted, matchId: match) with { Source = source };
        var events = new[]
        {
            E(1, 0, 124, K(Home)),
            E(2, 125, 249, K(Away)),
            E(3, 0, 10, K(Away)),
            E(4, 0, 10, U<Guid>()),
            E(5, 0, 10, K(Away), deleted: true),
            E(6, 0, 10, K(Away), source: Source.Cv),
            E(7, 0, 10, K(Away), code: "ATTACK"),
            E(8, 0, 10, K(Away), match: G(2)),
        };
        var set = PossessionComparer.ReferencesFromEvents(events, MatchId, ["POSSESSION"]);

        Assert.Equal(3, set.References.Count);
        Assert.Equal((1, 1, 1, 1, 1), (set.SkippedOtherCode, set.SkippedOtherMatch, set.SkippedDeleted, set.SkippedNotHuman, set.SkippedUnknownTeam));
        var c = PossessionComparer.Compare(Run(new Scene(250).A(0, 99).B(125, 249).Build()), set.References);
        Assert.Equal(11, c.ConflictingFrames);
        Assert.Equal(239, c.UsedReferenceFrames);
        Near(1.0, c.AgreementOverReference);
    }
}
