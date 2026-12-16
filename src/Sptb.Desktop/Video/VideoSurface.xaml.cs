using System.Collections.Specialized;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Shapes;
using Sptb.Desktop.Localization;
using Sptb.Desktop.Resources;

namespace Sptb.Desktop.Video;

/// <summary>
/// The video area: shows the presented frame of a <see cref="VideoViewModel"/> (its DataContext) and draws <see cref="VideoViewModel.Overlays"/> on a canvas, mapping source
/// pixels to the letterboxed picture with <see cref="LetterboxMapper"/> again whenever the area is resized or the frame size changes.
/// A new surface is created on every visit of a video page, while <see cref="Loc"/> and the view model live as long as the app: the surface listens to them only
/// between Loaded and Unloaded, so a page it left can be collected.
/// </summary>
public partial class VideoSurface : UserControl
{
    private VideoViewModel? _video;
    private bool _attached;

    /// <summary>Creates the control.</summary>
    public VideoSurface()
    {
        InitializeComponent();
        DataContextChanged += OnDataContextChanged;
        Loaded += (_, _) => Attach();
        Unloaded += (_, _) => Detach();
    }

    /// <summary>Gets the frame index of the picture last painted on screen (-1 when none). Tagging reads this, not the decoder's current frame.</summary>
    public long PresentedFrame => (DataContext as VideoViewModel)?.PresentedFrame ?? -1;

    /// <summary>Gets the overlay rectangles currently drawn (for tests and later tasks).</summary>
    public IReadOnlyList<Rectangle> OverlayRectangles => [.. OverlayCanvas.Children.OfType<Rectangle>()];

    /// <summary>Gets the ball marker ellipses currently drawn (for tests).</summary>
    public IReadOnlyList<Ellipse> BallEllipses => [.. OverlayCanvas.Children.OfType<Ellipse>()];

    /// <summary>Gets the ball trail polylines currently drawn (for tests).</summary>
    public IReadOnlyList<Polyline> BallTrails => [.. OverlayCanvas.Children.OfType<Polyline>()];

    /// <summary>Gets the mapping from source pixels to the overlay canvas at its current size.</summary>
    public LetterboxMapper Mapper
    {
        get
        {
            var video = DataContext as VideoViewModel;
            return new(video?.SourceWidth ?? 0, video?.SourceHeight ?? 0, OverlayCanvas.ActualWidth, OverlayCanvas.ActualHeight);
        }
    }

    private void Attach()
    {
        if (_attached)
        {
            return;
        }

        _attached = true;
        Loc.Instance.LanguageChanged += OnLanguageChanged;
        Listen(DataContext as VideoViewModel);
        RedrawOverlays();
    }

    private void Detach()
    {
        if (!_attached)
        {
            return;
        }

        _attached = false;
        Loc.Instance.LanguageChanged -= OnLanguageChanged;
        Listen(null);
    }

    private void Listen(VideoViewModel? video)
    {
        if (_video is not null)
        {
            _video.PropertyChanged -= OnVideoChanged;
            _video.Overlays.CollectionChanged -= OnOverlaysChanged;
        }

        _video = video;
        if (_video is not null)
        {
            _video.PropertyChanged += OnVideoChanged;
            _video.Overlays.CollectionChanged += OnOverlaysChanged;
        }
    }

    private void OnDataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (_attached)
        {
            Listen(e.NewValue as VideoViewModel);
        }

        RedrawOverlays();
    }

    private void OnLanguageChanged(object? sender, EventArgs e)
    {
        if (Dispatcher.CheckAccess())
        {
            RedrawOverlays();
        }
        else
        {
            _ = Dispatcher.BeginInvoke(RedrawOverlays); // a switch made on another thread: the overlays belong to this thread
        }
    }

    private void OnVideoChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(VideoViewModel.SourceWidth) or nameof(VideoViewModel.SourceHeight) or nameof(VideoViewModel.Frame) or nameof(VideoViewModel.BallOverlay) or "" or null)
        {
            RedrawOverlays();
        }

        if (e.PropertyName is nameof(VideoViewModel.IsEyedropperActive) or "" or null)
        {
            UpdateEyedropperCursor();
        }
    }

    private void UpdateEyedropperCursor()
    {
        Stage.Cursor = (DataContext as VideoViewModel)?.IsEyedropperActive == true ? Cursors.Cross : null;
    }

    private void OnStageMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (DataContext is not VideoViewModel { IsEyedropperActive: true } video)
        {
            return;
        }

        var pos = e.GetPosition(OverlayCanvas);
        if (Mapper.ControlToSource(pos.X, pos.Y) is { } src && video.HandleFrameClick(src.X, src.Y))
        {
            e.Handled = true;
        }
    }

    private void OnOverlaysChanged(object? sender, NotifyCollectionChangedEventArgs e) => RedrawOverlays();

    private void OnStageSizeChanged(object sender, SizeChangedEventArgs e) => RedrawOverlays();

    private void RedrawOverlays()
    {
        OverlayCanvas.Children.Clear();
        if (DataContext is not VideoViewModel video)
        {
            return;
        }

        var map = Mapper;
        if (map.Scale <= 0)
        {
            return;
        }

        foreach (var box in video.Overlays)
        {
            var (left, top) = map.SourceToControl(box.X, box.Y);
            var (right, bottom) = map.SourceToControl(box.X + box.Width, box.Y + box.Height);
            var colour = box.Kind switch
            {
                OverlayKind.TeamA => "Overlay.TeamA",
                OverlayKind.TeamB => "Overlay.TeamB",
                _ => "Overlay.Unknown",
            };
            var rectangle = new Rectangle { Width = right - left, Height = bottom - top, SnapsToDevicePixels = true };
            rectangle.SetResourceReference(Shape.StrokeProperty, colour);
            rectangle.SetResourceReference(Shape.StrokeThicknessProperty, "Overlay.StrokeThickness");
            Canvas.SetLeft(rectangle, left);
            Canvas.SetTop(rectangle, top);
            OverlayCanvas.Children.Add(rectangle);

            var labelText = box.Label ?? box.Kind switch
            {
                OverlayKind.TeamA => Loc.Instance[Strings.VideoOverlayTeamA],
                OverlayKind.TeamB => Loc.Instance[Strings.VideoOverlayTeamB],
                _ => string.Empty,
            };
            if (!string.IsNullOrEmpty(labelText))
            {
                var label = new TextBlock { Text = labelText };
                label.SetResourceReference(TextBlock.ForegroundProperty, colour);
                label.SetResourceReference(TextBlock.FontFamilyProperty, "Font.Family.Ui");
                label.SetResourceReference(TextBlock.FontSizeProperty, "Font.Size.Caption");
                Canvas.SetLeft(label, left);
                Canvas.SetTop(label, Math.Max(0, top - 18));
                OverlayCanvas.Children.Add(label);
            }
        }

        DrawBallOverlay(video.BallOverlay, map);
    }

    private void DrawBallOverlay(BallOverlay ball, LetterboxMapper map)
    {
        if (ball.Current is not { } cur)
        {
            return;
        }

        foreach (var seg in ball.Segments)
        {
            var polyline = new Polyline { StrokeThickness = 2.0, SnapsToDevicePixels = false };
            polyline.SetResourceReference(Shape.StrokeProperty, seg.IsInterpolated ? "Overlay.BallInterpolated" : "Overlay.Ball");
            if (seg.IsInterpolated)
            {
                polyline.StrokeDashArray = [3.0, 2.0];
            }

            foreach (var pt in seg.Points)
            {
                var (px, py) = map.SourceToControl(pt.X, pt.Y);
                polyline.Points.Add(new Point(px, py));
            }

            OverlayCanvas.Children.Add(polyline);
        }

        const double radius = 6.0;
        var (cx, cy) = map.SourceToControl(cur.X, cur.Y);
        var marker = new Ellipse
        {
            Width = radius * 2.0,
            Height = radius * 2.0,
            StrokeThickness = 2.0,
        };
        if (cur.IsInterpolated)
        {
            marker.Fill = System.Windows.Media.Brushes.Transparent;
            marker.SetResourceReference(Shape.StrokeProperty, "Overlay.BallInterpolated");
            marker.StrokeDashArray = [3.0, 2.0];
        }
        else
        {
            marker.SetResourceReference(Shape.FillProperty, "Overlay.Ball");
            marker.SetResourceReference(Shape.StrokeProperty, "Overlay.Ball");
        }

        Canvas.SetLeft(marker, cx - radius);
        Canvas.SetTop(marker, cy - radius);
        OverlayCanvas.Children.Add(marker);
    }
}
