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
using Sptb.Desktop.Resources;
using Sptb.Desktop.Shell;
using Sptb.Desktop.Theming;

namespace Sptb.Desktop;

/// <summary>Main application window for SPTRACKBALL (the shell).</summary>
public partial class MainWindow : Window
{
    private ShellViewModel? _shell;
    private bool _closingAfterShutdownPrep;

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
            DataContext = null;
            (shell as IDisposable)?.Dispose();
        };
    }

    /// <summary>Optional confirmation callback used when closing while CV is running (for tests; defaults to a Yes/No dialog).</summary>
    public Func<bool>? ConfirmCloseWhileCvRunning { get; set; }

    /// <summary>
    /// Optional confirmation callback used when closing while clips are being exported (for tests; defaults to a Yes/No dialog, "No" selected). When a CV run is active at the same time ONE question covers both:
    /// it goes to <see cref="ConfirmCloseWhileCvRunning"/> when that is set, else to this callback, else to the dialog (F-32).
    /// </summary>
    public Func<bool>? ConfirmCloseWhileExporting { get; set; }

    /// <summary>Optional callback that receives the message when the last tagged events could not be saved on close (for tests; defaults to a message box). The window closes either way.</summary>
    public Action<string>? ReportShutdownSaveFailure { get; set; }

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
    protected override void OnClosing(CancelEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        base.OnClosing(e);
        if (e.Cancel || _closingAfterShutdownPrep || _shell is not { } shell)
        {
            return;
        }

        // One question for everything that closing would stop (a CV run, a clip export, or both). "No" keeps the window and lets the work go on.
        var stopCv = shell.IsCvRunActive;
        var stopExport = shell.IsExportRunning;
        var dataExportOnly = shell.IsDataExportRunning && !shell.IsClipExportRunning;
        if ((stopCv || stopExport) && !AskBeforeClosing(stopCv, stopExport, dataExportOnly))
        {
            e.Cancel = true;
            return;
        }

        if (!stopCv && !stopExport && !shell.HasPendingTagWork && !shell.HasPendingCalibrateWork && !shell.HasPendingProjectionWork && !shell.HasPendingTrackEditWork)
        {
            return;
        }

        // T32 (S2-6): the window stays until the CV run and a running clip export (T11: the unfinished clip is removed) have stopped and Tag has committed its open picker and finished its queued writes (T16: and Calibrate has finished a running save or delete); only then it closes (and the shell,
        // then the project, are disposed by Closed / Exit).
        e.Cancel = true;
        IsEnabled = false;
        _ = PrepareAndCloseAsync(shell, stopCv, stopExport);
    }

    /// <summary>
    /// Asks, once, whether the window may close while work is running (T33, F-32): <paramref name="stopCv"/> = a CV run would be cancelled, <paramref name="stopExport"/> = a clip export would be cancelled
    /// and its unfinished clip deleted. Returns true when closing may go on. The answer to a dialog defaults to "No".
    /// </summary>
    /// <param name="stopCv">A CV run is active.</param>
    /// <param name="stopExport">A clip export or a raw data export (T23) is running.</param>
    /// <param name="dataExportOnly">The export that is running is the raw data export (no clip export): the question names it instead of the clip.</param>
    /// <returns>True for "yes, close".</returns>
    public bool AskBeforeClosing(bool stopCv, bool stopExport, bool dataExportOnly = false)
    {
        var hook = stopCv ? ConfirmCloseWhileCvRunning ?? (stopExport ? ConfirmCloseWhileExporting : null) : ConfirmCloseWhileExporting;
        if (hook is not null)
        {
            return hook();
        }

        var (title, body) = (stopCv, stopExport) switch
        {
            (true, true) when dataExportOnly => (Strings.DataExportCloseTitle, Strings.DataExportCloseWithCvBody),
            (false, true) when dataExportOnly => (Strings.DataExportCloseTitle, Strings.DataExportCloseBody),
            (true, true) => (Strings.CloseConfirmBothTitle, Strings.CloseConfirmBothBody),
            (true, false) => (Strings.ReviewCloseConfirmTitle, Strings.ReviewCloseConfirmBody),
            _ => (Strings.PresentCloseConfirmTitle, Strings.PresentCloseConfirmBody),
        };
        var result = MessageBox.Show(this, Loc.Instance[body], Loc.Instance[title], MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No);
        return result == MessageBoxResult.Yes;
    }

    private async Task PrepareAndCloseAsync(ShellViewModel shell, bool stopCv, bool stopExport)
    {
        // Let OnClosing return first: when there is nothing to wait for, everything below would otherwise run (and call Close) inside the closing event, which WPF refuses.
        await Task.Yield();
        string? saveFailure = null;
        try
        {
            if (stopCv)
            {
                await shell.StopCvForShutdownAsync().ConfigureAwait(true);
            }

            if (stopExport)
            {
                await shell.StopExportForShutdownAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(true);
            }

            saveFailure = await shell.PrepareTagForShutdownAsync().ConfigureAwait(true);
            await shell.PrepareCalibrateForShutdownAsync().ConfigureAwait(true);
            await shell.PrepareProjectionForShutdownAsync().ConfigureAwait(true);
            await shell.PrepareTrackEditForShutdownAsync().ConfigureAwait(true);
        }
        finally
        {
            try
            {
                if (saveFailure is not null)
                {
                    ReportSaveFailure(saveFailure);
                }
            }
            finally
            {
                _closingAfterShutdownPrep = true;
                Close();
            }
        }
    }

    private void ReportSaveFailure(string detail)
    {
        var message = Loc.Instance.Format(Strings.TagShutdownSaveFailedBody, detail);
        if (ReportShutdownSaveFailure is { } report)
        {
            report(message);
            return;
        }

        MessageBox.Show(this, message, Loc.Instance[Strings.TagShutdownSaveFailedTitle], MessageBoxButton.OK, MessageBoxImage.Warning);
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

    private void OnLanguageChanged(object? sender, EventArgs e)
    {
        if (Dispatcher.CheckAccess())
        {
            ApplyLanguage();
        }
        else
        {
            _ = Dispatcher.BeginInvoke(ApplyLanguage);
        }
    }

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
