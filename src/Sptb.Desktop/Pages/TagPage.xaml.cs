using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;

namespace Sptb.Desktop.Pages;

/// <summary>Tagging workspace (T08): video surface + code panel, dynamic shortcut badges, outcome picker, Missing list, and template/rebind modals.</summary>
public partial class TagPage : UserControl
{
    private static readonly TimeSpan HoverBadgeDelay = TimeSpan.FromMilliseconds(500);
    private readonly DispatcherTimer _hoverTimer;
    private CodeButtonViewModel? _hoveredButton;

    /// <summary>Creates the Tag page view.</summary>
    public TagPage()
    {
        InitializeComponent();
        _hoverTimer = new DispatcherTimer(DispatcherPriority.Normal, Dispatcher) { Interval = HoverBadgeDelay };
        _hoverTimer.Tick += (_, _) =>
        {
            _hoverTimer.Stop();
            if (_hoveredButton is not null) _hoveredButton.IsHoverDelayed = true;
        };
        Loaded += (_, _) =>
        {
            if (DataContext is TagPageViewModel vm)
            {
                vm.AttachFrameSource(() => VideoSurfaceControl.PresentedFrame);
                vm.DialogMoveRequested -= OnDialogMoveRequested;
                vm.DialogMoveRequested += OnDialogMoveRequested;
                _ = vm.ActivateAsync();
            }
        };
        Unloaded += (_, _) =>
        {
            if (DataContext is TagPageViewModel vm)
            {
                vm.AttachFrameSource(null);
                vm.DialogMoveRequested -= OnDialogMoveRequested;
            }

            _hoverTimer.Stop();
            _hoveredButton = null;
        };
    }

    /// <summary>Gets the frame index currently painted on <see cref="VideoSurfaceControl"/>.</summary>
    public long PresentedFrame => VideoSurfaceControl.PresentedFrame;

    /// <summary>The gamepad (T09) asked to move inside an open dialog: the keyboard focus moves one control that way.</summary>
    private void OnDialogMoveRequested(FocusNavigationDirection direction)
    {
        var from = Keyboard.FocusedElement as UIElement ?? this;
        from.MoveFocus(new TraversalRequest(direction));
    }

    private void OnCodeButtonMouseEnter(object sender, MouseEventArgs e)
    {
        _hoverTimer.Stop();
        if (_hoveredButton is not null) _hoveredButton.IsHoverDelayed = false;
        _hoveredButton = (sender as FrameworkElement)?.DataContext as CodeButtonViewModel;
        if (_hoveredButton is not null) _hoverTimer.Start();
    }

    private void OnCodeButtonMouseLeave(object sender, MouseEventArgs e)
    {
        _hoverTimer.Stop();
        if (_hoveredButton is not null)
        {
            _hoveredButton.IsHoverDelayed = false;
            _hoveredButton = null;
        }
    }
}
