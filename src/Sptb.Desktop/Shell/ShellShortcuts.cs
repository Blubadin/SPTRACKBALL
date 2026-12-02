using System.Windows.Input;

namespace Sptb.Desktop.Shell;

/// <summary>The workspaces in F-07 order; the number is the Ctrl+number shortcut.</summary>
public enum WorkspaceId
{
    /// <summary>Import (Ctrl+1).</summary>
    Import = 1,

    /// <summary>Calibrate (Ctrl+2).</summary>
    Calibrate = 2,

    /// <summary>Tag (Ctrl+3).</summary>
    Tag = 3,

    /// <summary>Review Tracks (Ctrl+4).</summary>
    Review = 4,

    /// <summary>Analyze (Ctrl+5).</summary>
    Analyze = 5,

    /// <summary>Present (Ctrl+6).</summary>
    Present = 6,
}

/// <summary>What a key press does at shell level.</summary>
public enum ShortcutKind
{
    /// <summary>Not a shell shortcut: the key goes on to the focused control.</summary>
    None,

    /// <summary>Switch workspace.</summary>
    Workspace,

    /// <summary>Play or pause the video.</summary>
    PlayPause,

    /// <summary>A held (auto-repeated) shell key: nothing happens, but the key is still kept from the focused control.</summary>
    Consume,
}

/// <summary>A resolved shortcut.</summary>
/// <param name="Kind">What to do.</param>
/// <param name="Workspace">The workspace for <see cref="ShortcutKind.Workspace"/>.</param>
public readonly record struct ShortcutAction(ShortcutKind Kind, WorkspaceId? Workspace = null);

/// <summary>
/// Shell keys, resolved from the virtual key (<see cref="Key"/>) and modifiers, never from the typed character, so they work with the Thai Kedmanee layout:
/// Ctrl+1…6 (or Ctrl+NumPad1…6) switch workspace; Space plays/pauses unless a text box has focus, and is consumed so it never also presses a focused button.
/// Keys the tagging spec reserves are left alone: 1–0 and Shift+1–0 (event buttons), Ctrl+Z, Ctrl+Y, Ctrl+/ (docs/specs/tagging-and-gamepad.md §5).
/// </summary>
public static class ShellShortcuts
{
    /// <summary>Resolves a key press.</summary>
    /// <param name="key">The virtual key (for Alt combinations pass <c>KeyEventArgs.SystemKey</c>).</param>
    /// <param name="modifiers">The modifiers held.</param>
    /// <param name="textInputFocused">True while a text box has keyboard focus.</param>
    /// <param name="isRepeat">True for an auto-repeated key press (key held down): a toggle must not flip again.</param>
    public static ShortcutAction Resolve(Key key, ModifierKeys modifiers, bool textInputFocused, bool isRepeat = false)
    {
        var action = Match(key, modifiers, textInputFocused);
        return isRepeat && action.Kind != ShortcutKind.None ? new ShortcutAction(ShortcutKind.Consume) : action;
    }

    private static ShortcutAction Match(Key key, ModifierKeys modifiers, bool textInputFocused)
    {
        if (modifiers == ModifierKeys.Control && WorkspaceOf(key) is { } workspace)
        {
            return new ShortcutAction(ShortcutKind.Workspace, workspace);
        }

        if (key == Key.Space && modifiers == ModifierKeys.None && !textInputFocused)
        {
            return new ShortcutAction(ShortcutKind.PlayPause);
        }

        return default;
    }

    private static WorkspaceId? WorkspaceOf(Key key) => key switch
    {
        >= Key.D1 and <= Key.D6 => (WorkspaceId)(key - Key.D1 + 1),
        >= Key.NumPad1 and <= Key.NumPad6 => (WorkspaceId)(key - Key.NumPad1 + 1),
        _ => null,
    };
}
