using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Markup;
using Sptb.Desktop.Localization;
using Sptb.Desktop.Shell;

namespace Sptb.Desktop;

/// <summary>Main application window for SPTRACKBALL (the shell).</summary>
public partial class MainWindow : Window
{
    /// <summary>Creates the window.</summary>
    public MainWindow()
    {
        InitializeComponent();
        ApplyLanguage();
        Loc.Instance.LanguageChanged += (_, _) => ApplyLanguage();
    }

    /// <summary>
    /// Resolves and runs a shell shortcut from the virtual key, before the focused control sees the key (tunnelling preview): Space toggles playback and never also
    /// presses a focused button, and Ctrl+1..6 works whatever the keyboard layout (Thai Kedmanee included).
    /// </summary>
    public static bool HandleShortcut(ShellViewModel shell, Key key, ModifierKeys modifiers, IInputElement? focused)
    {
        ArgumentNullException.ThrowIfNull(shell);
        var textInput = focused is TextBoxBase or PasswordBox or ComboBox { IsEditable: true };
        return shell.Run(ShellShortcuts.Resolve(key, modifiers, textInput));
    }

    /// <inheritdoc/>
    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        base.OnPreviewKeyDown(e);
        if (!e.Handled && DataContext is ShellViewModel shell && HandleShortcut(shell, e.Key == Key.System ? e.SystemKey : e.Key, Keyboard.Modifiers, Keyboard.FocusedElement))
        {
            e.Handled = true;
        }
    }

    private void ApplyLanguage()
    {
        // xml:lang drives line breaking and font fallback of Thai text.
        Language = XmlLanguage.GetLanguage(Loc.Instance.Culture.IetfLanguageTag);
    }
}
