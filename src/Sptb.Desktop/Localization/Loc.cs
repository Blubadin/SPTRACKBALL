using System.ComponentModel;
using System.Globalization;
using System.Resources;

namespace Sptb.Desktop.Localization;

/// <summary>UI language. The neutral resource file is English; Thai is <c>Strings.th.resx</c>.</summary>
public enum AppLanguage
{
    /// <summary>Thai.</summary>
    Thai,

    /// <summary>English.</summary>
    English,
}

/// <summary>
/// The UI text of the current language (MASTER §3 invariant 9: every text from <c>Strings.resx</c> / <c>Strings.th.resx</c>). Switching <see cref="Language"/> is instant:
/// XAML binds through <see cref="TrExtension"/> to the indexer, which this object re-announces (<c>Item[]</c>), and view models refresh on <see cref="LanguageChanged"/>.
/// No window is recreated and the app is not restarted (unlike v2's WpfLanguageSwitcher).
/// </summary>
public sealed class Loc : INotifyPropertyChanged
{
    private static readonly ResourceManager Manager = new("Sptb.Desktop.Resources.Strings", typeof(Loc).Assembly);
    private AppLanguage _language = AppLanguage.English;

    /// <summary>Gets the one instance the app uses.</summary>
    public static Loc Instance { get; } = new();

    /// <summary>Gets the Thai culture used for lookups.</summary>
    public static CultureInfo ThaiCulture { get; } = CultureInfo.GetCultureInfo("th-TH");

    /// <summary>Gets the English culture used for lookups.</summary>
    public static CultureInfo EnglishCulture { get; } = CultureInfo.GetCultureInfo("en-US");

    /// <inheritdoc/>
    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>Raised after the language changed (on the thread that changed it, the UI thread).</summary>
    public event EventHandler? LanguageChanged;

    /// <summary>Gets or sets the UI language; setting it refreshes every bound text at once.</summary>
    public AppLanguage Language
    {
        get => _language;
        set
        {
            if (_language == value)
            {
                return;
            }

            _language = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Language)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Culture)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs("Item[]"));
            LanguageChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>Gets the culture of <see cref="Language"/>.</summary>
    public CultureInfo Culture => _language == AppLanguage.Thai ? ThaiCulture : EnglishCulture;

    /// <summary>Gets the text of <paramref name="key"/> in the current language.</summary>
    public string this[string key] => Get(key);

    /// <summary>The language to start in: Thai on a Thai Windows, English otherwise.</summary>
    public static AppLanguage DefaultFor(CultureInfo uiCulture)
    {
        ArgumentNullException.ThrowIfNull(uiCulture);
        return uiCulture.TwoLetterISOLanguageName == "th" ? AppLanguage.Thai : AppLanguage.English;
    }

    /// <summary>Gets the text of <paramref name="key"/>; a missing key shows as <c>[key]</c> (the resource tests keep this from happening).</summary>
    public string Get(string key) => Manager.GetString(key, Culture) ?? $"[{key}]";

    /// <summary>Gets the text of <paramref name="key"/> with its placeholders filled in. Numbers are formatted by the caller (invariant digits).</summary>
    public string Format(string key, params object?[] args) => string.Format(Culture, Get(key), args);
}
