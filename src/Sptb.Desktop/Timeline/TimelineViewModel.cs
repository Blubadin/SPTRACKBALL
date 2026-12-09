using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows.Media;
using Sptb.Desktop.Localization;
using Sptb.Desktop.MatchSetup;
using Sptb.Desktop.Mvvm;
using Sptb.Desktop.Resources;
using Sptb.Desktop.Shell;
using Sptb.Desktop.Video;
using Sptb.Domain;
using Sptb.Media.Playback;
using Sptb.Storage;

namespace Sptb.Desktop.Timeline;

/// <summary>Row grouping mode for the Tag timeline (T10: toggle by Code or by Team).</summary>
public enum TimelineGroupMode
{
    /// <summary>One row per event code.</summary>
    ByCode = 0,

    /// <summary>One row per team (Home, Away, Unassigned).</summary>
    ByTeam = 1,
}

/// <summary>Drag interaction kind on a timeline event.</summary>
public enum TimelineDragKind
{
    /// <summary>No drag in progress.</summary>
    None = 0,

    /// <summary>Move entire span.</summary>
    Move = 1,

    /// <summary>Trim start frame (left edge).</summary>
    TrimStart = 2,

    /// <summary>Trim end frame (right edge).</summary>
    TrimEnd = 3,
}

/// <summary>One row lane header on the timeline.</summary>
public sealed class TimelineRowHeader(string key, string titleTh, string titleEn, SolidColorBrush accentBrush, int rowIndex, int subLaneCount, string? titleResourceKey = null) : LocalizedObject
{
    public string Key { get; } = key;
    public string Title => titleResourceKey is not null
        ? Text[titleResourceKey]
        : (Loc.Instance.Language == AppLanguage.Thai ? titleTh : titleEn);
    public SolidColorBrush AccentBrush { get; } = accentBrush;
    public int RowIndex { get; } = rowIndex;
    public int SubLaneCount { get; } = subLaneCount;
}

/// <summary>One rendered/filterable event item on the timeline.</summary>
public sealed class TimelineEventItem
{
    /// <summary>Creates a timeline event item.</summary>
    public TimelineEventItem(
        Event ev,
        CodeButton? button,
        bool isMissing,
        SolidColorBrush colorBrush,
        int rowIndex,
        int subLaneIndex,
        int subLaneCount)
    {
        Event = ev;
        Button = button;
        IsMissing = isMissing;
        ColorBrush = colorBrush;
        RowIndex = rowIndex;
        SubLaneIndex = subLaneIndex;
        SubLaneCount = subLaneCount;
    }

    /// <summary>Underlying stored domain event.</summary>
    public Event Event { get; }

    /// <summary>Resolved historical button definition, if found.</summary>
    public CodeButton? Button { get; }

    /// <summary>True when Span is a single frame (rendered as a pin rather than a bar).</summary>
    public bool IsInstant => Event.Span.Start == Event.Span.End;

    /// <summary>True when event lacks required location or outcome (shown with Missing indicator).</summary>
    public bool IsMissing { get; }

    /// <summary>Template button colour brush.</summary>
    public SolidColorBrush ColorBrush { get; }

    /// <summary>Display label in the active UI language.</summary>
    public string DisplayLabel
    {
        get
        {
            var codeLabel = Button is null
                ? Event.Code
                : (Loc.Instance.Language == AppLanguage.Thai ? Button.LabelTh : Button.LabelEn);
            return Event.Outcome.IsKnown ? $"{codeLabel} [{Event.Outcome.Value}]" : codeLabel;
        }
    }

    /// <summary>AutomationId tied to <see cref="Event.Id"/>.</summary>
    public string AutomationId => AutomationIds.TimelineEvent(Event.Id);

    /// <summary>Assigned row index in the current grouping mode.</summary>
    public int RowIndex { get; internal set; }

    /// <summary>Sub-lane index inside the row for overlapping events.</summary>
    public int SubLaneIndex { get; internal set; }

    /// <summary>Total sub-lanes in the row.</summary>
    public int SubLaneCount { get; internal set; }
}

/// <summary>Code filter or detail option.</summary>
public sealed class TimelineCodeOption(string? code, string? labelTh, string? labelEn) : LocalizedObject
{
    public string? Code { get; } = code;
    public string DisplayName => Code is null
        ? Text[Strings.TimelineFilterAll]
        : (Loc.Instance.Language == AppLanguage.Thai ? $"{labelTh ?? Code} ({Code})" : $"{labelEn ?? Code} ({Code})");
}

/// <summary>Team filter or detail option.</summary>
public sealed class TimelineTeamOption(Guid? teamId, bool isUnassignedChoice, string? teamName) : LocalizedObject
{
    public Guid? TeamId { get; } = teamId;
    public bool IsUnassignedChoice { get; } = isUnassignedChoice;
    public string DisplayName => TeamId is { }
        ? (teamName ?? string.Empty)
        : IsUnassignedChoice
            ? Text[Strings.TagDraftUnassigned]
            : Text[Strings.TimelineFilterAll];
}

/// <summary>Player filter or detail option.</summary>
public sealed class TimelinePlayerOption(Guid? playerId, bool isAllChoice, string? label) : LocalizedObject
{
    public Guid? PlayerId { get; } = playerId;
    public bool IsAllChoice { get; } = isAllChoice;
    public string DisplayName => PlayerId is { }
        ? (label ?? string.Empty)
        : IsAllChoice
            ? Text[Strings.TimelineFilterAll]
            : Text[Strings.TagDraftPlayerOptional];
}

/// <summary>Outcome filter or detail option.</summary>
public sealed class TimelineOutcomeOption(string? outcome, bool isUnknownChoice) : LocalizedObject
{
    public string? Outcome { get; } = outcome;
    public bool IsUnknownChoice { get; } = isUnknownChoice;
    public string DisplayName => !string.IsNullOrEmpty(Outcome)
        ? Outcome
        : IsUnknownChoice
            ? Text[Strings.TimelineOutcomeUnknown]
            : Text[Strings.TimelineFilterAll];
}

/// <summary>Period filter option.</summary>
public sealed class TimelinePeriodOption(int? periodIndex, Period? period) : LocalizedObject
{
    public int? PeriodIndex { get; } = periodIndex;
    public Period? Period { get; } = period;
    public string DisplayName => PeriodIndex is { } idx
        ? Text.Format(Strings.MatchPeriodLabel, idx.ToString(CultureInfo.InvariantCulture))
        : Text[Strings.TimelineFilterAll];
}

/// <summary>In-progress drag/trim state for live preview before committing a single <see cref="EditEventCommand"/> on mouse release.</summary>
public sealed class TimelineDragState
{
    internal TimelineDragState(Guid eventId, TimelineDragKind kind, FrameSpan originalSpan)
    {
        EventId = eventId;
        Kind = kind;
        OriginalSpan = originalSpan;
        PreviewSpan = originalSpan;
    }

    public Guid EventId { get; }
    public TimelineDragKind Kind { get; }
    public FrameSpan OriginalSpan { get; }
    public FrameSpan PreviewSpan { get; internal set; }
}

/// <summary>
/// ViewModel for the Tag workspace Timeline (T10): frame axis, Code/Team grouping with template button colours,
/// instant pins vs ranged bars, playhead tracking, zoom/pan, single-edit drag/trim, detail/context editing, soft delete, and view-only filters.
/// </summary>
public sealed class TimelineViewModel : LocalizedObject, IDisposable
{
    private readonly Action<Guid, Func<Event, Event>> _editEvent;
    private readonly Action<Guid> _deleteEvent;
    private readonly Func<long, Task> _jumpToFrame;
    private readonly TimelineCoordinateMapper _mapper = new(1, 800);

    private VideoInfo? _videoInfo;
    private long _playheadFrame = -1;
    private TimelineGroupMode _groupMode = TimelineGroupMode.ByCode;
    private Match? _match;
    private Team? _homeTeam;
    private Team? _awayTeam;
    private IReadOnlyList<Player> _homePlayers = [];
    private IReadOnlyList<Player> _awayPlayers = [];
    private IReadOnlyList<Period> _periods = [];
    private Guid _activeTemplateId;
    private int _activeTemplateVersion = 1;
    private IReadOnlyList<CodeButton> _activeTemplateButtons = [];
    private IReadOnlyList<Event> _rawEvents = [];
    private IReadOnlyDictionary<(Guid TemplateId, int Version, string Code), CodeButton?> _resolvedButtons =
        new Dictionary<(Guid, int, string), CodeButton?>();

    private TimelineDragState? _activeDrag;
    private Guid? _selectedEventId;
    private TimelineEventItem? _selectedItem;
    private bool _isSyncingSelection;

    private string? _selectedFilterCode;
    private TimelineTeamOption _selectedFilterTeam;
    private TimelinePlayerOption _selectedFilterPlayer;
    private TimelineOutcomeOption _selectedFilterOutcome;
    private TimelinePeriodOption _selectedFilterPeriod;
    private bool _filterMissingOnly;

    private TimelineCodeOption? _selectedDetailCode;
    private TimelineTeamOption? _selectedDetailTeam;
    private TimelinePlayerOption? _selectedDetailPlayer;
    private TimelineOutcomeOption? _selectedDetailOutcome;
    private bool _disposed;

    /// <summary>Creates the Timeline ViewModel.</summary>
    public TimelineViewModel(Action<Guid, Func<Event, Event>> editEvent, Action<Guid> deleteEvent, Func<long, Task> jumpToFrame)
    {
        _editEvent = editEvent ?? throw new ArgumentNullException(nameof(editEvent));
        _deleteEvent = deleteEvent ?? throw new ArgumentNullException(nameof(deleteEvent));
        _jumpToFrame = jumpToFrame ?? throw new ArgumentNullException(nameof(jumpToFrame));

        _selectedFilterTeam = new TimelineTeamOption(null, isUnassignedChoice: false, null);
        _selectedFilterPlayer = new TimelinePlayerOption(null, isAllChoice: true, null);
        _selectedFilterOutcome = new TimelineOutcomeOption(null, isUnknownChoice: false);
        _selectedFilterPeriod = new TimelinePeriodOption(null, null);

        FilterCodeOptions.Add(new TimelineCodeOption(null, null, null));
        FilterTeamOptions.Add(_selectedFilterTeam);
        FilterPlayerOptions.Add(_selectedFilterPlayer);
        FilterOutcomeOptions.Add(_selectedFilterOutcome);
        FilterPeriodOptions.Add(_selectedFilterPeriod);

        SetGroupByCodeCommand = new RelayCommand(_ => GroupMode = TimelineGroupMode.ByCode);
        SetGroupByTeamCommand = new RelayCommand(_ => GroupMode = TimelineGroupMode.ByTeam);
        ZoomInCommand = new RelayCommand(_ => ZoomAt(_mapper.Zoom * 1.4, _mapper.ViewportWidth * 0.5));
        ZoomOutCommand = new RelayCommand(_ => ZoomAt(_mapper.Zoom / 1.4, _mapper.ViewportWidth * 0.5));
        ZoomFitCommand = new RelayCommand(_ => SetZoom(1.0));
        ClearFiltersCommand = new RelayCommand(_ => ClearFilters());
        DeleteSelectedCommand = new RelayCommand(_ => DeleteSelected(), _ => HasSelection);
        JumpToSelectedCommand = new RelayCommand(_ =>
        {
            if (_selectedItem is { } item) _ = _jumpToFrame(item.Event.Span.Start);
        }, _ => HasSelection);
    }

    /// <summary>Raised when canvas visual state (zoom, scroll, playhead, selection, drag preview) needs repaint without layout change.</summary>
    public event EventHandler? VisualInvalidated;

    /// <summary>Raised when timeline rows changed and canvas measure height needs updating.</summary>
    public event EventHandler? LayoutInvalidated;

    /// <summary>Coordinate mapper shared with the timeline track canvas.</summary>
    public TimelineCoordinateMapper Mapper => _mapper;

    /// <summary>Active video info for frame axis &amp; mm:ss ticks.</summary>
    public VideoInfo? VideoInfo => _videoInfo;

    /// <summary>Whether a video is currently open for the timeline.</summary>
    public bool HasVideo => _videoInfo is not null && _videoInfo.FrameCount > 0;

    /// <summary>Current playhead frame tracking <c>VideoSurface.PresentedFrame</c>.</summary>
    public long PlayheadFrame
    {
        get => _playheadFrame;
        private set
        {
            if (SetProperty(ref _playheadFrame, value))
            {
                VisualInvalidated?.Invoke(this, EventArgs.Empty);
            }
        }
    }

    /// <summary>Row grouping mode (<see cref="TimelineGroupMode.ByCode"/> or <see cref="TimelineGroupMode.ByTeam"/>).</summary>
    public TimelineGroupMode GroupMode
    {
        get => _groupMode;
        set
        {
            if (SetProperty(ref _groupMode, value))
            {
                OnPropertyChanged(nameof(IsByCodeMode));
                OnPropertyChanged(nameof(IsByTeamMode));
                RebuildFilteredItemsAndRows();
            }
        }
    }

    public bool IsByCodeMode => _groupMode == TimelineGroupMode.ByCode;
    public bool IsByTeamMode => _groupMode == TimelineGroupMode.ByTeam;

    /// <summary>All non-deleted events for the active video (before view-only filtering).</summary>
    public IReadOnlyList<TimelineEventItem> AllItems { get; private set; } = [];

    /// <summary>Filtered events currently shown on the timeline, sorted by <see cref="FrameSpan.Start"/>.</summary>
    public IReadOnlyList<TimelineEventItem> FilteredItems { get; private set; } = [];

    /// <summary>Current row headers in vertical order.</summary>
    public IReadOnlyList<TimelineRowHeader> Rows { get; private set; } = [];

    /// <summary>Current active drag preview, or null.</summary>
    public TimelineDragState? ActiveDrag => _activeDrag;

    /// <summary>Selected event id, if any.</summary>
    public Guid? SelectedEventId => _selectedEventId;

    /// <summary>Selected timeline item, if any.</summary>
    public TimelineEventItem? SelectedItem
    {
        get => _selectedItem;
        private set
        {
            if (SetProperty(ref _selectedItem, value))
            {
                _selectedEventId = value?.Event.Id;
                OnPropertyChanged(nameof(SelectedEventId));
                OnPropertyChanged(nameof(HasSelection));
                OnPropertyChanged(nameof(SelectedEventSummary));
                DeleteSelectedCommand.RaiseCanExecuteChanged();
                JumpToSelectedCommand.RaiseCanExecuteChanged();
                SyncDetailEditors();
                VisualInvalidated?.Invoke(this, EventArgs.Empty);
            }
        }
    }

    public bool HasSelection => _selectedItem is not null;

    public string SelectedEventSummary
    {
        get
        {
            if (_selectedItem is not { } item) return string.Empty;
            var ev = item.Event;
            var spanText = ev.Span.Start == ev.Span.End
                ? ev.Span.Start.ToString(CultureInfo.InvariantCulture)
                : $"{ev.Span.Start}..{ev.Span.End}";
            var time = Timecode.FrameTime(ev.Span.Start, _videoInfo);
            var timeText = time is { } ts
                ? string.Create(CultureInfo.InvariantCulture, $"{(long)Math.Floor(ts.TotalMinutes):00}:{ts.Seconds:00}")
                : "--:--";
            var missingTag = item.IsMissing ? $" [{Text[Strings.TimelineMissingBadge]}]" : string.Empty;
            return $"{item.DisplayLabel} @ {timeText} (#{spanText}){missingTag}";
        }
    }

    public string EventCountText => Text.Format(
        Strings.TimelineEventCount,
        FilteredItems.Count.ToString(CultureInfo.InvariantCulture),
        AllItems.Count.ToString(CultureInfo.InvariantCulture));

    public string ZoomText => string.Create(CultureInfo.InvariantCulture, $"{_mapper.Zoom:0.#}×");

    public double ScrollOffsetPx
    {
        get => _mapper.ScrollOffsetPx;
        set
        {
            var prev = _mapper.ScrollOffsetPx;
            _mapper.SetScrollOffset(value);
            if (Math.Abs(_mapper.ScrollOffsetPx - prev) > 1e-6)
            {
                OnPropertyChanged(nameof(ScrollOffsetPx));
                VisualInvalidated?.Invoke(this, EventArgs.Empty);
            }
        }
    }

    public double MaxScrollOffsetPx => _mapper.MaxScrollOffsetPx;
    public double ViewportWidth => _mapper.ViewportWidth;

    // --- Filter properties (view-only) ---
    public ObservableCollection<TimelineCodeOption> FilterCodeOptions { get; } = [];
    public ObservableCollection<TimelineTeamOption> FilterTeamOptions { get; } = [];
    public ObservableCollection<TimelinePlayerOption> FilterPlayerOptions { get; } = [];
    public ObservableCollection<TimelineOutcomeOption> FilterOutcomeOptions { get; } = [];
    public ObservableCollection<TimelinePeriodOption> FilterPeriodOptions { get; } = [];

    public string? SelectedFilterCode
    {
        get => _selectedFilterCode;
        set
        {
            if (!string.Equals(_selectedFilterCode, value, StringComparison.Ordinal))
            {
                _selectedFilterCode = value;
                OnPropertyChanged(nameof(SelectedFilterCode));
                OnPropertyChanged(nameof(SelectedFilterCodeOption));
                RebuildFilteredItemsAndRows();
            }
        }
    }

    public TimelineCodeOption? SelectedFilterCodeOption
    {
        get => FilterCodeOptions.FirstOrDefault(o => string.Equals(o.Code, _selectedFilterCode, StringComparison.Ordinal)) ?? FilterCodeOptions.FirstOrDefault();
        set
        {
            var next = value?.Code;
            if (!string.Equals(_selectedFilterCode, next, StringComparison.Ordinal))
            {
                _selectedFilterCode = next;
                OnPropertyChanged(nameof(SelectedFilterCode));
                OnPropertyChanged(nameof(SelectedFilterCodeOption));
                RebuildFilteredItemsAndRows();
            }
        }
    }

    public TimelineTeamOption SelectedFilterTeam
    {
        get => _selectedFilterTeam;
        set
        {
            if (value is not null && !ReferenceEquals(_selectedFilterTeam, value))
            {
                _selectedFilterTeam = value;
                OnPropertyChanged(nameof(SelectedFilterTeam));
                RebuildFilteredItemsAndRows();
            }
        }
    }

    public TimelinePlayerOption SelectedFilterPlayer
    {
        get => _selectedFilterPlayer;
        set
        {
            if (value is not null && !ReferenceEquals(_selectedFilterPlayer, value))
            {
                _selectedFilterPlayer = value;
                OnPropertyChanged(nameof(SelectedFilterPlayer));
                RebuildFilteredItemsAndRows();
            }
        }
    }

    public TimelineOutcomeOption SelectedFilterOutcome
    {
        get => _selectedFilterOutcome;
        set
        {
            if (value is not null && !ReferenceEquals(_selectedFilterOutcome, value))
            {
                _selectedFilterOutcome = value;
                OnPropertyChanged(nameof(SelectedFilterOutcome));
                RebuildFilteredItemsAndRows();
            }
        }
    }

    public TimelinePeriodOption SelectedFilterPeriod
    {
        get => _selectedFilterPeriod;
        set
        {
            if (value is not null && !ReferenceEquals(_selectedFilterPeriod, value))
            {
                _selectedFilterPeriod = value;
                OnPropertyChanged(nameof(SelectedFilterPeriod));
                RebuildFilteredItemsAndRows();
            }
        }
    }

    public bool FilterMissingOnly
    {
        get => _filterMissingOnly;
        set
        {
            if (SetProperty(ref _filterMissingOnly, value))
            {
                RebuildFilteredItemsAndRows();
            }
        }
    }

    // --- Detail editor properties ---
    public ObservableCollection<TimelineCodeOption> DetailCodeOptions { get; } = [];
    public ObservableCollection<TimelineTeamOption> DetailTeamOptions { get; } = [];
    public ObservableCollection<TimelinePlayerOption> DetailPlayerOptions { get; } = [];
    public ObservableCollection<TimelineOutcomeOption> DetailOutcomeOptions { get; } = [];

    public TimelineCodeOption? SelectedDetailCode
    {
        get => _selectedDetailCode;
        set
        {
            if (SetProperty(ref _selectedDetailCode, value) && !_isSyncingSelection && value?.Code is { } code)
            {
                SetSelectedEventCode(code);
            }
        }
    }

    public TimelineTeamOption? SelectedDetailTeam
    {
        get => _selectedDetailTeam;
        set
        {
            if (SetProperty(ref _selectedDetailTeam, value) && !_isSyncingSelection && value is not null)
            {
                SetSelectedEventTeam(value.TeamId);
            }
        }
    }

    public TimelinePlayerOption? SelectedDetailPlayer
    {
        get => _selectedDetailPlayer;
        set
        {
            if (SetProperty(ref _selectedDetailPlayer, value) && !_isSyncingSelection && value is not null)
            {
                SetSelectedEventPlayer(value.PlayerId);
            }
        }
    }

    public TimelineOutcomeOption? SelectedDetailOutcome
    {
        get => _selectedDetailOutcome;
        set
        {
            if (SetProperty(ref _selectedDetailOutcome, value) && !_isSyncingSelection && value is not null)
            {
                SetSelectedEventOutcome(value.Outcome);
            }
        }
    }

    public RelayCommand SetGroupByCodeCommand { get; }
    public RelayCommand SetGroupByTeamCommand { get; }
    public RelayCommand ZoomInCommand { get; }
    public RelayCommand ZoomOutCommand { get; }
    public RelayCommand ZoomFitCommand { get; }
    public RelayCommand ClearFiltersCommand { get; }
    public RelayCommand DeleteSelectedCommand { get; }
    public RelayCommand JumpToSelectedCommand { get; }

    /// <summary>Updates playhead from <c>VideoSurface.PresentedFrame</c>.</summary>
    public void UpdatePlayhead(long presentedFrame) => PlayheadFrame = presentedFrame;

    /// <summary>Updates video metadata and resizes the frame axis.</summary>
    public void UpdateVideo(VideoInfo? info, long presentedFrame)
    {
        var changedVideo = !string.Equals(_videoInfo?.VideoId, info?.VideoId, StringComparison.Ordinal)
                           || _videoInfo?.FrameCount != info?.FrameCount;
        _videoInfo = info;
        _mapper.SetFrameCount(info?.FrameCount ?? 0);
        if (changedVideo)
        {
            _mapper.SetZoom(1.0);
            _mapper.SetScrollOffset(0.0);
            RebuildItemsFromSnapshot();
            RaiseScrollAndZoom();
        }

        PlayheadFrame = presentedFrame;
        OnPropertyChanged(nameof(HasVideo));
        OnPropertyChanged(nameof(VideoInfo));
        VisualInvalidated?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Applies the latest store snapshot to the timeline.</summary>
    public void ApplyData(
        VideoInfo? videoInfo,
        long presentedFrame,
        Match? match,
        Team? homeTeam,
        Team? awayTeam,
        IReadOnlyList<Player> homePlayers,
        IReadOnlyList<Player> awayPlayers,
        IReadOnlyList<Period> periods,
        Guid activeTemplateId,
        int activeTemplateVersion,
        IReadOnlyList<CodeButton> activeTemplateButtons,
        IReadOnlyList<Event> events,
        IReadOnlyDictionary<(Guid TemplateId, int Version, string Code), CodeButton?> resolvedButtons)
    {
        _videoInfo = videoInfo;
        _mapper.SetFrameCount(videoInfo?.FrameCount ?? 0);
        _match = match;
        _homeTeam = homeTeam;
        _awayTeam = awayTeam;
        _homePlayers = homePlayers;
        _awayPlayers = awayPlayers;
        _periods = periods;
        _activeTemplateId = activeTemplateId;
        _activeTemplateVersion = activeTemplateVersion;
        _activeTemplateButtons = activeTemplateButtons;
        _rawEvents = events;
        _resolvedButtons = resolvedButtons;
        _playheadFrame = presentedFrame;

        RebuildFilterOptions();
        RebuildItemsFromSnapshot();
        OnPropertyChanged(nameof(HasVideo));
        OnPropertyChanged(nameof(PlayheadFrame));
        RaiseScrollAndZoom();
        VisualInvalidated?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Updates the active template buttons (used to resolve colours and code options immediately on template switch).</summary>
    public void UpdateActiveTemplate(Guid templateId, int templateVersion, IReadOnlyList<CodeButton> buttons)
    {
        _activeTemplateId = templateId;
        _activeTemplateVersion = templateVersion;
        _activeTemplateButtons = buttons;
        RebuildFilterOptions();
        RebuildItemsFromSnapshot();
        VisualInvalidated?.Invoke(this, EventArgs.Empty);
    }

    public void SetViewportWidth(double width)
    {
        _mapper.SetViewportWidth(width);
        RaiseScrollAndZoom();
        VisualInvalidated?.Invoke(this, EventArgs.Empty);
    }

    public void SetZoom(double zoom)
    {
        _mapper.SetZoom(zoom);
        RaiseScrollAndZoom();
        VisualInvalidated?.Invoke(this, EventArgs.Empty);
    }

    public void ZoomAt(double newZoom, double anchorViewportX)
    {
        _mapper.ZoomAt(newZoom, anchorViewportX);
        RaiseScrollAndZoom();
        VisualInvalidated?.Invoke(this, EventArgs.Empty);
    }

    public void PanBy(double deltaPx)
    {
        var prev = _mapper.ScrollOffsetPx;
        _mapper.PanBy(deltaPx);
        if (Math.Abs(_mapper.ScrollOffsetPx - prev) > 1e-6)
        {
            OnPropertyChanged(nameof(ScrollOffsetPx));
            VisualInvalidated?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>Selects an event without jumping video.</summary>
    public void SelectEvent(Guid? eventId)
    {
        SelectedItem = eventId is { } id
            ? FilteredItems.FirstOrDefault(i => i.Event.Id == id) ?? AllItems.FirstOrDefault(i => i.Event.Id == id)
            : null;
    }

    /// <summary>Jumps video to <paramref name="frame"/>.</summary>
    public Task JumpToFrameAsync(long frame) => _jumpToFrame(frame);

    /// <summary>Selects an event item and jumps video to its <see cref="FrameSpan.Start"/>.</summary>
    public Task SelectAndJumpToEventAsync(TimelineEventItem item)
    {
        ArgumentNullException.ThrowIfNull(item);
        SelectedItem = item;
        return _jumpToFrame(item.Event.Span.Start);
    }

    /// <summary>Starts a move/trim drag operation on <paramref name="eventId"/>.</summary>
    public void BeginDrag(Guid eventId, TimelineDragKind kind)
    {
        if (kind == TimelineDragKind.None) return;
        var item = AllItems.FirstOrDefault(i => i.Event.Id == eventId);
        if (item is null) return;
        SelectedItem = item;
        _activeDrag = new TimelineDragState(eventId, kind, item.Event.Span);
        VisualInvalidated?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Updates the live drag preview span (clamped to video bounds and Start &lt;= End; no Storage write).</summary>
    public void UpdateDrag(long deltaFrames)
    {
        if (_activeDrag is null) return;
        _activeDrag.PreviewSpan = _activeDrag.Kind switch
        {
            TimelineDragKind.Move => _mapper.MoveSpan(_activeDrag.OriginalSpan, deltaFrames),
            TimelineDragKind.TrimStart => _mapper.TrimStart(_activeDrag.OriginalSpan, deltaFrames),
            TimelineDragKind.TrimEnd => _mapper.TrimEnd(_activeDrag.OriginalSpan, deltaFrames),
            _ => _activeDrag.OriginalSpan,
        };
        VisualInvalidated?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Ends the drag and emits ONE <see cref="EditEventCommand"/> iff the span changed.</summary>
    public void CommitDrag()
    {
        var drag = _activeDrag;
        _activeDrag = null;
        if (drag is null) return;

        if (drag.PreviewSpan != drag.OriginalSpan)
        {
            var item = AllItems.FirstOrDefault(i => i.Event.Id == drag.EventId);
            if (item is not null)
            {
                var span = drag.PreviewSpan;
                _editEvent(item.Event.Id, e => e with { Span = span });
                return;
            }
        }

        VisualInvalidated?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Cancels an in-progress drag without mutating storage.</summary>
    public void CancelDrag()
    {
        if (_activeDrag is null) return;
        _activeDrag = null;
        VisualInvalidated?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Edits the selected event's Code via Storage.</summary>
    public void SetSelectedEventCode(string newCode)
    {
        if (_selectedItem is null || string.IsNullOrWhiteSpace(newCode)) return;
        var ev = _selectedItem.Event;
        var matchesActive = _activeTemplateButtons.Any(b => string.Equals(b.Code, newCode, StringComparison.Ordinal));
        var nextTemplateId = matchesActive && _activeTemplateId != Guid.Empty ? _activeTemplateId : ev.TemplateId;
        var nextTemplateVer = matchesActive && _activeTemplateId != Guid.Empty ? _activeTemplateVersion : ev.TemplateVersion;
        if (string.Equals(ev.Code, newCode, StringComparison.Ordinal) && nextTemplateId == ev.TemplateId && nextTemplateVer == ev.TemplateVersion)
        {
            return;
        }

        _editEvent(ev.Id, e => e with { Code = newCode, TemplateId = nextTemplateId, TemplateVersion = nextTemplateVer });
    }

    /// <summary>Edits the selected event's Team via Storage.</summary>
    public void SetSelectedEventTeam(Guid? teamId)
    {
        if (_selectedItem is null) return;
        var ev = _selectedItem.Event;
        var currentTeam = ev.TeamId.IsKnown ? ev.TeamId.Value : (Guid?)null;
        if (currentTeam == teamId) return;

        var nextTeam = teamId is { } tid ? Known.Of(tid) : Known.Unknown<Guid>(UnknownReason.NotTagged);
        _editEvent(ev.Id, e =>
        {
            // The player is checked against the newest stored event (it may have been changed since this snapshot).
            var nextPlayer = e.PlayerId;
            if (e.PlayerId.IsKnown)
            {
                var belongsToNewTeam = teamId is { } t &&
                    ((_homeTeam?.Id == t && _homePlayers.Any(p => p.Id == e.PlayerId.Value))
                     || (_awayTeam?.Id == t && _awayPlayers.Any(p => p.Id == e.PlayerId.Value)));
                if (!belongsToNewTeam)
                {
                    nextPlayer = Known.Unknown<Guid>(UnknownReason.NotTagged);
                }
            }

            return e with { TeamId = nextTeam, PlayerId = nextPlayer };
        });
    }

    /// <summary>Edits the selected event's Player via Storage.</summary>
    public void SetSelectedEventPlayer(Guid? playerId)
    {
        if (_selectedItem is null) return;
        var ev = _selectedItem.Event;
        var currentPlayer = ev.PlayerId.IsKnown ? ev.PlayerId.Value : (Guid?)null;
        if (currentPlayer == playerId) return;

        var nextPlayer = playerId is { } pid ? Known.Of(pid) : Known.Unknown<Guid>(UnknownReason.NotTagged);
        _editEvent(ev.Id, e => e with { PlayerId = nextPlayer });
    }

    /// <summary>Edits the selected event's Outcome via Storage.</summary>
    public void SetSelectedEventOutcome(string? outcome)
    {
        if (_selectedItem is null) return;
        var ev = _selectedItem.Event;
        var currentOutcome = ev.Outcome.IsKnown ? ev.Outcome.Value : null;
        if (string.Equals(currentOutcome, outcome, StringComparison.Ordinal)) return;

        var nextOutcome = string.IsNullOrEmpty(outcome)
            ? Known.Unknown<string>(UnknownReason.NotTagged)
            : Known.Of(outcome);
        _editEvent(ev.Id, e => e with { Outcome = nextOutcome });
    }

    /// <summary>Soft-deletes the selected event via Storage.</summary>
    public void DeleteSelected()
    {
        if (_selectedItem is null) return;
        _deleteEvent(_selectedItem.Event.Id);
    }

    /// <summary>Clears all view-only filters.</summary>
    public void ClearFilters()
    {
        _selectedFilterCode = null;
        _selectedFilterTeam = FilterTeamOptions[0];
        _selectedFilterPlayer = FilterPlayerOptions[0];
        _selectedFilterOutcome = FilterOutcomeOptions[0];
        _selectedFilterPeriod = FilterPeriodOptions[0];
        _filterMissingOnly = false;
        OnPropertyChanged(nameof(SelectedFilterCode));
        OnPropertyChanged(nameof(SelectedFilterCodeOption));
        OnPropertyChanged(nameof(SelectedFilterTeam));
        OnPropertyChanged(nameof(SelectedFilterPlayer));
        OnPropertyChanged(nameof(SelectedFilterOutcome));
        OnPropertyChanged(nameof(SelectedFilterPeriod));
        OnPropertyChanged(nameof(FilterMissingOnly));
        RebuildFilteredItemsAndRows();
    }

    /// <summary>Gets available code options for a given event (for context menu).</summary>
    public IReadOnlyList<TimelineCodeOption> GetEditableCodes(TimelineEventItem item)
    {
        var list = new List<TimelineCodeOption>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var btn in _activeTemplateButtons)
        {
            if (seen.Add(btn.Code)) list.Add(new TimelineCodeOption(btn.Code, btn.LabelTh, btn.LabelEn));
        }

        if (seen.Add(item.Event.Code))
        {
            list.Add(new TimelineCodeOption(item.Event.Code, item.Button?.LabelTh, item.Button?.LabelEn));
        }

        return list;
    }

    /// <summary>Gets available team options for a given event (for context menu).</summary>
    public IReadOnlyList<TimelineTeamOption> GetEditableTeams()
    {
        var list = new List<TimelineTeamOption>
        {
            new(null, isUnassignedChoice: true, null),
        };
        if (_homeTeam is not null && !IsPlaceholderMatch)
        {
            list.Add(new TimelineTeamOption(_homeTeam.Id, false, _homeTeam.Name));
        }

        if (_awayTeam is not null && !IsPlaceholderMatch)
        {
            list.Add(new TimelineTeamOption(_awayTeam.Id, false, _awayTeam.Name));
        }

        return list;
    }

    /// <summary>Gets available player options for a given event (for context menu / detail panel).</summary>
    public IReadOnlyList<TimelinePlayerOption> GetEditablePlayers(TimelineEventItem item)
    {
        var list = new List<TimelinePlayerOption> { new(null, isAllChoice: false, null) };
        IEnumerable<Player> players;
        if (item.Event.TeamId.IsKnown && _homeTeam is not null && item.Event.TeamId.Value == _homeTeam.Id)
        {
            players = _homePlayers;
        }
        else if (item.Event.TeamId.IsKnown && _awayTeam is not null && item.Event.TeamId.Value == _awayTeam.Id)
        {
            players = _awayPlayers;
        }
        else
        {
            players = _homePlayers.Concat(_awayPlayers);
        }

        foreach (var p in players)
        {
            var label = p.ShirtNumber.IsKnown
                ? string.Create(CultureInfo.InvariantCulture, $"#{p.ShirtNumber.Value} {p.DisplayName}")
                : p.DisplayName;
            list.Add(new TimelinePlayerOption(p.Id, false, label));
        }

        return list;
    }

    /// <summary>Gets available outcome options for a given event (for context menu / detail panel).</summary>
    public IReadOnlyList<TimelineOutcomeOption> GetEditableOutcomes(TimelineEventItem item)
    {
        var list = new List<TimelineOutcomeOption> { new(null, isUnknownChoice: true) };
        var outcomes = item.Button?.Outcomes
                       ?? _activeTemplateButtons.FirstOrDefault(b => string.Equals(b.Code, item.Event.Code, StringComparison.Ordinal))?.Outcomes
                       ?? [];
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var o in outcomes)
        {
            if (seen.Add(o)) list.Add(new TimelineOutcomeOption(o, false));
        }

        if (item.Event.Outcome.IsKnown && seen.Add(item.Event.Outcome.Value))
        {
            list.Add(new TimelineOutcomeOption(item.Event.Outcome.Value, false));
        }

        return list;
    }

    /// <inheritdoc/>
    public void Dispose() => _disposed = true;

    protected override void OnLanguageChanged()
    {
        if (_disposed) return;
        base.OnLanguageChanged();
    }

    private bool IsPlaceholderMatch => ActiveMatchResolver.IsPlaceholder(_match);

    private void RebuildFilterOptions()
    {
        var prevCode = _selectedFilterCode;
        var prevTeamId = _selectedFilterTeam.TeamId;
        var prevUnassigned = _selectedFilterTeam.IsUnassignedChoice;
        var prevPlayerId = _selectedFilterPlayer.PlayerId;
        var prevOutcome = _selectedFilterOutcome.Outcome;
        var prevUnknownOutcome = _selectedFilterOutcome.IsUnknownChoice;
        var prevPeriodIdx = _selectedFilterPeriod.PeriodIndex;

        FilterCodeOptions.Clear();
        FilterCodeOptions.Add(new TimelineCodeOption(null, null, null));
        var seenCodes = new HashSet<string>(StringComparer.Ordinal);
        foreach (var b in _activeTemplateButtons)
        {
            if (seenCodes.Add(b.Code)) FilterCodeOptions.Add(new TimelineCodeOption(b.Code, b.LabelTh, b.LabelEn));
        }

        foreach (var ev in _rawEvents)
        {
            if (seenCodes.Add(ev.Code))
            {
                _resolvedButtons.TryGetValue((ev.TemplateId, ev.TemplateVersion, ev.Code), out var resolved);
                FilterCodeOptions.Add(new TimelineCodeOption(ev.Code, resolved?.LabelTh, resolved?.LabelEn));
            }
        }

        _selectedFilterCode = prevCode is not null && seenCodes.Contains(prevCode) ? prevCode : null;
        OnPropertyChanged(nameof(SelectedFilterCode));
        OnPropertyChanged(nameof(SelectedFilterCodeOption));

        FilterTeamOptions.Clear();
        var allTeam = new TimelineTeamOption(null, false, null);
        var unassignedTeam = new TimelineTeamOption(null, true, null);
        FilterTeamOptions.Add(allTeam);
        FilterTeamOptions.Add(unassignedTeam);
        if (_homeTeam is not null && !IsPlaceholderMatch) FilterTeamOptions.Add(new TimelineTeamOption(_homeTeam.Id, false, _homeTeam.Name));
        if (_awayTeam is not null && !IsPlaceholderMatch) FilterTeamOptions.Add(new TimelineTeamOption(_awayTeam.Id, false, _awayTeam.Name));
        _selectedFilterTeam = prevUnassigned
            ? unassignedTeam
            : (prevTeamId is { } tid ? FilterTeamOptions.FirstOrDefault(t => t.TeamId == tid) : null) ?? allTeam;
        OnPropertyChanged(nameof(SelectedFilterTeam));

        FilterPlayerOptions.Clear();
        var allPlayer = new TimelinePlayerOption(null, isAllChoice: true, null);
        FilterPlayerOptions.Add(allPlayer);
        foreach (var p in _homePlayers.Concat(_awayPlayers))
        {
            var label = p.ShirtNumber.IsKnown
                ? string.Create(CultureInfo.InvariantCulture, $"#{p.ShirtNumber.Value} {p.DisplayName}")
                : p.DisplayName;
            FilterPlayerOptions.Add(new TimelinePlayerOption(p.Id, false, label));
        }

        _selectedFilterPlayer = (prevPlayerId is { } pid ? FilterPlayerOptions.FirstOrDefault(p => p.PlayerId == pid) : null) ?? allPlayer;
        OnPropertyChanged(nameof(SelectedFilterPlayer));

        FilterOutcomeOptions.Clear();
        var allOutcome = new TimelineOutcomeOption(null, false);
        var unknownOutcome = new TimelineOutcomeOption(null, true);
        FilterOutcomeOptions.Add(allOutcome);
        FilterOutcomeOptions.Add(unknownOutcome);
        var seenOutcomes = new HashSet<string>(StringComparer.Ordinal);
        foreach (var b in _activeTemplateButtons)
        {
            foreach (var o in b.Outcomes)
            {
                if (seenOutcomes.Add(o)) FilterOutcomeOptions.Add(new TimelineOutcomeOption(o, false));
            }
        }

        foreach (var ev in _rawEvents)
        {
            if (ev.Outcome.IsKnown && seenOutcomes.Add(ev.Outcome.Value))
            {
                FilterOutcomeOptions.Add(new TimelineOutcomeOption(ev.Outcome.Value, false));
            }
        }

        _selectedFilterOutcome = prevUnknownOutcome
            ? unknownOutcome
            : (prevOutcome is not null ? FilterOutcomeOptions.FirstOrDefault(o => string.Equals(o.Outcome, prevOutcome, StringComparison.Ordinal)) : null) ?? allOutcome;
        OnPropertyChanged(nameof(SelectedFilterOutcome));

        FilterPeriodOptions.Clear();
        var allPeriod = new TimelinePeriodOption(null, null);
        FilterPeriodOptions.Add(allPeriod);
        foreach (var period in _periods)
        {
            FilterPeriodOptions.Add(new TimelinePeriodOption(period.Index, period));
        }

        _selectedFilterPeriod = (prevPeriodIdx is { } pidx ? FilterPeriodOptions.FirstOrDefault(p => p.PeriodIndex == pidx) : null) ?? allPeriod;
        OnPropertyChanged(nameof(SelectedFilterPeriod));
    }

    private void RebuildItemsFromSnapshot()
    {
        VideoId? activeVideoId = _videoInfo?.VideoId is { } hex && VideoId.TryParse(hex, out var parsed) ? parsed : null;
        var items = new List<TimelineEventItem>(_rawEvents.Count);
        foreach (var ev in _rawEvents)
        {
            if (ev.IsDeleted) continue;
            if (activeVideoId is { } vid && ev.VideoId != vid) continue;

            _resolvedButtons.TryGetValue((ev.TemplateId, ev.TemplateVersion, ev.Code), out var btn);
            var isMissing = ProjectStore.IsEventMissingData(ev, btn);
            var brush = TimelineButtonPalette.BrushForCode(ev.Code, _activeTemplateButtons);
            items.Add(new TimelineEventItem(ev, btn, isMissing, brush, 0, 0, 1));
        }

        items.Sort((a, b) =>
        {
            var cmp = a.Event.Span.Start.CompareTo(b.Event.Span.Start);
            return cmp != 0 ? cmp : a.Event.Id.CompareTo(b.Event.Id);
        });
        AllItems = items;
        OnPropertyChanged(nameof(AllItems));

        RebuildFilteredItemsAndRows();

        if (_selectedEventId is { } sid)
        {
            SelectedItem = AllItems.FirstOrDefault(i => i.Event.Id == sid);
        }
    }

    private void RebuildFilteredItemsAndRows()
    {
        var period = _selectedFilterPeriod.Period;
        var filtered = new List<TimelineEventItem>(AllItems.Count);
        foreach (var item in AllItems)
        {
            var ev = item.Event;
            if (!string.IsNullOrEmpty(_selectedFilterCode) && !string.Equals(ev.Code, _selectedFilterCode, StringComparison.Ordinal))
                continue;

            if (_selectedFilterTeam.IsUnassignedChoice)
            {
                if (ev.TeamId.IsKnown) continue;
            }
            else if (_selectedFilterTeam.TeamId is { } tid)
            {
                if (!ev.TeamId.IsKnown || ev.TeamId.Value != tid) continue;
            }

            if (_selectedFilterPlayer.PlayerId is { } pid)
            {
                if (!ev.PlayerId.IsKnown || ev.PlayerId.Value != pid) continue;
            }

            if (_selectedFilterOutcome.IsUnknownChoice)
            {
                if (ev.Outcome.IsKnown) continue;
            }
            else if (!string.IsNullOrEmpty(_selectedFilterOutcome.Outcome))
            {
                if (!ev.Outcome.IsKnown || !string.Equals(ev.Outcome.Value, _selectedFilterOutcome.Outcome, StringComparison.Ordinal))
                    continue;
            }

            if (period is not null)
            {
                if (ev.VideoId != period.VideoId) continue;
                if (period.Span.Start.IsKnown && ev.Span.End < period.Span.Start.Value) continue;
                if (period.Span.End.IsKnown && ev.Span.Start > period.Span.End.Value) continue;
            }

            if (_filterMissingOnly && !item.IsMissing) continue;

            filtered.Add(item);
        }

        Rows = _groupMode == TimelineGroupMode.ByCode
            ? AssignByCodeRows(filtered)
            : AssignByTeamRows(filtered);
        OnPropertyChanged(nameof(Rows));

        FilteredItems = filtered;
        OnPropertyChanged(nameof(FilteredItems));
        OnPropertyChanged(nameof(EventCountText));
        LayoutInvalidated?.Invoke(this, EventArgs.Empty);
        VisualInvalidated?.Invoke(this, EventArgs.Empty);
    }

    private List<TimelineRowHeader> AssignByCodeRows(List<TimelineEventItem> filtered)
    {
        var rowIndexByCode = new Dictionary<string, int>(StringComparer.Ordinal);
        var tempRows = new List<(string Key, string TitleTh, string TitleEn, SolidColorBrush Brush)>();

        foreach (var btn in _activeTemplateButtons)
        {
            if (!string.IsNullOrEmpty(_selectedFilterCode) && !string.Equals(btn.Code, _selectedFilterCode, StringComparison.Ordinal))
                continue;
            if (rowIndexByCode.ContainsKey(btn.Code)) continue;

            rowIndexByCode[btn.Code] = tempRows.Count;
            tempRows.Add((btn.Code, btn.LabelTh, btn.LabelEn, TimelineButtonPalette.BrushForCode(btn.Code, _activeTemplateButtons)));
        }

        foreach (var item in filtered)
        {
            if (!rowIndexByCode.TryGetValue(item.Event.Code, out var rowIndex))
            {
                rowIndex = tempRows.Count;
                rowIndexByCode[item.Event.Code] = rowIndex;
                var titleTh = item.Button?.LabelTh ?? item.Event.Code;
                var titleEn = item.Button?.LabelEn ?? item.Event.Code;
                tempRows.Add((item.Event.Code, titleTh, titleEn, item.ColorBrush));
            }

            item.RowIndex = rowIndex;
        }

        var laneCounts = AssignSubLanes(filtered, tempRows.Count);
        var rows = new List<TimelineRowHeader>(tempRows.Count);
        for (var i = 0; i < tempRows.Count; i++)
        {
            rows.Add(new TimelineRowHeader(tempRows[i].Key, tempRows[i].TitleTh, tempRows[i].TitleEn, tempRows[i].Brush, i, laneCounts[i]));
        }

        return rows;
    }

    private List<TimelineRowHeader> AssignByTeamRows(List<TimelineEventItem> filtered)
    {
        var tempRows = new List<(string Key, string TitleTh, string TitleEn, string? ResourceKey, SolidColorBrush Brush)>();
        var homeIdx = -1;
        var awayIdx = -1;

        if (_homeTeam is not null && !IsPlaceholderMatch)
        {
            homeIdx = tempRows.Count;
            var brush = TeamRowBrush(_homeTeam.KitPrimary, "Team.A");
            tempRows.Add((_homeTeam.Id.ToString("D"), _homeTeam.Name, _homeTeam.Name, null, brush));
        }

        if (_awayTeam is not null && !IsPlaceholderMatch)
        {
            awayIdx = tempRows.Count;
            var brush = TeamRowBrush(_awayTeam.KitPrimary, "Team.B");
            tempRows.Add((_awayTeam.Id.ToString("D"), _awayTeam.Name, _awayTeam.Name, null, brush));
        }

        var unassignedIdx = tempRows.Count;
        tempRows.Add(("UNASSIGNED", string.Empty, string.Empty, Strings.TagDraftUnassigned, CreateFrozenBrush(new Rgb(140, 140, 140))));

        foreach (var item in filtered)
        {
            if (item.Event.TeamId.IsKnown)
            {
                var tid = item.Event.TeamId.Value;
                if (homeIdx >= 0 && _homeTeam!.Id == tid) item.RowIndex = homeIdx;
                else if (awayIdx >= 0 && _awayTeam!.Id == tid) item.RowIndex = awayIdx;
                else item.RowIndex = unassignedIdx;
            }
            else
            {
                item.RowIndex = unassignedIdx;
            }
        }

        var laneCounts = AssignSubLanes(filtered, tempRows.Count);
        var rows = new List<TimelineRowHeader>(tempRows.Count);
        for (var i = 0; i < tempRows.Count; i++)
        {
            rows.Add(new TimelineRowHeader(tempRows[i].Key, tempRows[i].TitleTh, tempRows[i].TitleEn, tempRows[i].Brush, i, laneCounts[i], tempRows[i].ResourceKey));
        }

        return rows;
    }

    private static int[] AssignSubLanes(List<TimelineEventItem> items, int rowCount)
    {
        var laneEndsPerRow = new List<long>[rowCount];
        for (var i = 0; i < rowCount; i++) laneEndsPerRow[i] = [];

        foreach (var item in items)
        {
            if (item.RowIndex < 0 || item.RowIndex >= rowCount) continue;
            var lanes = laneEndsPerRow[item.RowIndex];
            var placed = -1;
            for (var l = 0; l < lanes.Count; l++)
            {
                if (lanes[l] < item.Event.Span.Start)
                {
                    placed = l;
                    lanes[l] = item.Event.Span.End;
                    break;
                }
            }

            if (placed < 0)
            {
                placed = lanes.Count;
                lanes.Add(item.Event.Span.End);
            }

            item.SubLaneIndex = placed;
        }

        var counts = new int[rowCount];
        for (var i = 0; i < rowCount; i++)
        {
            counts[i] = Math.Max(1, Math.Min(3, laneEndsPerRow[i].Count));
        }

        foreach (var item in items)
        {
            if (item.RowIndex >= 0 && item.RowIndex < rowCount)
            {
                item.SubLaneCount = counts[item.RowIndex];
                item.SubLaneIndex = Math.Min(item.SubLaneIndex, item.SubLaneCount - 1);
            }
        }

        return counts;
    }

    private void SyncDetailEditors()
    {
        _isSyncingSelection = true;
        try
        {
            DetailCodeOptions.Clear();
            DetailTeamOptions.Clear();
            DetailPlayerOptions.Clear();
            DetailOutcomeOptions.Clear();

            if (_selectedItem is not { } item)
            {
                _selectedDetailCode = null;
                _selectedDetailTeam = null;
                _selectedDetailPlayer = null;
                _selectedDetailOutcome = null;
                OnPropertyChanged(nameof(SelectedDetailCode));
                OnPropertyChanged(nameof(SelectedDetailTeam));
                OnPropertyChanged(nameof(SelectedDetailPlayer));
                OnPropertyChanged(nameof(SelectedDetailOutcome));
                return;
            }

            foreach (var c in GetEditableCodes(item)) DetailCodeOptions.Add(c);
            _selectedDetailCode = DetailCodeOptions.FirstOrDefault(c => string.Equals(c.Code, item.Event.Code, StringComparison.Ordinal));

            foreach (var t in GetEditableTeams()) DetailTeamOptions.Add(t);
            _selectedDetailTeam = item.Event.TeamId.IsKnown
                ? DetailTeamOptions.FirstOrDefault(t => t.TeamId == item.Event.TeamId.Value) ?? DetailTeamOptions[0]
                : DetailTeamOptions[0];

            foreach (var p in GetEditablePlayers(item)) DetailPlayerOptions.Add(p);
            _selectedDetailPlayer = item.Event.PlayerId.IsKnown
                ? DetailPlayerOptions.FirstOrDefault(p => p.PlayerId == item.Event.PlayerId.Value) ?? DetailPlayerOptions[0]
                : DetailPlayerOptions[0];

            foreach (var o in GetEditableOutcomes(item)) DetailOutcomeOptions.Add(o);
            _selectedDetailOutcome = item.Event.Outcome.IsKnown
                ? DetailOutcomeOptions.FirstOrDefault(o => string.Equals(o.Outcome, item.Event.Outcome.Value, StringComparison.Ordinal)) ?? DetailOutcomeOptions[0]
                : DetailOutcomeOptions[0];

            OnPropertyChanged(nameof(SelectedDetailCode));
            OnPropertyChanged(nameof(SelectedDetailTeam));
            OnPropertyChanged(nameof(SelectedDetailPlayer));
            OnPropertyChanged(nameof(SelectedDetailOutcome));
        }
        finally
        {
            _isSyncingSelection = false;
        }
    }

    private void RaiseScrollAndZoom()
    {
        OnPropertyChanged(nameof(ScrollOffsetPx));
        OnPropertyChanged(nameof(MaxScrollOffsetPx));
        OnPropertyChanged(nameof(ViewportWidth));
        OnPropertyChanged(nameof(ZoomText));
    }

    /// <summary>
    /// The accent of a team row: the team's main kit colour when the user picked one; otherwise the theme's own team token (<paramref name="themeToken"/>, F-33), never a colour made up for the team.
    /// Without a running application (or off the UI thread) the neutral grey of the unassigned row is used.
    /// </summary>
    private static SolidColorBrush TeamRowBrush(Known<Rgb> kit, string themeToken)
    {
        if (kit.TryGetValue(out var rgb))
        {
            return CreateFrozenBrush(rgb);
        }

        if (System.Windows.Application.Current is { } app && app.Dispatcher.CheckAccess() && app.TryFindResource(themeToken) is SolidColorBrush token)
        {
            var copy = token.Clone();
            copy.Freeze();
            return copy;
        }

        return CreateFrozenBrush(new Rgb(140, 140, 140));
    }

    private static SolidColorBrush CreateFrozenBrush(Rgb rgb)
    {
        var b = new SolidColorBrush(Color.FromRgb(rgb.R, rgb.G, rgb.B));
        b.Freeze();
        return b;
    }
}
