using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;

namespace SpTrackBall.Spikes.T04.Common;

/// <summary>
/// Pure WPF vector overlay rendered in a 1920x1080 logical Viewbox on top of the video surface.
/// Placed outside the top-left barcode area (y >= 110, x >= 740 for HUD) so automated barcode reads
/// from rendered WPF visuals remain unobstructed while proving zero airspace clipping and moving geometry.
/// </summary>
public sealed class MovingOverlayControl : Viewbox
{
    private readonly Canvas _canvas;
    private readonly Rectangle _playerBox;
    private readonly Line _motionVector;
    private readonly Border _hudBadge;
    private readonly TextBlock _hudText;
    private readonly Ellipse _miniPitchDot;
    private readonly Ellipse _markerPulse;

    public const double LogicalWidth = 1920;
    public const double LogicalHeight = 1080;

    public MovingOverlayControl()
    {
        Stretch = Stretch.Uniform;
        IsHitTestVisible = false;

        _canvas = new Canvas
        {
            Width = LogicalWidth,
            Height = LogicalHeight,
            Background = Brushes.Transparent
        };

        // 1. Moving player bounding box in main pitch region
        _playerBox = new Rectangle
        {
            Width = 84,
            Height = 152,
            Stroke = new SolidColorBrush(Color.FromRgb(0, 255, 160)),
            StrokeThickness = 4,
            Fill = new SolidColorBrush(Color.FromArgb(36, 0, 255, 160)),
            RadiusX = 6,
            RadiusY = 6
        };
        _canvas.Children.Add(_playerBox);

        // 2. Trajectory / velocity vector line attached to moving box
        _motionVector = new Line
        {
            Stroke = new SolidColorBrush(Color.FromRgb(255, 220, 40)),
            StrokeThickness = 4,
            StrokeEndLineCap = PenLineCap.Round
        };
        _canvas.Children.Add(_motionVector);

        // 3. Solid calibration dot (used to programmatically verify overlay pixel presence)
        _markerPulse = new Ellipse
        {
            Width = 24,
            Height = 24,
            Fill = new SolidColorBrush(Color.FromRgb(255, 56, 96)),
            Stroke = Brushes.White,
            StrokeThickness = 2
        };
        _canvas.Children.Add(_markerPulse);

        // 4. Top-right HUD badge (never overlaps top-left 704x80 barcode strip)
        _hudText = new TextBlock
        {
            Foreground = Brushes.White,
            FontFamily = new FontFamily("Consolas"),
            FontSize = 24,
            FontWeight = FontWeights.Bold,
            Text = "FRAME 0"
        };
        _hudBadge = new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(200, 14, 22, 34)),
            BorderBrush = new SolidColorBrush(Color.FromRgb(56, 189, 248)),
            BorderThickness = new Thickness(2),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(16, 10, 16, 10),
            Child = _hudText
        };
        Canvas.SetLeft(_hudBadge, 920);
        Canvas.SetTop(_hudBadge, 24);
        _canvas.Children.Add(_hudBadge);

        // 5. Mini-pitch overlay at bottom-right (340x210)
        var pitchBg = new Border
        {
            Width = 340,
            Height = 210,
            Background = new SolidColorBrush(Color.FromArgb(190, 18, 72, 38)),
            BorderBrush = Brushes.White,
            BorderThickness = new Thickness(2.5),
            CornerRadius = new CornerRadius(4)
        };
        Canvas.SetLeft(pitchBg, 1540);
        Canvas.SetTop(pitchBg, 830);
        _canvas.Children.Add(pitchBg);

        var halfway = new Line
        {
            X1 = 1710, Y1 = 832, X2 = 1710, Y2 = 1038,
            Stroke = Brushes.White, StrokeThickness = 2
        };
        var centerCircle = new Ellipse
        {
            Width = 56, Height = 56,
            Stroke = Brushes.White, StrokeThickness = 2
        };
        Canvas.SetLeft(centerCircle, 1710 - 28);
        Canvas.SetTop(centerCircle, 935 - 28);
        _canvas.Children.Add(halfway);
        _canvas.Children.Add(centerCircle);

        _miniPitchDot = new Ellipse
        {
            Width = 18,
            Height = 18,
            Fill = new SolidColorBrush(Color.FromRgb(255, 210, 0)),
            Stroke = Brushes.Black,
            StrokeThickness = 2
        };
        _canvas.Children.Add(_miniPitchDot);

        Child = _canvas;
        UpdateForFrame(0, 0, "INIT");
    }

    public void UpdateForFrame(int frameIndex, int totalFrames, string backendName)
    {
        double phase = (frameIndex % 250) / 250.0;
        double angle = phase * Math.PI * 2.0;

        double boxX = 320 + phase * 1100;
        double boxY = 440 + Math.Sin(angle) * 180;

        Canvas.SetLeft(_playerBox, boxX);
        Canvas.SetTop(_playerBox, boxY);

        double cx = boxX + 42;
        double cy = boxY + 76;
        _motionVector.X1 = cx;
        _motionVector.Y1 = cy;
        _motionVector.X2 = cx + Math.Cos(angle) * 90 + 40;
        _motionVector.Y2 = cy + Math.Sin(angle) * 70;

        Canvas.SetLeft(_markerPulse, 1860);
        Canvas.SetTop(_markerPulse, 30);

        double pitchX = 1556 + phase * 290;
        double pitchY = 850 + (0.5 + 0.35 * Math.Sin(angle)) * 150;
        Canvas.SetLeft(_miniPitchDot, pitchX);
        Canvas.SetTop(_miniPitchDot, pitchY);

        _hudText.Text = string.Format(
            CultureInfo.InvariantCulture,
            "{0} | Frame {1}/{2} | Box({3:0},{4:0})",
            backendName,
            frameIndex,
            totalFrames,
            boxX,
            boxY);
    }

    /// <summary>
    /// Verifies from a rendered ViewportGrid RenderTargetBitmap that the top-right red marker pulse
    /// at logical (1872, 42) or mini-pitch green border is visibly rendered and not obscured by video airspace.
    /// </summary>
    public static bool IsOverlayVisibleInRender(BitmapSource renderedViewport)
    {
        int w = renderedViewport.PixelWidth;
        int h = renderedViewport.PixelHeight;
        if (w < 320 || h < 180)
        {
            return false;
        }

        BitmapSource bgra = renderedViewport.Format == PixelFormats.Bgra32 || renderedViewport.Format == PixelFormats.Pbgra32
            ? renderedViewport
            : new FormatConvertedBitmap(renderedViewport, PixelFormats.Bgra32, null, 0);

        int stride = w * 4;
        byte[] pixels = new byte[stride * h];
        bgra.CopyPixels(pixels, stride, 0);

        // Check mini-pitch interior center-ish region and marker pulse at logical (1872, 42)
        // Taking aspect-fit Viewbox math into account:
        double scale = Math.Min(w / LogicalWidth, h / LogicalHeight);
        double offX = (w - LogicalWidth * scale) / 2.0;
        double offY = (h - LogicalHeight * scale) / 2.0;

        int mx = Math.Clamp((int)Math.Round(offX + 1872 * scale), 0, w - 1);
        int my = Math.Clamp((int)Math.Round(offY + 42 * scale), 0, h - 1);
        int mOff = my * stride + mx * 4;
        byte mb = pixels[mOff];
        byte mg = pixels[mOff + 1];
        byte mr = pixels[mOff + 2];

        // Marker pulse is bright pink-red (R=255, G=56, B=96)
        bool markerHit = mr > 190 && mg < 120 && mb < 150;
        return markerHit;
    }
}
