using System.Collections.Specialized;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Shapes;
using Sptb.Desktop.Localization;
using Sptb.Desktop.Resources;

namespace Sptb.Desktop.Video;

/// <summary>
/// The video area: shows the presented frame of a <see cref="VideoViewModel"/> (its DataContext) and draws <see cref="VideoViewModel.Overlays"/> on a canvas, mapping source
/// pixels to the letterboxed picture with <see cref="LetterboxMapper"/> again whenever the area is resized or the frame size changes.
/// </summary>
public partial class VideoSurface : UserControl
{
    private VideoViewModel? _video;

    /// <summary>Creates the control.</summary>
    public VideoSurface()
    {
        InitializeComponent();
        DataContextChanged += OnDataContextChanged;
        Loc.Instance.LanguageChanged += (_, _) => RedrawOverlays();
    }

    /// <summary>Gets the frame index of the picture last painted on screen (-1 when none). Tagging reads this, not the decoder's current frame.</summary>
    public long PresentedFrame => _video?.PresentedFrame ?? -1;

    /// <summary>Gets the overlay rectangles currently drawn (for tests and later tasks).</summary>
    public IReadOnlyList<Rectangle> OverlayRectangles => [.. OverlayCanvas.Children.OfType<Rectangle>()];

    /// <summary>Gets the mapping from source pixels to the overlay canvas at its current size.</summary>
    public LetterboxMapper Mapper => new(_video?.SourceWidth ?? 0, _video?.SourceHeight ?? 0, OverlayCanvas.ActualWidth, OverlayCanvas.ActualHeight);

    private void OnDataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (_video is not null)
        {
            _video.PropertyChanged -= OnVideoChanged;
            _video.Overlays.CollectionChanged -= OnOverlaysChanged;
        }

        _video = e.NewValue as VideoViewModel;
        if (_video is not null)
        {
            _video.PropertyChanged += OnVideoChanged;
            _video.Overlays.CollectionChanged += OnOverlaysChanged;
        }

        RedrawOverlays();
    }

    private void OnVideoChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(VideoViewModel.SourceWidth) or nameof(VideoViewModel.SourceHeight) or nameof(VideoViewModel.Frame) or "" or null)
        {
            RedrawOverlays();
        }
    }

    private void OnOverlaysChanged(object? sender, NotifyCollectionChangedEventArgs e) => RedrawOverlays();

    private void OnStageSizeChanged(object sender, SizeChangedEventArgs e) => RedrawOverlays();

    private void RedrawOverlays()
    {
        OverlayCanvas.Children.Clear();
        if (_video is null)
        {
            return;
        }

        var map = Mapper;
        if (map.Scale <= 0)
        {
            return;
        }

        foreach (var box in _video.Overlays)
        {
            var (left, top) = map.SourceToControl(box.X, box.Y);
            var (right, bottom) = map.SourceToControl(box.X + box.Width, box.Y + box.Height);
            var colour = box.Kind == OverlayKind.TeamA ? "Overlay.TeamA" : "Overlay.TeamB";
            var rectangle = new Rectangle { Width = right - left, Height = bottom - top, SnapsToDevicePixels = true };
            rectangle.SetResourceReference(Shape.StrokeProperty, colour);
            rectangle.SetResourceReference(Shape.StrokeThicknessProperty, "Overlay.StrokeThickness");
            Canvas.SetLeft(rectangle, left);
            Canvas.SetTop(rectangle, top);
            OverlayCanvas.Children.Add(rectangle);

            var label = new TextBlock { Text = Loc.Instance[box.Kind == OverlayKind.TeamA ? Strings.VideoOverlayTeamA : Strings.VideoOverlayTeamB] };
            label.SetResourceReference(TextBlock.ForegroundProperty, colour);
            label.SetResourceReference(TextBlock.FontFamilyProperty, "Font.Family.Ui");
            label.SetResourceReference(TextBlock.FontSizeProperty, "Font.Size.Caption");
            Canvas.SetLeft(label, left);
            Canvas.SetTop(label, Math.Max(0, top - 18));
            OverlayCanvas.Children.Add(label);
        }
    }
}
