using System.Windows.Data;
using System.Windows.Markup;

namespace Sptb.Desktop.Localization;

/// <summary>
/// <c>{loc:Tr Key}</c> in XAML: a one-way binding to <see cref="Loc.Instance"/>[Key], so the text follows a language switch at once.
/// </summary>
[MarkupExtensionReturnType(typeof(object))]
public sealed class TrExtension : MarkupExtension
{
    /// <summary>Creates the extension (XAML property syntax).</summary>
    public TrExtension()
    {
    }

    /// <summary>Creates the extension for <paramref name="key"/>.</summary>
    public TrExtension(string key)
    {
        Key = key;
    }

    /// <summary>Gets or sets the resource key.</summary>
    [ConstructorArgument("key")]
    public string Key { get; set; } = string.Empty;

    /// <inheritdoc/>
    public override object ProvideValue(IServiceProvider serviceProvider)
    {
        var binding = new Binding($"[{Key}]") { Source = Loc.Instance, Mode = BindingMode.OneWay };
        return binding.ProvideValue(serviceProvider);
    }
}
