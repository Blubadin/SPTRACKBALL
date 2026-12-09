using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Sptb.Desktop.MatchSetup;
using Sptb.Domain;

namespace Sptb.Desktop.Controls;

/// <summary>
/// Custom HSV/RGB/Hex WPF colour picker (T07, zero external libraries).
/// Renders the saturation-value plane and hue bar via <see cref="ColorMath"/> onto <see cref="WriteableBitmap"/>.
/// </summary>
public partial class ColorPickerControl : UserControl
{
    private const int SvSize = 160;
    private const int HueWidth = 20;
    private const int HueHeight = 160;

    /// <summary>Identifies the <see cref="SelectedColor"/> dependency property.</summary>
    public static readonly DependencyProperty SelectedColorProperty = DependencyProperty.Register(
        nameof(SelectedColor),
        typeof(Rgb),
        typeof(ColorPickerControl),
        new FrameworkPropertyMetadata(new Rgb(128, 128, 128), FrameworkPropertyMetadataOptions.BindsTwoWayByDefault, OnSelectedColorChanged));

    private readonly WriteableBitmap _svBitmap = new(SvSize, SvSize, 96, 96, PixelFormats.Bgra32, null);
    private readonly WriteableBitmap _hueBitmap = new(HueWidth, HueHeight, 96, 96, PixelFormats.Bgra32, null);
    private double _hue;
    private double _sat = 1.0;
    private double _val = 1.0;
    private bool _updating;
    private bool _draggingSv;
    private bool _draggingHue;

    /// <summary>Creates the custom colour picker.</summary>
    public ColorPickerControl()
    {
        InitializeComponent();
        SvImage.Source = _svBitmap;
        HueImage.Source = _hueBitmap;
        var huePixels = ColorMath.RenderHueBarBgra(HueWidth, HueHeight);
        _hueBitmap.WritePixels(new Int32Rect(0, 0, HueWidth, HueHeight), huePixels, HueWidth * 4, 0);
        SyncFromRgb(SelectedColor, updateHsv: true);
    }

    /// <summary>Gets or sets the selected 8-bit RGB colour.</summary>
    public Rgb SelectedColor
    {
        get => (Rgb)GetValue(SelectedColorProperty);
        set => SetValue(SelectedColorProperty, value);
    }

    private static void OnSelectedColorChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var control = (ColorPickerControl)d;
        if (!control._updating)
        {
            control.SyncFromRgb((Rgb)e.NewValue, updateHsv: true);
        }
    }

    private void SyncFromRgb(Rgb rgb, bool updateHsv)
    {
        _updating = true;
        try
        {
            if (updateHsv)
            {
                var (h, s, v) = ColorMath.RgbToHsv(rgb);
                if (s > 1e-6)
                {
                    _hue = h;
                }

                _sat = s;
                _val = v;
            }

            RedrawSv();
            UpdateIndicators();
            PreviewSwatch.Background = new SolidColorBrush(Color.FromRgb(rgb.R, rgb.G, rgb.B));
            HexBox.Text = ColorMath.FormatHex(rgb);
            RedBox.Text = rgb.R.ToString(CultureInfo.InvariantCulture);
            GreenBox.Text = rgb.G.ToString(CultureInfo.InvariantCulture);
            BlueBox.Text = rgb.B.ToString(CultureInfo.InvariantCulture);
        }
        finally
        {
            _updating = false;
        }
    }

    private void RedrawSv()
    {
        var pixels = ColorMath.RenderSvSquareBgra(_hue, SvSize, SvSize);
        _svBitmap.WritePixels(new Int32Rect(0, 0, SvSize, SvSize), pixels, SvSize * 4, 0);
    }

    private void UpdateIndicators()
    {
        var sx = Math.Clamp(_sat, 0.0, 1.0) * (SvSize - 1);
        var sy = (1.0 - Math.Clamp(_val, 0.0, 1.0)) * (SvSize - 1);
        Canvas.SetLeft(SvIndicator, sx - 5);
        Canvas.SetTop(SvIndicator, sy - 5);

        var hy = Math.Clamp(_hue / 360.0, 0.0, 1.0) * (HueHeight - 1);
        Canvas.SetLeft(HueIndicator, 0);
        Canvas.SetTop(HueIndicator, hy - 2);
    }

    private void ApplyHsv()
    {
        var rgb = ColorMath.HsvToRgb(_hue, _sat, _val);
        _updating = true;
        try
        {
            SelectedColor = rgb;
        }
        finally
        {
            _updating = false;
        }

        SyncFromRgb(rgb, updateHsv: false);
    }

    private void OnSvMouseDown(object sender, MouseButtonEventArgs e)
    {
        _draggingSv = true;
        SvImage.CaptureMouse();
        UpdateSvFromPoint(e.GetPosition(SvImage));
        e.Handled = true;
    }

    private void OnSvMouseMove(object sender, MouseEventArgs e)
    {
        if (_draggingSv)
        {
            UpdateSvFromPoint(e.GetPosition(SvImage));
        }
    }

    private void OnSvMouseUp(object sender, MouseButtonEventArgs e)
    {
        if (_draggingSv)
        {
            _draggingSv = false;
            SvImage.ReleaseMouseCapture();
            e.Handled = true;
        }
    }

    private void UpdateSvFromPoint(Point pt)
    {
        _sat = Math.Clamp(pt.X / Math.Max(1.0, SvImage.ActualWidth), 0.0, 1.0);
        _val = 1.0 - Math.Clamp(pt.Y / Math.Max(1.0, SvImage.ActualHeight), 0.0, 1.0);
        ApplyHsv();
    }

    private void OnHueMouseDown(object sender, MouseButtonEventArgs e)
    {
        _draggingHue = true;
        HueImage.CaptureMouse();
        UpdateHueFromPoint(e.GetPosition(HueImage));
        e.Handled = true;
    }

    private void OnHueMouseMove(object sender, MouseEventArgs e)
    {
        if (_draggingHue)
        {
            UpdateHueFromPoint(e.GetPosition(HueImage));
        }
    }

    private void OnHueMouseUp(object sender, MouseButtonEventArgs e)
    {
        if (_draggingHue)
        {
            _draggingHue = false;
            HueImage.ReleaseMouseCapture();
            e.Handled = true;
        }
    }

    private void UpdateHueFromPoint(Point pt)
    {
        _hue = Math.Clamp(pt.Y / Math.Max(1.0, HueImage.ActualHeight), 0.0, 1.0) * 359.999;
        ApplyHsv();
    }

    private void OnHexLostFocus(object sender, RoutedEventArgs e) => CommitHex();

    private void OnChannelLostFocus(object sender, RoutedEventArgs e) => CommitChannels();

    private void OnInputKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter)
        {
            return;
        }

        if (ReferenceEquals(sender, HexBox))
        {
            CommitHex();
        }
        else
        {
            CommitChannels();
        }

        e.Handled = true;
    }

    private void CommitHex()
    {
        if (_updating)
        {
            return;
        }

        if (ColorMath.TryParseHex(HexBox.Text, out var rgb))
        {
            SelectedColor = rgb;
            SyncFromRgb(rgb, updateHsv: true);
        }
        else
        {
            HexBox.Text = ColorMath.FormatHex(SelectedColor);
        }
    }

    private void CommitChannels()
    {
        if (_updating)
        {
            return;
        }

        if (byte.TryParse(RedBox.Text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var r)
            && byte.TryParse(GreenBox.Text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var g)
            && byte.TryParse(BlueBox.Text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var b))
        {
            var rgb = new Rgb(r, g, b);
            SelectedColor = rgb;
            SyncFromRgb(rgb, updateHsv: true);
        }
        else
        {
            var cur = SelectedColor;
            RedBox.Text = cur.R.ToString(CultureInfo.InvariantCulture);
            GreenBox.Text = cur.G.ToString(CultureInfo.InvariantCulture);
            BlueBox.Text = cur.B.ToString(CultureInfo.InvariantCulture);
        }
    }
}
