using System.ComponentModel;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using Sptb.Analytics.Calibration;
using Sptb.Domain;

namespace Sptb.Desktop.Pages;

/// <summary>
/// Draws the mini map of the Review Tracks page (DataContext: <see cref="MiniMapViewModel"/>): the pitch lines with G1 on the left and a dot for each track with a known pitch position.
/// Dots take the main kit colour of the team (neutral grey when it is not known); a dot outside the lines is hollow; a referee is a diamond and anyone else a square; the selected track has a ring. A click selects the nearest dot.
/// </summary>
public sealed class MiniMapView : FrameworkElement
{
    private const double DotRadius = 4.5;
    private MiniMapViewModel? _vm;

    /// <summary>Creates the view.</summary>
    public MiniMapView()
    {
        ClipToBounds = true;
        DataContextChanged += (_, e) => Attach(e.NewValue as MiniMapViewModel);
        Unloaded += (_, _) => Attach(null);
        Loaded += (_, _) => Attach(DataContext as MiniMapViewModel);
        SizeChanged += (_, _) => InvalidateVisual();
    }

    private void Attach(MiniMapViewModel? vm)
    {
        if (ReferenceEquals(vm, _vm))
        {
            return;
        }

        if (_vm is not null)
        {
            _vm.PropertyChanged -= OnChanged;
        }

        _vm = vm;
        if (_vm is not null)
        {
            _vm.PropertyChanged += OnChanged;
        }

        InvalidateVisual();
    }

    private void OnChanged(object? sender, PropertyChangedEventArgs e) => InvalidateVisual();

    private Brush Res(string key, Brush fallback) => TryFindResource(key) as Brush ?? fallback;

    /// <inheritdoc/>
    protected override void OnRender(DrawingContext drawingContext)
    {
        ArgumentNullException.ThrowIfNull(drawingContext);
        drawingContext.DrawRectangle(Res("Surface.Raised", Brushes.Transparent), null, new Rect(0, 0, ActualWidth, ActualHeight));
        if (_vm?.Model is not { } model)
        {
            return;
        }

        var mapper = new PitchDiagramMapper(model.Length, model.Width, MiniMapViewModel.DiagramSide, ActualWidth, ActualHeight, MiniMapViewModel.DiagramMargin);
        if (!mapper.IsUsable)
        {
            return;
        }

        var linePen = new Pen(Res("Text.Secondary", Brushes.Gray), 1);
        foreach (var polyline in model.Lines)
        {
            if (polyline.Count < 2)
            {
                continue;
            }

            var figure = new StreamGeometry();
            using (var ctx = figure.Open())
            {
                var first = mapper.ToDiagram(polyline[0]);
                ctx.BeginFigure(new Point(first.X, first.Y), false, false);
                for (var i = 1; i < polyline.Count; i++)
                {
                    var p = mapper.ToDiagram(polyline[i]);
                    ctx.LineTo(new Point(p.X, p.Y), true, false);
                }
            }

            figure.Freeze();
            drawingContext.DrawGeometry(null, linePen, figure);
        }

        var outline = new Pen(Brushes.White, 1);
        var halo = new Pen(Res("Accent.Default", Brushes.DodgerBlue), 2.4);
        var secondHalo = new Pen(Res("Text.Primary", Brushes.White), 2.0) { DashStyle = DashStyles.Dash }; // the second track of a merge: a dashed ring, so it differs from the selection by its line, not by colour alone
        foreach (var mark in _vm.Marks)
        {
            var d = mapper.ToDiagram(mark.Position);
            var rgb = mark.Kit.TryGetValue(out var kit) ? kit : MiniMapViewModel.NeutralGrey;
            var color = Color.FromRgb(rgb.R, rgb.G, rgb.B);
            var fill = new SolidColorBrush(color);
            fill.Freeze();
            var centre = new Point(d.X, d.Y);
            if (_vm.SelectedTrackId == mark.TrackId)
            {
                drawingContext.DrawEllipse(null, halo, centre, DotRadius + 4, DotRadius + 4); // the selected track stands out by a ring, not by colour alone
            }

            if (_vm.SecondTrackId == mark.TrackId)
            {
                drawingContext.DrawEllipse(null, secondHalo, centre, DotRadius + 7, DotRadius + 7);
            }

            if (!mark.InPitch)
            {
                var ring = new Pen(fill, 1.6);
                ring.Freeze();
                DrawShape(drawingContext, mark.Shape, null, ring, centre);
            }
            else
            {
                DrawShape(drawingContext, mark.Shape, fill, outline, centre);
            }
        }

        DrawBall(drawingContext, mapper, _vm.Ball);
    }

    private void DrawBall(DrawingContext drawingContext, PitchDiagramMapper mapper, Video.BallOverlay ball)
    {
        if (ball.Current is not { } cur)
        {
            return;
        }

        var solidBrush = Res("Overlay.Ball", Brushes.Yellow);
        var interpBrush = Res("Overlay.BallInterpolated", Brushes.Gold);
        var solidPen = new Pen(solidBrush, 1.5);
        solidPen.Freeze();
        var dashedPen = new Pen(interpBrush, 1.5) { DashStyle = DashStyles.Dash };
        dashedPen.Freeze();

        foreach (var seg in ball.Segments)
        {
            if (seg.Points.Count < 2)
            {
                continue;
            }

            var figure = new StreamGeometry();
            using (var ctx = figure.Open())
            {
                var first = mapper.ToDiagram(new PitchPoint(seg.Points[0].X, seg.Points[0].Y));
                ctx.BeginFigure(new Point(first.X, first.Y), false, false);
                for (var i = 1; i < seg.Points.Count; i++)
                {
                    var p = mapper.ToDiagram(new PitchPoint(seg.Points[i].X, seg.Points[i].Y));
                    ctx.LineTo(new Point(p.X, p.Y), true, false);
                }
            }

            figure.Freeze();
            drawingContext.DrawGeometry(null, seg.IsInterpolated ? dashedPen : solidPen, figure);
        }

        var d = mapper.ToDiagram(new PitchPoint(cur.X, cur.Y));
        var centre = new Point(d.X, d.Y);
        const double ballRadius = 4.0;
        if (cur.IsInterpolated)
        {
            drawingContext.DrawEllipse(null, dashedPen, centre, ballRadius, ballRadius);
        }
        else
        {
            drawingContext.DrawEllipse(solidBrush, null, centre, ballRadius, ballRadius);
        }
    }

    /// <inheritdoc/>
    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        base.OnMouseLeftButtonDown(e);
        if (_vm is null)
        {
            return;
        }

        var at = e.GetPosition(this);
        if ((Keyboard.Modifiers & ModifierKeys.Control) != 0)
        {
            _vm.SelectSecondAt(at.X, at.Y, ActualWidth, ActualHeight);
        }
        else
        {
            _vm.SelectAt(at.X, at.Y, ActualWidth, ActualHeight);
        }

        e.Handled = true;
    }

    private static void DrawShape(DrawingContext drawingContext, MiniMapShape shape, Brush? fill, Pen pen, Point centre)
    {
        if (shape == MiniMapShape.Circle)
        {
            drawingContext.DrawEllipse(fill, pen, centre, DotRadius, DotRadius);
            return;
        }

        if (shape == MiniMapShape.Square)
        {
            drawingContext.DrawRectangle(fill, pen, new Rect(centre.X - DotRadius, centre.Y - DotRadius, DotRadius * 2, DotRadius * 2));
            return;
        }

        var figure = new StreamGeometry();
        using (var ctx = figure.Open())
        {
            ctx.BeginFigure(new Point(centre.X, centre.Y - DotRadius - 1), true, true);
            ctx.LineTo(new Point(centre.X + DotRadius + 1, centre.Y), true, false);
            ctx.LineTo(new Point(centre.X, centre.Y + DotRadius + 1), true, false);
            ctx.LineTo(new Point(centre.X - DotRadius - 1, centre.Y), true, false);
        }

        figure.Freeze();
        drawingContext.DrawGeometry(fill, pen, figure);
    }
}
