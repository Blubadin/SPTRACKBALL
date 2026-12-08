using System.ComponentModel;
using System.Globalization;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using Sptb.Domain;

namespace Sptb.Desktop.Pages;

/// <summary>
/// Pitch field canvas whose <see cref="AutomationPeer"/> exposes it as a UIA control element with its exact [0..L] x [0..W] bounding rectangle.
/// </summary>
public sealed class PitchFieldCanvas : Canvas
{
    /// <inheritdoc/>
    protected override AutomationPeer OnCreateAutomationPeer() => new PitchFieldAutomationPeer(this);

    private sealed class PitchFieldAutomationPeer(PitchFieldCanvas owner) : FrameworkElementAutomationPeer(owner)
    {
        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Custom;
        protected override string GetClassNameCore() => nameof(PitchFieldCanvas);
        protected override bool IsControlElementCore() => owner.IsVisible;
        protected override bool IsContentElementCore() => owner.IsVisible;
    }
}

/// <summary>Custom WPF Mini-pitch control (T12, zero external packages): draws pitch markings, G1/G2 orientation, team attacking direction arrow, and cursor.</summary>
public partial class MiniPitchControl : UserControl
{
    private const double OuterMarginDip = 14.0;
    private MiniPitchViewModel? _vm;

    /// <summary>Creates the Mini-pitch control.</summary>
    public MiniPitchControl()
    {
        InitializeComponent();
        DataContextChanged += OnDataContextChanged;
        Loaded += (_, _) => Attach(DataContext as MiniPitchViewModel);
        Unloaded += (_, _) => Attach(null);
    }

    private void OnDataContextChanged(object sender, DependencyPropertyChangedEventArgs e) =>
        Attach(IsLoaded ? e.NewValue as MiniPitchViewModel : null);

    private void Attach(MiniPitchViewModel? vm)
    {
        if (_vm is not null)
        {
            _vm.PropertyChanged -= OnViewModelPropertyChanged;
        }

        _vm = vm;
        if (_vm is not null)
        {
            _vm.PropertyChanged += OnViewModelPropertyChanged;
            Redraw();
        }
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is "" or null
            or nameof(MiniPitchViewModel.IsOpen)
            or nameof(MiniPitchViewModel.PitchLengthM)
            or nameof(MiniPitchViewModel.PitchWidthM)
            or nameof(MiniPitchViewModel.CursorLocation)
            or nameof(MiniPitchViewModel.TeamAttackDirection)
            or nameof(MiniPitchViewModel.IsHomeTeam)
            or nameof(MiniPitchViewModel.IsAwayTeam))
        {
            Redraw();
        }
    }

    private void OnTurfSizeChanged(object sender, SizeChangedEventArgs e) => Redraw();

    private void OnTurfMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (_vm is not { IsOpen: true }) return;
        var pos = e.GetPosition(PitchField);
        var mapper = new PitchCoordinateMapper(_vm.PitchLengthM, _vm.PitchWidthM, PitchField.ActualWidth, PitchField.ActualHeight);
        if (mapper.ControlToPitch(pos.X, pos.Y) is { } point)
        {
            _vm.ConfirmClick(point);
            e.Handled = true;
        }
    }

    private void Redraw()
    {
        PitchField.Children.Clear();
        if (_vm is null) return;

        var availW = TurfHost.ActualWidth - (2 * OuterMarginDip);
        var availH = TurfHost.ActualHeight - (2 * OuterMarginDip);
        if (availW <= 0 || availH <= 0) return;

        var L = _vm.PitchLengthM;
        var W = _vm.PitchWidthM;
        var fit = new PitchCoordinateMapper(L, W, availW, availH);
        if (!fit.IsValid) return;

        var (_, _, pitchW, pitchH) = fit.PitchRect;
        PitchField.Width = pitchW;
        PitchField.Height = pitchH;

        var mapper = new PitchCoordinateMapper(L, W, pitchW, pitchH);

        // Outer boundary + pitch markings
        AddRect(mapper, 0, 0, L, W, "Status.Success", 1.5);
        AddLine(mapper, L / 2.0, 0, L / 2.0, W, "Status.Success", 1.2);
        AddCircle(mapper, L / 2.0, W / 2.0, Math.Min(9.15, Math.Min(L / 4.0, W / 2.0)), "Status.Success", 1.2);
        AddDot(mapper, L / 2.0, W / 2.0, 2.5, "Status.Success");

        // Penalty boxes, 6-yard boxes, penalty spots, and goals (G1 at X=0, G2 at X=L)
        DrawGoalEnd(mapper, L, W, isG1: true);
        DrawGoalEnd(mapper, L, W, isG1: false);

        // G1 / G2 labels (canonical axis orientation)
        AddPitchLabel(mapper, 1.5, 1.5, "G1", "Text.Secondary");
        AddPitchLabel(mapper, Math.Max(0, L - 8.5), 1.5, "G2", "Text.Secondary");

        // Team attacking direction arrow (visual aid only — never flips canonical coordinates)
        if (_vm.HasAttackDirection)
        {
            var brushKey = _vm.IsHomeTeam ? "Team.A" : _vm.IsAwayTeam ? "Team.B" : "Accent.Default";
            var towardG2 = _vm.IsAttackingTowardG2;
            DrawDirectionArrow(mapper, L, W, towardG2, brushKey);
        }

        // Cursor crosshair at CursorLocation
        DrawCursor(mapper, _vm.CursorLocation);
    }

    private void DrawGoalEnd(PitchCoordinateMapper mapper, double L, double W, bool isG1)
    {
        var midY = W / 2.0;
        var penHalfW = Math.Min(20.16, W / 2.0);
        var goalBoxHalfW = Math.Min(9.16, W / 2.0);
        var goalHalfW = Math.Min(3.66, W / 2.0);
        var penDepth = Math.Min(16.5, L / 2.0);
        var goalBoxDepth = Math.Min(5.5, L / 2.0);
        var penSpotX = isG1 ? Math.Min(11.0, L / 2.0) : Math.Max(L / 2.0, L - 11.0);

        var penX = isG1 ? 0.0 : L - penDepth;
        var boxX = isG1 ? 0.0 : L - goalBoxDepth;
        var goalX = isG1 ? -2.0 : L;

        AddRect(mapper, penX, midY - penHalfW, penDepth, penHalfW * 2.0, "Status.Success", 1.2);
        AddRect(mapper, boxX, midY - goalBoxHalfW, goalBoxDepth, goalBoxHalfW * 2.0, "Status.Success", 1.0);
        AddRect(mapper, goalX, midY - goalHalfW, 2.0, goalHalfW * 2.0, "Border.Strong", 1.2);
        AddDot(mapper, penSpotX, midY, 2.5, "Status.Success");
    }

    private void DrawDirectionArrow(PitchCoordinateMapper mapper, double L, double W, bool towardG2, string brushKey)
    {
        var y = Math.Clamp(W * 0.14, 4.0, W - 4.0);
        var xStart = L * (towardG2 ? 0.34 : 0.66);
        var xEnd = L * (towardG2 ? 0.66 : 0.34);
        AddLine(mapper, xStart, y, xEnd, y, brushKey, 2.5);

        var headLen = Math.Min(4.0, L * 0.05);
        var dir = towardG2 ? -1.0 : 1.0;
        AddLine(mapper, xEnd, y, xEnd + (dir * headLen), y - 2.2, brushKey, 2.5);
        AddLine(mapper, xEnd, y, xEnd + (dir * headLen), y + 2.2, brushKey, 2.5);
    }

    private void DrawCursor(PitchCoordinateMapper mapper, PitchPoint cursor)
    {
        var (cx, cy) = mapper.PitchToControl(cursor);
        const double radius = 7.0;
        const double arm = 11.0;

        var ring = new Ellipse { Width = radius * 2.0, Height = radius * 2.0, StrokeThickness = 2.0, IsHitTestVisible = false };
        ring.SetResourceReference(Shape.StrokeProperty, "Focus.Ring");
        Canvas.SetLeft(ring, cx - radius);
        Canvas.SetTop(ring, cy - radius);
        PitchField.Children.Add(ring);

        var hLine = new Line { X1 = cx - arm, Y1 = cy, X2 = cx + arm, Y2 = cy, StrokeThickness = 1.5, IsHitTestVisible = false };
        hLine.SetResourceReference(Shape.StrokeProperty, "Focus.Ring");
        PitchField.Children.Add(hLine);

        var vLine = new Line { X1 = cx, Y1 = cy - arm, X2 = cx, Y2 = cy + arm, StrokeThickness = 1.5, IsHitTestVisible = false };
        vLine.SetResourceReference(Shape.StrokeProperty, "Focus.Ring");
        PitchField.Children.Add(vLine);

        var dot = new Ellipse { Width = 5.0, Height = 5.0, IsHitTestVisible = false };
        dot.SetResourceReference(Shape.FillProperty, "Status.Warning");
        Canvas.SetLeft(dot, cx - 2.5);
        Canvas.SetTop(dot, cy - 2.5);
        PitchField.Children.Add(dot);
    }

    private void AddRect(PitchCoordinateMapper mapper, double xM, double yM, double wM, double hM, string strokeKey, double thickness)
    {
        var (x, y) = mapper.PitchToControl(new PitchPoint(xM, yM));
        var w = Math.Max(0.0, wM * mapper.Scale);
        var h = Math.Max(0.0, hM * mapper.Scale);
        var rect = new Rectangle { Width = w, Height = h, StrokeThickness = thickness, IsHitTestVisible = false };
        rect.SetResourceReference(Shape.StrokeProperty, strokeKey);
        Canvas.SetLeft(rect, x);
        Canvas.SetTop(rect, y);
        PitchField.Children.Add(rect);
    }

    private void AddLine(PitchCoordinateMapper mapper, double x1M, double y1M, double x2M, double y2M, string strokeKey, double thickness)
    {
        var (x1, y1) = mapper.PitchToControl(new PitchPoint(x1M, y1M));
        var (x2, y2) = mapper.PitchToControl(new PitchPoint(x2M, y2M));
        var line = new Line { X1 = x1, Y1 = y1, X2 = x2, Y2 = y2, StrokeThickness = thickness, IsHitTestVisible = false };
        line.SetResourceReference(Shape.StrokeProperty, strokeKey);
        PitchField.Children.Add(line);
    }

    private void AddCircle(PitchCoordinateMapper mapper, double cxM, double cyM, double radiusM, string strokeKey, double thickness)
    {
        var (cx, cy) = mapper.PitchToControl(new PitchPoint(cxM, cyM));
        var r = Math.Max(0.0, radiusM * mapper.Scale);
        var circle = new Ellipse { Width = r * 2.0, Height = r * 2.0, StrokeThickness = thickness, IsHitTestVisible = false };
        circle.SetResourceReference(Shape.StrokeProperty, strokeKey);
        Canvas.SetLeft(circle, cx - r);
        Canvas.SetTop(circle, cy - r);
        PitchField.Children.Add(circle);
    }

    private void AddDot(PitchCoordinateMapper mapper, double cxM, double cyM, double radiusDip, string fillKey)
    {
        var (cx, cy) = mapper.PitchToControl(new PitchPoint(cxM, cyM));
        var dot = new Ellipse { Width = radiusDip * 2.0, Height = radiusDip * 2.0, IsHitTestVisible = false };
        dot.SetResourceReference(Shape.FillProperty, fillKey);
        Canvas.SetLeft(dot, cx - radiusDip);
        Canvas.SetTop(dot, cy - radiusDip);
        PitchField.Children.Add(dot);
    }

    private void AddPitchLabel(PitchCoordinateMapper mapper, double xM, double yM, string text, string foregroundKey)
    {
        var (x, y) = mapper.PitchToControl(new PitchPoint(xM, yM));
        var label = new TextBlock
        {
            Text = text,
            FontSize = 11,
            FontWeight = FontWeights.SemiBold,
            IsHitTestVisible = false,
        };
        label.SetResourceReference(TextBlock.ForegroundProperty, foregroundKey);
        Canvas.SetLeft(label, x);
        Canvas.SetTop(label, y);
        PitchField.Children.Add(label);
    }
}
