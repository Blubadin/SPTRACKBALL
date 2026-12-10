using System.Windows.Threading;
using Sptb.Desktop.Mvvm;

namespace Sptb.Desktop.Localization;

/// <summary>
/// View model whose texts come from <see cref="Loc"/>: after a language switch it tells bindings that every property may have changed, so all its texts refresh at once.
/// The view models of the shell live as long as the app, so the subscription is never removed.
/// A switch made on another thread (a test, a worker) is handed to the dispatcher of the thread that made the view model: its bound controls and commands may only be touched there.
/// </summary>
public abstract class LocalizedObject : ObservableObject
{
    private readonly Dispatcher? _owner = Dispatcher.FromThread(Thread.CurrentThread);

    /// <summary>Subscribes to language changes.</summary>
    protected LocalizedObject()
    {
        Loc.Instance.LanguageChanged += (_, _) => OnLanguageSwitched();
    }

    /// <summary>Gets the text source (an instance member so bound text properties stay instance properties).</summary>
#pragma warning disable CA1822 // instance on purpose: WPF binds to instance properties that read it
    protected Loc Text => Loc.Instance;
#pragma warning restore CA1822

    private void OnLanguageSwitched()
    {
        if (_owner is null || _owner.CheckAccess())
        {
            OnLanguageChanged();
        }
        else if (!_owner.HasShutdownStarted)
        {
            _ = _owner.BeginInvoke(OnLanguageChanged);
        }
    }

    /// <summary>Refreshes every bound text (override to refresh nested objects too).</summary>
    protected virtual void OnLanguageChanged() => OnPropertyChanged(string.Empty);
}
