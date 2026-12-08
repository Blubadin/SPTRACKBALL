using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Markup;
using Sptb.Desktop.Localization;
using Sptb.Desktop.Pages;
using Sptb.Desktop.Shell;
using Sptb.Desktop.Theming;

namespace Sptb.Desktop;

/// <summary>Main application window for SPTRACKBALL (the shell).</summary>
public partial class MainWindow : Window
{
    private ShellViewModel? _shell;

    /// <summary>Creates the window.</summary>
    public MainWindow()
    {
        InitializeComponent();
        ApplyLanguage();
        Loc.Instance.LanguageChanged += OnLanguageChanged;
        DataContextChanged += OnDataContextChanged;
        SourceInitialized += (_, _) => ApplyTitleBar();
        Deactivated += (_, _) =>
        {
            if (_shell?.CurrentPage is TagPageViewModel tagPage)
            {
                tagPage.ReleaseAllHeldKeys();
            }
        };
        Closed += (_, _) =>
        {
            Loc.Instance.LanguageChanged -= OnLanguageChanged;
            var shell = _shell;
            Listen(null);
            (shell as IDisposable)?.Dispose();
        };
    }

    /// <summary>
    /// Resolves and runs a shell shortcut from the virtual key, before the focused control sees the key (tunnelling preview): Space toggles playback and never also
    /// presses a focused button, a held key does not toggle again, and Ctrl+1..6 works whatever the keyboard layout (Thai Kedmanee included).
    /// </summary>
    public static bool HandleShortcut(ShellViewModel shell, Key key, ModifierKeys modifiers, IInputElement? focused, bool isRepeat = false)
    {
        ArgumentNullException.ThrowIfNull(shell);
        var textInput = focused is TextBoxBase or PasswordBox or ComboBox { IsEditable: true };
        return shell.Run(ShellShortcuts.Resolve(key, modifiers, textInput, isRepeat));
    }

    /// <inheritdoc/>
    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        base.OnPreviewKeyDown(e);
        if (e.Handled || DataContext is not ShellViewModel shell)
        {
            return;
        }

        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        var modifiers = Keyboard.Modifiers;
        var focused = Keyboard.FocusedElement;

        if (shell.CurrentPage is TagPageViewModel tagPage)
        {
            if (!tagPage.IsModalDialogOpen && modifiers == ModifierKeys.Control
                && key is (>= Key.D1 and <= Key.D6) or (>= Key.NumPad1 and <= Key.NumPad6))
            {
                var ws = ShellShortcuts.Resolve(key, modifiers, Input.WpfKeyMapper.IsTextEntryElement(focused), e.IsRepeat);
                if (shell.Run(ws))
                {
                    e.Handled = true;
                    return;
                }
            }

            if (tagPage.HandlePreviewKeyDown(key, modifiers, focused, e.IsRepeat))
            {
                e.Handled = true;
            }

            return;
        }

        if (HandleShortcut(shell, key, modifiers, focused, e.IsRepeat))
        {
            e.Handled = true;
        }
    }

    /// <inheritdoc/>
    protected override void OnPreviewKeyUp(KeyEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        base.OnPreviewKeyUp(e);
        if (!e.Handled && DataContext is ShellViewModel { CurrentPage: TagPageViewModel tagPage })
        {
            var key = e.Key == Key.System ? e.SystemKey : e.Key;
            if (tagPage.HandleKeyUp(key, Keyboard.Modifiers))
            {
                e.Handled = true;
            }
        }
    }

    /// <inheritdoc/>
    protected override void OnKeyUp(KeyEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        base.OnKeyUp(e);
        if (!e.Handled && DataContext is ShellViewModel { CurrentPage: TagPageViewModel tagPage })
        {
            var key = e.Key == Key.System ? e.SystemKey : e.Key;
            if (tagPage.HandleKeyUp(key, Keyboard.Modifiers))
            {
                e.Handled = true;
            }
        }
    }

    private void OnLanguageChanged(object? sender, EventArgs e) => ApplyLanguage();

    private void ApplyLanguage()
    {
        // xml:lang drives line breaking and font fallback of Thai text.
        Language = XmlLanguage.GetLanguage(Loc.Instance.Culture.IetfLanguageTag);
    }

    private void OnDataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        Listen(e.NewValue as ShellViewModel);
        ApplyTitleBar();
    }

    private void Listen(ShellViewModel? shell)
    {
        if (_shell is not null)
        {
            _shell.PropertyChanged -= OnShellChanged;
        }

        _shell = shell;
        if (_shell is not null)
        {
            _shell.PropertyChanged += OnShellChanged;
        }
    }

    private void OnShellChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(ShellViewModel.CurrentTheme))
        {
            ApplyTitleBar();
        }
    }

    /// <summary>Makes the Windows title bar dark in the dark theme (DWMWA_USE_IMMERSIVE_DARK_MODE, Windows 10 20H1+ / 11). Best effort: older Windows ignore it.</summary>
    private void ApplyTitleBar()
    {
        var handle = new WindowInteropHelper(this).Handle;
        if (handle == IntPtr.Zero || _shell is null)
        {
            return;
        }

        var dark = _shell.CurrentTheme == ThemeKind.Dark ? 1 : 0;
        _ = NativeMethods.DwmSetWindowAttribute(handle, NativeMethods.DwmwaUseImmersiveDarkMode, ref dark, sizeof(int));
    }

    private static class NativeMethods
    {
        public const int DwmwaUseImmersiveDarkMode = 20;

        [DllImport("dwmapi.dll", ExactSpelling = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        public static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);
    }
}
