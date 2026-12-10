using System.Windows.Controls;
using System.Windows.Input;
using Sptb.Desktop.Video;

namespace Sptb.Desktop.Pages;

/// <summary>Review Tracks page view (logic in <see cref="ReviewTracksViewModel"/>).</summary>
public partial class ReviewTracksPage : UserControl
{
    /// <summary>Creates the view.</summary>
    public ReviewTracksPage()
    {
        InitializeComponent();
    }

    /// <summary>
    /// A click on the picture (T18b) selects the track whose box holds the point; Ctrl+click marks the second track of a merge. The click is not handled here, so the video keeps its own click behaviour.
    /// The point is mapped to source pixels with the same letterbox mapping the boxes are drawn with.
    /// </summary>
    private void OnVideoMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (DataContext is not ReviewTracksViewModel vm || vm.Video.IsEyedropperActive || e.ChangedButton != MouseButton.Left)
        {
            return;
        }

        var mapper = Surface.Mapper;
        var at = e.GetPosition(Surface);
        if (at.X < 0 || at.Y < 0 || at.X > mapper.ControlWidth || at.Y > mapper.ControlHeight)
        {
            return; // the transport row below the picture, not the picture
        }

        if (mapper.ControlToSource(at.X, at.Y) is { } source)
        {
            vm.SelectTrackAtSource(source.X, source.Y, (Keyboard.Modifiers & ModifierKeys.Control) != 0);
        }
    }

    /// <summary>Ctrl+Z undoes and Ctrl+Y (or Ctrl+Shift+Z) redoes a track edit; typing in a text box keeps its own undo.</summary>
    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (DataContext is not ReviewTracksViewModel vm || (Keyboard.Modifiers & ModifierKeys.Control) == 0 || Keyboard.FocusedElement is TextBox)
        {
            return;
        }

        var shift = (Keyboard.Modifiers & ModifierKeys.Shift) != 0;
        if (e.Key == Key.Z && !shift)
        {
            _ = vm.Edit.UndoAsync();
            e.Handled = true;
        }
        else if (e.Key == Key.Y || (e.Key == Key.Z && shift))
        {
            _ = vm.Edit.RedoAsync();
            e.Handled = true;
        }
    }
}
