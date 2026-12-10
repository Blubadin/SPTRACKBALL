using Sptb.Analytics.Tagging;
using Sptb.Domain;
using Xunit;

namespace Sptb.Storage.Tests;

/// <summary>
/// T20a drift guard: the tag statistics group events by <see cref="SpadlTypeMap"/>. If a built-in template gains a SPADL type (or an ambiguous button with a new
/// code) without a row there, this test fails instead of the statistics silently counting it as an unmapped type.
/// </summary>
public sealed class SpadlMapDriftTests
{
    public static TheoryData<string> Levels() => new() { "Basic", "Standard", "Research" };

    [Theory]
    [MemberData(nameof(Levels))]
    public void Every_button_of_a_built_in_template_has_a_group_in_the_tag_statistics(string level)
    {
        var template = BuiltInTemplates.Definitions.Single(d => d.Template.Level.ToString() == level);
        Assert.NotEmpty(template.Buttons);
        foreach (var b in template.Buttons)
        {
            if (b.SpadlType.TryGetValue(out var type))
            {
                Assert.True(SpadlTypeMap.TryGet(type, out _), $"{level}/{b.Code}: SPADL type '{type}' has no row in SpadlTypeMap");
            }
            else if (b.SpadlType.Reason == UnknownReason.Ambiguous)
            {
                Assert.True(SpadlTypeMap.TryGetUnspecifiedSetPiece(b.Code, out _), $"{level}/{b.Code}: ambiguous SPADL type but no unspecified set-piece kind for this code");
            }
            else
            {
                Assert.Equal(UnknownReason.NotApplicable, b.SpadlType.Reason);
            }
        }
    }

    [Fact]
    public void The_spadl_types_of_all_three_levels_together_are_exactly_the_22_of_the_map()
    {
        var all = BuiltInTemplates.Definitions.SelectMany(d => d.Buttons).Where(b => b.SpadlType.IsKnown).Select(b => b.SpadlType.Value).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
        Assert.Equal(SpadlTypeMap.All.Select(i => i.Type).ToArray(), all);
    }
}
