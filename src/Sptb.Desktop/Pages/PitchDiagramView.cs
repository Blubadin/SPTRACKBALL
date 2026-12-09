using System.ComponentModel;
using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using Sptb.Analytics.Calibration;
using Sptb.Domain;

namespace Sptb.Desktop.Pages;

/// <summary>
/// The pitch diagram of the Calibrate page (DataContext: <see cref="CalibratePageViewModel"/>): the pitch lines and a dot for every ready-made pitch point. G1 is drawn on the side of the picture where G1 is
/// (<see cref="PitchDiagramMapper"/>); a click on a dot gives the waiting picture point that pitch point. Pitch coordinates never depend on the side, only the drawing does.
/// </summary>
public sealed class PitchDiagramView : FrameworkElement
{
    private const double DiagramMargin = 14;
    private const double HitRadius = 11;
    private CalibratePageViewModel? _vm;

    /// <summary>Creates the view.</summary>
    public PitchDiagramView()
    {
        ClipToBounds = true;
        DataContextChanged += (_, e) => Attach(e.NewValue as CalibratePageViewModel);
        Unloaded += (_, _) => Attach(null);
        Loaded += (_, _) => Attach(DataContext as CalibratePageViewModel);
        SizeChanged += (_, _) => InvalidateVisual();
    }

    private PitchModel Model => _vm?.WorkingModel ?? PitchModel.Create(CalibratePageViewModel.ProposedLengthM, CalibratePageViewModel.ProposedWidthM)!;

    private PitchDiagramMapper Mapper => new(Model.Length, Model.Width, _vm?.DiagramSide ?? ImageSide.Left, ActualWidth, ActualHeight, DiagramMargin);

    private void Attach(CalibratePageViewModel? vm)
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
        var mapper = Mapper;
        if (_vm is null || !mapper.IsUsable)
        {
            return;
        }

        var model = Model;
        var linePen = new Pen(Res("Text.Secondary", Brushes.Gray), 1.2);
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

        var accent = Res("Accent.Default", Brushes.DodgerBlue);
        var text = Res("Text.Primary", Brushes.White);
        var typeface = new Typeface("Segoe UI");
        var dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        var used = _vm.PairStates.Select(s => s.LandmarkId).ToHashSet(StringComparer.Ordinal);
        foreach (var landmark in model.Landmarks)
        {
            var d = mapper.ToDiagram(landmark.Point);
            var centre = new Point(d.X, d.Y);
            if (used.Contains(landmark.Id))
            {
                drawingContext.DrawEllipse(accent, new Pen(text, 1), centre, 5, 5);
            }
            else
            {
                drawingContext.DrawEllipse(Res("Surface.Panel", Brushes.Black), new Pen(accent, 1.6), centre, 4.5, 4.5);
            }
        }

        // Goal names at the middle of each goal line (G1 is X=0, G2 is X=L; the mapper puts them on the correct side).
        foreach (var (name, x) in new[] { ("G1", 0.0), ("G2", model.Length) })
        {
            var d = mapper.ToDiagram(new PitchPoint(x, model.Width / 2));
            var label = new FormattedText(name, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, typeface, 12, text, dpi);
            var left = d.X < ActualWidth / 2;
            drawingContext.DrawText(label, new Point(left ? d.X + 4 : d.X - 4 - label.Width, d.Y - (label.Height / 2)));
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
        var mapper = Mapper;
        string? best = null;
        var bestDistance = HitRadius;
        foreach (var landmark in Model.Landmarks)
        {
            var d = mapper.ToDiagram(landmark.Point);
            var distance = double.Hypot(d.X - at.X, d.Y - at.Y);
            if (distance <= bestDistance)
            {
                best = landmark.Id;
                bestDistance = distance;
            }
        }

        if (best is not null)
        {
            _vm.AssignLandmark(best);
        }

        e.Handled = true;
    }
}
