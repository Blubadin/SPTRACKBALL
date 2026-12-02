using Sptb.Desktop.Mvvm;

namespace Sptb.Desktop.Localization;

/// <summary>
/// View model whose texts come from <see cref="Loc"/>: after a language switch it tells bindings that every property may have changed, so all its texts refresh at once.
/// The view models of the shell live as long as the app, so the subscription is never removed.
/// </summary>
public abstract class LocalizedObject : ObservableObject
{
    /// <summary>Subscribes to language changes.</summary>
    protected LocalizedObject()
    {
        Loc.Instance.LanguageChanged += (_, _) => OnLanguageChanged();
    }

    /// <summary>Gets the text source (an instance member so bound text properties stay instance properties).</summary>
#pragma warning disable CA1822 // instance on purpose: WPF binds to instance properties that read it
    protected Loc Text => Loc.Instance;
#pragma warning restore CA1822

    /// <summary>Refreshes every bound text (override to refresh nested objects too).</summary>
    protected virtual void OnLanguageChanged() => OnPropertyChanged(string.Empty);
}
