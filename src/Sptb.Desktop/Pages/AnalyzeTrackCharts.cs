using System.Globalization;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Sptb.Analytics.Calibration;
using Sptb.Desktop.Analyze;
using Sptb.Desktop.Localization;
using Sptb.Desktop.Resources;
using Sptb.Domain;

namespace Sptb.Desktop.Pages;

/// <summary>
/// Base of the three drawings of the "from tracks" tab (T21b): it keeps the theme brushes as dependency properties that re-draw the control when they change (a Dark/Light switch repaints it),
/// so no colour is written in code, and gives the control a name for UI Automation.
/// </summary>
public abstract class AnalyzeThemedView : FrameworkElement
{
    private static readonly Typeface UiTypeface = new("Segoe UI");

    private static readonly string[] ThemeKeys =
    [
        "Accent.Default", "Border.Control", "Border.Strong", "Border.Subtle", "Focus.Ring", "Surface.Panel", "Surface.Raised", "Team.A", "Team.B", "Text.Primary", "Text.Secondary",
    ];

    private static readonly Dictionary<string, DependencyProperty> ThemeProperties = ThemeKeys.ToDictionary(
        key => key,
        key => DependencyProperty.Register("Theme:" + key, typeof(Brush), typeof(AnalyzeThemedView), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender)),
        StringComparer.Ordinal);

    /// <summary>Creates the view and ties its brushes to the theme.</summary>
    protected AnalyzeThemedView()
    {
        ClipToBounds = true;
        Focusable = true;
        FocusVisualStyle = null;
        SizeChanged += (_, _) => InvalidateVisual();
        foreach (var (key, property) in ThemeProperties)
        {
            SetResourceReference(property, key);
        }
    }

    /// <summary>Gets the name used when the page gives none.</summary>
    protected abstract string FallbackName { get; }

    /// <summary>Gets the brush of a theme key (transparent when the theme does not have it).</summary>
    /// <param name="key">The resource key.</param>
    /// <returns>The brush.</returns>
    protected Brush Res(string key) => ThemeProperties.TryGetValue(key, out var property) && GetValue(property) is Brush brush ? brush : Brushes.Transparent;

    /// <summary>Makes a pen.</summary>
    /// <param name="key">The theme key of the colour.</param>
    /// <param name="thickness">The thickness.</param>
    /// <param name="dash">The dash style, or null for a solid line.</param>
    /// <param name="lineJoin">The line join style.</param>
    /// <returns>The pen.</returns>
    protected Pen MakePen(string key, double thickness, DashStyle? dash = null, PenLineJoin lineJoin = PenLineJoin.Miter)
    {
        var pen = new Pen(Res(key), thickness) { LineJoin = lineJoin };
        if (dash is not null)
        {
            pen.DashStyle = dash;
        }

        if (pen.CanFreeze)
        {
            pen.Freeze();
        }

        return pen;
    }

    /// <summary>Makes a text to draw.</summary>
    /// <param name="text">The text.</param>
    /// <param name="key">The theme key of the colour.</param>
    /// <param name="size">The size in DIPs.</param>
    /// <returns>The formatted text.</returns>
    protected FormattedText Label(string text, string key, double size = 11) => new(
        text,
        Loc.Instance.Culture,
        FlowDirection,
        UiTypeface,
        size,
        Res(key),
        VisualTreeHelper.GetDpi(this).PixelsPerDip);

    /// <summary>Draws the keyboard focus ring.</summary>
    /// <param name="dc">The drawing context.</param>
    protected void DrawFocus(DrawingContext dc)
    {
        if (IsKeyboardFocused)
        {
            dc.DrawRectangle(null, MakePen("Focus.Ring", 2), new Rect(1, 1, Math.Max(0, ActualWidth - 2), Math.Max(0, ActualHeight - 2)));
        }
    }

    /// <inheritdoc/>
    protected override void OnGotKeyboardFocus(KeyboardFocusChangedEventArgs e)
    {
        base.OnGotKeyboardFocus(e);
        InvalidateVisual();
    }

    /// <inheritdoc/>
    protected override void OnLostKeyboardFocus(KeyboardFocusChangedEventArgs e)
    {
        base.OnLostKeyboardFocus(e);
        InvalidateVisual();
    }

    /// <inheritdoc/>
    protected override AutomationPeer OnCreateAutomationPeer() => new ThemedPeer(this);

    private sealed class ThemedPeer(AnalyzeThemedView owner) : FrameworkElementAutomationPeer(owner)
    {
        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Custom;

        protected override string GetClassNameCore() => owner.GetType().Name;

        protected override bool IsControlElementCore() => owner.IsVisible;

        protected override bool IsContentElementCore() => owner.IsVisible;

        protected override string GetNameCore()
        {
            var name = base.GetNameCore();
            return string.IsNullOrWhiteSpace(name) ? owner.FallbackName : name;
        }
    }
}

/// <summary>The pitch with a heatmap: the seconds in each cell as the opacity of the accent colour (brighter on dark, darker on light), a scale under the pitch, and the seconds of the cell under the pointer as a tool tip.</summary>
public sealed class AnalyzeHeatmapView : AnalyzeThemedView
{
    /// <summary>The grid to draw (null: only the empty pitch is drawn).</summary>
    public static readonly DependencyProperty DataProperty = DependencyProperty.Register(nameof(Data), typeof(HeatmapData), typeof(AnalyzeHeatmapView), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    private const double Pad = 12;
    private const double ScaleHeight = 22;

    /// <summary>Creates the heatmap view.</summary>
    public AnalyzeHeatmapView()
    {
        RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.NearestNeighbor);
    }

    /// <summary>Gets or sets the grid.</summary>
    public HeatmapData? Data
    {
        get => (HeatmapData?)GetValue(DataProperty);
        set => SetValue(DataProperty, value);
    }

    /// <inheritdoc/>
    protected override string FallbackName => "Heatmap";

    private PitchCoordinateMapper Mapper
    {
        get
        {
            var d = Data;
            return new PitchCoordinateMapper(d?.PitchLength ?? PitchCoordinateMapper.DefaultPitchLengthM, d?.PitchWidth ?? PitchCoordinateMapper.DefaultPitchWidthM, Math.Max(0, ActualWidth - (2 * Pad)), Math.Max(0, ActualHeight - (2 * Pad) - ScaleHeight));
        }
    }

    /// <inheritdoc/>
    protected override void OnRender(DrawingContext drawingContext)
    {
        ArgumentNullException.ThrowIfNull(drawingContext);
        drawingContext.DrawRectangle(Res("Surface.Raised"), null, new Rect(0, 0, ActualWidth, ActualHeight));
        var mapper = Mapper;
        if (!mapper.IsValid)
        {
            return;
        }

        var (rx, ry, rw, rh) = mapper.PitchRect;
        var pitch = new Rect(rx + Pad, ry + Pad, rw, rh);
        drawingContext.DrawRectangle(Res("Surface.Panel"), MakePen("Border.Strong", 1), pitch);
        if (Data is { } data && data.Columns > 0 && data.Rows > 0 && data.MaxSeconds > 0)
        {
            var accent = Res("Accent.Default");
            if (accent is SolidColorBrush solid)
            {
                // One premultiplied BGRA bitmap instead of thousands of PushOpacity/Pop render layers (same pixel colours, sub-millisecond render).
                var c = solid.Color;
                var brushAlpha = (c.A / 255.0) * Math.Clamp(solid.Opacity, 0.0, 1.0);
                var stride = data.Columns * 4;
                var pixels = new byte[data.Rows * stride];
                var invMax = 1.0 / data.MaxSeconds;
                for (var row = 0; row < data.Rows; row++)
                {
                    var rowOffset = row * data.Columns;
                    var pixelRow = row * stride;
                    for (var col = 0; col < data.Columns; col++)
                    {
                        var seconds = data.Seconds[rowOffset + col];
                        if (!(seconds > 0))
                        {
                            continue;
                        }

                        var alpha = Math.Clamp(seconds * invMax, 0.04, 1.0) * 0.85 * brushAlpha;
                        var p = pixelRow + (col * 4);
                        pixels[p] = (byte)Math.Round(c.B * alpha);
                        pixels[p + 1] = (byte)Math.Round(c.G * alpha);
                        pixels[p + 2] = (byte)Math.Round(c.R * alpha);
                        pixels[p + 3] = (byte)Math.Round(255.0 * alpha);
                    }
                }

                var bitmap = BitmapSource.Create(data.Columns, data.Rows, 96, 96, PixelFormats.Pbgra32, null, pixels, stride);
                bitmap.Freeze();
                drawingContext.DrawImage(bitmap, pitch);
            }
            else
            {
                var cw = rw / data.Columns;
                var ch = rh / data.Rows;
                for (var row = 0; row < data.Rows; row++)
                {
                    for (var col = 0; col < data.Columns; col++)
                    {
                        var seconds = data.Seconds[(row * data.Columns) + col];
                        if (!(seconds > 0))
                        {
                            continue;
                        }

                        drawingContext.PushOpacity(Math.Clamp(seconds / data.MaxSeconds, 0.04, 1.0) * 0.85);
                        drawingContext.DrawRectangle(accent, null, new Rect(pitch.X + (col * cw), pitch.Y + (row * ch), cw, ch));
                        drawingContext.Pop();
                    }
                }
            }

            DrawScale(drawingContext, pitch, data);
        }

        DrawLines(drawingContext, mapper);
        DrawFocus(drawingContext);
    }

    private void DrawLines(DrawingContext dc, PitchCoordinateMapper mapper)
    {
        if (PitchModel.Create(mapper.PitchLengthM, mapper.PitchWidthM) is not { } model)
        {
            return;
        }

        var pen = MakePen("Border.Control", 1);
        var figure = new StreamGeometry();
        using (var ctx = figure.Open())
        {
            foreach (var polyline in model.Lines)
            {
                if (polyline.Count < 2)
                {
                    continue;
                }

                ctx.BeginFigure(ToControl(mapper, polyline[0].X, polyline[0].Y), false, false);
                for (var i = 1; i < polyline.Count; i++)
                {
                    ctx.LineTo(ToControl(mapper, polyline[i].X, polyline[i].Y), true, false);
                }
            }
        }

        figure.Freeze();
        dc.DrawGeometry(null, pen, figure);
    }

    private static Point ToControl(PitchCoordinateMapper mapper, double x, double y)
    {
        var (cx, cy) = mapper.PitchToControl(new PitchPoint(x, y));
        return new Point(cx + Pad, cy + Pad);
    }

    private void DrawScale(DrawingContext dc, Rect pitch, HeatmapData data)
    {
        const int Steps = 10;
        var width = Math.Min(160, pitch.Width * 0.5);
        var left = pitch.X;
        var top = pitch.Bottom + 6;
        var stepWidth = width / Steps;
        var accent = Res("Accent.Default");
        for (var i = 0; i < Steps; i++)
        {
            dc.PushOpacity(Math.Clamp((i + 1.0) / Steps, 0.04, 1.0) * 0.85);
            dc.DrawRectangle(accent, null, new Rect(left + (i * stepWidth), top, stepWidth, 10));
            dc.Pop();
        }

        dc.DrawRectangle(null, MakePen("Border.Strong", 1), new Rect(left, top, width, 10));
        var low = Label("0 s", "Text.Secondary", 10);
        var high = Label(data.MaxSeconds.ToString("0.#", Loc.Instance.Culture) + " s", "Text.Secondary", 10);
        dc.DrawText(low, new Point(left, top + 10));
        dc.DrawText(high, new Point(left + width - high.Width, top + 10));
    }

    /// <inheritdoc/>
    protected override void OnMouseMove(MouseEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        base.OnMouseMove(e);
        ToolTip = CellTip(e.GetPosition(this));
    }

    private string? CellTip(Point at)
    {
        if (Data is not { } data || data.Columns <= 0 || data.Rows <= 0)
        {
            return null;
        }

        var mapper = Mapper;
        if (mapper.ControlToPitch(at.X - Pad, at.Y - Pad) is not { } p || p.X < 0 || p.Y < 0 || p.X >= data.PitchLength || p.Y >= data.PitchWidth)
        {
            return null;
        }

        var col = Math.Min(data.Columns - 1, (int)(p.X / data.CellMetres));
        var row = Math.Min(data.Rows - 1, (int)(p.Y / data.CellMetres));
        var seconds = data.Seconds[(row * data.Columns) + col];
        var x0 = col * data.CellMetres;
        var y0 = row * data.CellMetres;
        return Loc.Instance.Format(Strings.TrackAnalyzeHeatCellTip, x0.ToString("0.#", Loc.Instance.Culture), (x0 + data.CellMetres).ToString("0.#", Loc.Instance.Culture), y0.ToString("0.#", Loc.Instance.Culture), (y0 + data.CellMetres).ToString("0.#", Loc.Instance.Culture), seconds.ToString("0.#", Loc.Instance.Culture));
    }
}

/// <summary>The pitch with the mean positions of the people (attack left to right): a dot per person in the team colour with its shirt number, a diamond for the team, and a faded hollow dot with a star when the coverage is below the threshold.</summary>
public sealed class AnalyzeMeanMapView : AnalyzeThemedView
{
    /// <summary>The map to draw.</summary>
    public static readonly DependencyProperty MapProperty = DependencyProperty.Register(nameof(Map), typeof(MeanMapView), typeof(AnalyzeMeanMapView), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    private const double Pad = 14;

    /// <summary>Gets or sets the map.</summary>
    public MeanMapView? Map
    {
        get => (MeanMapView?)GetValue(MapProperty);
        set => SetValue(MapProperty, value);
    }

    /// <inheritdoc/>
    protected override string FallbackName => "Mean positions";

    private PitchCoordinateMapper Mapper
    {
        get
        {
            var m = Map;
            var length = m is { PitchLength: > 0 } ? m.PitchLength : PitchCoordinateMapper.DefaultPitchLengthM;
            var width = m is { PitchWidth: > 0 } ? m.PitchWidth : PitchCoordinateMapper.DefaultPitchWidthM;
            return new PitchCoordinateMapper(length, width, Math.Max(0, ActualWidth - (2 * Pad)), Math.Max(0, ActualHeight - (2 * Pad)));
        }
    }

    private static string TeamBrush(int index) => index switch
    {
        0 => "Team.A",
        1 => "Team.B",
        _ => "Text.Secondary",
    };

    /// <inheritdoc/>
    protected override void OnRender(DrawingContext drawingContext)
    {
        ArgumentNullException.ThrowIfNull(drawingContext);
        drawingContext.DrawRectangle(Res("Surface.Raised"), null, new Rect(0, 0, ActualWidth, ActualHeight));
        var mapper = Mapper;
        if (!mapper.IsValid)
        {
            return;
        }

        var (rx, ry, rw, rh) = mapper.PitchRect;
        drawingContext.DrawRectangle(Res("Surface.Panel"), MakePen("Border.Strong", 1), new Rect(rx + Pad, ry + Pad, rw, rh));
        if (PitchModel.Create(mapper.PitchLengthM, mapper.PitchWidthM) is { } model)
        {
            var pen = MakePen("Border.Control", 1);
            var figure = new StreamGeometry();
            using (var ctx = figure.Open())
            {
                foreach (var polyline in model.Lines)
                {
                    if (polyline.Count < 2)
                    {
                        continue;
                    }

                    ctx.BeginFigure(ToControl(mapper, polyline[0].X, polyline[0].Y), false, false);
                    for (var i = 1; i < polyline.Count; i++)
                    {
                        ctx.LineTo(ToControl(mapper, polyline[i].X, polyline[i].Y), true, false);
                    }
                }
            }

            figure.Freeze();
            drawingContext.DrawGeometry(null, pen, figure);
        }

        if (Map is { } map)
        {
            foreach (var dot in map.Dots)
            {
                DrawDot(drawingContext, ToControl(mapper, dot.X, dot.Y), dot);
            }
        }

        DrawFocus(drawingContext);
    }

    private void DrawDot(DrawingContext dc, Point center, MeanDot dot)
    {
        var brush = Res(TeamBrush(dot.TeamIndex));
        var isTeam = dot.Label == "◆";
        if (dot.Faded)
        {
            dc.PushOpacity(0.55);
        }

        if (isTeam)
        {
            var r = 8.0;
            var g = new StreamGeometry();
            using (var ctx = g.Open())
            {
                ctx.BeginFigure(new Point(center.X, center.Y - r), true, true);
                ctx.PolyLineTo([new Point(center.X + r, center.Y), new Point(center.X, center.Y + r), new Point(center.X - r, center.Y)], true, false);
            }

            g.Freeze();
            dc.DrawGeometry(brush, MakePen("Text.Primary", 1), g);
        }
        else
        {
            // A dot with a doubtful coverage is hollow: shape, not only fade, tells it apart.
            dc.DrawEllipse(dot.Faded ? Res("Surface.Panel") : brush, new Pen(brush, dot.Faded ? 2 : 1), center, 6, 6);
            var text = Label(dot.Label, "Text.Primary", 11);
            dc.DrawText(text, new Point(center.X + 8, center.Y - (text.Height / 2)));
        }

        if (dot.Faded)
        {
            dc.Pop();
        }
    }

    private static Point ToControl(PitchCoordinateMapper mapper, double x, double y)
    {
        var (cx, cy) = mapper.PitchToControl(new PitchPoint(x, y));
        return new Point(cx + Pad, cy + Pad);
    }

    /// <inheritdoc/>
    protected override void OnMouseMove(MouseEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        base.OnMouseMove(e);
        var at = e.GetPosition(this);
        var mapper = Mapper;
        MeanDot? best = null;
        var bestDistance = 12.0;
        if (Map is { } map && mapper.IsValid)
        {
            foreach (var dot in map.Dots)
            {
                var d = (ToControl(mapper, dot.X, dot.Y) - at).Length;
                if (d <= bestDistance)
                {
                    bestDistance = d;
                    best = dot;
                }
            }
        }

        ToolTip = best?.Tip;
    }
}

/// <summary>
/// The line chart of the team shape (width, length, area or defensive line over time). A line is never drawn across a gap: an UNKNOWN value, or two points further apart than the gap size, end the line. A click (or Enter on the focused
/// chart) opens the instant under the pointer in the video; Left and Right move along the line, Up and Down change the team.
/// </summary>
public sealed class AnalyzeShapeChartView : AnalyzeThemedView
{
    /// <summary>The chart to draw.</summary>
    public static readonly DependencyProperty ChartProperty = DependencyProperty.Register(nameof(Chart), typeof(ShapeChartData), typeof(AnalyzeShapeChartView), new FrameworkPropertyMetadata(null, OnChartChanged));

    /// <summary>Runs when an instant is opened; the parameter is the <see cref="ShapePoint"/>.</summary>
    public static readonly DependencyProperty JumpCommandProperty = DependencyProperty.Register(nameof(JumpCommand), typeof(ICommand), typeof(AnalyzeShapeChartView), new PropertyMetadata(null));

    private const double Left = 44;
    private const double Right = 12;
    private const double Top = 10;
    private const double Bottom = 24;
    private int _series;
    private int _selected = -1;

    /// <summary>Gets or sets the chart.</summary>
    public ShapeChartData? Chart
    {
        get => (ShapeChartData?)GetValue(ChartProperty);
        set => SetValue(ChartProperty, value);
    }

    /// <summary>Gets or sets the command that opens an instant in the video.</summary>
    public ICommand? JumpCommand
    {
        get => (ICommand?)GetValue(JumpCommandProperty);
        set => SetValue(JumpCommandProperty, value);
    }

    /// <inheritdoc/>
    protected override string FallbackName => "Team shape chart";

    private static void OnChartChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var view = (AnalyzeShapeChartView)d;
        view._selected = -1;
        view._series = 0;
        view.ToolTip = null;
        view.InvalidateVisual();
    }

    private Rect Plot => new(Left, Top, Math.Max(0, ActualWidth - Left - Right), Math.Max(0, ActualHeight - Top - Bottom));

    private static Point At(Rect plot, ShapeChartData chart, double x, double y) => new(plot.X + (x / chart.XMax * plot.Width), plot.Bottom - (y / chart.YMax * plot.Height));

    private static string SeriesBrush(int index) => index switch
    {
        0 => "Team.A",
        1 => "Team.B",
        _ => "Text.Secondary",
    };

    private static DashStyle SeriesDash(int index) => index switch
    {
        1 => DashStyles.Dash,
        2 => DashStyles.Dot,
        _ => DashStyles.Solid,
    };

    /// <inheritdoc/>
    protected override void OnRender(DrawingContext drawingContext)
    {
        ArgumentNullException.ThrowIfNull(drawingContext);
        drawingContext.DrawRectangle(Res("Surface.Raised"), null, new Rect(0, 0, ActualWidth, ActualHeight));
        var plot = Plot;
        if (Chart is not { } chart || plot.Width < 20 || plot.Height < 20)
        {
            DrawFocus(drawingContext);
            return;
        }

        DrawAxes(drawingContext, plot, chart);
        for (var s = 0; s < chart.Series.Count; s++)
        {
            DrawSeries(drawingContext, plot, chart, chart.Series[s]);
        }

        if (_selected >= 0 && _series < chart.Series.Count && _selected < chart.Series[_series].Points.Count)
        {
            var p = chart.Series[_series].Points[_selected];
            var x = plot.X + (p.X / chart.XMax * plot.Width);
            drawingContext.DrawLine(MakePen("Focus.Ring", 1.5), new Point(x, plot.Top), new Point(x, plot.Bottom));
            if (p.Y is { } y)
            {
                drawingContext.DrawEllipse(null, MakePen("Focus.Ring", 2), At(plot, chart, p.X, y), 5, 5);
            }
        }

        DrawFocus(drawingContext);
    }

    private void DrawAxes(DrawingContext dc, Rect plot, ShapeChartData chart)
    {
        var grid = MakePen("Border.Subtle", 1);
        var axis = MakePen("Border.Strong", 1);
        dc.DrawRectangle(Res("Surface.Panel"), axis, plot);
        const int YTicks = 4;
        for (var i = 0; i <= YTicks; i++)
        {
            var value = chart.YMax * i / YTicks;
            var y = plot.Bottom - (plot.Height * i / YTicks);
            if (i > 0 && i < YTicks)
            {
                dc.DrawLine(grid, new Point(plot.Left, y), new Point(plot.Right, y));
            }

            var text = Label(value.ToString("0", Loc.Instance.Culture), "Text.Secondary", 10);
            dc.DrawText(text, new Point(plot.Left - 4 - text.Width, y - (text.Height / 2)));
        }

        var minutes = chart.XMax / 60.0;
        var step = minutes > 60 ? 15 : minutes > 20 ? 10 : minutes > 8 ? 5 : 1;
        for (var m = 0; m <= minutes; m += step)
        {
            var x = plot.Left + (m * 60.0 / chart.XMax * plot.Width);
            if (m > 0)
            {
                dc.DrawLine(grid, new Point(x, plot.Top), new Point(x, plot.Bottom));
            }

            var text = Label(m.ToString(Loc.Instance.Culture) + "'", "Text.Secondary", 10);
            dc.DrawText(text, new Point(x - (text.Width / 2), plot.Bottom + 3));
        }

        var dash = MakePen("Border.Control", 1, DashStyles.Dot);
        foreach (var start in chart.VideoStarts.Skip(1))
        {
            var x = plot.X + (start / chart.XMax * plot.Width);
            dc.DrawLine(dash, new Point(x, plot.Top), new Point(x, plot.Bottom));
        }
    }

    private void DrawSeries(DrawingContext dc, Rect plot, ShapeChartData chart, ShapeSeriesData series)
    {
        var key = SeriesBrush(series.TeamIndex);
        var pen = MakePen(key, 2, SeriesDash(series.TeamIndex), PenLineJoin.Bevel);
        var brush = Res(key);
        var maxPixels = Math.Max(1, (int)Math.Ceiling(plot.Width));
        var points = series.Points;
        if (points.Count == 0)
        {
            return;
        }

        // Stream runs directly without allocating per-run lists; combine all multi-point runs into one frozen StreamGeometry.
        StreamGeometry? geometry = null;
        StreamGeometryContext? ctx = null;
        var index = 0;
        try
        {
            while (index < points.Count)
            {
                if (points[index].Y is null)
                {
                    index++;
                    continue;
                }

                var runStart = index;
                index++;
                while (index < points.Count && points[index].Y is not null && points[index].X - points[index - 1].X <= chart.GapSeconds)
                {
                    index++;
                }

                var runCount = index - runStart;
                if (runCount == 1)
                {
                    // A known value with no neighbour: a dot, so it is not lost, and no line to anything.
                    var p = points[runStart];
                    dc.DrawEllipse(brush, null, At(plot, chart, p.X, p.Y!.Value), 2.5, 2.5);
                    continue;
                }

                geometry ??= new StreamGeometry();
                ctx ??= geometry.Open();
                if (runCount <= maxPixels)
                {
                    ctx.BeginFigure(At(plot, chart, points[runStart].X, points[runStart].Y!.Value), false, false);
                    for (var i = runStart + 1; i < index; i++)
                    {
                        ctx.LineTo(At(plot, chart, points[i].X, points[i].Y!.Value), true, false);
                    }
                }
                else
                {
                    // 2-pixel column envelope: preserves every peak and trough while keeping geometry vertex count bounded.
                    var started = false;
                    var i = runStart;
                    while (i < index)
                    {
                        var first = At(plot, chart, points[i].X, points[i].Y!.Value);
                        var bucket = (int)Math.Floor(first.X * 0.5);
                        var minY = first;
                        var maxY = first;
                        var last = first;
                        var j = i + 1;
                        while (j < index)
                        {
                            var pt = At(plot, chart, points[j].X, points[j].Y!.Value);
                            if ((int)Math.Floor(pt.X * 0.5) != bucket)
                            {
                                break;
                            }

                            if (pt.Y < minY.Y)
                            {
                                minY = pt;
                            }

                            if (pt.Y > maxY.Y)
                            {
                                maxY = pt;
                            }

                            last = pt;
                            j++;
                        }

                        if (!started)
                        {
                            ctx.BeginFigure(first, false, false);
                            started = true;
                        }
                        else
                        {
                            ctx.LineTo(first, true, false);
                        }

                        if (j - i > 1)
                        {
                            if (minY != first)
                            {
                                ctx.LineTo(minY, true, false);
                            }

                            if (maxY != minY && maxY != first)
                            {
                                ctx.LineTo(maxY, true, false);
                            }

                            if (last != maxY && last != minY && last != first)
                            {
                                ctx.LineTo(last, true, false);
                            }
                        }

                        i = j;
                    }
                }
            }
        }
        finally
        {
            ctx?.Close();
        }

        if (geometry is not null)
        {
            geometry.Freeze();
            dc.DrawGeometry(null, pen, geometry);
        }
    }

    private (int Series, int Index)? Nearest(Point at)
    {
        if (Chart is not { } chart)
        {
            return null;
        }

        var plot = Plot;
        if (!plot.Contains(at) || chart.XMax <= 0)
        {
            return null;
        }

        var seconds = (at.X - plot.X) / plot.Width * chart.XMax;
        (int Series, int Index)? best = null;
        var bestDistance = 10.0;
        for (var s = 0; s < chart.Series.Count; s++)
        {
            var points = chart.Series[s].Points;
            var lo = 0;
            var hi = points.Count - 1;
            while (lo < hi)
            {
                var mid = (lo + hi) / 2;
                if (points[mid].X < seconds)
                {
                    lo = mid + 1;
                }
                else
                {
                    hi = mid;
                }
            }

            for (var i = Math.Max(0, lo - 1); i <= Math.Min(points.Count - 1, lo); i++)
            {
                // The instant under the pointer counts even when its value is UNKNOWN: the person can open the video there to see why.
                var d = Math.Abs(plot.X + (points[i].X / chart.XMax * plot.Width) - at.X);
                if (d <= bestDistance)
                {
                    bestDistance = d;
                    best = (s, i);
                }
            }
        }

        return best;
    }

    /// <inheritdoc/>
    protected override void OnMouseMove(MouseEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        base.OnMouseMove(e);
        if (Nearest(e.GetPosition(this)) is { } hit && Chart is { } chart)
        {
            ToolTip = chart.Series[hit.Series].Points[hit.Index].Tip;
            Cursor = Cursors.Hand;
        }
        else
        {
            ToolTip = null;
            Cursor = Cursors.Arrow;
        }
    }

    /// <inheritdoc/>
    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        base.OnMouseLeftButtonDown(e);
        Focus();
        if (Nearest(e.GetPosition(this)) is { } hit && Chart is { } chart)
        {
            _series = hit.Series;
            _selected = hit.Index;
            InvalidateVisual();
            Open(chart.Series[hit.Series].Points[hit.Index]);
            e.Handled = true;
        }
    }

    /// <inheritdoc/>
    protected override void OnKeyDown(KeyEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        base.OnKeyDown(e);
        if (Chart is not { Series.Count: > 0 } chart)
        {
            return;
        }

        var points = chart.Series[Math.Min(_series, chart.Series.Count - 1)].Points;
        switch (e.Key)
        {
            case Key.Right when points.Count > 0:
                _selected = Math.Min(points.Count - 1, _selected + 1);
                break;
            case Key.Left when points.Count > 0:
                _selected = Math.Max(0, _selected < 0 ? 0 : _selected - 1);
                break;
            case Key.Down:
                _series = (_series + 1) % chart.Series.Count;
                _selected = Math.Min(_selected, chart.Series[_series].Points.Count - 1);
                break;
            case Key.Up:
                _series = (_series + chart.Series.Count - 1) % chart.Series.Count;
                _selected = Math.Min(_selected, chart.Series[_series].Points.Count - 1);
                break;
            case Key.Enter or Key.Space when _selected >= 0 && _selected < points.Count:
                Open(points[_selected]);
                e.Handled = true;
                return;
            default:
                return;
        }

        var current = chart.Series[_series].Points;
        ToolTip = _selected >= 0 && _selected < current.Count ? current[_selected].Tip : null;
        InvalidateVisual();
        e.Handled = true;
    }

    private void Open(ShapePoint point)
    {
        if (JumpCommand is { } command && command.CanExecute(point))
        {
            command.Execute(point);
        }
    }
}
