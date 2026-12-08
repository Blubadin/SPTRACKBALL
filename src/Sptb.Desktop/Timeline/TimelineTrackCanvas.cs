using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Sptb.Desktop.Localization;
using Sptb.Desktop.Resources;
using Sptb.Desktop.Shell;
using Sptb.Domain;

namespace Sptb.Desktop.Timeline;

/// <summary>
/// High-performance custom-drawn timeline track canvas using <see cref="OnRender"/> with binary/range viewport culling
/// and lightweight UI Automation peers per event (<see cref="AutomationIds.TimelineEvent"/>).
/// </summary>
public sealed class TimelineTrackCanvas : FrameworkElement
{
    /// <summary>Height of the top mm:ss frame ruler in DIPs.</summary>
    public const double RulerHeight = 24.0;

    /// <summary>Height of each Code/Team track row in DIPs.</summary>
    public const double RowHeight = 28.0;

    private const double MinBarWidthPx = 8.0;
    private const double EdgeTrimGripPx = 6.0;
    private const double DragThresholdPx = 4.0;
    private const double PinHitHalfWidthPx = 7.0;

    private static readonly Typeface UiTypeface = new(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.Medium, FontStretches.Normal);
    private static readonly StreamGeometry PlayheadTriangle = BuildPlayheadTriangle();
    private static readonly TranslateTransform ReusableTranslate = new();

    private readonly Dictionary<string, FormattedText> _tickTextCache = new(StringComparer.Ordinal);
    private double _tickTextCacheDpi;
    private Brush? _tickTextCacheBrush;
    private double _cachedPixelsPerDip = 1.0;

    /// <summary>Elapsed milliseconds of the most recent <see cref="OnRender"/> call (for perf diagnostics).</summary>
    public double LastOnRenderMs { get; private set; }

    private TimelineViewModel? _vm;
    private TimelineEventItem? _pressedItem;
    private TimelineDragKind _pressedDragKind;
    private Point _mouseDownPos;
    private bool _isPointerDown;
    private bool _dragStarted;
    private bool _isScrubbingRuler;

    private Brush _surfaceCanvasBrush = Brushes.Black;
    private object? _lastThemeTokenBrush;
    private Brush _surfaceRaisedBrush = Brushes.DarkGray;
    private Brush _rowAltBrush = Brushes.DimGray;
    private Brush _textPrimaryBrush = Brushes.White;
    private Brush _textSecondaryBrush = Brushes.LightGray;
    private Pen _borderSubtlePen = CreateFrozenPen(Brushes.Gray, 1.0);
    private Pen _playheadPen = CreateFrozenPen(Brushes.Red, 2.0);
    private Brush _playheadBrush = Brushes.Red;
    private Pen _focusRingPen = CreateFrozenPen(Brushes.Cyan, 2.0);
    private Brush _missingBrush = Brushes.Orange;
    private Pen _barOutlinePen = CreateFrozenPen(Brushes.Black, 1.0);
    private Brush _onAccentTextBrush = Brushes.White;

    /// <summary>Creates the timeline track canvas.</summary>
    public TimelineTrackCanvas()
    {
        Focusable = true;
        ClipToBounds = true;
        Loaded += (_, _) =>
        {
            _cachedPixelsPerDip = VisualTreeHelper.GetDpi(this).PixelsPerDip;
            RefreshThemeBrushes();
        };
        DataContextChanged += OnDataContextChanged;
        SizeChanged += (_, e) =>
        {
            if (_vm is not null && e.WidthChanged)
            {
                _vm.SetViewportWidth(Math.Max(1.0, ActualWidth));
            }
        };
    }

    /// <summary>Gets the view model bound to this canvas.</summary>
    internal TimelineViewModel? ViewModel => _vm;

    /// <summary>Refreshes cached theme brushes/pens from WPF dynamic resources (never allocates inside OnRender).</summary>
    public void RefreshThemeBrushes()
    {
        _lastThemeTokenBrush = TryFindResource("Surface.Canvas");
        RefreshThemeBrushesCore();
        InvalidateVisual();
    }

    private void RefreshThemeBrushesCore()
    {
        _surfaceCanvasBrush = FindBrush("Surface.Canvas", Brushes.Black);
        _surfaceRaisedBrush = FindBrush("Surface.Raised", Brushes.DimGray);
        _rowAltBrush = FindBrush("Surface.Panel", Brushes.DarkSlateGray);
        _textPrimaryBrush = FindBrush("Text.Primary", Brushes.White);
        _textSecondaryBrush = FindBrush("Text.Secondary", Brushes.LightGray);
        _borderSubtlePen = CreateFrozenPen(FindBrush("Border.Subtle", Brushes.Gray), 1.0);
        _playheadBrush = FindBrush("Status.Error", Brushes.Red);
        _playheadPen = CreateFrozenPen(_playheadBrush, 2.0);
        _focusRingPen = CreateFrozenPen(FindBrush("Focus.Ring", Brushes.Cyan), 2.0);
        _missingBrush = FindBrush("Status.Warning", Brushes.Orange);
        _barOutlinePen = CreateFrozenPen(FindBrush("Border.Strong", Brushes.Black), 1.0);
        _onAccentTextBrush = new SolidColorBrush(Colors.White);
        _onAccentTextBrush.Freeze();
    }

    /// <inheritdoc/>
    protected override Size MeasureOverride(Size availableSize)
    {
        var rowCount = Math.Max(1, _vm?.Rows.Count ?? 1);
        var desiredHeight = RulerHeight + (rowCount * RowHeight);
        var desiredWidth = double.IsInfinity(availableSize.Width) ? 800.0 : availableSize.Width;
        return new Size(desiredWidth, desiredHeight);
    }

    /// <inheritdoc/>
    protected override void OnRender(DrawingContext drawingContext)
    {
        ArgumentNullException.ThrowIfNull(drawingContext);
        var width = ActualWidth;
        var height = ActualHeight;
        if (width <= 0 || height <= 0) return;

        var sw = System.Diagnostics.Stopwatch.GetTimestamp();
        var currentTokenBrush = Application.Current?.Resources["Surface.Canvas"];
        if (currentTokenBrush is not null && !ReferenceEquals(currentTokenBrush, _lastThemeTokenBrush))
        {
            _lastThemeTokenBrush = currentTokenBrush;
            RefreshThemeBrushesCore();
        }

        // Background
        drawingContext.DrawRectangle(_surfaceCanvasBrush, null, new Rect(0, 0, width, height));

        if (_vm is null) return;

        var rows = _vm.Rows;
        var rowCount = Math.Max(1, rows.Count);
        for (var i = 0; i < rowCount; i++)
        {
            var y = RulerHeight + (i * RowHeight);
            if (y >= height) break;
            if (i % 2 == 1)
            {
                drawingContext.DrawRectangle(_rowAltBrush, null, new Rect(0, y, width, RowHeight));
            }

            drawingContext.DrawLine(_borderSubtlePen, new Point(0, y + RowHeight), new Point(width, y + RowHeight));
        }

        // Ruler background
        drawingContext.DrawRectangle(_surfaceRaisedBrush, null, new Rect(0, 0, width, RulerHeight));
        drawingContext.DrawLine(_borderSubtlePen, new Point(0, RulerHeight), new Point(width, RulerHeight));

        if (_vm.HasVideo)
        {
            var ticks = TimelineTimeAxis.BuildTicks(_vm.Mapper, _vm.VideoInfo, minLabelSpacingPx: 80.0);
            var pixelsPerDip = _cachedPixelsPerDip;
            foreach (var tick in ticks)
            {
                if (tick.ViewportX < -40 || tick.ViewportX > width + 40) continue;
                drawingContext.DrawLine(_borderSubtlePen, new Point(tick.ViewportX, RulerHeight - 7), new Point(tick.ViewportX, height));
                drawingContext.DrawText(GetCachedTickText(tick.Label, pixelsPerDip), new Point(tick.ViewportX + 3, 4));
            }

            // Viewport culling of events
            DrawVisibleEvents(drawingContext, width, height, pixelsPerDip);

            // Playhead
            if (_vm.PlayheadFrame >= 0 && _vm.PlayheadFrame < _vm.Mapper.FrameCount)
            {
                var px = _vm.Mapper.FrameCenterToViewportX(_vm.PlayheadFrame);
                if (px >= -4 && px <= width + 4)
                {
                    drawingContext.DrawLine(_playheadPen, new Point(px, 0), new Point(px, height));
                    ReusableTranslate.X = px;
                    ReusableTranslate.Y = 0;
                    drawingContext.PushTransform(ReusableTranslate);
                    drawingContext.DrawGeometry(_playheadBrush, null, PlayheadTriangle);
                    drawingContext.Pop();
                }
            }
        }
        else
        {
            var msg = Loc.Instance[Strings.TimelineNoVideo];
            var ft = new FormattedText(msg, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, UiTypeface, 12.0, _textSecondaryBrush, _cachedPixelsPerDip);
            drawingContext.DrawText(ft, new Point(12, RulerHeight + 10));
        }

        LastOnRenderMs = System.Diagnostics.Stopwatch.GetElapsedTime(sw).TotalMilliseconds;
    }

    /// <summary>Computes the viewport bounding rectangle of <paramref name="item"/>, or <see cref="Rect.Empty"/> if off-screen.</summary>
    public Rect GetItemViewportRect(TimelineEventItem item)
    {
        if (_vm is null || !_vm.HasVideo) return Rect.Empty;
        var span = _vm.ActiveDrag is { } drag && drag.EventId == item.Event.Id
            ? drag.PreviewSpan
            : item.Event.Span;

        var rowTop = RulerHeight + (item.RowIndex * RowHeight);
        var laneHeight = (RowHeight - 4.0) / Math.Max(1, item.SubLaneCount);
        var y = rowTop + 2.0 + (item.SubLaneIndex * laneHeight);
        var h = Math.Max(8.0, laneHeight - 2.0);

        if (span.Start == span.End)
        {
            var cx = _vm.Mapper.FrameCenterToViewportX(span.Start);
            return new Rect(cx - 6.0, y, 12.0, h);
        }

        var x1 = _vm.Mapper.FrameToViewportX(span.Start);
        var x2 = _vm.Mapper.FrameEndToViewportX(span.End);
        var w = Math.Max(MinBarWidthPx, x2 - x1);
        return new Rect(x1, y, w, h);
    }

    /// <inheritdoc/>
    protected override AutomationPeer OnCreateAutomationPeer() => new TimelineCanvasAutomationPeer(this);

    /// <inheritdoc/>
    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        base.OnMouseWheel(e);
        if (_vm is null || !_vm.HasVideo) return;

        var pos = e.GetPosition(this);
        if ((Keyboard.Modifiers & ModifierKeys.Control) != 0)
        {
            var factor = e.Delta > 0 ? 1.25 : 0.8;
            _vm.ZoomAt(_vm.Mapper.Zoom * factor, pos.X);
        }
        else
        {
            _vm.PanBy(-e.Delta * 0.6);
        }

        e.Handled = true;
    }

    /// <inheritdoc/>
    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        Focus();
        if (HandlePointerDown(e.GetPosition(this), captureMouse: true))
        {
            e.Handled = true;
        }
    }

    /// <summary>Handles a pointer-down at viewport coordinates <paramref name="pos"/>.</summary>
    public bool HandlePointerDown(Point pos, bool captureMouse = false)
    {
        if (_vm is null || !_vm.HasVideo) return false;

        if (pos.Y <= RulerHeight)
        {
            _isScrubbingRuler = true;
            if (captureMouse) CaptureMouse();
            var frame = _vm.Mapper.ViewportXToFrame(pos.X);
            JumpRulerFrame(frame);
            return true;
        }

        var hit = HitTest(pos);
        if (hit is not null)
        {
            _pressedItem = hit.Value.Item;
            _pressedDragKind = hit.Value.DragKind;
            _mouseDownPos = pos;
            _isPointerDown = true;
            _dragStarted = false;
            if (captureMouse) CaptureMouse();
            return true;
        }

        _vm.SelectEvent(null);
        return false;
    }

    /// <inheritdoc/>
    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        HandlePointerMove(e.GetPosition(this));
    }

    /// <summary>Handles pointer movement at viewport coordinates <paramref name="pos"/>.</summary>
    public void HandlePointerMove(Point pos)
    {
        if (_vm is null || !_vm.HasVideo) return;

        if (_isScrubbingRuler)
        {
            JumpRulerFrame(_vm.Mapper.ViewportXToFrame(pos.X));
            return;
        }

        if (_pressedItem is not null && _isPointerDown)
        {
            if (!_dragStarted && Math.Abs(pos.X - _mouseDownPos.X) >= DragThresholdPx)
            {
                _dragStarted = true;
                _vm.BeginDrag(_pressedItem.Event.Id, _pressedDragKind);
            }

            if (_dragStarted)
            {
                var deltaFrames = _vm.Mapper.DeltaPxToDeltaFrames(pos.X - _mouseDownPos.X);
                _vm.UpdateDrag(deltaFrames);
            }

            return;
        }

        if (pos.Y <= RulerHeight)
        {
            Cursor = Cursors.Hand;
            return;
        }

        var hit = HitTest(pos);
        Cursor = hit?.DragKind switch
        {
            TimelineDragKind.TrimStart or TimelineDragKind.TrimEnd => Cursors.SizeWE,
            TimelineDragKind.Move => Cursors.Hand,
            _ => Cursors.Arrow,
        };
    }

    /// <inheritdoc/>
    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        if (HandlePointerUp())
        {
            e.Handled = true;
        }
    }

    /// <summary>Handles pointer release, committing any active drag as a single edit.</summary>
    public bool HandlePointerUp()
    {
        if (_isScrubbingRuler)
        {
            _isScrubbingRuler = false;
            if (IsMouseCaptured) ReleaseMouseCapture();
            return true;
        }

        if (_pressedItem is null) return false;
        var item = _pressedItem;
        var dragged = _dragStarted;
        _pressedItem = null;
        _isPointerDown = false;
        _dragStarted = false;
        if (IsMouseCaptured) ReleaseMouseCapture();

        if (dragged)
        {
            _vm?.CommitDrag();
        }
        else if (_vm is not null)
        {
            _ = _vm.SelectAndJumpToEventAsync(item);
        }

        return true;
    }

    /// <inheritdoc/>
    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        base.OnLostMouseCapture(e);
        if (_dragStarted)
        {
            _vm?.CancelDrag();
        }

        _isScrubbingRuler = false;
        _pressedItem = null;
        _isPointerDown = false;
        _dragStarted = false;
    }

    /// <inheritdoc/>
    protected override void OnMouseRightButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseRightButtonUp(e);
        if (_vm is null || !_vm.HasVideo) return;

        var pos = e.GetPosition(this);
        var hit = HitTest(pos);
        if (hit is null) return;

        var item = hit.Value.Item;
        _vm.SelectEvent(item.Event.Id);
        OpenContextMenu(item);
        e.Handled = true;
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (_vm is not { HasSelection: true } || _vm.SelectedItem is not { } item) return;
        if (e.Key == Key.Delete)
        {
            _vm.DeleteSelected();
            e.Handled = true;
        }
        else if (e.Key is Key.Left or Key.Right)
        {
            var step = (Keyboard.Modifiers & ModifierKeys.Shift) != 0 ? 1L : 10L;
            var delta = e.Key == Key.Left ? -step : step;
            _vm.BeginDrag(item.Event.Id, TimelineDragKind.Move);
            _vm.UpdateDrag(delta);
            _vm.CommitDrag();
            e.Handled = true;
        }
    }

    private void DrawVisibleEvents(DrawingContext dc, double viewportWidth, double viewportHeight, double pixelsPerDip)
    {
        var items = _vm!.FilteredItems;
        if (items.Count == 0) return;

        var (firstFrame, lastFrame) = _vm.Mapper.GetVisibleFrameRange(marginPx: 16.0);
        var selectedId = _vm.SelectedEventId;
        var activeDrag = _vm.ActiveDrag;

        // FilteredItems are sorted by Span.Start: we can upper-bound stop once Span.Start > lastFrame (unless actively dragged earlier/later).
        for (var i = 0; i < items.Count; i++)
        {
            var item = items[i];
            var isDragged = activeDrag is not null && activeDrag.EventId == item.Event.Id;
            var span = isDragged ? activeDrag!.PreviewSpan : item.Event.Span;

            if (!isDragged)
            {
                if (span.Start > lastFrame) break;
                if (span.End < firstFrame) continue;
            }

            var rowTop = RulerHeight + (item.RowIndex * RowHeight);
            if (rowTop >= viewportHeight || rowTop + RowHeight < RulerHeight) continue;

            var laneHeight = (RowHeight - 4.0) / Math.Max(1, item.SubLaneCount);
            var y = rowTop + 2.0 + (item.SubLaneIndex * laneHeight);
            var h = Math.Max(8.0, laneHeight - 2.0);
            var isSelected = selectedId == item.Event.Id;

            if (span.Start == span.End)
            {
                var cx = _vm.Mapper.FrameCenterToViewportX(span.Start);
                if (cx < -16 || cx > viewportWidth + 16) continue;

                // Instant event: pin (stem + rect head; zero Bezier tessellation, stroke only when selected)
                var pen = isSelected ? _focusRingPen : null;
                var stemPen = TimelineButtonPalette.StemPenForBrush(item.ColorBrush, isSelected);
                dc.DrawLine(stemPen, new Point(cx, y + h), new Point(cx, y + 6));
                dc.DrawRectangle(item.ColorBrush, pen, new Rect(cx - 4.0, y + (h * 0.45) - 4.0, 8.0, 8.0));

                if (item.IsMissing)
                {
                    dc.DrawRectangle(_missingBrush, null, new Rect(cx + 3.0, y + 1.0, 5.0, 5.0));
                }
            }
            else
            {
                var rawX1 = _vm.Mapper.FrameToViewportX(span.Start);
                var rawX2 = _vm.Mapper.FrameEndToViewportX(span.End);
                var rawW = Math.Max(MinBarWidthPx, rawX2 - rawX1);
                var drawX1 = Math.Max(-8.0, rawX1);
                var drawX2 = Math.Min(viewportWidth + 8.0, rawX1 + rawW);
                var drawW = drawX2 - drawX1;
                if (drawW <= 0) continue;

                var rect = new Rect(drawX1, y, drawW, h);
                dc.DrawRectangle(item.ColorBrush, isSelected ? _focusRingPen : null, rect);

                if (item.IsMissing && drawW >= 10)
                {
                    dc.DrawRectangle(_missingBrush, null, new Rect(rect.Right - 7.0, rect.Top + 2.0, 5.0, 5.0));
                }

                if (rawW >= 42.0)
                {
                    var textX = Math.Max(4.0, rawX1 + 5.0);
                    var maxTextW = Math.Max(0.0, Math.Min(viewportWidth, rawX1 + rawW) - textX - 10.0);
                    if (maxTextW >= 20.0)
                    {
                        var ft = new FormattedText(
                            item.DisplayLabel,
                            CultureInfo.CurrentUICulture,
                            FlowDirection.LeftToRight,
                            UiTypeface,
                            11.0,
                            _onAccentTextBrush,
                            pixelsPerDip)
                        {
                            MaxTextWidth = maxTextW,
                            MaxLineCount = 1,
                            Trimming = TextTrimming.CharacterEllipsis,
                        };
                        dc.DrawText(ft, new Point(textX, y + Math.Max(0.0, (h - ft.Height) * 0.5)));
                    }
                }
            }
        }
    }

    private (TimelineEventItem Item, TimelineDragKind DragKind)? HitTest(Point pos)
    {
        if (_vm is null || !_vm.HasVideo || pos.Y < RulerHeight) return null;

        var items = _vm.FilteredItems;
        var (firstFrame, lastFrame) = _vm.Mapper.GetVisibleFrameRange(marginPx: 20.0);

        for (var i = items.Count - 1; i >= 0; i--)
        {
            var item = items[i];
            if (item.Event.Span.Start > lastFrame) continue;
            if (item.Event.Span.End < firstFrame) continue;

            var rowTop = RulerHeight + (item.RowIndex * RowHeight);
            if (pos.Y < rowTop || pos.Y > rowTop + RowHeight) continue;

            var laneHeight = (RowHeight - 4.0) / Math.Max(1, item.SubLaneCount);
            var y = rowTop + 2.0 + (item.SubLaneIndex * laneHeight);
            var h = Math.Max(8.0, laneHeight - 2.0);
            if (pos.Y < y - 2.0 || pos.Y > y + h + 2.0) continue;

            if (item.IsInstant)
            {
                var cx = _vm.Mapper.FrameCenterToViewportX(item.Event.Span.Start);
                if (Math.Abs(pos.X - cx) <= PinHitHalfWidthPx)
                {
                    return (item, TimelineDragKind.Move);
                }
            }
            else
            {
                var x1 = _vm.Mapper.FrameToViewportX(item.Event.Span.Start);
                var x2 = _vm.Mapper.FrameEndToViewportX(item.Event.Span.End);
                var w = Math.Max(MinBarWidthPx, x2 - x1);
                var right = x1 + w;
                if (pos.X >= x1 - 2.0 && pos.X <= right + 2.0)
                {
                    if (w >= 14.0)
                    {
                        if (pos.X <= x1 + EdgeTrimGripPx) return (item, TimelineDragKind.TrimStart);
                        if (pos.X >= right - EdgeTrimGripPx) return (item, TimelineDragKind.TrimEnd);
                    }

                    return (item, TimelineDragKind.Move);
                }
            }
        }

        return null;
    }

    private void JumpRulerFrame(long frame)
    {
        if (_vm is null) return;
        _ = _vm.SelectedItem is { Event.Span.Start: var s } && s == frame
            ? Task.CompletedTask
            : JumpToFrameCore(frame);
    }

    private Task JumpToFrameCore(long frame)
    {
        // Invoke JumpToFrame through a helper or ViewModel method
        return _vm is null ? Task.CompletedTask : _vmJump(frame);
    }

    private Task _vmJump(long frame)
    {
        if (_vm is null) return Task.CompletedTask;
        return _vm.JumpToFrameAsync(frame);
    }

    private void OpenContextMenu(TimelineEventItem item)
    {
        if (_vm is null) return;
        var menu = new ContextMenu();

        var jumpItem = new MenuItem { Header = Loc.Instance[Strings.TimelineCtxJump] };
        AutomationProperties.SetAutomationId(jumpItem, AutomationIds.TagTimelineCtxJump);
        jumpItem.Click += (_, _) => _ = _vm.SelectAndJumpToEventAsync(item);
        menu.Items.Add(jumpItem);

        var codeMenu = new MenuItem { Header = Loc.Instance[Strings.TimelineCtxCode] };
        AutomationProperties.SetAutomationId(codeMenu, AutomationIds.TagTimelineCtxCode);
        foreach (var opt in _vm.GetEditableCodes(item))
        {
            var mi = new MenuItem { Header = opt.DisplayName, IsChecked = string.Equals(opt.Code, item.Event.Code, StringComparison.Ordinal) };
            mi.Click += (_, _) => { if (opt.Code is not null) _vm.SetSelectedEventCode(opt.Code); };
            codeMenu.Items.Add(mi);
        }
        menu.Items.Add(codeMenu);

        var teamMenu = new MenuItem { Header = Loc.Instance[Strings.TimelineCtxTeam] };
        AutomationProperties.SetAutomationId(teamMenu, AutomationIds.TagTimelineCtxTeam);
        foreach (var opt in _vm.GetEditableTeams())
        {
            var currentTeam = item.Event.TeamId.IsKnown ? item.Event.TeamId.Value : (Guid?)null;
            var mi = new MenuItem { Header = opt.DisplayName, IsChecked = currentTeam == opt.TeamId };
            mi.Click += (_, _) => _vm.SetSelectedEventTeam(opt.TeamId);
            teamMenu.Items.Add(mi);
        }
        menu.Items.Add(teamMenu);

        var playerMenu = new MenuItem { Header = Loc.Instance[Strings.TimelineCtxPlayer] };
        AutomationProperties.SetAutomationId(playerMenu, AutomationIds.TagTimelineCtxPlayer);
        foreach (var opt in _vm.GetEditablePlayers(item))
        {
            var currentPlayer = item.Event.PlayerId.IsKnown ? item.Event.PlayerId.Value : (Guid?)null;
            var mi = new MenuItem { Header = opt.DisplayName, IsChecked = currentPlayer == opt.PlayerId };
            mi.Click += (_, _) => _vm.SetSelectedEventPlayer(opt.PlayerId);
            playerMenu.Items.Add(mi);
        }
        menu.Items.Add(playerMenu);

        var outcomeMenu = new MenuItem { Header = Loc.Instance[Strings.TimelineCtxOutcome] };
        AutomationProperties.SetAutomationId(outcomeMenu, AutomationIds.TagTimelineCtxOutcome);
        foreach (var opt in _vm.GetEditableOutcomes(item))
        {
            var currentOutcome = item.Event.Outcome.IsKnown ? item.Event.Outcome.Value : null;
            var mi = new MenuItem { Header = opt.DisplayName, IsChecked = string.Equals(currentOutcome, opt.Outcome, StringComparison.Ordinal) };
            mi.Click += (_, _) => _vm.SetSelectedEventOutcome(opt.Outcome);
            outcomeMenu.Items.Add(mi);
        }
        menu.Items.Add(outcomeMenu);

        menu.Items.Add(new Separator());
        var deleteItem = new MenuItem { Header = Loc.Instance[Strings.TimelineCtxDelete] };
        AutomationProperties.SetAutomationId(deleteItem, AutomationIds.TagTimelineCtxDelete);
        deleteItem.Click += (_, _) => _vm.DeleteSelected();
        menu.Items.Add(deleteItem);

        menu.PlacementTarget = this;
        menu.IsOpen = true;
    }

    private void OnDataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (_vm is not null)
        {
            _vm.VisualInvalidated -= OnVisualInvalidated;
            _vm.LayoutInvalidated -= OnLayoutInvalidated;
        }

        _vm = e.NewValue as TimelineViewModel;
        if (_vm is not null)
        {
            _vm.VisualInvalidated += OnVisualInvalidated;
            _vm.LayoutInvalidated += OnLayoutInvalidated;
            if (ActualWidth > 0) _vm.SetViewportWidth(ActualWidth);
        }

        InvalidateMeasure();
        InvalidateVisual();
    }

    private void OnVisualInvalidated(object? sender, EventArgs e) => InvalidateVisual();

    private void OnLayoutInvalidated(object? sender, EventArgs e)
    {
        InvalidateMeasure();
        InvalidateVisual();
    }

    private FormattedText GetCachedTickText(string label, double pixelsPerDip)
    {
        if (Math.Abs(_tickTextCacheDpi - pixelsPerDip) > 1e-6 || !ReferenceEquals(_tickTextCacheBrush, _textSecondaryBrush))
        {
            _tickTextCache.Clear();
            _tickTextCacheDpi = pixelsPerDip;
            _tickTextCacheBrush = _textSecondaryBrush;
        }

        if (!_tickTextCache.TryGetValue(label, out var ft))
        {
            ft = new FormattedText(label, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, UiTypeface, 11.0, _textSecondaryBrush, pixelsPerDip);
            _tickTextCache[label] = ft;
        }

        return ft;
    }

    private static StreamGeometry BuildPlayheadTriangle()
    {
        var g = new StreamGeometry();
        using (var ctx = g.Open())
        {
            ctx.BeginFigure(new Point(-5, 0), true, true);
            ctx.LineTo(new Point(5, 0), true, false);
            ctx.LineTo(new Point(0, 8), true, false);
        }

        g.Freeze();
        return g;
    }

    private Brush FindBrush(string key, Brush fallback)
    {
        if (TryFindResource(key) is SolidColorBrush scb)
        {
            if (scb.IsFrozen) return scb;
            var clone = scb.Clone();
            clone.Freeze();
            return clone;
        }

        return fallback;
    }

    private static Pen CreateFrozenPen(Brush brush, double thickness)
    {
        var pen = new Pen(brush, thickness);
        pen.Freeze();
        return pen;
    }
}

/// <summary>UI Automation peer for <see cref="TimelineTrackCanvas"/> exposing visible event pins/bars with per-EventId AutomationIds.</summary>
public sealed class TimelineCanvasAutomationPeer(TimelineTrackCanvas owner) : FrameworkElementAutomationPeer(owner)
{
    private readonly TimelineTrackCanvas _owner = owner;

    protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.List;

    protected override string GetClassNameCore() => nameof(TimelineTrackCanvas);

    protected override List<AutomationPeer> GetChildrenCore()
    {
        var vm = _owner.ViewModel;
        if (vm is null || !vm.HasVideo) return [];

        var (firstFrame, lastFrame) = vm.Mapper.GetVisibleFrameRange(marginPx: 16.0);
        var peers = new List<AutomationPeer>();
        foreach (var item in vm.FilteredItems)
        {
            if (item.Event.Span.Start > lastFrame) break;
            if (item.Event.Span.End < firstFrame) continue;
            peers.Add(new TimelineEventAutomationPeer(_owner, item));
            if (peers.Count >= 200) break;
        }

        return peers;
    }
}

/// <summary>Lightweight UIA peer for a single timeline pin or bar.</summary>
public sealed class TimelineEventAutomationPeer(TimelineTrackCanvas owner, TimelineEventItem item)
    : AutomationPeer, IInvokeProvider, ITransformProvider
{
    private readonly TimelineTrackCanvas _owner = owner;
    private readonly TimelineEventItem _item = item;

    public override object? GetPattern(PatternInterface patternInterface) => patternInterface switch
    {
        PatternInterface.Invoke => this,
        PatternInterface.Transform => this,
        _ => null,
    };

    public bool CanMove => true;
    public bool CanResize => false;
    public bool CanRotate => false;

    public void Move(double x, double y)
    {
        if (_owner.ViewModel is not { } vm) return;
        var rect = GetBoundingRectangleCore();
        if (rect.IsEmpty) return;
        var deltaFrames = vm.Mapper.DeltaPxToDeltaFrames(x - rect.Left);
        if (deltaFrames == 0) deltaFrames = 1;
        vm.BeginDrag(_item.Event.Id, TimelineDragKind.Move);
        vm.UpdateDrag(deltaFrames);
        vm.CommitDrag();
    }

    public void Resize(double width, double height) { }
    public void Rotate(double degrees) { }

    public void Invoke()
    {
        if (_owner.ViewModel is { } vm)
        {
            _ = vm.SelectAndJumpToEventAsync(_item);
        }
    }

    protected override string GetAutomationIdCore() => _item.AutomationId;
    protected override string GetNameCore() => _item.DisplayLabel;
    protected override string GetClassNameCore() => "TimelineEventItem";
    protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.ListItem;
    protected override bool IsControlElementCore() => true;
    protected override bool IsContentElementCore() => true;
    protected override bool IsEnabledCore() => true;
    protected override List<AutomationPeer> GetChildrenCore() => [];

    protected override Rect GetBoundingRectangleCore()
    {
        var local = _owner.GetItemViewportRect(_item);
        if (local.IsEmpty || PresentationSource.FromVisual(_owner) is null) return Rect.Empty;
        var topLeft = _owner.PointToScreen(local.TopLeft);
        var bottomRight = _owner.PointToScreen(local.BottomRight);
        return new Rect(topLeft, bottomRight);
    }

    protected override Point GetClickablePointCore()
    {
        var rect = GetBoundingRectangleCore();
        return rect.IsEmpty ? new Point(0, 0) : new Point((rect.Left + rect.Right) * 0.5, (rect.Top + rect.Bottom) * 0.5);
    }

    protected override bool HasKeyboardFocusCore() => false;
    protected override bool IsKeyboardFocusableCore() => false;
    protected override void SetFocusCore() { }
    protected override bool IsOffscreenCore() => GetBoundingRectangleCore().IsEmpty;
    protected override AutomationPeer? GetLabeledByCore() => null;
    protected override string GetHelpTextCore() => string.Empty;
    protected override string GetAcceleratorKeyCore() => string.Empty;
    protected override string GetAccessKeyCore() => string.Empty;
    protected override string GetItemStatusCore() => _item.IsMissing ? "Missing" : string.Empty;
    protected override string GetItemTypeCore() => _item.IsInstant ? "Pin" : "Bar";
    protected override bool IsPasswordCore() => false;
    protected override bool IsRequiredForFormCore() => false;
    protected override AutomationOrientation GetOrientationCore() => AutomationOrientation.Horizontal;
}
