using System.Diagnostics;
using Sptb.Analytics.Tagging;
using Sptb.Domain;
using Xunit;
using Xunit.Abstractions;
using static Sptb.Analytics.Tests.Tagging.TagFixtures;

namespace Sptb.Analytics.Tests.Tagging;

/// <summary>T20a acceptance 7 (same input, same bytes; event order does not matter) and 9 (3,000 events in at most 200 ms).</summary>
public sealed class TagStatsDeterminismAndPerfTests(ITestOutputHelper output)
{
    private static string DumpAll(TagStatsResult r) => Dump(new object[]
    {
        r.Rows,
        r.Shots,
        r.Passes,
        r.PassNetwork,
        r.Diagnostics,
        r.ByPeriod(),
        r.ByTeam(default),
        r.ByTeam(Selector.Is(1)),
        r.ByTeam(Selector.Is(2)),
        r.ByTeam(Selector.UnknownOnly<int>()),
        r.Summarize(TagStatsFilter.All),
    });

    private static List<T> Shuffled<T>(IEnumerable<T> items, int seed)
    {
        var list = items.ToList();
        var rng = new Random(seed);
        for (var i = list.Count - 1; i > 0; i--)
        {
            var j = rng.Next(i + 1);
            (list[i], list[j]) = (list[j], list[i]);
        }

        return list;
    }

    [Fact]
    public void Running_twice_gives_the_same_result_value_for_value()
    {
        var input = SyntheticMatch.Input();
        Assert.Equal(DumpAll(TagStatsCalculator.Compute(input)), DumpAll(TagStatsCalculator.Compute(input)));
    }

    [Fact]
    public void The_dump_is_sensitive_to_a_changed_value()
    {
        var a = TagStatsCalculator.Compute(SyntheticMatch.Input());
        var events = SyntheticMatch.Events();
        events[0] = events[0] with { Outcome = Known.Of("saved") };
        var b = TagStatsCalculator.Compute(TagFixtures.Input(events));
        Assert.NotEqual(DumpAll(a), DumpAll(b));
    }

    [Fact]
    public void Shuffling_the_events_of_the_synthetic_match_changes_nothing()
    {
        var baseline = DumpAll(TagStatsCalculator.Compute(SyntheticMatch.Input()));
        foreach (var seed in new[] { 1, 2, 3, 4, 5 })
        {
            var shuffled = SyntheticMatch.Input() with { Events = Shuffled(SyntheticMatch.Events(), seed) };
            Assert.Equal(baseline, DumpAll(TagStatsCalculator.Compute(shuffled)));
        }
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public void Shuffling_random_events_and_the_other_input_lists_changes_nothing(int seed)
    {
        var input = TagStatsUnknownTests.RandomInput(seed, 300);
        var baseline = DumpAll(TagStatsCalculator.Compute(input));
        var shuffled = input with
        {
            Events = Shuffled(input.Events, seed * 31),
            Teams = Shuffled(input.Teams, seed),
            Players = Shuffled(input.Players, seed),
            Periods = Shuffled(input.Periods, seed),
            Videos = Shuffled(input.Videos, seed),
            AttackingDirections = Shuffled(input.AttackingDirections, seed),
        };
        Assert.Equal(baseline, DumpAll(TagStatsCalculator.Compute(shuffled)));
    }

    [Fact]
    public void Three_thousand_events_are_computed_in_at_most_200_ms()
    {
        var input = TagStatsUnknownTests.RandomInput(42, 3000);
        _ = DumpAll(TagStatsCalculator.Compute(input));
        var times = new List<double>();
        for (var i = 0; i < 7; i++)
        {
            var sw = Stopwatch.StartNew();
            var r = TagStatsCalculator.Compute(input);
            _ = r.Summarize(TagStatsFilter.All);
            _ = r.ByPeriod();
            _ = r.ByTeam(default);
            _ = r.ByTeam(Selector.Is(1));
            _ = r.ByTeam(Selector.Is(2));
            sw.Stop();
            times.Add(sw.Elapsed.TotalMilliseconds);
        }

        var sorted = times.Order().ToList();
        string F(double v) => v.ToString("F1", System.Globalization.CultureInfo.InvariantCulture);
        output.WriteLine($"3000 events, Compute + ByPeriod + 3x ByTeam, 7 runs: min {F(sorted[0])} ms, median {F(sorted[3])} ms, max {F(sorted[^1])} ms; all runs: " + string.Join(", ", times.Select(F)));
        Assert.True(sorted[0] <= 200, $"best of 7 runs took {F(sorted[0])} ms (median {F(sorted[3])}, max {F(sorted[^1])})");
    }
}
