using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using Sptb.Input;

namespace Sptb.Desktop.Input;

/// <summary>Converts WPF <see cref="Key"/> and <see cref="ModifierKeys"/> to layout-independent <see cref="VirtualKey"/> and <see cref="KeyModifiers"/>.</summary>
public static class WpfKeyMapper
{
    /// <summary>Converts a WPF key (already resolved for <see cref="Key.System"/>) to <see cref="VirtualKey"/>.</summary>
    public static VirtualKey ToVirtualKey(Key key)
    {
        if (key == Key.ImeProcessed) return VirtualKey.ProcessKey;
        var vk = KeyInterop.VirtualKeyFromKey(key);
        return vk > 0 ? (VirtualKey)vk : VirtualKey.None;
    }

    /// <summary>Converts WPF <see cref="ModifierKeys"/> to <see cref="KeyModifiers"/>.</summary>
    public static KeyModifiers ToModifiers(ModifierKeys modifiers)
    {
        var result = KeyModifiers.None;
        if (modifiers.HasFlag(ModifierKeys.Shift)) result |= KeyModifiers.Shift;
        if (modifiers.HasFlag(ModifierKeys.Control)) result |= KeyModifiers.Control;
        if (modifiers.HasFlag(ModifierKeys.Alt)) result |= KeyModifiers.Alt;
        return result;
    }

    /// <summary>Builds a <see cref="KeyChord"/> from a WPF key event.</summary>
    public static KeyChord ToChord(Key key, ModifierKeys modifiers) => new(ToVirtualKey(key), ToModifiers(modifiers));

    /// <summary>True when keyboard focus is inside a text box or open combo box dropdown where typing/navigation keys belong to the control.</summary>
    public static bool IsTextEntryElement(IInputElement? focused) =>
        focused is TextBoxBase or PasswordBox or ComboBox { IsEditable: true } or ComboBox { IsDropDownOpen: true } or ComboBoxItem;

    /// <summary>True when the key event indicates an IME is composing.</summary>
    public static bool IsImeKey(Key key) => key == Key.ImeProcessed;
}
