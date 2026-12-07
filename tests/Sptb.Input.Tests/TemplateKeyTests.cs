using Sptb.Input;
using Sptb.Storage;
using Xunit;

namespace Sptb.Input.Tests;

/// <summary>The hotkey and pad text stored in each built-in button must be what the registry binds to that button's slot (tagging spec section 5).</summary>
public sealed class TemplateKeyTests
{
    [Fact]
    public void Built_in_buttons_carry_the_registry_key_and_pad_label_of_their_page_slot()
    {
        var registry = CommandRegistry.CreateDefault();
        foreach (var definition in BuiltInTemplates.Definitions)
        {
            for (var i = 0; i < definition.Buttons.Count; i++)
            {
                var slot = i % BuiltInTemplates.PageSize + 1;
                var command = registry.Get($"event.{slot:D2}");
                var button = definition.Buttons[i];
                Assert.Equal(registry.KeysOf(command.Id).Single().Label, button.Hotkey);
                Assert.Equal(command.Pad!.Value.Label, button.PadBinding);
            }
        }
    }

    [Fact]
    public void A_template_never_has_more_buttons_per_page_than_event_commands()
    {
        var registry = CommandRegistry.CreateDefault();
        var slots = registry.Commands.Count(c => c.EventSlot is not null);
        Assert.Equal(BuiltInTemplates.PageSize, slots);
        Assert.All(BuiltInTemplates.Definitions, d => Assert.InRange(d.Buttons.Count, 1, 2 * slots));
    }
}
