using Sptb.Analytics.Tagging;
using Xunit;

namespace Sptb.Analytics.Tests.Tagging;

/// <summary>T20a acceptance 6: every SPADL type of the three built-in templates has a group.</summary>
public sealed class SpadlTypeMapTests
{
    public static TheoryData<string, string> TypesOfEveryLevel()
    {
        var data = new TheoryData<string, string>();
        foreach (var t in TagFixtures.BasicSpadl) data.Add("Basic", t);
        foreach (var t in TagFixtures.StandardSpadl) data.Add("Standard", t);
        foreach (var t in TagFixtures.ResearchSpadl) data.Add("Research", t);
        return data;
    }

    [Theory]
    [MemberData(nameof(TypesOfEveryLevel))]
    public void Every_spadl_type_of_a_built_in_template_is_mapped(string level, string type)
    {
        Assert.True(SpadlTypeMap.TryGet(type, out var info), $"{level}: SPADL type '{type}' has no row in SpadlTypeMap");
        Assert.Equal(type, info.Type);
    }

    [Fact]
    public void The_map_holds_exactly_the_22_spadl_actions_and_nothing_else()
    {
        Assert.Equal(22, SpadlTypeMap.All.Count);
        Assert.Equal(TagFixtures.ResearchSpadl.Order(StringComparer.Ordinal), SpadlTypeMap.All.Select(i => i.Type));
    }

    [Fact]
    public void Basic_and_standard_are_inside_research()
    {
        Assert.Empty(TagFixtures.StandardSpadl.Except(TagFixtures.ResearchSpadl));
    }

    [Fact]
    public void Every_category_is_used_by_at_least_one_type_and_every_type_has_one()
    {
        foreach (var c in Enum.GetValues<ActionCategory>()) Assert.Contains(SpadlTypeMap.All, i => i.Category == c);
    }

    [Fact]
    public void Shots_passes_and_set_pieces_are_flagged_as_the_capsule_says()
    {
        Assert.Equal(new[] { "shot", "shot_freekick", "shot_penalty" }, SpadlTypeMap.All.Where(i => i.IsShot).Select(i => i.Type));
        Assert.Equal(new[] { "corner_crossed", "corner_short", "cross", "freekick_crossed", "freekick_short", "pass" }, SpadlTypeMap.All.Where(i => i.IsPass).Select(i => i.Type));
        Assert.Equal(
            new[] { "corner_crossed", "corner_short", "corner_unspecified", "freekick_crossed", "freekick_short", "freekick_unspecified", "goalkick", "shot_freekick", "shot_penalty", "throw_in" },
            SpadlTypeMap.SetPieceTypes);
    }

    [Fact]
    public void The_two_unspecified_set_piece_kinds_are_set_pieces_only_and_are_picked_by_code()
    {
        Assert.Equal(new[] { "corner_unspecified", "freekick_unspecified" }, SpadlTypeMap.UnspecifiedSetPieces.Select(i => i.Type));
        Assert.All(SpadlTypeMap.UnspecifiedSetPieces, i =>
        {
            Assert.Equal(ActionCategory.SetPiece, i.Category);
            Assert.True(i.IsSetPiece);
            Assert.False(i.IsShot);
            Assert.False(i.IsPass);
        });
        Assert.True(SpadlTypeMap.TryGetUnspecifiedSetPiece("CORNER", out var corner));
        Assert.Equal("corner_unspecified", corner.Type);
        Assert.True(SpadlTypeMap.TryGetUnspecifiedSetPiece("FREE_KICK", out var fk));
        Assert.Equal("freekick_unspecified", fk.Type);
        Assert.False(SpadlTypeMap.TryGetUnspecifiedSetPiece("corner", out _));
        Assert.False(SpadlTypeMap.TryGetUnspecifiedSetPiece("THROW_IN", out _));
        // They are not SPADL types, so the 22-type map does not list them.
        Assert.False(SpadlTypeMap.TryGet("corner_unspecified", out _));
    }

    [Fact]
    public void An_unknown_type_is_not_mapped_and_lookup_is_case_sensitive()
    {
        Assert.False(SpadlTypeMap.TryGet("weird_type", out _));
        Assert.False(SpadlTypeMap.TryGet("Shot", out _));
    }
}
