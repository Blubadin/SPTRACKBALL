using System.ComponentModel;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Threading;
using Sptb.Desktop.Analyze;

namespace Sptb.Desktop.Pages;

/// <summary>The "from tracks" tab of the Analyze page (logic in <see cref="Analyze.TrackAnalyzeViewModel"/>).</summary>
public partial class AnalyzeTrackPanel : UserControl
{
    private readonly UIElement[] _progressiveSections;
    private TrackAnalyzeViewModel? _vm;
    private int _revealVersion;
    private bool _showingData;
    private bool _revealInProgress;
    private bool _revealComplete;

    /// <summary>Creates the view.</summary>
    public AnalyzeTrackPanel()
    {
        InitializeComponent();
        _progressiveSections = [TableSection, HeatmapSection, MeanSection, ShapeSection, ZonesSection];
        DataContextChanged += OnDataContextChanged;
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        AttachVm(DataContext as TrackAnalyzeViewModel);
    }

    private void OnDataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        AttachVm(e.NewValue as TrackAnalyzeViewModel);
    }

    private void AttachVm(TrackAnalyzeViewModel? next)
    {
        if (!ReferenceEquals(_vm, next))
        {
            if (_vm is not null)
            {
                _vm.PropertyChanged -= OnVmPropertyChanged;
            }

            _vm = next;
            if (_vm is not null)
            {
                _vm.PropertyChanged += OnVmPropertyChanged;
            }
        }

        UpdateDataVisibility(_vm?.HasData == true);
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        _revealVersion++;
        _revealInProgress = false;
        RowsTable.CancelPending();
        if (_vm is not null)
        {
            _vm.PropertyChanged -= OnVmPropertyChanged;
            _vm = null;
        }
    }

    private void OnVmPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(TrackAnalyzeViewModel.HasData) or "" or null)
        {
            UpdateDataVisibility(_vm?.HasData == true);
        }
    }

    /// <summary>
    /// Reveals the six data sections one dispatcher tick at a time when data first appears so first-time WPF template inflation and layout stay within a single UI frame budget instead of stalling the UI thread.
    /// </summary>
    private void UpdateDataVisibility(bool hasData)
    {
        if (!hasData)
        {
            if (!_showingData)
            {
                return;
            }

            _showingData = false;
            _revealInProgress = false;
            _revealComplete = false;
            _revealVersion++;
            RowsTable.CancelPending();
            DataContainer.Visibility = Visibility.Collapsed;
            foreach (var section in _progressiveSections)
            {
                section.Visibility = Visibility.Collapsed;
            }

            return;
        }

        if (_showingData && (_revealComplete || _revealInProgress))
        {
            return;
        }

        _showingData = true;
        _revealInProgress = true;
        var version = ++_revealVersion;
        DataContainer.Visibility = Visibility.Visible;
        RevealNextSection(version, 0);
    }

    private void RevealNextSection(int version, int index)
    {
        if (version != _revealVersion)
        {
            return;
        }

        while (index < _progressiveSections.Length && _progressiveSections[index].Visibility == Visibility.Visible)
        {
            if (index == 0 && RowsTable.HasPendingRows)
            {
                RowsTable.StartPendingRows(() => RevealNextSection(version, index + 1));
                return;
            }

            index++;
        }

        if (index >= _progressiveSections.Length)
        {
            _revealInProgress = false;
            _revealComplete = true;
            return;
        }

        // ContextIdle (3) is below Input (5), Background (4), and Render (7), so each section finishes layout/render and pumps input/timers before the next starts, while ApplicationIdle (2) waits for all sections.
        Dispatcher.BeginInvoke(DispatcherPriority.ContextIdle, () =>
        {
            if (version != _revealVersion)
            {
                return;
            }

            _progressiveSections[index].Visibility = Visibility.Visible;
            if (index == 0)
            {
                RowsTable.StartPendingRows(() => RevealNextSection(version, index + 1));
            }
            else
            {
                RevealNextSection(version, index + 1);
            }
        });
    }
}

/// <summary>
/// Renders the physical statistics table rows directly without per-cell XAML reflection bindings or DataTemplate tear-down on every filter/sort change.
/// Creates new row visuals in small batches across dispatcher ticks so first-open layout never stalls the UI thread, and reuses row visuals in place on subsequent updates.
/// Uses only theme resource references (no hardcoded colours).
/// </summary>
public sealed class AnalyzeTrackTableView : StackPanel
{
    /// <summary>The rows to display.</summary>
    public static readonly DependencyProperty RowsProperty = DependencyProperty.Register(
        nameof(Rows),
        typeof(IReadOnlyList<TrackTableRow>),
        typeof(AnalyzeTrackTableView),
        new PropertyMetadata(null, OnRowsChanged));

    private const int NewRowsPerBatch = 4;
    private static readonly double[] ColumnWidths = [170, 110, 72, 84, 84, 96, 96, 96, 96, 96, 84, 72];
    private static readonly Thickness CellMargin = new(6, 3, 6, 3);
    private static readonly Thickness RowBorderThickness = new(0, 1, 0, 0);

    private readonly List<RowVisual> _pool = [];
    private int _syncVersion;
    private IReadOnlyList<TrackTableRow>? _pendingRows;
    private int _pendingStart;
    private Action? _onPendingDone;

    /// <summary>Creates the table view.</summary>
    public AnalyzeTrackTableView()
    {
        IsVisibleChanged += OnIsVisibleChanged;
    }

    /// <summary>Gets or sets the rows to display.</summary>
    public IReadOnlyList<TrackTableRow>? Rows
    {
        get => (IReadOnlyList<TrackTableRow>?)GetValue(RowsProperty);
        set => SetValue(RowsProperty, value);
    }

    internal bool HasPendingRows => _pendingRows is not null && _pendingStart < _pendingRows.Count;

    /// <summary>Cancels any queued batch callback and clears the completion callback while keeping deferred rows ready to resume when shown again.</summary>
    internal void CancelPending()
    {
        _syncVersion++;
        _onPendingDone = null;
    }

    /// <summary>Starts materializing any deferred new rows one small batch per dispatcher tick, then invokes <paramref name="onDone"/>.</summary>
    internal void StartPendingRows(Action onDone)
    {
        if (!HasPendingRows)
        {
            onDone();
            return;
        }

        _onPendingDone = onDone;
        var version = ++_syncVersion;
        Dispatcher.BeginInvoke(DispatcherPriority.ContextIdle, () => AppendBatch(version));
    }

    private void OnIsVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (IsVisible)
        {
            if (HasPendingRows)
            {
                var version = ++_syncVersion;
                Dispatcher.BeginInvoke(DispatcherPriority.ContextIdle, () => AppendBatch(version));
            }
        }
        else
        {
            _syncVersion++;
        }
    }

    private static void OnRowsChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        ((AnalyzeTrackTableView)d).SyncRows(e.NewValue as IReadOnlyList<TrackTableRow>);
    }

    private void SyncRows(IReadOnlyList<TrackTableRow>? rows)
    {
        var version = ++_syncVersion;
        _pendingRows = null;
        _pendingStart = 0;
        var onDone = _onPendingDone;
        _onPendingDone = null;
        var count = rows?.Count ?? 0;

        // Hide any surplus pooled rows immediately.
        for (var i = count; i < _pool.Count; i++)
        {
            if (_pool[i].Border.Visibility != Visibility.Collapsed)
            {
                _pool[i].Border.Visibility = Visibility.Collapsed;
            }
        }

        if (count == 0)
        {
            onDone?.Invoke();
            return;
        }

        // Update all already-pooled rows in place immediately (fast: no new visual creation).
        var pooledCount = Math.Min(count, _pool.Count);
        for (var i = 0; i < pooledCount; i++)
        {
            var visual = _pool[i];
            if (visual.Border.Visibility != Visibility.Visible)
            {
                visual.Border.Visibility = Visibility.Visible;
            }

            visual.Bind(rows![i]);
        }

        if (pooledCount < count)
        {
            _pendingRows = rows;
            _pendingStart = pooledCount;
            _onPendingDone = onDone;
            if (IsVisible)
            {
                Dispatcher.BeginInvoke(DispatcherPriority.ContextIdle, () => AppendBatch(version));
            }
        }
        else
        {
            onDone?.Invoke();
        }
    }

    private void AppendBatch(int version)
    {
        if (version != _syncVersion || _pendingRows is null || !IsVisible)
        {
            return;
        }

        var rows = _pendingRows;
        var start = _pendingStart;
        if (start >= rows.Count)
        {
            CompletePending();
            return;
        }

        var cellStyle = TryFindResource("TextStyle.Value") as Style;
        var end = Math.Min(rows.Count, start + NewRowsPerBatch);
        for (var i = start; i < end; i++)
        {
            var visual = CreateRow(cellStyle);
            _pool.Add(visual);
            Children.Add(visual.Border);
            visual.Bind(rows[i]);
        }

        _pendingStart = end;
        if (end < rows.Count)
        {
            Dispatcher.BeginInvoke(DispatcherPriority.ContextIdle, () => AppendBatch(version));
        }
        else
        {
            CompletePending();
        }
    }

    private void CompletePending()
    {
        _pendingRows = null;
        _pendingStart = 0;
        var onDone = _onPendingDone;
        _onPendingDone = null;
        onDone?.Invoke();
    }

    private static RowVisual CreateRow(Style? cellStyle)
    {
        var grid = new Grid();
        for (var c = 0; c < ColumnWidths.Length; c++)
        {
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(ColumnWidths[c]) });
        }

        var cells = new TextBlock[ColumnWidths.Length];
        for (var c = 0; c < ColumnWidths.Length; c++)
        {
            var tb = new TextBlock
            {
                Margin = CellMargin,
                TextAlignment = c <= 1 ? TextAlignment.Left : TextAlignment.Right,
                TextTrimming = TextTrimming.CharacterEllipsis,
            };
            if (cellStyle is not null)
            {
                tb.Style = cellStyle;
            }

            Grid.SetColumn(tb, c);
            grid.Children.Add(tb);
            cells[c] = tb;
        }

        var border = new Border
        {
            BorderThickness = RowBorderThickness,
            Child = grid,
        };
        border.SetResourceReference(Border.BorderBrushProperty, "Border.Subtle");
        return new RowVisual(border, grid, cells);
    }

    /// <inheritdoc/>
    protected override AutomationPeer OnCreateAutomationPeer() => new TablePeer(this);

    private sealed class RowVisual(Border border, Grid grid, TextBlock[] cells)
    {
        private bool _isTeamTotal;
        private bool _isLowCoverage;
        private string? _rowId;

        public Border Border => border;

        public void Bind(TrackTableRow row)
        {
            if (!string.Equals(_rowId, row.RowId, StringComparison.Ordinal))
            {
                _rowId = row.RowId;
                AutomationProperties.SetAutomationId(cells[0], row.RowId);
            }

            if (_isTeamTotal != row.IsTeamTotal)
            {
                _isTeamTotal = row.IsTeamTotal;
                if (row.IsTeamTotal)
                {
                    border.SetResourceReference(Border.BackgroundProperty, "Accent.Subtle");
                    grid.SetResourceReference(TextElement.FontWeightProperty, "Font.Weight.SemiBold");
                }
                else
                {
                    border.ClearValue(Border.BackgroundProperty);
                    grid.ClearValue(TextElement.FontWeightProperty);
                }
            }

            if (_isLowCoverage != row.IsLowCoverage)
            {
                _isLowCoverage = row.IsLowCoverage;
                grid.Opacity = row.IsLowCoverage ? 0.6 : 1.0;
            }

            var n = Math.Min(cells.Length, row.Cells.Count);
            for (var c = 0; c < n; c++)
            {
                var cell = row.Cells[c];
                var tb = cells[c];
                if (!string.Equals(tb.Text, cell.Text, StringComparison.Ordinal))
                {
                    tb.Text = cell.Text;
                }

                if (!Equals(tb.ToolTip, cell.Tip))
                {
                    tb.ToolTip = cell.Tip;
                }
            }
        }
    }

    private sealed class TablePeer(AnalyzeTrackTableView owner) : FrameworkElementAutomationPeer(owner)
    {
        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Table;

        protected override string GetClassNameCore() => nameof(AnalyzeTrackTableView);

        protected override bool IsControlElementCore() => owner.IsVisible;

        protected override bool IsContentElementCore() => owner.IsVisible;
    }
}
