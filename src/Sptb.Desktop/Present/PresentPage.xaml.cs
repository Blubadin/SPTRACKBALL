using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Sptb.Desktop.Present;

/// <summary>Present page view (logic in <see cref="PresentPageViewModel"/>). The code here only turns a mouse drag in the playlist into a call of <see cref="PresentPageViewModel.MoveItemAsync"/>.</summary>
public partial class PresentPage : UserControl
{
    private const string DragFormat = "Sptb.PlaylistItem";
    private Point _dragStart;
    private PlaylistItemViewModel? _dragItem;

    /// <summary>Creates the view.</summary>
    public PresentPage()
    {
        InitializeComponent();

        // The gamepad moves the picked clip (T34): keep it in view.
        DataContextChanged += (_, e) =>
        {
            if (e.OldValue is PresentPageViewModel old) old.PropertyChanged -= OnPageChanged;
            if (e.NewValue is PresentPageViewModel current) current.PropertyChanged += OnPageChanged;
        };
    }

    private void OnPageChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(PresentPageViewModel.SelectedClip) && DataContext is PresentPageViewModel { SelectedClip: { } clip }) ClipList.ScrollIntoView(clip);
    }

    private void OnItemMouseDown(object sender, MouseButtonEventArgs e)
    {
        _dragStart = e.GetPosition(null);
        _dragItem = ItemAt(e.OriginalSource as DependencyObject);
    }

    private void OnItemMouseMove(object sender, MouseEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed || _dragItem is null)
        {
            return;
        }

        var position = e.GetPosition(null);
        if (Math.Abs(position.X - _dragStart.X) < SystemParameters.MinimumHorizontalDragDistance
            && Math.Abs(position.Y - _dragStart.Y) < SystemParameters.MinimumVerticalDragDistance)
        {
            return;
        }

        var item = _dragItem;
        _dragItem = null;
        DragDrop.DoDragDrop(ItemList, new DataObject(DragFormat, item.Entry.Item.Id), DragDropEffects.Move);
    }

    private void OnItemDragOver(object sender, DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(DragFormat) ? DragDropEffects.Move : DragDropEffects.None;
        e.Handled = true;
    }

    private void OnItemDrop(object sender, DragEventArgs e)
    {
        if (DataContext is not PresentPageViewModel vm || !e.Data.GetDataPresent(DragFormat) || e.Data.GetData(DragFormat) is not Guid itemId)
        {
            return;
        }

        // Dropped on a row: take that row's place. Dropped below the last row: go last.
        var target = ItemAt(e.OriginalSource as DependencyObject);
        var index = target?.Index ?? int.MaxValue;
        e.Handled = true;
        _ = DropAsync(vm, itemId, index);
    }

    private static async Task DropAsync(PresentPageViewModel vm, Guid itemId, int index)
    {
        // The move runs through the page's own queue, which shows any failure; nothing more to do here.
        await vm.MoveItemAsync(itemId, index).ConfigureAwait(true);
    }

    private static PlaylistItemViewModel? ItemAt(DependencyObject? source)
    {
        for (var node = source; node is not null; node = node is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(node) : LogicalTreeHelper.GetParent(node))
        {
            if (node is ListBoxItem { DataContext: PlaylistItemViewModel item })
            {
                return item;
            }
        }

        return null;
    }
}
