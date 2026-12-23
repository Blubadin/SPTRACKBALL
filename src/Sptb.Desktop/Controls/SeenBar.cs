using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Input;
using System.Windows.Media;
using Sptb.Analytics.Tracking;

namespace Sptb.Desktop.Controls;

/// <summary>
/// The "seen" bar of one track (T39): where it was seen (solid, full height), filled in (lower part, slanted lines), missing or unknown (full height, crossed lines), edited by a person (full height, light band on
/// top) or outside its life (thin base line), with the playhead as a marker in a strip above the segments, so it never covers one (not even a gap of one frame). The shape tells the states apart as well as the colour. A click asks <see cref="SeekCommand"/> for the frame under the pointer.
/// The segments and the playhead are separate visuals, so playing moves the playhead without drawing the segments again.
/// </summary>
public sealed class SeenBar : FrameworkElement
{
    /// <summary>The coverage drawn.</summary>
    public static readonly DependencyProperty CoverageProperty = DependencyProperty.Register(nameof(Coverage), typeof(TrackCoverage), typeof(SeenBar), new PropertyMetadata(null, OnSegmentsChanged));

    /// <summary>The frame on screen (-1 when none).</summary>
    public static readonly DependencyProperty PlayheadFrameProperty = DependencyProperty.Register(nameof(PlayheadFrame), typeof(long), typeof(SeenBar), new PropertyMetadata(-1L, static (d, _) => ((SeenBar)d).DrawPlayhead()));

    /// <summary>The command of a click; its parameter is the frame (a <see cref="long"/>).</summary>
    public static readonly DependencyProperty SeekCommandProperty = DependencyProperty.Register(nameof(SeekCommand), typeof(ICommand), typeof(SeenBar), new PropertyMetadata(null));

    /// <summary>Set on the swatches of the legend: the whole bar shows this one state.</summary>
    public static readonly DependencyProperty SampleStateProperty = DependencyProperty.Register(nameof(SampleState), typeof(TrackCoverageState?), typeof(SeenBar), new PropertyMetadata(null, OnSegmentsChanged));

    private static readonly DependencyProperty SeenBrushProperty = BrushProperty("SeenBrush");
    private static readonly DependencyProperty FilledBrushProperty = BrushProperty("FilledBrush");
    private static readonly DependencyProperty MissingBrushProperty = BrushProperty("MissingBrush");
    private static readonly DependencyProperty EditedBrushProperty = BrushProperty("EditedBrush");
    private static readonly DependencyProperty PatternBrushProperty = BrushProperty("PatternBrush");
    private static readonly DependencyProperty OutsideBrushProperty = BrushProperty("OutsideBrush");
    private static readonly DependencyProperty PlayheadBrushProperty = BrushProperty("PlayheadBrush");

    private const double PatternTile = 6;
    private const double MarkerStrip = 5;
    private const double MarkerHalfWidth = 3.5;

    private readonly DrawingVisual _segments = new();
    private readonly DrawingVisual _playhead = new();
    private readonly VisualCollection _visuals;

    /// <summary>Creates the bar.</summary>
    public SeenBar()
    {
        _visuals = new VisualCollection(this) { _segments, _playhead };
        UseLayoutRounding = true;
        SnapsToDevicePixels = true;
        SetResourceReference(SeenBrushProperty, "SeenBar.Seen");
        SetResourceReference(FilledBrushProperty, "SeenBar.Filled");
        SetResourceReference(MissingBrushProperty, "SeenBar.Missing");
        SetResourceReference(EditedBrushProperty, "SeenBar.Edited");
        SetResourceReference(PatternBrushProperty, "SeenBar.Pattern");
        SetResourceReference(OutsideBrushProperty, "SeenBar.Outside");
        SetResourceReference(PlayheadBrushProperty, "SeenBar.Playhead");
    }

    /// <summary>Gets or sets the coverage drawn.</summary>
    public TrackCoverage? Coverage
    {
        get => (TrackCoverage?)GetValue(CoverageProperty);
        set => SetValue(CoverageProperty, value);
    }

    /// <summary>Gets or sets the frame on screen.</summary>
    public long PlayheadFrame
    {
        get => (long)GetValue(PlayheadFrameProperty);
        set => SetValue(PlayheadFrameProperty, value);
    }

    /// <summary>Gets or sets the command of a click.</summary>
    public ICommand? SeekCommand
    {
        get => (ICommand?)GetValue(SeekCommandProperty);
        set => SetValue(SeekCommandProperty, value);
    }

    /// <summary>Gets or sets the one state a legend swatch shows.</summary>
    public TrackCoverageState? SampleState
    {
        get => (TrackCoverageState?)GetValue(SampleStateProperty);
        set => SetValue(SampleStateProperty, value);
    }

    /// <summary>How many times the segments were drawn (tests: moving the playhead must not draw them).</summary>
    internal int SegmentDrawCount { get; private set; }

    /// <summary>The runs of pixel columns drawn last (tests).</summary>
    internal IReadOnlyList<TrackCoverageColumnRun> DrawnRuns { get; private set; } = [];

    /// <summary>Where the segments begin, below the strip of the playhead marker (a legend swatch has no strip).</summary>
    internal double SegmentTop => SampleState is null ? MarkerStrip : 0;

    /// <summary>What the playhead marker covers; empty when none is drawn (tests).</summary>
    internal Rect PlayheadBounds => _playhead.ContentBounds;

    /// <inheritdoc/>
    protected override int VisualChildrenCount => _visuals.Count;

    /// <summary>Asks for the frame under <paramref name="x"/> (what a click does).</summary>
    internal void SeekAt(double x)
    {
        if (Coverage is not { } coverage || SeekCommand is not { } command || ActualWidth <= 0)
        {
            return;
        }

        object frame = TrackCoverageMap.FrameAt(coverage.RangeStart, coverage.RangeEnd, x, ActualWidth);
        if (command.CanExecute(frame))
        {
            command.Execute(frame);
        }
    }

    /// <inheritdoc/>
    protected override Visual GetVisualChild(int index) => _visuals[index];

    /// <inheritdoc/>
    protected override AutomationPeer OnCreateAutomationPeer() => new SeenBarAutomationPeer(this);

    /// <inheritdoc/>
    protected override void OnRender(DrawingContext drawingContext)
    {
        ArgumentNullException.ThrowIfNull(drawingContext);
        drawingContext.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize)); // the whole height takes the click
    }

    /// <inheritdoc/>
    protected override void OnRenderSizeChanged(SizeChangedInfo sizeInfo)
    {
        base.OnRenderSizeChanged(sizeInfo);
        DrawSegments();
        DrawPlayhead();
    }

    /// <inheritdoc/>
    protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
    {
        base.OnDpiChanged(oldDpi, newDpi);
        DrawSegments();
        DrawPlayhead();
    }

    /// <inheritdoc/>
    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        base.OnMouseLeftButtonDown(e);
        if (Coverage is not null && SeekCommand is not null)
        {
            SeekAt(e.GetPosition(this).X);
            e.Handled = true;
        }
    }

    private static DependencyProperty BrushProperty(string name) =>
        DependencyProperty.Register(name, typeof(Brush), typeof(SeenBar), new PropertyMetadata(null, OnSegmentsChanged));

    private static void OnSegmentsChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var bar = (SeenBar)d;
        bar.DrawSegments();
        bar.DrawPlayhead();
    }

    private void DrawSegments()
    {
        using var dc = _segments.RenderOpen();
        DrawnRuns = [];
        var width = ActualWidth;
        var height = ActualHeight;
        if (width <= 0 || height <= 0)
        {
            return;
        }

        var top = Math.Min(SegmentTop, height);
        var body = height - top;
        var scale = VisualTreeHelper.GetDpi(this).DpiScaleX;
        var columns = Math.Max(1, (int)Math.Round(width * scale));
        if (SampleState is { } sample)
        {
            SegmentDrawCount++;
            DrawnRuns = [new TrackCoverageColumnRun(0, columns - 1, sample)];
        }
        else if (Coverage is { } coverage)
        {
            SegmentDrawCount++;
            DrawnRuns = TrackCoverageColumns.Build(coverage, columns);
        }
        else
        {
            return;
        }

        var slanted = Lines(crossed: false);
        var crossedLines = Lines(crossed: true);
        foreach (var run in DrawnRuns)
        {
            var rect = new Rect(run.Start / scale, top, (run.End - run.Start + 1) / scale, body);
            switch (run.State)
            {
                case TrackCoverageState.Seen:
                    dc.DrawRectangle((Brush?)GetValue(SeenBrushProperty), null, rect);
                    break;
                case TrackCoverageState.Filled:
                    var cut = Math.Floor(body * 0.45);
                    var low = new Rect(rect.X, top + cut, rect.Width, body - cut);
                    dc.DrawRectangle((Brush?)GetValue(FilledBrushProperty), null, low);
                    dc.DrawRectangle(slanted, null, low);
                    break;
                case TrackCoverageState.Missing:
                    dc.DrawRectangle((Brush?)GetValue(MissingBrushProperty), null, rect);
                    dc.DrawRectangle(crossedLines, null, rect);
                    break;
                case TrackCoverageState.Edited:
                    dc.DrawRectangle((Brush?)GetValue(EditedBrushProperty), null, rect);
                    dc.DrawRectangle((Brush?)GetValue(PatternBrushProperty), null, new Rect(rect.X, top + Math.Floor(body * 0.15), rect.Width, Math.Max(2, Math.Floor(body * 0.25))));
                    break;
                default:
                    dc.DrawRectangle((Brush?)GetValue(OutsideBrushProperty), null, new Rect(rect.X, height - 2, rect.Width, 2));
                    break;
            }
        }
    }

    private DrawingBrush Lines(bool crossed)
    {
        var geometry = new GeometryGroup();
        geometry.Children.Add(new LineGeometry(new Point(0, PatternTile), new Point(PatternTile, 0)));
        if (crossed)
        {
            geometry.Children.Add(new LineGeometry(new Point(0, 0), new Point(PatternTile, PatternTile)));
        }

        var tile = new Rect(0, 0, PatternTile, PatternTile);
        var brush = new DrawingBrush(new GeometryDrawing(null, new Pen((Brush?)GetValue(PatternBrushProperty), 1.2), geometry))
        {
            TileMode = TileMode.Tile,
            Viewport = tile,
            ViewportUnits = BrushMappingMode.Absolute,
            Viewbox = tile,
            ViewboxUnits = BrushMappingMode.Absolute,
        };
        brush.Freeze();
        return brush;
    }

    private void DrawPlayhead()
    {
        using var dc = _playhead.RenderOpen();
        if (SampleState is not null || Coverage is not { } coverage || ActualWidth <= 0 || ActualHeight <= 0
            || PlayheadFrame < coverage.RangeStart || PlayheadFrame > coverage.RangeEnd)
        {
            return;
        }

        var scale = VisualTreeHelper.GetDpi(this).DpiScaleX;
        var x = Math.Round(TrackCoverageMap.XOf(coverage.RangeStart, coverage.RangeEnd, PlayheadFrame, ActualWidth) * scale) / scale;
        var marker = new StreamGeometry();
        using (var path = marker.Open())
        {
            path.BeginFigure(new Point(x - MarkerHalfWidth, 0), isFilled: true, isClosed: true);
            path.LineTo(new Point(x + MarkerHalfWidth, 0), isStroked: false, isSmoothJoin: false);
            path.LineTo(new Point(x, MarkerStrip - 0.5), isStroked: false, isSmoothJoin: false);
        }

        marker.Freeze();
        dc.PushClip(new RectangleGeometry(new Rect(0, 0, ActualWidth, MarkerStrip)));
        dc.DrawGeometry((Brush?)GetValue(PlayheadBrushProperty), null, marker);
        dc.Pop();
    }

    private sealed class SeenBarAutomationPeer(SeenBar owner) : FrameworkElementAutomationPeer(owner)
    {
        protected override string GetClassNameCore() => nameof(SeenBar);

        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Custom;
    }
}
