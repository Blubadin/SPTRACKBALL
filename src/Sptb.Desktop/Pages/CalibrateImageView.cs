using System.ComponentModel;
using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using Sptb.Domain;

namespace Sptb.Desktop.Pages;

/// <summary>
/// The picture area of the Calibrate page (DataContext: <see cref="CalibratePageViewModel"/>): the presented frame at the zoom and pan of the page, the pitch lines reprojected over it, and a numbered marker for every pair.
/// Left click = take a picture point (or grab a marker and drag it); wheel = zoom about the pointer; right or middle button drag = pan; Escape = forget the waiting point.
/// Picture pixels and control units are converted only by <see cref="CalibrateViewMapper"/>.
/// </summary>
public sealed class CalibrateImageView : FrameworkElement
{
    private const double HitRadius = 11;
    private const double MarkerRadius = 7;
    private CalibratePageViewModel? _vm;
    private int _dragPair = -1;
    private int _dragMaskVertex = -1;
    private int _selectedMaskVertex = -1;
    private bool _panning;
    private Point _panFrom;

    /// <summary>Creates the view.</summary>
    public CalibrateImageView()
    {
        Focusable = true;
        ClipToBounds = true;
        DataContextChanged += (_, e) => Attach(e.NewValue as CalibratePageViewModel);
        Unloaded += (_, _) => Attach(null);
        Loaded += (_, _) => Attach(DataContext as CalibratePageViewModel);
        SizeChanged += (_, _) => InvalidateVisual();
    }

    /// <summary>Gets the mapper for the current size of the control.</summary>
    public CalibrateViewMapper Mapper => _vm?.MapperFor(ActualWidth, ActualHeight) ?? new CalibrateViewMapper(0, 0, ActualWidth, ActualHeight);

    private void Attach(CalibratePageViewModel? vm)
    {
        if (ReferenceEquals(vm, _vm))
        {
            return;
        }

        if (_vm is not null)
        {
            _vm.PropertyChanged -= OnChanged;
            _vm.Video.PropertyChanged -= OnChanged;
            _vm.ZoomRequested -= OnZoomRequested;
        }

        _vm = vm;
        if (_vm is not null)
        {
            _vm.PropertyChanged += OnChanged;
            _vm.Video.PropertyChanged += OnChanged;
            _vm.ZoomRequested += OnZoomRequested;
        }

        InvalidateVisual();
    }

    private void OnChanged(object? sender, PropertyChangedEventArgs e) => InvalidateVisual();

    private void OnZoomRequested(object? sender, double factor)
    {
        if (_vm is null)
        {
            return;
        }

        _vm.SetView(Mapper.ZoomedAt(ActualWidth / 2, ActualHeight / 2, factor));
        InvalidateVisual();
    }

    private Brush Res(string key, Brush fallback) => TryFindResource(key) as Brush ?? fallback;

    /// <inheritdoc/>
    protected override void OnRender(DrawingContext drawingContext)
    {
        ArgumentNullException.ThrowIfNull(drawingContext);
        var bounds = new Rect(0, 0, ActualWidth, ActualHeight);
        drawingContext.DrawRectangle(Res("Surface.Video", Brushes.Black), null, bounds);
        if (_vm is null || _vm.SourceSize.Width <= 0)
        {
            return;
        }

        var mapper = Mapper;
        if (mapper.Scale <= 0)
        {
            return;
        }

        var (w, h) = _vm.SourceSize;
        var (x0, y0) = mapper.SourceToControl(0, 0);
        if (_vm.Video.Frame is { } frame)
        {
            drawingContext.DrawImage(frame, new Rect(x0, y0, w * mapper.Scale, h * mapper.Scale));
        }

        var lineBrush = Res("Overlay.TeamA", Brushes.Orange);
        var linePen = new Pen(lineBrush, 2);
        linePen.Freeze();

        var maskVertices = _vm.PitchMaskVertices;
        if (maskVertices.Count >= 3)
        {
            var maskBrush = Res("Overlay.TeamB", Brushes.DeepSkyBlue);
            var maskFill = maskBrush.Clone();
            maskFill.Opacity = 0.18;
            maskFill.Freeze();
            var maskPen = new Pen(maskBrush, 2);
            maskPen.Freeze();

            var polyGeom = new StreamGeometry();
            using (var ctx = polyGeom.Open())
            {
                var p0 = mapper.SourceToControl(maskVertices[0].X, maskVertices[0].Y);
                ctx.BeginFigure(new Point(p0.X, p0.Y), true, true);
                for (var i = 1; i < maskVertices.Count; i++)
                {
                    var pi = mapper.SourceToControl(maskVertices[i].X, maskVertices[i].Y);
                    ctx.LineTo(new Point(pi.X, pi.Y), true, false);
                }
            }

            polyGeom.Freeze();
            drawingContext.DrawGeometry(maskFill, maskPen, polyGeom);

            if (_vm.IsEditingPitchMask)
            {
                var focusBrush = Res("Focus.Ring", Brushes.Cyan);
                var outlinePen = new Pen(Res("Surface.Video", Brushes.Black), 2.5);
                outlinePen.Freeze();
                var handlePen = new Pen(maskBrush, 2);
                handlePen.Freeze();
                var selectedPen = new Pen(focusBrush, 2.5);
                selectedPen.Freeze();
                for (var i = 0; i < maskVertices.Count; i++)
                {
                    var c = mapper.SourceToControl(maskVertices[i].X, maskVertices[i].Y);
                    var centre = new Point(c.X, c.Y);
                    drawingContext.DrawEllipse(null, outlinePen, centre, 6, 6);
                    drawingContext.DrawEllipse(maskBrush, i == _selectedMaskVertex ? selectedPen : handlePen, centre, 5, 5);
                }
            }
        }
        foreach (var polyline in _vm.OverlayPolylines)
        {
            if (polyline.Count < 2)
            {
                continue;
            }

            var figure = new StreamGeometry();
            using (var ctx = figure.Open())
            {
                var first = mapper.SourceToControl(polyline[0].X, polyline[0].Y);
                ctx.BeginFigure(new Point(first.X, first.Y), false, false);
                for (var i = 1; i < polyline.Count; i++)
                {
                    var p = mapper.SourceToControl(polyline[i].X, polyline[i].Y);
                    ctx.LineTo(new Point(p.X, p.Y), true, false);
                }
            }

            figure.Freeze();
            drawingContext.DrawGeometry(null, linePen, figure);
        }

        var usedBrush = Res("Overlay.TeamB", Brushes.DeepSkyBlue);
        var checkBrush = Res("Overlay.Unknown", Brushes.LightGray);
        var textBrush = Res("Text.OnVideo", Brushes.White);
        var typeface = new Typeface("Segoe UI");
        var dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        var states = _vm.PairStates;
        for (var i = 0; i < states.Count; i++)
        {
            var c = mapper.SourceToControl(states[i].Image.X, states[i].Image.Y);
            var centre = new Point(c.X, c.Y);
            var fill = states[i].IsCheck ? checkBrush : usedBrush;
            drawingContext.DrawEllipse(null, new Pen(Brushes.Black, 3), centre, MarkerRadius, MarkerRadius);
            drawingContext.DrawEllipse(null, new Pen(fill, 1.8), centre, MarkerRadius, MarkerRadius);
            var label = new FormattedText((i + 1).ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture, FlowDirection.LeftToRight, typeface, 13, textBrush, dpi);
            drawingContext.DrawText(label, new Point(centre.X + MarkerRadius + 2, centre.Y - (label.Height / 2)));
        }

        if (_vm.PendingPoint is { } pending)
        {
            var c = mapper.SourceToControl(pending.X, pending.Y);
            var pen = new Pen(textBrush, 2);
            drawingContext.DrawLine(pen, new Point(c.X - 10, c.Y), new Point(c.X + 10, c.Y));
            drawingContext.DrawLine(pen, new Point(c.X, c.Y - 10), new Point(c.X, c.Y + 10));
        }
    }

    private int HitPair(Point at)
    {
        if (_vm is null)
        {
            return -1;
        }

        var mapper = Mapper;
        var best = -1;
        var bestDistance = HitRadius;
        for (var i = 0; i < _vm.PairStates.Count; i++)
        {
            var c = mapper.SourceToControl(_vm.PairStates[i].Image.X, _vm.PairStates[i].Image.Y);
            var d = double.Hypot(c.X - at.X, c.Y - at.Y);
            if (d <= bestDistance)
            {
                best = i;
                bestDistance = d;
            }
        }

        return best;
    }

    private int HitMaskVertex(Point at)
    {
        if (_vm is null || !_vm.IsEditingPitchMask)
        {
            return -1;
        }

        var mapper = Mapper;
        var best = -1;
        var bestDistance = HitRadius;
        var verts = _vm.PitchMaskVertices;
        for (var i = 0; i < verts.Count; i++)
        {
            var c = mapper.SourceToControl(verts[i].X, verts[i].Y);
            var d = double.Hypot(c.X - at.X, c.Y - at.Y);
            if (d <= bestDistance)
            {
                best = i;
                bestDistance = d;
            }
        }

        return best;
    }

    private bool HitMaskEdge(Point at, out int edgeIndex, out ImagePoint projectedSource)
    {
        edgeIndex = -1;
        projectedSource = default;
        if (_vm is null || !_vm.IsEditingPitchMask || _vm.PitchMaskVertices.Count < 3)
        {
            return false;
        }

        var mapper = Mapper;
        var verts = _vm.PitchMaskVertices;
        var bestDist = 8.0;
        var found = false;

        for (var i = 0; i < verts.Count; i++)
        {
            var a = mapper.SourceToControl(verts[i].X, verts[i].Y);
            var b = mapper.SourceToControl(verts[(i + 1) % verts.Count].X, verts[(i + 1) % verts.Count].Y);
            var dx = b.X - a.X;
            var dy = b.Y - a.Y;
            var lenSq = (dx * dx) + (dy * dy);
            if (lenSq <= 1e-6)
            {
                continue;
            }

            var t = Math.Clamp((((at.X - a.X) * dx) + ((at.Y - a.Y) * dy)) / lenSq, 0.05, 0.95);
            var px = a.X + (t * dx);
            var py = a.Y + (t * dy);
            var d = double.Hypot(at.X - px, at.Y - py);
            if (d <= bestDist && Mapper.ControlToSource(px, py) is { } src)
            {
                bestDist = d;
                edgeIndex = i;
                projectedSource = new ImagePoint(src.X, src.Y);
                found = true;
            }
        }

        return found;
    }

    private ImagePoint? ToSource(Point at) => Mapper.ControlToSource(at.X, at.Y) is { } s ? new ImagePoint(s.X, s.Y) : null;

    /// <inheritdoc/>
    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        base.OnMouseLeftButtonDown(e);
        Focus();
        var at = e.GetPosition(this);
        var maskHit = HitMaskVertex(at);
        if (maskHit >= 0 && _vm is not null)
        {
            _dragMaskVertex = maskHit;
            _selectedMaskVertex = maskHit;
            CaptureMouse();
            InvalidateVisual();
        }
        else if (HitMaskEdge(at, out var edgeIdx, out var proj) && _vm is not null && _vm.InsertPitchMaskVertex(edgeIdx, proj))
        {
            _dragMaskVertex = edgeIdx + 1;
            _selectedMaskVertex = edgeIdx + 1;
            CaptureMouse();
            InvalidateVisual();
        }
        else
        {
            var hit = HitPair(at);
            if (hit >= 0 && _vm is not null)
            {
                _dragPair = hit;
                _vm.BeginDrag(hit);
                CaptureMouse();
            }
            else if (_vm is { IsEditingPitchMask: false } && ToSource(at) is { } point)
            {
                // While editing the pitch mask an empty click must not start a calibration pair by accident.
                _vm.BeginPoint(point);
            }
        }

        e.Handled = true;
    }

    /// <inheritdoc/>
    protected override void OnMouseMove(MouseEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        base.OnMouseMove(e);
        var at = e.GetPosition(this);
        if (_dragMaskVertex >= 0 && _vm is not null && ToSource(at) is { } maskPoint)
        {
            _vm.MovePitchMaskVertex(_dragMaskVertex, maskPoint);
        }
        else if (_dragPair >= 0 && _vm is not null && ToSource(at) is { } point)
        {
            var (w, h) = _vm.SourceSize;
            _vm.MovePair(_dragPair, new ImagePoint(Math.Clamp(point.X, 0, w), Math.Clamp(point.Y, 0, h)), remember: false);
        }
        else if (_panning && _vm is not null)
        {
            _vm.SetView(Mapper.PannedBy(at.X - _panFrom.X, at.Y - _panFrom.Y));
            _panFrom = at;
            InvalidateVisual();
        }
    }

    /// <inheritdoc/>
    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        _dragPair = -1;
        _dragMaskVertex = -1;
        ReleaseMouseCapture();
    }

    /// <inheritdoc/>
    protected override void OnMouseDown(MouseButtonEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        base.OnMouseDown(e);
        if (e.ChangedButton == MouseButton.Right && _vm is not null && _vm.IsEditingPitchMask)
        {
            var hit = HitMaskVertex(e.GetPosition(this));
            if (hit >= 0)
            {
                _vm.RemovePitchMaskVertex(hit);
                _selectedMaskVertex = Math.Min(_selectedMaskVertex, _vm.PitchMaskVertices.Count - 1);
                e.Handled = true;
                return;
            }
        }

        if (e.ChangedButton is MouseButton.Right or MouseButton.Middle)
        {
            _panning = true;
            _panFrom = e.GetPosition(this);
            CaptureMouse();
            e.Handled = true;
        }
    }

    /// <inheritdoc/>
    protected override void OnMouseUp(MouseButtonEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        base.OnMouseUp(e);
        if (e.ChangedButton is MouseButton.Right or MouseButton.Middle)
        {
            _panning = false;
            ReleaseMouseCapture();
        }
    }

    /// <inheritdoc/>
    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        base.OnMouseWheel(e);
        if (_vm is null)
        {
            return;
        }

        var at = e.GetPosition(this);
        _vm.SetView(Mapper.ZoomedAt(at.X, at.Y, e.Delta > 0 ? 1.25 : 0.8));
        InvalidateVisual();
        e.Handled = true;
    }

    /// <inheritdoc/>
    protected override void OnKeyDown(KeyEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        base.OnKeyDown(e);
        if (e.Key == Key.Escape && _vm is not null)
        {
            _vm.CancelPending();
            e.Handled = true;
        }
        else if (_vm is not null && _vm.IsEditingPitchMask && _selectedMaskVertex >= 0 && _selectedMaskVertex < _vm.PitchMaskVertices.Count)
        {
            var step = (Keyboard.Modifiers & ModifierKeys.Shift) != 0 ? 10.0 : 1.0;
            var cur = _vm.PitchMaskVertices[_selectedMaskVertex];
            switch (e.Key)
            {
                case Key.Left:
                    _vm.MovePitchMaskVertex(_selectedMaskVertex, cur with { X = cur.X - step });
                    e.Handled = true;
                    break;
                case Key.Right:
                    _vm.MovePitchMaskVertex(_selectedMaskVertex, cur with { X = cur.X + step });
                    e.Handled = true;
                    break;
                case Key.Up:
                    _vm.MovePitchMaskVertex(_selectedMaskVertex, cur with { Y = cur.Y - step });
                    e.Handled = true;
                    break;
                case Key.Down:
                    _vm.MovePitchMaskVertex(_selectedMaskVertex, cur with { Y = cur.Y + step });
                    e.Handled = true;
                    break;
                case Key.Delete when _vm.RemovePitchMaskVertex(_selectedMaskVertex):
                    _selectedMaskVertex = Math.Min(_selectedMaskVertex, _vm.PitchMaskVertices.Count - 1);
                    e.Handled = true;
                    break;
            }
        }
    }
}
