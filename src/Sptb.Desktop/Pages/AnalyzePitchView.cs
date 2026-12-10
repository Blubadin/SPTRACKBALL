using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Input;
using System.Windows.Media;
using Sptb.Analytics.Calibration;
using Sptb.Analytics.Tagging;
using Sptb.Desktop.Analyze;
using Sptb.Domain;

namespace Sptb.Desktop.Pages;

/// <summary>What an <see cref="AnalyzePitchView"/> draws.</summary>
public enum AnalyzePitchMode
{
    /// <summary>Shots as marks whose shape and colour follow the result.</summary>
    Shots = 0,

    /// <summary>Passes as arrows whose line style and colour follow the result.</summary>
    Passes = 1,
}

/// <summary>
/// A pitch seen from above for the shot map and the pass map of the Analyze page (T20b): G1 on the left, the team attacks from left to right (the points are already turned by the
/// calculator, so the drawing never turns anything). Shapes and line styles carry the result, so colour is never the only signal. A click (or Enter on the focused map) opens the nearest
/// point in the video through <see cref="JumpCommand"/>; the arrow keys move between points. All colours come from the theme resources.
/// </summary>
public sealed class AnalyzePitchView : FrameworkElement
{
    /// <summary>The mode.</summary>
    public static readonly DependencyProperty ModeProperty = DependencyProperty.Register(nameof(Mode), typeof(AnalyzePitchMode), typeof(AnalyzePitchView), new FrameworkPropertyMetadata(AnalyzePitchMode.Shots, FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>The shots (mode Shots).</summary>
    public static readonly DependencyProperty ShotsProperty = DependencyProperty.Register(nameof(Shots), typeof(IReadOnlyList<ShotDot>), typeof(AnalyzePitchView), new FrameworkPropertyMetadata(null, OnDataChanged));

    /// <summary>The passes (mode Passes).</summary>
    public static readonly DependencyProperty PassesProperty = DependencyProperty.Register(nameof(Passes), typeof(IReadOnlyList<PassArrow>), typeof(AnalyzePitchView), new FrameworkPropertyMetadata(null, OnDataChanged));

    /// <summary>Pitch length in metres.</summary>
    public static readonly DependencyProperty PitchLengthProperty = DependencyProperty.Register(nameof(PitchLength), typeof(double), typeof(AnalyzePitchView), new FrameworkPropertyMetadata(105.0, FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>Pitch width in metres.</summary>
    public static readonly DependencyProperty PitchWidthProperty = DependencyProperty.Register(nameof(PitchWidth), typeof(double), typeof(AnalyzePitchView), new FrameworkPropertyMetadata(68.0, FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>Runs when a point is opened; the parameter is the <see cref="ShotDot"/> or <see cref="PassArrow"/>.</summary>
    public static readonly DependencyProperty JumpCommandProperty = DependencyProperty.Register(nameof(JumpCommand), typeof(ICommand), typeof(AnalyzePitchView), new PropertyMetadata(null));

    // The theme brushes are dynamic-resource references stored in properties that re-draw the map when they change, so a theme switch (Dark/Light) repaints it.
    private static readonly string[] ThemeKeys =
    [
        "Border.Control", "Border.Strong", "Focus.Ring", "Status.Error", "Status.Info", "Status.Success", "Status.Warning", "Surface.Panel", "Surface.Raised", "Text.Primary", "Text.Secondary",
    ];

    private static readonly Dictionary<string, DependencyProperty> ThemeProperties = ThemeKeys.ToDictionary(
        key => key,
        key => DependencyProperty.Register("Theme:" + key, typeof(Brush), typeof(AnalyzePitchView), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender)),
        StringComparer.Ordinal);

    private const double Pad = 14;
    private const double HitRadius = 12;
    private int _selected = -1;
    private int _renderCount;

    /// <summary>Creates the view.</summary>
    public AnalyzePitchView()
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

    /// <inheritdoc/>
    protected override AutomationPeer OnCreateAutomationPeer() => new AnalyzePitchViewAutomationPeer(this);

    private sealed class AnalyzePitchViewAutomationPeer(AnalyzePitchView owner) : FrameworkElementAutomationPeer(owner)
    {
        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Custom;

        protected override string GetClassNameCore() => nameof(AnalyzePitchView);

        protected override bool IsControlElementCore() => owner.IsVisible;

        protected override bool IsContentElementCore() => owner.IsVisible;

        // The name comes from AutomationProperties.Name (set in the page); a map without one still gets a name from its mode, so it never shows up unnamed.
        protected override string GetNameCore()
        {
            var name = base.GetNameCore();
            return string.IsNullOrWhiteSpace(name) ? owner.Mode == AnalyzePitchMode.Shots ? "Shot map" : "Pass map" : name;
        }
    }

    /// <summary>Gets or sets what is drawn.</summary>
    public AnalyzePitchMode Mode
    {
        get => (AnalyzePitchMode)GetValue(ModeProperty);
        set => SetValue(ModeProperty, value);
    }

    /// <summary>Gets or sets the shots to draw.</summary>
    public IReadOnlyList<ShotDot>? Shots
    {
        get => (IReadOnlyList<ShotDot>?)GetValue(ShotsProperty);
        set => SetValue(ShotsProperty, value);
    }

    /// <summary>Gets or sets the passes to draw.</summary>
    public IReadOnlyList<PassArrow>? Passes
    {
        get => (IReadOnlyList<PassArrow>?)GetValue(PassesProperty);
        set => SetValue(PassesProperty, value);
    }

    /// <summary>Gets or sets the pitch length in metres.</summary>
    public double PitchLength
    {
        get => (double)GetValue(PitchLengthProperty);
        set => SetValue(PitchLengthProperty, value);
    }

    /// <summary>Gets or sets the pitch width in metres.</summary>
    public double PitchWidth
    {
        get => (double)GetValue(PitchWidthProperty);
        set => SetValue(PitchWidthProperty, value);
    }

    /// <summary>Gets or sets the command that opens a point in the video.</summary>
    public ICommand? JumpCommand
    {
        get => (ICommand?)GetValue(JumpCommandProperty);
        set => SetValue(JumpCommandProperty, value);
    }

    private int Count => Mode == AnalyzePitchMode.Shots ? Shots?.Count ?? 0 : Passes?.Count ?? 0;

    private PitchCoordinateMapper Mapper => new(PitchLength, PitchWidth, Math.Max(0, ActualWidth - (2 * Pad)), Math.Max(0, ActualHeight - (2 * Pad)));

    private static void OnDataChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var view = (AnalyzePitchView)d;
        view._selected = -1;
        view.ToolTip = null;
        view.InvalidateVisual();
    }

    private Brush Res(string key) => ThemeProperties.TryGetValue(key, out var property) && GetValue(property) is Brush brush ? brush : Brushes.Transparent;

    private static Point ToControl(PitchCoordinateMapper mapper, double x, double y)
    {
        var (cx, cy) = mapper.PitchToControl(new PitchPoint(x, y));
        return new Point(cx + Pad, cy + Pad);
    }

    /// <inheritdoc/>
    protected override void OnRender(DrawingContext drawingContext)
    {
        ArgumentNullException.ThrowIfNull(drawingContext);
        _renderCount++;
        drawingContext.DrawRectangle(Res("Surface.Raised"), null, new Rect(0, 0, ActualWidth, ActualHeight));
        var mapper = Mapper;
        if (!mapper.IsValid)
        {
            return;
        }

        DrawPitch(drawingContext, mapper);
        if (Mode == AnalyzePitchMode.Shots)
        {
            DrawShots(drawingContext, mapper);
        }
        else
        {
            DrawPasses(drawingContext, mapper);
        }

        if (IsKeyboardFocused)
        {
            drawingContext.DrawRectangle(null, new Pen(Res("Focus.Ring"), 2), new Rect(1, 1, Math.Max(0, ActualWidth - 2), Math.Max(0, ActualHeight - 2)));
        }
    }

    private void DrawPitch(DrawingContext dc, PitchCoordinateMapper mapper)
    {
        var (rx, ry, rw, rh) = mapper.PitchRect;
        dc.DrawRectangle(Res("Surface.Panel"), new Pen(Res("Border.Strong"), 1), new Rect(rx + Pad, ry + Pad, rw, rh));
        var linePen = new Pen(Res("Border.Control"), 1);
        if (PitchModel.Create(PitchLength, PitchWidth) is { } model)
        {
            foreach (var polyline in model.Lines)
            {
                if (polyline.Count < 2)
                {
                    continue;
                }

                var figure = new StreamGeometry();
                using (var ctx = figure.Open())
                {
                    ctx.BeginFigure(ToControl(mapper, polyline[0].X, polyline[0].Y), false, false);
                    for (var i = 1; i < polyline.Count; i++)
                    {
                        ctx.LineTo(ToControl(mapper, polyline[i].X, polyline[i].Y), true, false);
                    }
                }

                figure.Freeze();
                dc.DrawGeometry(null, linePen, figure);
            }
        }

        // The direction of play: an arrow under the pitch, pointing right (every team is turned to attack left to right).
        var y = ry + rh + Pad + (Pad / 2);
        var from = new Point(rx + Pad + (rw * 0.35), y);
        var to = new Point(rx + Pad + (rw * 0.65), y);
        var arrowPen = new Pen(Res("Text.Secondary"), 1.5);
        dc.DrawLine(arrowPen, from, to);
        dc.DrawLine(arrowPen, to, new Point(to.X - 6, to.Y - 4));
        dc.DrawLine(arrowPen, to, new Point(to.X - 6, to.Y + 4));
    }

    private static Pen MakePen(Brush brush, double thickness, DashStyle? dash = null)
    {
        var pen = new Pen(brush, thickness);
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

    private void DrawShots(DrawingContext dc, PitchCoordinateMapper mapper)
    {
        if (Shots is not { } shots)
        {
            return;
        }

        // Brushes, pens and shapes are made once per render (not once per point): a match can have hundreds of shots.
        var outline = MakePen(Res("Text.Primary"), 1.2);
        var hollow = MakePen(Res("Text.Secondary"), 1.6);
        var success = Res("Status.Success");
        var info = Res("Status.Info");
        var warning = Res("Status.Warning");
        var error = Res("Status.Error");
        var secondary = Res("Text.Secondary");
        const double r = 6;
        var star = Star(new Point(0, 0), r + 3, (r + 3) * 0.45);
        var triangle = Polygon(new Point(0, -r - 1), new Point(r + 1, r), new Point(-r - 1, r));
        var diamond = Diamond(new Point(0, 0), r + 1);
        for (var i = 0; i < shots.Count; i++)
        {
            var s = shots[i];
            var c = ToControl(mapper, s.X, s.Y);
            switch (s.Class)
            {
                case ShotOutcomeClass.Goal:
                    DrawAt(dc, c, star, success, outline);
                    break;
                case ShotOutcomeClass.OnTarget:
                case ShotOutcomeClass.Saved:
                    DrawAt(dc, c, triangle, info, outline);
                    break;
                case ShotOutcomeClass.Blocked:
                    dc.DrawRectangle(warning, outline, new Rect(c.X - r + 1, c.Y - r + 1, (2 * r) - 2, (2 * r) - 2));
                    break;
                case ShotOutcomeClass.OffTarget:
                    dc.DrawEllipse(error, outline, c, r, r);
                    break;
                case ShotOutcomeClass.OutcomeUnknown:
                    // UNKNOWN is hollow: nothing is claimed about the result.
                    DrawAt(dc, c, diamond, Brushes.Transparent, hollow);
                    break;
                default:
                    DrawAt(dc, c, diamond, secondary, outline);
                    break;
            }

            if (i == _selected)
            {
                dc.DrawEllipse(null, MakePen(Res("Focus.Ring"), 2), c, 11, 11);
            }
        }
    }

    private static void DrawAt(DrawingContext dc, Point at, Geometry shape, Brush fill, Pen pen)
    {
        dc.PushTransform(new TranslateTransform(at.X, at.Y));
        dc.DrawGeometry(fill, pen, shape);
        dc.Pop();
    }

    private void DrawPasses(DrawingContext dc, PitchCoordinateMapper mapper)
    {
        if (Passes is not { } passes)
        {
            return;
        }

        var brushes = new Dictionary<PassDrawClass, (Brush Brush, Pen Pen, Pen Head)>
        {
            [PassDrawClass.Success] = StyleOf(Res("Status.Success"), 1.8, DashStyles.Solid),
            [PassDrawClass.Failed] = StyleOf(Res("Status.Error"), 1.8, DashStyles.Dash),
            [PassDrawClass.Other] = StyleOf(Res("Status.Warning"), 1.8, DashStyles.Dot),
            [PassDrawClass.Unknown] = StyleOf(Res("Text.Secondary"), 1, DashStyles.Solid),
        };
        var dotOutline = MakePen(Res("Text.Primary"), 1);
        for (var i = 0; i < passes.Count; i++)
        {
            var p = passes[i];
            var start = ToControl(mapper, p.StartX, p.StartY);
            var (brush, pen, head) = brushes[p.Class];
            if (p.EndX is { } ex && p.EndY is { } ey)
            {
                var end = ToControl(mapper, ex, ey);
                dc.DrawLine(pen, start, end);
                DrawArrowHead(dc, head, start, end);
                dc.DrawEllipse(brush, null, start, 2, 2);
            }
            else
            {
                // End UNKNOWN: only the start is known, so only a dot is drawn (no made-up arrow).
                dc.DrawEllipse(brush, dotOutline, start, 4, 4);
            }

            if (i == _selected)
            {
                dc.DrawEllipse(null, MakePen(Res("Focus.Ring"), 2), start, 9, 9);
            }
        }
    }

    private static (Brush Brush, Pen Pen, Pen Head) StyleOf(Brush brush, double thickness, DashStyle dash) => (brush, MakePen(brush, thickness, dash), MakePen(brush, thickness));

    private static void DrawArrowHead(DrawingContext dc, Pen pen, Point from, Point to)
    {
        var d = to - from;
        var length = d.Length;
        if (length < 1)
        {
            return;
        }

        d /= length;
        var normal = new Vector(-d.Y, d.X);
        var size = Math.Min(8, length);
        dc.DrawLine(pen, to, to - (d * size) + (normal * (size * 0.45)));
        dc.DrawLine(pen, to, to - (d * size) - (normal * (size * 0.45)));
    }

    private static StreamGeometry Polygon(params Point[] points)
    {
        var g = new StreamGeometry();
        using (var ctx = g.Open())
        {
            ctx.BeginFigure(points[0], true, true);
            ctx.PolyLineTo(points.AsSpan(1).ToArray(), true, false);
        }

        g.Freeze();
        return g;
    }

    private static StreamGeometry Diamond(Point c, double r) => Polygon(new Point(c.X, c.Y - r), new Point(c.X + r, c.Y), new Point(c.X, c.Y + r), new Point(c.X - r, c.Y));

    private static StreamGeometry Star(Point c, double outer, double inner)
    {
        var points = new Point[10];
        for (var i = 0; i < 10; i++)
        {
            var radius = i % 2 == 0 ? outer : inner;
            var angle = (-Math.PI / 2) + (i * Math.PI / 5);
            points[i] = new Point(c.X + (radius * Math.Cos(angle)), c.Y + (radius * Math.Sin(angle)));
        }

        return Polygon(points);
    }

    // ------------------------------------------------------------------ hit testing

    private object? ItemAt(Point at, out int index)
    {
        index = -1;
        var mapper = Mapper;
        if (!mapper.IsValid)
        {
            return null;
        }

        var best = HitRadius;
        object? found = null;
        if (Mode == AnalyzePitchMode.Shots && Shots is { } shots)
        {
            for (var i = 0; i < shots.Count; i++)
            {
                var d = (ToControl(mapper, shots[i].X, shots[i].Y) - at).Length;
                if (d <= best)
                {
                    best = d;
                    found = shots[i];
                    index = i;
                }
            }
        }
        else if (Mode == AnalyzePitchMode.Passes && Passes is { } passes)
        {
            for (var i = 0; i < passes.Count; i++)
            {
                var p = passes[i];
                var start = ToControl(mapper, p.StartX, p.StartY);
                var d = p.EndX is { } ex && p.EndY is { } ey ? DistanceToSegment(at, start, ToControl(mapper, ex, ey)) : (start - at).Length;
                if (d <= best)
                {
                    best = d;
                    found = p;
                    index = i;
                }
            }
        }

        return found;
    }

    private static double DistanceToSegment(Point p, Point a, Point b)
    {
        var ab = b - a;
        var lengthSquared = ab.LengthSquared;
        if (lengthSquared < 1e-9)
        {
            return (p - a).Length;
        }

        var t = Math.Clamp(Vector.Multiply(p - a, ab) / lengthSquared, 0, 1);
        return (p - (a + (ab * t))).Length;
    }

    private static string TipOf(object? item) => item switch
    {
        ShotDot s => s.Tooltip,
        PassArrow p => p.Tooltip,
        _ => string.Empty,
    };

    /// <inheritdoc/>
    protected override void OnMouseMove(MouseEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        base.OnMouseMove(e);
        var item = ItemAt(e.GetPosition(this), out _);
        ToolTip = item is null ? null : TipOf(item);
        Cursor = item is null ? Cursors.Arrow : Cursors.Hand;
    }

    /// <inheritdoc/>
    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        base.OnMouseLeftButtonDown(e);
        Focus();
        if (ItemAt(e.GetPosition(this), out var index) is { } item)
        {
            _selected = index;
            InvalidateVisual();
            Open(item);
            e.Handled = true;
        }
    }

    /// <inheritdoc/>
    protected override void OnKeyDown(KeyEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        base.OnKeyDown(e);
        var count = Count;
        switch (e.Key)
        {
            case Key.Right or Key.Down when count > 0:
                _selected = Math.Min(count - 1, _selected + 1);
                break;
            case Key.Left or Key.Up when count > 0:
                _selected = Math.Max(0, _selected - 1);
                break;
            case Key.Enter or Key.Space when _selected >= 0 && _selected < count:
                Open(Mode == AnalyzePitchMode.Shots ? Shots![_selected] : Passes![_selected]);
                e.Handled = true;
                return;
            default:
                return;
        }

        ToolTip = _selected >= 0 ? TipOf(Mode == AnalyzePitchMode.Shots ? Shots![_selected] : Passes![_selected]) : null;
        InvalidateVisual();
        e.Handled = true;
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

    private void Open(object item)
    {
        if (JumpCommand is { } command && command.CanExecute(item))
        {
            command.Execute(item);
        }
    }

    /// <summary>Gets how many times the map has been drawn (for tests: a theme change must draw it again).</summary>
    internal int RenderCount => _renderCount;

    /// <summary>Gets the brush the map uses now for a theme key (for tests).</summary>
    /// <param name="key">The theme key, for example <c>Surface.Raised</c>.</param>
    /// <returns>The brush.</returns>
    internal Brush ThemeBrush(string key) => Res(key);

    /// <summary>Gets the text of the point the keyboard selected (for tests and screen readers), or an empty string.</summary>
    internal string SelectedTip => _selected >= 0 && _selected < Count ? TipOf(Mode == AnalyzePitchMode.Shots ? Shots![_selected] : Passes![_selected]) : string.Empty;
}
