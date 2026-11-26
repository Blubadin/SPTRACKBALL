using System.Globalization;
using System.Resources;

namespace Sptb.Desktop.Resources;

/// <summary>
/// Strongly typed wrapper for localized desktop UI strings.
/// </summary>
public static class Strings
{
    private static readonly ResourceManager Manager =
        new("Sptb.Desktop.Resources.Strings", typeof(Strings).Assembly);

    /// <summary>
    /// Gets the localized application window title.
    /// </summary>
    public static string AppTitle =>
        Manager.GetString(nameof(AppTitle), CultureInfo.CurrentUICulture) ?? string.Empty;
}
