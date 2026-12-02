// Adapted from SportScout v2 src/SportScout.Design/ThemeManager.cs (read-only reference, C:\dev\SportScout); namespace changed, Dark/Light only, no density switch.
using System.Collections.ObjectModel;
using System.Windows;

namespace Sptb.Desktop.Theming;

/// <summary>The palette in use. Dark is the default (less glare around the video).</summary>
public enum ThemeKind
{
    /// <summary>Dark theme.</summary>
    Dark,

    /// <summary>Light theme.</summary>
    Light,
}

/// <summary>Switches the theme of the running app.</summary>
public interface IThemeService
{
    /// <summary>Gets the theme in use.</summary>
    ThemeKind Current { get; }

    /// <summary>Switches to <paramref name="theme"/> at once (no window is recreated).</summary>
    void Apply(ThemeKind theme);
}

/// <summary>
/// Puts the token dictionaries and the control styles into a resource dictionary and switches the colour tokens at run time. Every control refers to colours with
/// DynamicResource, so <see cref="Apply"/> can be called again with another theme and the visible UI follows immediately.
/// </summary>
public static class ThemeManager
{
    private const string Prefix = "/SPTRACKBALL;component/Theming/";

    /// <summary>Gets the shared (theme-independent) tokens.</summary>
    public static Uri SharedUri { get; } = Pack("Tokens.Shared.xaml");

    /// <summary>Gets the control styles.</summary>
    public static Uri ControlsUri { get; } = Pack("Controls.xaml");

    /// <summary>Resource file of a theme's colour tokens.</summary>
    public static Uri ThemeUri(ThemeKind theme) => theme switch
    {
        ThemeKind.Dark => Pack("Tokens.Dark.xaml"),
        ThemeKind.Light => Pack("Tokens.Light.xaml"),
        _ => throw new ArgumentOutOfRangeException(nameof(theme)),
    };

    /// <summary>Installs (first call) or switches (later calls) the theme in <paramref name="resources"/>, usually <c>Application.Current.Resources</c>.</summary>
    public static void Apply(ResourceDictionary resources, ThemeKind theme)
    {
        ArgumentNullException.ThrowIfNull(resources);
        var merged = resources.MergedDictionaries;
        if (!merged.Any(d => d.Source == SharedUri))
        {
            merged.Add(new ResourceDictionary { Source = SharedUri });
            merged.Add(new ResourceDictionary { Source = ControlsUri });
        }

        var next = ThemeUri(theme);
        RemoveThemes(merged);
        merged.Add(new ResourceDictionary { Source = next });
    }

    private static void RemoveThemes(Collection<ResourceDictionary> merged)
    {
        var themes = Enum.GetValues<ThemeKind>().Select(ThemeUri).ToHashSet();
        for (var i = merged.Count - 1; i >= 0; i--)
        {
            if (merged[i].Source is { } source && themes.Contains(source))
            {
                merged.RemoveAt(i);
            }
        }
    }

    private static Uri Pack(string relative) => new(Prefix + relative, UriKind.Relative);
}

/// <summary><see cref="IThemeService"/> over the application resources.</summary>
public sealed class ApplicationThemeService : IThemeService
{
    private readonly ResourceDictionary _resources;

    /// <summary>Creates the service and installs <paramref name="initial"/>.</summary>
    public ApplicationThemeService(ResourceDictionary resources, ThemeKind initial)
    {
        _resources = resources ?? throw new ArgumentNullException(nameof(resources));
        Apply(initial);
    }

    /// <inheritdoc/>
    public ThemeKind Current { get; private set; }

    /// <inheritdoc/>
    public void Apply(ThemeKind theme)
    {
        ThemeManager.Apply(_resources, theme);
        Current = theme;
    }
}
