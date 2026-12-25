using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Sptb.Desktop.Input;
using Sptb.Desktop.EventFill;
using Sptb.Desktop.Localization;
using Sptb.Desktop.MatchSetup;
using Sptb.Desktop.Mvvm;
using Sptb.Desktop.Project;
using Sptb.Desktop.Resources;
using Sptb.Desktop.Shell;
using Sptb.Desktop.Timeline;
using Sptb.Desktop.Video;
using Sptb.Domain;
using Sptb.Input;
using Sptb.Storage;

namespace Sptb.Desktop.Pages;

/// <summary>Timer abstraction so the 3-second outcome picker timeout and hold-scrubbing are deterministic in unit tests.</summary>
public interface ITagTimer : IDisposable
{
    /// <summary>Raised when the interval elapses.</summary>
    event EventHandler? Tick;

    /// <summary>Starts or restarts the timer with <paramref name="interval"/>.</summary>
    void Start(TimeSpan interval);

    /// <summary>Stops the timer.</summary>
    void Cancel();
}

/// <summary>WPF <see cref="DispatcherTimer"/> implementation of <see cref="ITagTimer"/>.</summary>
public sealed class DispatcherTagTimer : ITagTimer
{
    private readonly DispatcherTimer _timer;

    /// <summary>Creates a timer on the given dispatcher (defaults to current dispatcher).</summary>
    public DispatcherTagTimer(Dispatcher? dispatcher = null)
    {
        _timer = new DispatcherTimer(DispatcherPriority.Normal, dispatcher ?? Dispatcher.CurrentDispatcher);
        _timer.Tick += (_, e) => Tick?.Invoke(this, e);
    }

    /// <inheritdoc/>
    public event EventHandler? Tick;

    /// <inheritdoc/>
    public void Start(TimeSpan interval)
    {
        _timer.Stop();
        _timer.Interval = interval;
        _timer.Start();
    }

    /// <inheritdoc/>
    public void Cancel() => _timer.Stop();

    /// <inheritdoc/>
    public void Dispose() => _timer.Stop();
}

/// <summary>Event args raised synchronously when a code button becomes highlighted.</summary>
public sealed class ButtonHighlightEventArgs(CodeButtonViewModel button, long startTimestamp) : EventArgs
{
    /// <summary>Gets the button that was highlighted.</summary>
    public CodeButtonViewModel Button { get; } = button;

    /// <summary>Gets the <see cref="Stopwatch.GetTimestamp"/> captured when the input arrived.</summary>
    public long StartTimestamp { get; } = startTimestamp;
}

/// <summary>Template item in the Tag page template selector.</summary>
public sealed class TemplateOptionViewModel(CodeTemplate template, IReadOnlyList<CodeButton> buttons)
{
    /// <summary>Gets the template header.</summary>
    public CodeTemplate Template { get; } = template;

    /// <summary>Gets the template id.</summary>
    public Guid Id => Template.Id;

    /// <summary>Gets the template level.</summary>
    public TemplateLevel Level => Template.Level;

    /// <summary>Gets the template version.</summary>
    public int Version => Template.Version;

    /// <summary>Gets the buttons of this template in panel order.</summary>
    public IReadOnlyList<CodeButton> Buttons { get; } = buttons;

    /// <summary>Gets the display text (with version for Custom templates).</summary>
    public string DisplayName => Template.Level == TemplateLevel.Custom
        ? string.Create(CultureInfo.InvariantCulture, $"{Template.Name} (v{Template.Version})")
        : Template.Name;
}

/// <summary>One event button shown on the Tag code panel.</summary>
public sealed class CodeButtonViewModel : LocalizedObject
{
    private readonly TagPageViewModel _owner;
    private bool _isHighlighted;
    private bool _isDurationActive;
    private bool _isHoverDelayed;

    internal CodeButtonViewModel(TagPageViewModel owner, CodeButton button, int slot, int absoluteIndex)
    {
        _owner = owner;
        Button = button;
        Slot = slot;
        ColorBrush = TimelineButtonPalette.BrushAt(absoluteIndex);
        TriggerCommand = new RelayCommand(_ => _owner.TriggerButton(this));
    }

    /// <summary>Gets the deterministic template colour matching the timeline rows/bars.</summary>
    public SolidColorBrush ColorBrush { get; }

    /// <summary>Gets the domain button definition.</summary>
    public CodeButton Button { get; }

    /// <summary>Gets the 1-based slot (1..20) on the current page.</summary>
    public int Slot { get; }

    /// <summary>Gets the event code.</summary>
    public string Code => Button.Code;

    /// <summary>Gets the primary label in the active UI language.</summary>
    public string PrimaryLabel => Loc.Instance.Language == AppLanguage.Thai ? Button.LabelTh : Button.LabelEn;

    /// <summary>Gets the secondary label in the other language (both TH and EN shown per spec §2).</summary>
    public string SecondaryLabel => Loc.Instance.Language == AppLanguage.Thai ? Button.LabelEn : Button.LabelTh;

    /// <summary>Gets whether this button requires tapping a pitch location (✔).</summary>
    public bool RequiresLocation => Button.RequiresLocation;

    /// <summary>Gets whether this is a Duration button.</summary>
    public bool IsDuration => Button.Kind == ButtonKind.Duration;

    /// <summary>Gets the dynamic keyboard shortcut from <see cref="CommandRegistry"/> (never from stored Hotkey/PadBinding strings).</summary>
    public string ShortcutText => _owner.ShortcutLabelForSlot(Slot);

    /// <summary>Gets the dynamic pad binding label from <see cref="CommandRegistry"/>.</summary>
    public string PadText => _owner.PadLabelForSlot(Slot);

    /// <summary>Gets the tooltip shown after 0.5s hover: "key — name" from registry (spec §7).</summary>
    public string TooltipText => string.IsNullOrEmpty(ShortcutText)
        ? $"{PrimaryLabel} ({SecondaryLabel})"
        : $"{ShortcutText} — {PrimaryLabel} ({SecondaryLabel})";

    /// <summary>Gets whether the shortcut badge is visible (when Ctrl is held OR hovered >= 0.5s).</summary>
    public bool ShowBadge => !string.IsNullOrEmpty(ShortcutText) && (_owner.IsCtrlHeld || _isHoverDelayed);

    /// <summary>Gets or sets whether the button is transiently highlighted after press.</summary>
    public bool IsHighlighted
    {
        get => _isHighlighted;
        internal set => SetProperty(ref _isHighlighted, value);
    }

    /// <summary>Gets or sets whether this Duration button is currently recording a span.</summary>
    public bool IsDurationActive
    {
        get => _isDurationActive;
        internal set => SetProperty(ref _isDurationActive, value);
    }

    /// <summary>Gets or sets whether the pointer hovered over this button for 0.5s.</summary>
    public bool IsHoverDelayed
    {
        get => _isHoverDelayed;
        set
        {
            if (SetProperty(ref _isHoverDelayed, value))
            {
                OnPropertyChanged(nameof(ShowBadge));
            }
        }
    }

    /// <summary>Gets the AutomationId (<c>Tag.Button.Slot&lt;n&gt;</c>).</summary>
    public string AutomationId => AutomationIds.TagButton(Slot);

    /// <summary>Gets the click command.</summary>
    public RelayCommand TriggerCommand { get; }

    internal void RefreshShortcut()
    {
        OnPropertyChanged(nameof(ShortcutText));
        OnPropertyChanged(nameof(PadText));
        OnPropertyChanged(nameof(TooltipText));
        OnPropertyChanged(nameof(ShowBadge));
    }

    internal void RefreshBadgeVisibility() => OnPropertyChanged(nameof(ShowBadge));
}

/// <summary>One draft team choice (Unassigned, Team A, or Team B).</summary>
public sealed class TeamChoiceViewModel(Guid? teamId, string displayName, bool isHome = false, bool isAway = false) : LocalizedObject
{
    /// <summary>Gets the team id, or null for Unassigned.</summary>
    public Guid? TeamId { get; } = teamId;

    /// <summary>Gets whether this is Team A (Home).</summary>
    public bool IsHome { get; } = isHome;

    /// <summary>Gets whether this is Team B (Away).</summary>
    public bool IsAway { get; } = isAway;

    /// <summary>Gets the label shown in the selector.</summary>
    public string DisplayName => TeamId is null ? Text[Strings.TagDraftUnassigned] : displayName;
}

/// <summary>One draft player choice (Optional/None or a player from the selected team).</summary>
public sealed class PlayerChoiceViewModel(Guid? playerId, string displayName) : LocalizedObject
{
    /// <summary>Gets the player id, or null for Optional (F-11).</summary>
    public Guid? PlayerId { get; } = playerId;

    /// <summary>Gets the label shown in the selector.</summary>
    public string DisplayName => PlayerId is null ? Text[Strings.TagDraftPlayerOptional] : displayName;
}

/// <summary>One outcome choice inside the Outcome Picker (spec §3).</summary>
public sealed class OutcomeOptionViewModel : ObservableObject
{
    private readonly TagPageViewModel _owner;
    private bool _isSelected;

    internal OutcomeOptionViewModel(TagPageViewModel owner, int index, string code)
    {
        _owner = owner;
        Index = index;
        Code = code;
        SelectCommand = new RelayCommand(_ => _owner.SelectAndConfirmOutcome(Index));
    }

    /// <summary>Gets the 0-based index.</summary>
    public int Index { get; }

    /// <summary>Gets the outcome code.</summary>
    public string Code { get; }

    /// <summary>Gets or sets whether this option is currently highlighted.</summary>
    public bool IsSelected
    {
        get => _isSelected;
        internal set => SetProperty(ref _isSelected, value);
    }

    /// <summary>Gets the AutomationId (<c>Tag.Outcome.Row&lt;index&gt;</c>).</summary>
    public string AutomationId => AutomationIds.TagOutcome(Index);

    /// <summary>Gets the click command (confirms immediately).</summary>
    public RelayCommand SelectCommand { get; }
}

/// <summary>One event shown in the Missing ("ยังขาด") or Recent events list.</summary>
public sealed class EventRowViewModel : LocalizedObject
{
    private readonly TagPageViewModel _owner;

    internal EventRowViewModel(TagPageViewModel owner, int index, Event ev, CodeButton? button, bool missingLocation, bool missingOutcome, bool isMissingRow)
    {
        _owner = owner;
        Index = index;
        Event = ev;
        Button = button;
        MissingLocation = missingLocation;
        MissingOutcome = missingOutcome;
        AutomationId = isMissingRow ? AutomationIds.TagMissingRow(index) : AutomationIds.TagRecentRow(index);
        LocationAutomationId = isMissingRow ? AutomationIds.TagMissingLocation(index) : AutomationIds.TagRecentLocation(index);
        JumpCommand = new RelayCommand(_ => _ = _owner.JumpToFrameAsync(ev.Span.Start));
        EditLocationCommand = new RelayCommand(_ => _owner.OpenMiniPitchForEvent(ev, button));
    }

    /// <summary>Gets the 0-based row index.</summary>
    public int Index { get; }

    /// <summary>Gets the stored event.</summary>
    public Event Event { get; }

    /// <summary>Gets the resolved button definition at <see cref="Event.TemplateVersion"/> (F-14), or null.</summary>
    public CodeButton? Button { get; }

    /// <summary>Gets whether location is missing.</summary>
    public bool MissingLocation { get; }

    /// <summary>Gets whether outcome is missing.</summary>
    public bool MissingOutcome { get; }

    /// <summary>Gets the AutomationId.</summary>
    public string AutomationId { get; }

    /// <summary>Gets the AutomationId of the location button on this row.</summary>
    public string LocationAutomationId { get; }

    /// <summary>Gets the compact location button text (coordinate if known, or localized Locate label).</summary>
    public string LocationButtonText
    {
        get
        {
            if (!Event.Location.IsKnown) return Text[Strings.TagMiniPitchEditLoc];
            var x = Event.Location.Value.X.ToString("0.0", CultureInfo.InvariantCulture);
            var y = Event.Location.Value.Y.ToString("0.0", CultureInfo.InvariantCulture);

            // Words, not only a colour: a location CV filled must not read like a person's tap (T19b item 9).
            return Event.LocationSource is { IsKnown: true, Value: Source.Inferred } ? Text.Format(Strings.TagFillCvFilled, x, y) : $"({x}, {y})";
        }
    }

    /// <summary>Gets the display title (label from historical button version + frame).</summary>
    public string SummaryText
    {
        get
        {
            var label = Button is null
                ? Event.Code
                : (Loc.Instance.Language == AppLanguage.Thai ? Button.LabelTh : Button.LabelEn);
            var outcome = Event.Outcome.IsKnown ? $" [{Event.Outcome.Value}]" : string.Empty;
            var span = Event.Span.Start == Event.Span.End
                ? Event.Span.Start.ToString(CultureInfo.InvariantCulture)
                : $"{Event.Span.Start}..{Event.Span.End}";
            return $"{label}{outcome} @ {span}";
        }
    }

    /// <summary>Gets what is missing in the active language.</summary>
    public string MissingDetailText => (MissingLocation, MissingOutcome) switch
    {
        (true, true) => Text[Strings.TagMissingBoth],
        (true, false) => Text[Strings.TagMissingLocation],
        (false, true) => Text[Strings.TagMissingOutcome],
        _ => string.Empty,
    };

    /// <summary>Gets the click command that jumps to the event's frame.</summary>
    public RelayCommand JumpCommand { get; }

    /// <summary>Gets the command that opens the Mini-pitch to set or edit this event's location.</summary>
    public RelayCommand EditLocationCommand { get; }
}

/// <summary>One row in the Ctrl+/ on-screen keymap overlay (spec §7).</summary>
public sealed class KeyMapRowViewModel(string keyText, string padText, string labelText)
{
    /// <summary>Gets the keyboard chord text.</summary>
    public string KeyText { get; } = keyText;

    /// <summary>Gets the pad chord text.</summary>
    public string PadText { get; } = padText;

    /// <summary>Gets the command or button label.</summary>
    public string LabelText { get; } = labelText;
}

/// <summary>
/// Tag workspace ViewModel (T08): code panel templates, CommandRegistry + KeyDispatcher wiring, draft team/player (F-11),
/// frame-exact event recording (PresentedFrame, VideoTagged), 3s Outcome Picker (spec §3), Missing list, Undo/Redo, and 3-way key rebinding.
/// </summary>
public sealed partial class TagPageViewModel : LocalizedObject, IDisposable
{
    private static readonly TimeSpan DefaultOutcomeTimeout = TimeSpan.FromSeconds(3);
    private static readonly TimeSpan HighlightDuration = TimeSpan.FromMilliseconds(180);
    private static readonly TimeSpan HoldScrubInterval = TimeSpan.FromMilliseconds(60);

    private readonly VideoViewModel _video;
    private readonly ProjectViewModel? _project;
    private readonly CommandRegistry _registry;
    private readonly KeyDispatcher _dispatcher;
    private readonly IKeyBindingsStore? _keyBindings;
    private Func<long> _getPresentedFrame;
    private readonly Func<long> _defaultGetPresentedFrame;
    private readonly TimeSpan _outcomeTimeout;
    private readonly ITagTimer _outcomeTimer;
    private readonly ITagTimer _highlightTimer;
    private readonly ITagTimer _scrubTimer;
    private readonly MiniPitchViewModel _miniPitch;
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly SemaphoreSlim _storeGate = new(1, 1);

    private TemplateOptionViewModel? _selectedTemplate;
    private int _currentPageIndex;
    private bool _isCtrlHeld;
    private bool _isCurrentVideoBound;
    private Guid? _activeMatchId;
    private Match? _activeMatch;
    private Team? _homeTeam;
    private Team? _awayTeam;
    private string? _matchTitle;
    private IReadOnlyList<Player> _homePlayers = [];
    private IReadOnlyList<Player> _awayPlayers = [];
    private IReadOnlyList<Period> _periods = [];
    private IReadOnlyList<AttackingDirection> _attackingDirections = [];
    private TeamChoiceViewModel _selectedTeam;
    private PlayerChoiceViewModel _selectedPlayer;
    private readonly Dictionary<int, PendingDuration> _pendingDurations = [];
    private ActiveMiniPitchSession? _activeMiniPitch;
    private ActiveOutcomeSession? _activeOutcome;
    private int _highlightedOutcomeIndex = -1;
    private CodeButtonViewModel? _lastHighlightedButton;
    private int _scrubDirection;
    private string? _statusText;
    private bool _isRecentDrawerOpen;
    private bool _isKeyMapOverlayOpen;
    private KeyRebindDialogViewModel? _keyRebindDialog;
    private TemplateEditorViewModel? _templateEditor;
    private Task _lastQueuedWrite = Task.CompletedTask;
    private int _pendingWrites;
    private string? _unreportedWriteError;
    private bool _lastKnownIsOpen;
    private int _lastKnownVideoCount;
    private bool _disposed;

    private sealed record PendingDuration(CodeButton Button, long StartFrame, Guid? TeamId, Guid? PlayerId);

    private sealed record ActiveMiniPitchSession(Event Event, Guid UndoGroupId, CodeButton? Button, bool OpenOutcomeAfter);

    private sealed record ActiveOutcomeSession(Event Event, Guid UndoGroupId, CodeButton Button);

    private sealed record StoreSnapshot(
        IReadOnlyList<TemplateOptionViewModel> Templates,
        bool IsVideoBound,
        Match? Match,
        Team? HomeTeam,
        Team? AwayTeam,
        IReadOnlyList<Player> HomePlayers,
        IReadOnlyList<Player> AwayPlayers,
        IReadOnlyList<Period> Periods,
        IReadOnlyList<AttackingDirection> AttackingDirections,
        IReadOnlyList<Event> Events,
        IReadOnlyDictionary<(Guid TemplateId, int Version, string Code), CodeButton?> ResolvedButtons);

    /// <summary>Creates the Tag workspace ViewModel.</summary>
    public TagPageViewModel(
        VideoViewModel video,
        ProjectViewModel? project,
        CommandRegistry? registry = null,
        IKeyBindingsStore? keyBindings = null,
        Func<long>? getPresentedFrame = null,
        TimeSpan? outcomePickerTimeout = null,
        ITagTimer? outcomeTimer = null,
        ITagTimer? highlightTimer = null,
        ITagTimer? scrubTimer = null)
    {
        _video = video ?? throw new ArgumentNullException(nameof(video));
        _project = project;
        _registry = registry ?? CommandRegistry.CreateDefault();
        _keyBindings = keyBindings;
        _keyBindings?.LoadInto(_registry);
        _dispatcher = new KeyDispatcher(_registry);
        _defaultGetPresentedFrame = getPresentedFrame ?? (() => _video.PresentedFrame);
        _getPresentedFrame = _defaultGetPresentedFrame;
        _outcomeTimeout = outcomePickerTimeout ?? DefaultOutcomeTimeout;

        _outcomeTimer = outcomeTimer ?? new DispatcherTagTimer();
        _outcomeTimer.Tick += (_, _) => OnOutcomeTimeout();
        _highlightTimer = highlightTimer ?? new DispatcherTagTimer();
        _highlightTimer.Tick += (_, _) => ClearHighlight();
        _scrubTimer = scrubTimer ?? new DispatcherTagTimer();
        _scrubTimer.Tick += (_, _) => OnScrubTick();
        _miniPitch = new MiniPitchViewModel(OnMiniPitchConfirm, OnMiniPitchSkip);
        EventFill = new EventFillViewModel(new EventFillHost(
            () => _project?.Store,
            () => _video.Info?.VideoId is { } hex && VideoId.TryParse(hex, out var id) ? id : null,
            QueueEventFillWrite,
            JumpToFrameAsync,
            frame => Timecode.FrameTime(frame, _video.Info) is { } time ? Timecode.Format(time) : frame.ToString(CultureInfo.InvariantCulture),
            ProjectViewModel.Actor,
            Opening: () =>
            {
                EndTaggingSessions();
                return FlushPendingWritesAsync();
            },
            IsTagging: () => IsOutcomePickerOpen || IsMiniPitchOpen,
            Status: said => SetStatus(said)));

        _selectedTeam = new TeamChoiceViewModel(null, string.Empty);
        _selectedPlayer = new PlayerChoiceViewModel(null, string.Empty);
        TeamOptions.Add(_selectedTeam);
        PlayerOptions.Add(_selectedPlayer);

        NextPageCommand = new RelayCommand(_ => ToggleButtonPage(), _ => HasMultiplePages);
        UndoCommand = new RelayCommand(_ => EnqueueUndo());
        RedoCommand = new RelayCommand(_ => EnqueueRedo());
        SelectTeamACommand = new RelayCommand(_ => SelectTeam(isHome: true));
        SelectTeamBCommand = new RelayCommand(_ => SelectTeam(isHome: false));
        ClearPlayerCommand = new RelayCommand(_ => ClearPlayer());
        ConfirmOutcomeCommand = new RelayCommand(_ => ConfirmOutcomePicker(), _ => IsOutcomePickerOpen);
        CancelOutcomeCommand = new RelayCommand(_ => CancelOutcomeToUnknown(), _ => IsOutcomePickerOpen);
        ToggleRecentEventsCommand = new RelayCommand(_ => IsRecentDrawerOpen = !IsRecentDrawerOpen);
        ToggleKeyMapOverlayCommand = new RelayCommand(_ => IsKeyMapOverlayOpen = !IsKeyMapOverlayOpen);
        OpenKeyBindingsCommand = new RelayCommand(_ => OpenKeyBindings());
        OpenTemplateEditorCommand = new RelayCommand(_ => OpenTemplateEditor(), _ => CanEditTemplate);

        OpenPadSettingsCommand = new RelayCommand(_ => OpenPadSettings());
        PropertyChanged += OnLayerPropertyChanged;
        RefreshPadLanes();

        _video.PropertyChanged += OnVideoChanged;
        if (_project is not null)
        {
            _project.PropertyChanged += OnProjectChanged;
        }

        Timeline = new TimelineViewModel(EnqueueTimelineEdit, EnqueueTimelineDelete, JumpToFrameAsync);
        LoadBuiltInPreviewTemplates();
    }

    /// <summary>Gets the "fill locations from CV" panel (T19b).</summary>
    public EventFillViewModel EventFill { get; }

    /// <summary>Gets the Tag page timeline ViewModel (T10).</summary>
    public TimelineViewModel Timeline { get; }

    /// <summary>Raised synchronously when an event button becomes highlighted (used to measure render latency).</summary>
    public event EventHandler<ButtonHighlightEventArgs>? ButtonHighlighted;

#pragma warning disable CA1822 // instance on purpose: WPF binds to instance properties
    /// <summary>Gets the AutomationId of the Tag page root.</summary>
    public string AutomationId => AutomationIds.Page(WorkspaceId.Tag);

    /// <summary>Gets the AutomationId of the embedded video surface.</summary>
    public string SurfaceAutomationId => AutomationIds.PageVideo(WorkspaceId.Tag);
#pragma warning restore CA1822

    /// <summary>Gets the shared video ViewModel.</summary>
    public VideoViewModel Video => _video;

    /// <summary>Gets the command registry used for shortcuts and hints.</summary>
    public CommandRegistry Registry => _registry;

    /// <summary>Gets the templates available in the selector.</summary>
    public ObservableCollection<TemplateOptionViewModel> Templates { get; } = [];

    /// <summary>Gets or sets the active template.</summary>
    public TemplateOptionViewModel? SelectedTemplate
    {
        get => _selectedTemplate;
        set
        {
            if (SetProperty(ref _selectedTemplate, value))
            {
                _currentPageIndex = 0;
                _pendingDurations.Clear();
                RebuildVisibleButtons();
                OpenTemplateEditorCommand.RaiseCanExecuteChanged();
                Timeline?.UpdateActiveTemplate(value?.Id ?? Guid.Empty, value?.Version ?? 1, value?.Buttons ?? []);
            }
        }
    }

    /// <summary>Gets the up to 20 buttons shown on the current button page.</summary>
    public ObservableCollection<CodeButtonViewModel> VisibleButtons { get; } = [];

    /// <summary>Gets whether the active template spans more than one 20-button page.</summary>
    public bool HasMultiplePages => PageCount > 1;

    /// <summary>Gets the current page indicator text (e.g. "Page 1 / 2").</summary>
    public string PageIndicatorText => Text.Format(
        Strings.TagPageIndicator,
        (_currentPageIndex + 1).ToString(CultureInfo.InvariantCulture),
        PageCount.ToString(CultureInfo.InvariantCulture));

    /// <summary>Gets whether Ctrl is currently held (shows shortcut badges on every button, spec §7).</summary>
    public bool IsCtrlHeld
    {
        get => _isCtrlHeld;
        private set
        {
            if (SetProperty(ref _isCtrlHeld, value))
            {
                foreach (var button in VisibleButtons) button.RefreshBadgeVisibility();
            }
        }
    }

    /// <summary>Gets the draft team choices.</summary>
    public ObservableCollection<TeamChoiceViewModel> TeamOptions { get; } = [];

    /// <summary>Gets or sets the selected draft team.</summary>
    public TeamChoiceViewModel SelectedTeam
    {
        get => _selectedTeam;
        set
        {
            if (value is not null && SetProperty(ref _selectedTeam, value))
            {
                RebuildPlayerOptions();
            }
        }
    }

    /// <summary>Gets the draft player choices for the selected team.</summary>
    public ObservableCollection<PlayerChoiceViewModel> PlayerOptions { get; } = [];

    /// <summary>Gets or sets the selected draft player (optional per F-11).</summary>
    public PlayerChoiceViewModel SelectedPlayer
    {
        get => _selectedPlayer;
        set
        {
            if (value is not null) SetProperty(ref _selectedPlayer, value);
        }
    }

    /// <summary>Gets whether the open project has a configured Match.</summary>
    public bool HasMatch => _activeMatchId is not null && _matchTitle is not null;

    /// <summary>Gets the match status label in TH/EN.</summary>
    public string MatchStatusText => HasMatch ? _matchTitle! : Text[Strings.TagNoMatch];

    /// <summary>Gets the active match id if any events or match exist.</summary>
    public Guid? ActiveMatchId => _activeMatchId;

    /// <summary>Gets whether a project is open and its video is bound so events can be recorded.</summary>
    public bool CanTag => _project?.IsOpen == true && _video.HasVideo && _isCurrentVideoBound;

    /// <summary>Gets whether the template editor can save edits (requires an open project).</summary>
    public bool CanEditTemplate => _project?.IsOpen == true && _selectedTemplate is not null;

    /// <summary>Gets the status / warning banner text (e.g. open project / bind video / duration active / undo info).</summary>
    public string StatusText
    {
        get
        {
            if (!string.IsNullOrEmpty(_statusText)) return _statusText;
            if (_project?.IsOpen != true) return Text[Strings.TagNeedProject];
            if (!_video.HasVideo) return Text[Strings.TagNeedVideo];
            if (!_isCurrentVideoBound) return Text[Strings.TagNeedBoundVideo];
            return string.Empty;
        }
    }

    /// <summary>Gets whether the status banner has text.</summary>
    public bool HasStatusText => !string.IsNullOrEmpty(StatusText);

    /// <summary>Gets whether the Outcome Picker is open (spec §3).</summary>
    public bool IsOutcomePickerOpen => _activeOutcome is not null;

    /// <summary>Gets the Mini-pitch location picker ViewModel (T12).</summary>
    public MiniPitchViewModel MiniPitch => _miniPitch;

    /// <summary>Gets whether the Mini-pitch location picker is currently open (CommandLayer.MiniPitch).</summary>
    public bool IsMiniPitchOpen => _miniPitch.IsOpen;

    /// <summary>Gets whether event code buttons can be triggered (blocked while Mini-pitch is open).</summary>
    public bool CanTriggerCodeButtons => !_miniPitch.IsOpen;

    /// <summary>Gets the title of the active Outcome Picker.</summary>
    public string OutcomePickerTitle => _activeOutcome is { } session
        ? Text.Format(Strings.TagOutcomePickerTitle, Loc.Instance.Language == AppLanguage.Thai ? session.Button.LabelTh : session.Button.LabelEn)
        : string.Empty;

    /// <summary>Gets the outcomes of the active event button.</summary>
    public ObservableCollection<OutcomeOptionViewModel> OutcomeOptions { get; } = [];

    /// <summary>Gets the currently highlighted outcome index (-1 if none selected yet).</summary>
    public int HighlightedOutcomeIndex => _highlightedOutcomeIndex;

    /// <summary>Gets the events missing location (✔) and/or outcome ("Missing / ยังขาด").</summary>
    public ObservableCollection<EventRowViewModel> MissingEvents { get; } = [];

    /// <summary>Gets the Missing section header with live count.</summary>
    public string MissingHeaderText => Text.Format(Strings.TagMissingHeader, MissingEvents.Count.ToString(CultureInfo.InvariantCulture));

    /// <summary>Gets whether there are no missing events.</summary>
    public bool HasNoMissingEvents => MissingEvents.Count == 0;

    /// <summary>Gets recent events of the active match.</summary>
    public ObservableCollection<EventRowViewModel> RecentEvents { get; } = [];

    /// <summary>Gets the Recent events header with live count.</summary>
    public string RecentHeaderText => Text.Format(Strings.TagRecentHeader, RecentEvents.Count.ToString(CultureInfo.InvariantCulture));

    /// <summary>Gets or sets whether the Recent Events drawer is expanded.</summary>
    public bool IsRecentDrawerOpen
    {
        get => _isRecentDrawerOpen;
        set => SetProperty(ref _isRecentDrawerOpen, value);
    }

    /// <summary>Gets or sets whether the Ctrl+/ on-screen keymap overlay is visible.</summary>
    public bool IsKeyMapOverlayOpen
    {
        get => _isKeyMapOverlayOpen;
        set
        {
            if (SetProperty(ref _isKeyMapOverlayOpen, value))
            {
                if (value) RebuildKeyMapRows();
            }
        }
    }

    /// <summary>Gets the rows shown in the Ctrl+/ keymap overlay.</summary>
    public ObservableCollection<KeyMapRowViewModel> KeyMapRows { get; } = [];

    /// <summary>Gets the open Key Rebind modal dialog, or null.</summary>
    public KeyRebindDialogViewModel? KeyRebindDialog
    {
        get => _keyRebindDialog;
        private set
        {
            if (SetProperty(ref _keyRebindDialog, value))
            {
                OnPropertyChanged(nameof(IsKeyRebindOpen));
                OnPropertyChanged(nameof(IsModalDialogOpen));
            }
        }
    }

    /// <summary>Gets whether the Key Rebind dialog is open.</summary>
    public bool IsKeyRebindOpen => _keyRebindDialog is not null;

    /// <summary>Gets the open Template Editor modal dialog, or null.</summary>
    public TemplateEditorViewModel? TemplateEditor
    {
        get => _templateEditor;
        private set
        {
            if (SetProperty(ref _templateEditor, value))
            {
                OnPropertyChanged(nameof(IsTemplateEditorOpen));
                OnPropertyChanged(nameof(IsModalDialogOpen));
            }
        }
    }

    /// <summary>Gets whether the Template Editor dialog is open.</summary>
    public bool IsTemplateEditorOpen => _templateEditor is not null;

    /// <summary>Gets whether any modal dialog is open (suppresses Normal/OutcomePicker/MiniPitch commands).</summary>
    public bool IsModalDialogOpen => IsKeyRebindOpen || IsTemplateEditorOpen || IsPadSettingsOpen;

    public RelayCommand NextPageCommand { get; }
    public RelayCommand UndoCommand { get; }
    public RelayCommand RedoCommand { get; }
    public RelayCommand SelectTeamACommand { get; }
    public RelayCommand SelectTeamBCommand { get; }
    public RelayCommand ClearPlayerCommand { get; }
    public RelayCommand ConfirmOutcomeCommand { get; }
    public RelayCommand CancelOutcomeCommand { get; }
    public RelayCommand ToggleRecentEventsCommand { get; }
    public RelayCommand ToggleKeyMapOverlayCommand { get; }
    public RelayCommand OpenKeyBindingsCommand { get; }
    public RelayCommand OpenPadSettingsCommand { get; }
    public RelayCommand OpenTemplateEditorCommand { get; }

    private int PageCount => _selectedTemplate is { Buttons.Count: > 0 } t
        ? (t.Buttons.Count + BuiltInTemplates.PageSize - 1) / BuiltInTemplates.PageSize
        : 1;

    private CommandLayer CurrentLayer => IsModalDialogOpen
        ? CommandLayer.Dialog
        : IsMiniPitchOpen
            ? CommandLayer.MiniPitch
            : IsOutcomePickerOpen
                ? CommandLayer.OutcomePicker
                : CommandLayer.Normal;

    /// <summary>Refreshes templates, match/teams/players and events from the open <see cref="ProjectStore"/> off the UI thread.</summary>
    public Task ActivateAsync() => RefreshFromStoreAsync();

    internal void AttachFrameSource(Func<long>? getPresentedFrame)
    {
        _getPresentedFrame = getPresentedFrame ?? _defaultGetPresentedFrame;
        Timeline.UpdatePlayhead(_getPresentedFrame());
    }

    /// <summary>Gets whether something is still unsaved: an open outcome picker or a store write in progress (T32, S2-6).</summary>
    public bool HasPendingWork => !_disposed && (IsOutcomePickerOpen || !EventFill.PendingSave.IsCompleted || Volatile.Read(ref _pendingWrites) > 0);

    /// <summary>
    /// Saves everything the page still holds before the window closes (T32, S2-6): the outcome picker that is still open is committed with the outcome highlighted, an open
    /// Mini-pitch is dropped (its event is already stored with an UNKNOWN location), and a pressed Save of the fill panel and every queued write are awaited, for at most
    /// <see cref="ShutdownFlushTimeout"/>.
    /// Returns an error message when a write failed or did not finish, or null when everything was saved. Never throws.
    /// </summary>
    public async Task<string?> PrepareForShutdownAsync()
    {
        try
        {
            // An error from before the close request was already shown in the status line; only failures from the writes made now are reported by the close dialog.
            _unreportedWriteError = null;
            MarkShutdownStarted(); // from here the pad tags and opens nothing more
            EndTaggingSessions();

            var save = EventFill.PendingSave;
            var waited = !save.IsCompleted;
            var drain = DrainAsync(save);
            if (await Task.WhenAny(drain, Task.Delay(ShutdownFlushTimeout)).ConfigureAwait(true) != drain)
            {
                EventFill.CancelPendingSave();
                return Text[Strings.TagShutdownTimeout];
            }

            await drain.ConfigureAwait(true);
            if (waited && await save.ConfigureAwait(true) is { } lost) _unreportedWriteError ??= lost();
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            // UI boundary: closing must never hang or crash because a write failed; the caller shows the message and still closes.
            return error.Message;
        }

        var failure = _unreportedWriteError;
        _unreportedWriteError = null;
        return failure;
    }

    /// <summary>How long closing waits for the queued writes before it gives up and says so.</summary>
    internal static readonly TimeSpan ShutdownFlushTimeout = TimeSpan.FromSeconds(10);

    private async Task DrainAsync(Task save)
    {
        await save.ConfigureAwait(true); // its write joins the queue only once it has planned
        await DrainWritesAsync().ConfigureAwait(true);
    }

    private async Task DrainWritesAsync()
    {
        while (true)
        {
            var last = _lastQueuedWrite;
            await last.ConfigureAwait(true);
            if (ReferenceEquals(last, _lastQueuedWrite))
            {
                if (Volatile.Read(ref _pendingWrites) == 0)
                {
                    return;
                }

                // A write is still running that is not the last one queued: give the UI thread back (so the caller's timeout can fire) and look again.
                await Task.Delay(10).ConfigureAwait(true);
            }
        }
    }

    /// <summary>Waits until all queued background store writes have completed (used by tests and before closing).</summary>
    public Task FlushPendingWritesAsync() => _lastQueuedWrite;

    /// <summary>Refreshes every button's shortcut badge and tooltip from <see cref="CommandRegistry"/>.</summary>
    public void RefreshShortcutBadges()
    {
        foreach (var button in VisibleButtons) button.RefreshShortcut();
        if (IsKeyMapOverlayOpen) RebuildKeyMapRows();
        else if (PadMapCells.Count > 0) RebuildPadMap(); // the pad map follows the pad bindings the person set
    }

    /// <summary>Handles a WPF <c>PreviewKeyDown</c> event using <see cref="WpfKeyMapper"/>.</summary>
    public bool HandlePreviewKeyDown(Key key, ModifierKeys modifiers, System.Windows.IInputElement? focused, bool isRepeat) =>
        HandlePreviewKeyDown(key, modifiers, WpfKeyMapper.IsTextEntryElement(focused), WpfKeyMapper.IsImeKey(key), isRepeat);

    /// <summary>Handles a key-down press through <see cref="KeyDispatcher"/>. Returns true when <c>e.Handled</c> should be set.</summary>
    public bool HandlePreviewKeyDown(Key key, ModifierKeys modifiers, bool isTextEntry, bool isIme, bool isRepeat)
    {
        var startTs = Stopwatch.GetTimestamp();
        IsCtrlHeld = modifiers.HasFlag(ModifierKeys.Control) || key is Key.LeftCtrl or Key.RightCtrl;

        if (KeyRebindDialog is { IsCapturingKey: true } rebind && !isRepeat)
        {
            if (key == Key.Escape && modifiers == ModifierKeys.None)
            {
                rebind.SubmitKey(new KeyChord(VirtualKey.Escape));
                return true;
            }

            var captured = WpfKeyMapper.ToChord(key, modifiers);
            if (captured.IsBindable)
            {
                rebind.SubmitKey(captured);
            }

            return true;
        }

        if (PadSettingsDialog is { IsCapturing: true } padSettings && !isRepeat)
        {
            // The gamepad settings wait for a button: Esc stops waiting; no other key does anything meanwhile (the keyboard is not what is being set).
            if (key == Key.Escape && modifiers == ModifierKeys.None) padSettings.CancelCapture(timedOut: false);
            return true;
        }

        var vk = WpfKeyMapper.ToVirtualKey(key);
        var mods = WpfKeyMapper.ToModifiers(modifiers);
        var state = new InputState(isTextEntry, isIme, IsModalDialogOpen);
        var layer = CurrentLayer;
        var result = _dispatcher.KeyDown(vk, mods, _clock.ElapsedMilliseconds, layer, state, isRepeat);

        if (result.Status is DispatchStatus.Fired or DispatchStatus.Repeated && result.Command is { } cmd)
        {
            ExecuteCommand(cmd, startTs, mods);
        }

        return result.Handled;
    }

    /// <summary>Handles a WPF key-up event through <see cref="KeyDispatcher"/>.</summary>
    public bool HandleKeyUp(Key key, ModifierKeys modifiers = ModifierKeys.None)
    {
        IsCtrlHeld = modifiers.HasFlag(ModifierKeys.Control);
        var vk = WpfKeyMapper.ToVirtualKey(key);
        var result = _dispatcher.KeyUp(vk);
        if (result.Status == DispatchStatus.HoldEnded && result.Command is { } cmd)
        {
            StopHoldCommand(cmd);
        }

        return result.Handled;
    }

    /// <summary>Releases all held keys (for example on window deactivation or switching pages).</summary>
    public void ReleaseAllHeldKeys()
    {
        IsCtrlHeld = false;
        foreach (var cmd in _dispatcher.ReleaseAll())
        {
            StopHoldCommand(cmd);
        }
    }

    /// <summary>Triggers a code button from a mouse click or keyboard slot.</summary>
    public void TriggerButton(CodeButtonViewModel buttonVm, long? inputTimestamp = null)
    {
        ArgumentNullException.ThrowIfNull(buttonVm);
        if (IsMiniPitchOpen) return;
        var ts = inputTimestamp ?? Stopwatch.GetTimestamp();
        HighlightButton(buttonVm, ts);

        if (_activeOutcome is { } active)
        {
            if (string.Equals(active.Button.Code, buttonVm.Code, StringComparison.Ordinal))
            {
                CycleOutcome(1);
                return;
            }

            CommitOutcomePicker();
        }

        var frame = _getPresentedFrame();
        if (!CanTag || frame < 0 || _video.Info is not { } videoInfo || _project?.Store is null)
        {
            SetStatus(_project?.IsOpen != true
                ? Text[Strings.TagNeedProject]
                : (!_video.HasVideo || frame < 0)
                    ? Text[Strings.TagNeedVideo]
                    : Text[Strings.TagNeedBoundVideo]);
            return;
        }

        var btn = buttonVm.Button;
        var (draftTeamId, draftPlayerId, source) = ResolveDraft(); // two gamepads: the team and player of the gamepad that pressed (F-34)
        FrameSpan span;
        if (btn.Kind == ButtonKind.Duration)
        {
            _pendingDurations.TryGetValue(source, out var pending);
            if (pending is null || !string.Equals(pending.Button.Code, btn.Code, StringComparison.Ordinal))
            {
                _pendingDurations[source] = new PendingDuration(btn, frame, draftTeamId, draftPlayerId);
                RefreshDurationVisuals();
                SetStatus(Text.Format(Strings.TagDurationStarted, buttonVm.PrimaryLabel, frame.ToString(CultureInfo.InvariantCulture)));
                return;
            }

            if (frame < pending.StartFrame)
            {
                SetStatus(Text[Strings.TagDurationInvalidOrder]);
                return;
            }

            span = new FrameSpan(pending.StartFrame, frame);
            _pendingDurations.Remove(source);
            RefreshDurationVisuals();
        }
        else
        {
            span = FrameSpan.Instant(frame);
        }

        var undoGroupId = Guid.NewGuid();
        var commandId = Guid.NewGuid();
        var teamId = draftTeamId is { } tid ? Known.Of(tid) : Known.Unknown<Guid>(UnknownReason.NotTagged);
        var playerId = draftPlayerId is { } pid ? Known.Of(pid) : Known.Unknown<Guid>(UnknownReason.NotTagged);
        var videoId = VideoId.Parse(videoInfo.VideoId);
        var templateId = _selectedTemplate!.Id;
        var templateVersion = _selectedTemplate.Version;

        var ev = new Event
        {
            Id = Guid.NewGuid(),
            CommandId = commandId,
            MatchId = _activeMatchId ?? Guid.Empty, // replaced inside store task if a default match is created
            VideoId = videoId,
            TemplateId = templateId,
            TemplateVersion = templateVersion,
            Code = btn.Code,
            Span = span,
            TeamId = teamId,
            PlayerId = playerId,
            Location = Known.Unknown<PitchPoint>(UnknownReason.NotTagged),
            EndLocation = Known.Unknown<PitchPoint>(UnknownReason.NotApplicable),
            Outcome = Known.Unknown<string>(UnknownReason.NotTagged),
            Descriptors = new Dictionary<string, string>(),
            TimeQuality = Known.Of(TimeQuality.VideoTagged),
            LocationSource = Known.Unknown<Source>(UnknownReason.NotTagged),
            LocationTrackId = Known.Unknown<Guid>(UnknownReason.NotApplicable),
            LocationFrame = Known.Unknown<long>(UnknownReason.NotApplicable),
            LocationConfidence = Known.Unknown<double>(UnknownReason.NotApplicable),
            Source = Source.Human,
            Confidence = Known.Unknown<double>(UnknownReason.NotApplicable),
            CreatedBy = ProjectViewModel.Actor,
            CreatedAt = DateTimeOffset.UtcNow,
        };

        SetStatus(null);
        QueueStoreOperation(store =>
        {
            var matchId = ActiveMatchResolver.EnsureActiveMatch(store, ProjectViewModel.Actor).Id;
            var resolved = ev with { MatchId = matchId };
            store.CreateEvent(new CreateEventCommand(commandId, undoGroupId, ProjectViewModel.Actor, resolved));
            return ReadSnapshot(store);
        });

        if (btn.RequiresLocation)
        {
            _video.Pause();
            OpenMiniPitchSession(ev, undoGroupId, btn, openOutcomeAfter: btn.Outcomes.Count > 0);
        }
        else if (btn.Outcomes.Count > 0)
        {
            OpenOutcomePicker(ev, undoGroupId, btn);
        }
    }

    /// <summary>Opens the Mini-pitch retroactively for an existing event (from Missing or Recent list).</summary>
    public void OpenMiniPitchForEvent(Event ev, CodeButton? button = null)
    {
        ArgumentNullException.ThrowIfNull(ev);
        if (IsMiniPitchOpen) return;
        if (IsOutcomePickerOpen) CommitOutcomePicker();
        _video.Pause();
        _ = JumpToFrameAsync(ev.Span.Start);
        OpenMiniPitchSession(ev, Guid.NewGuid(), button, openOutcomeAfter: false);
    }

    /// <summary>Selects outcome <paramref name="index"/> and confirms immediately (mouse click).</summary>
    public void SelectAndConfirmOutcome(int index)
    {
        if (_activeOutcome is null || index < 0 || index >= OutcomeOptions.Count) return;
        SetHighlightedOutcome(index);
        ConfirmOutcomePicker();
    }

    /// <summary>Jumps the video to <paramref name="frame"/>.</summary>
    public Task JumpToFrameAsync(long frame) => _video.GoToFrameAsync(frame);

    internal string ShortcutLabelForSlot(int slot)
    {
        if (slot < 1 || slot > BuiltInTemplates.PageSize) return string.Empty;
        var keys = _registry.KeysOf($"event.{slot:D2}");
        return keys.Count == 0 ? string.Empty : keys[0].Label;
    }

    internal string PadLabelForSlot(int slot)
    {
        if (slot < 1 || slot > BuiltInTemplates.PageSize) return string.Empty;
        return _registry.PadOf($"event.{slot:D2}")?.Label ?? string.Empty;
    }

    /// <inheritdoc/>
    protected override void OnLanguageChanged()
    {
        base.OnLanguageChanged();
        if (IsKeyMapOverlayOpen) RebuildKeyMapRows();
        foreach (var row in PadLaneRows) row.Refresh();
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _outcomeTimer.Dispose();
        _highlightTimer.Dispose();
        _scrubTimer.Dispose();
        EventFill.Dispose();
        Timeline.Dispose();
        _video.PropertyChanged -= OnVideoChanged;
        if (_project is not null) _project.PropertyChanged -= OnProjectChanged;
        _storeGate.Dispose();
    }

    private void ExecuteCommand(CommandDefinition cmd, long startTs, KeyModifiers modifiers)
    {
        if (cmd.EventSlot is { } slot)
        {
            if (slot >= 1 && slot <= VisibleButtons.Count)
            {
                TriggerButton(VisibleButtons[slot - 1], startTs);
            }

            return;
        }

        switch (cmd.Id)
        {
            case "page.next": ToggleButtonPage(); break;
            case "team.a": SelectTeam(isHome: true); break;
            case "team.b": SelectTeam(isHome: false); break;
            case "player.next": CyclePlayer(1); break;
            case "player.prev": CyclePlayer(-1); break;
            case "player.clear": ClearPlayer(); break;
            case "outcome.cycle.up": CycleOutcome(-1); break;
            case "outcome.cycle.down": CycleOutcome(1); break;
            case "outcome.confirm": ConfirmOutcomePicker(); break;
            case "outcome.unknown": CancelOutcomeToUnknown(); break;
            case "location.confirm": _miniPitch.Confirm(); break;
            case "location.skip": _miniPitch.Skip(); break;
            case "location.move.left": MoveMiniPitchCursor(-1, 0, modifiers); break;
            case "location.move.right": MoveMiniPitchCursor(1, 0, modifiers); break;
            case "location.move.up": MoveMiniPitchCursor(0, -1, modifiers); break;
            case "location.move.down": MoveMiniPitchCursor(0, 1, modifiers); break;
            case "playback.toggle": _video.TogglePlay(); break;
            case "scrub.back": StartHoldScrub(-1); break;
            case "scrub.forward": StartHoldScrub(1); break;
            case "step.back": _ = _video.StepAsync(-1); break;
            case "step.forward": _ = _video.StepAsync(1); break;
            case "seek.back5": _ = SeekSecondsAsync(-5); break;
            case "seek.forward5": _ = SeekSecondsAsync(5); break;
            case "speed.slow": StepSpeed(-1); break;
            case "speed.fast": StepSpeed(1); break;
            case "speed.normal": ResetSpeed(); break;
            case "undo": EnqueueUndo(); break;
            case "redo": EnqueueRedo(); break;
            case "events.list": IsRecentDrawerOpen = !IsRecentDrawerOpen; break;
            case "overlay.toggle": IsKeyMapOverlayOpen = !IsKeyMapOverlayOpen; break;
            case "dialog.cancel": CloseOpenDialog(); break;
            case "dialog.ok": ConfirmOpenDialog(); break;
        }
    }

    private void StopHoldCommand(CommandDefinition cmd)
    {
        if (cmd.Id is "scrub.back" or "scrub.forward")
        {
            _scrubDirection = 0;
            _scrubTimer.Cancel();
        }
    }

    private void StartHoldScrub(int direction)
    {
        _scrubDirection = direction;
        _ = _video.StepAsync(direction);
        _scrubTimer.Start(HoldScrubInterval);
    }

    private void OnScrubTick()
    {
        if (_scrubDirection != 0) _ = _video.StepAsync(_scrubDirection);
    }

    private Task SeekSecondsAsync(int seconds)
    {
        if (_video.Info is not { } info) return Task.CompletedTask;
        var frames = Math.Max(1, (int)Math.Round(Math.Abs(seconds) * (double)info.FrameRateNumerator / info.FrameRateDenominator));
        return _video.StepAsync(seconds < 0 ? -frames : frames);
    }

    private void StepSpeed(int delta)
    {
        var speeds = _video.Speeds;
        var idx = -1;
        for (var i = 0; i < speeds.Count; i++)
        {
            if (ReferenceEquals(speeds[i], _video.SelectedSpeed)) { idx = i; break; }
        }

        if (idx < 0) return;
        var next = Math.Clamp(idx + delta, 0, speeds.Count - 1);
        _video.SelectedSpeed = speeds[next];
    }

    private void ResetSpeed()
    {
        var normal = _video.Speeds.FirstOrDefault(s => Math.Abs(s.Value - 1.0) < 0.001);
        if (normal is not null) _video.SelectedSpeed = normal;
    }

    private void HighlightButton(CodeButtonViewModel buttonVm, long startTimestamp)
    {
        if (_lastHighlightedButton is not null && !ReferenceEquals(_lastHighlightedButton, buttonVm))
        {
            _lastHighlightedButton.IsHighlighted = false;
        }

        _lastHighlightedButton = buttonVm;
        buttonVm.IsHighlighted = true;
        ButtonHighlighted?.Invoke(this, new ButtonHighlightEventArgs(buttonVm, startTimestamp));
        _highlightTimer.Start(HighlightDuration);
    }

    private void ClearHighlight()
    {
        _highlightTimer.Cancel();
        if (_lastHighlightedButton is not null)
        {
            _lastHighlightedButton.IsHighlighted = false;
            _lastHighlightedButton = null;
        }
    }

    private void ToggleButtonPage()
    {
        if (PageCount <= 1) return;
        _currentPageIndex = (_currentPageIndex + 1) % PageCount;
        RebuildVisibleButtons();
    }

    private void SelectTeam(bool isHome)
    {
        if (InPadLaneDraft())
        {
            SetStatus(Text[Strings.TagPadTeamFixed]); // with two gamepads each one tags its own team (the gamepad settings swap them)
            return;
        }

        var choice = isHome
            ? TeamOptions.FirstOrDefault(t => t.IsHome)
            : TeamOptions.FirstOrDefault(t => t.IsAway);
        if (choice is not null) SelectedTeam = choice;
    }

    private void CyclePlayer(int delta)
    {
        if (_activePadLane is { } lane && IsMultiPad)
        {
            CyclePadPlayer(lane, delta);
            return;
        }

        if (PlayerOptions.Count <= 1) return;
        var idx = PlayerOptions.IndexOf(SelectedPlayer);
        var next = idx < 0 ? 1 : (idx + delta + PlayerOptions.Count) % PlayerOptions.Count;
        SelectedPlayer = PlayerOptions[next];
    }

    private void ClearPlayer()
    {
        if (_activePadLane is { } lane && IsMultiPad) ClearPadPlayer(lane);
        else SelectedPlayer = PlayerOptions[0];
    }

    private void MoveMiniPitchCursor(int dx, int dy, KeyModifiers modifiers)
    {
        var step = modifiers.HasFlag(KeyModifiers.Shift) ? 5.0 : 1.0;
        _miniPitch.MoveCursor(dx * step, dy * step);
    }

    private void OpenMiniPitchSession(Event ev, Guid undoGroupId, CodeButton? btn, bool openOutcomeAfter)
    {
        var (lengthM, widthM, isAssumed) = ResolvePitchDimensions(_activeMatch);
        var (direction, teamLabel, isHome, isAway) = ResolveTeamAttackDirection(ev);
        var label = btn is null
            ? ev.Code
            : (Loc.Instance.Language == AppLanguage.Thai ? btn.LabelTh : btn.LabelEn);
        var initialLocation = ev.Location.IsKnown ? ev.Location.Value : (PitchPoint?)null;
        if (EventFill.IsOpen) EventFill.Close(); // the panel lies over the mini-pitch
        _activeMiniPitch = new ActiveMiniPitchSession(ev, undoGroupId, btn, openOutcomeAfter);
        _miniPitch.Open(label, lengthM, widthM, isAssumed, direction, teamLabel, isHome, isAway, initialLocation,
            isCvFilled: initialLocation is not null && ev.LocationSource is { IsKnown: true, Value: Source.Inferred });
        RaiseMiniPitchProperties();
    }

    private void OnMiniPitchConfirm(PitchPoint point)
    {
        if (_activeMiniPitch is not { } session) return;
        _activeMiniPitch = null;
        RaiseMiniPitchProperties();

        var cmdId = Guid.NewGuid();
        QueueStoreOperation(store =>
        {
            var stored = store.GetEvent(session.Event.Id);
            if (stored is null) return ReadSnapshot(store);
            var updated = stored with
            {
                Location = Known.Of(point),
                LocationSource = Known.Of(Source.Human),
                LocationTrackId = Known.Unknown<Guid>(UnknownReason.NotApplicable),
                LocationFrame = Known.Unknown<long>(UnknownReason.NotApplicable),
                LocationConfidence = Known.Unknown<double>(UnknownReason.NotApplicable),
            };
            store.EditEvent(new EditEventCommand(cmdId, session.UndoGroupId, ProjectViewModel.Actor, updated));
            return ReadSnapshot(store);
        });

        if (session.OpenOutcomeAfter && session.Button is { Outcomes.Count: > 0 } btn)
        {
            OpenOutcomePicker(session.Event, session.UndoGroupId, btn);
        }
    }

    private void OnMiniPitchSkip()
    {
        if (_activeMiniPitch is not { } session) return;
        _activeMiniPitch = null;
        RaiseMiniPitchProperties();

        if (session.OpenOutcomeAfter && session.Button is { Outcomes.Count: > 0 } btn)
        {
            OpenOutcomePicker(session.Event, session.UndoGroupId, btn);
        }
    }

    private void CancelMiniPitchSilent()
    {
        _activeMiniPitch = null;
        _miniPitch.CloseSilent();
        RaiseMiniPitchProperties();
    }

    private void RaiseMiniPitchProperties()
    {
        OnPropertyChanged(nameof(IsMiniPitchOpen));
        OnPropertyChanged(nameof(CanTriggerCodeButtons));
    }

    private static (double LengthM, double WidthM, bool IsAssumed) ResolvePitchDimensions(Match? match)
    {
        if (match is not null
            && match.PitchLength.TryGetValue(out var length)
            && match.PitchWidth.TryGetValue(out var width)
            && length > 0 && width > 0
            && double.IsFinite(length) && double.IsFinite(width))
        {
            return (length, width, false);
        }

        return (PitchCoordinateMapper.DefaultPitchLengthM, PitchCoordinateMapper.DefaultPitchWidthM, true);
    }

    private (Known<PlayDirection> Direction, string? TeamLabel, bool IsHome, bool IsAway) ResolveTeamAttackDirection(Event ev)
    {
        var unknown = Known.Unknown<PlayDirection>(UnknownReason.NotTagged);
        if (!ev.TeamId.IsKnown || _activeMatch is null) return (unknown, null, false, false);

        var teamId = ev.TeamId.Value;
        var isHome = teamId == _activeMatch.HomeTeamId;
        var isAway = teamId == _activeMatch.AwayTeamId;
        var team = isHome ? _homeTeam : isAway ? _awayTeam : null;
        var teamLabel = team is null ? null : (string.IsNullOrWhiteSpace(team.ShortName) ? team.Name : team.ShortName);

        var videoPeriods = _periods.Where(p => p.VideoId == ev.VideoId).ToList();
        var period = videoPeriods.FirstOrDefault(p =>
            p.Span.Start.IsKnown && p.Span.End.IsKnown && ev.Span.Start >= p.Span.Start.Value && ev.Span.Start <= p.Span.End.Value)
            ?? videoPeriods.FirstOrDefault(p =>
                (!p.Span.Start.IsKnown || ev.Span.Start >= p.Span.Start.Value) && (!p.Span.End.IsKnown || ev.Span.Start <= p.Span.End.Value))
            ?? (videoPeriods.Count == 1 ? videoPeriods[0] : null);

        if (period is null) return (unknown, teamLabel, isHome, isAway);

        var dir = _attackingDirections.FirstOrDefault(d => d.PeriodIndex == period.Index && d.TeamId == teamId);
        return dir is not null && dir.Direction.IsKnown
            ? (dir.Direction, teamLabel, isHome, isAway)
            : (unknown, teamLabel, isHome, isAway);
    }

    private void OpenOutcomePicker(Event ev, Guid undoGroupId, CodeButton btn)
    {
        if (EventFill.IsOpen) EventFill.Close(); // the panel lies over the picker
        _activeOutcome = new ActiveOutcomeSession(ev, undoGroupId, btn);
        OutcomeOptions.Clear();
        for (var i = 0; i < btn.Outcomes.Count; i++)
        {
            OutcomeOptions.Add(new OutcomeOptionViewModel(this, i, btn.Outcomes[i]));
        }

        _highlightedOutcomeIndex = -1;
        OnPropertyChanged(nameof(IsOutcomePickerOpen));
        OnPropertyChanged(nameof(OutcomePickerTitle));
        OnPropertyChanged(nameof(HighlightedOutcomeIndex));
        ConfirmOutcomeCommand.RaiseCanExecuteChanged();
        CancelOutcomeCommand.RaiseCanExecuteChanged();
        _outcomeTimer.Start(_outcomeTimeout);
    }

    private void CycleOutcome(int delta)
    {
        if (_activeOutcome is null || OutcomeOptions.Count == 0) return;
        int next;
        if (_highlightedOutcomeIndex < 0)
        {
            next = 0;
        }
        else
        {
            next = (_highlightedOutcomeIndex + delta + OutcomeOptions.Count) % OutcomeOptions.Count;
        }

        SetHighlightedOutcome(next);
        _outcomeTimer.Start(_outcomeTimeout);
    }

    private void SetHighlightedOutcome(int index)
    {
        _highlightedOutcomeIndex = index;
        for (var i = 0; i < OutcomeOptions.Count; i++)
        {
            OutcomeOptions[i].IsSelected = i == index;
        }

        OnPropertyChanged(nameof(HighlightedOutcomeIndex));
    }

    private void OnOutcomeTimeout() => CommitOutcomePicker();

    private void ConfirmOutcomePicker() => CommitOutcomePicker();

    private void CancelOutcomeToUnknown()
    {
        if (_activeOutcome is null) return;
        _outcomeTimer.Cancel();
        _activeOutcome = null;
        OutcomeOptions.Clear();
        _highlightedOutcomeIndex = -1;
        CloseOutcomeProperties();
    }

    private void CommitOutcomePicker()
    {
        if (_activeOutcome is not { } session) return;
        _outcomeTimer.Cancel();
        var chosenIndex = _highlightedOutcomeIndex;
        _activeOutcome = null;
        OutcomeOptions.Clear();
        _highlightedOutcomeIndex = -1;
        CloseOutcomeProperties();

        if (chosenIndex < 0 || chosenIndex >= session.Button.Outcomes.Count) return;
        var chosen = session.Button.Outcomes[chosenIndex];
        var updatedEvent = session.Event with { Outcome = Known.Of(chosen) };

        QueueStoreOperation(store =>
        {
            var matchId = _activeMatchId ?? ActiveMatchResolver.EnsureActiveMatch(store, ProjectViewModel.Actor).Id;
            var stored = store.GetEvent(session.Event.Id) ?? (updatedEvent with { MatchId = matchId });
            store.EditEvent(new EditEventCommand(Guid.NewGuid(), session.UndoGroupId, ProjectViewModel.Actor, stored with { Outcome = Known.Of(chosen) }));
            return ReadSnapshot(store);
        });
    }

    private void CloseOutcomeProperties()
    {
        OnPropertyChanged(nameof(IsOutcomePickerOpen));
        OnPropertyChanged(nameof(OutcomePickerTitle));
        OnPropertyChanged(nameof(HighlightedOutcomeIndex));
        ConfirmOutcomeCommand.RaiseCanExecuteChanged();
        CancelOutcomeCommand.RaiseCanExecuteChanged();
    }

    /// <summary>Saves the open outcome picker and drops an open mini-pitch: what comes next must not be followed by a late write of theirs.</summary>
    private void EndTaggingSessions()
    {
        if (IsOutcomePickerOpen) CommitOutcomePicker();
        if (IsMiniPitchOpen) CancelMiniPitchSilent();
    }

    private void EnqueueUndo() => EnqueueUndoRedo(undo: true);

    private void EnqueueRedo() => EnqueueUndoRedo(undo: false);

    private void EnqueueUndoRedo(bool undo)
    {
        if (_project?.Store is null) return;
        CancelMiniPitchSilent();
        if (IsOutcomePickerOpen) CommitOutcomePicker();
        var cmdId = Guid.NewGuid();
        var trackGone = false;
        QueueStoreOperation(store =>
        {
            try
            {
                if (undo) store.Undo(cmdId, ProjectViewModel.Actor);
                else store.Redo(cmdId, ProjectViewModel.Actor);
                return ReadSnapshot(store);
            }
            catch (StorageException ex) when (ex.Code == StorageErrorCodes.NothingToUndo)
            {
                return ReadSnapshot(store);
            }
            catch (StorageException ex) when (ex.Data.Contains(ProjectStore.UndoTrackGone))
            {
                trackGone = true;
                throw new StorageException(ex.Code, Loc.Instance[Strings.TagFillUndoTrack]);
            }
        }, error =>
        {
            if (error is not null)
            {
                EventFill.ShowNote(trackGone ? () => Text[Strings.TagFillUndoTrack] : () => error);
                return;
            }

            SetStatus(Text[undo ? Strings.TagUndoDone : Strings.TagRedoDone]);
            EventFill.FollowUndo();
        });
    }

    private void OpenKeyBindings()
    {
        KeyRebindDialog = new KeyRebindDialogViewModel(
            _registry,
            _keyBindings,
            RefreshShortcutBadges,
            () => KeyRebindDialog = null);
    }

    private void OpenTemplateEditor()
    {
        if (_selectedTemplate is null || _project?.Store is null) return;
        TemplateEditor = new TemplateEditorViewModel(
            _selectedTemplate.Template,
            _selectedTemplate.Buttons,
            SaveEditedTemplateAsync,
            () => TemplateEditor = null);
    }

    private void CloseOpenDialog()
    {
        if (PadSettingsDialog is { } padSettings)
        {
            if (padSettings.IsCapturing) padSettings.CancelCapture(timedOut: false);
            else padSettings.CloseCommand.Execute(null);
        }
        else if (KeyRebindDialog is not null) KeyRebindDialog.CloseCommand.Execute(null);
        else if (TemplateEditor is not null) TemplateEditor = null;
    }

    private void ConfirmOpenDialog()
    {
        if (PadSettingsDialog is { } padSettings)
        {
            padSettings.BeginCapture(); // A on the gamepad: change the selected row (B closes)
        }
        else if (KeyRebindDialog is { HasConflict: true } rebind)
        {
            if (rebind.CanSwap) rebind.ResolveSwapCommand.Execute(null);
            else rebind.ResolveReplaceCommand.Execute(null);
        }
        else if (KeyRebindDialog is not null)
        {
            KeyRebindDialog.CloseCommand.Execute(null);
        }
        else if (TemplateEditor is not null)
        {
            TemplateEditor.SaveCommand.Execute(null);
        }
    }

    private async Task SaveEditedTemplateAsync(Guid originalId, IReadOnlyList<CodeButton> buttons, string? customName)
    {
        if (_project?.Store is null) return;
        Guid savedId = Guid.Empty;
        var queued = QueueStoreOperationAsync(store =>
        {
            var saved = store.SaveTemplateEdit(originalId, buttons, ProjectViewModel.Actor, customName);
            savedId = saved.Id;
            return ReadSnapshot(store);
        });
        _lastQueuedWrite = queued; // so flushing (tests, closing) waits for this save too
        await queued.ConfigureAwait(true);

        if (savedId != Guid.Empty)
        {
            var match = Templates.FirstOrDefault(t => t.Id == savedId);
            if (match is not null) SelectedTemplate = match;
        }
    }

    /// <summary>A write of the fill panel, in the same queue as tagging so that the undo order is the order of the clicks.</summary>
    private Task QueueEventFillWrite(Action<ProjectStore> work)
    {
        var queued = QueueStoreOperationAsync(store =>
        {
            work(store);
            return ReadSnapshot(store);
        });
        _lastQueuedWrite = queued;
        return queued;
    }

    /// <param name="work">The write, run off the UI thread.</param>
    /// <param name="finished">Told on the UI thread how it ended: null, or the error that is now in the status line.</param>
    private void QueueStoreOperation(Func<ProjectStore, StoreSnapshot> work, Action<string?>? finished = null)
    {
        _lastQueuedWrite = QueueStoreOperationAsync(work, finished);
    }

    private async Task QueueStoreOperationAsync(Func<ProjectStore, StoreSnapshot> work, Action<string?>? finished = null)
    {
        Interlocked.Increment(ref _pendingWrites);
        try
        {
            await _storeGate.WaitAsync().ConfigureAwait(true);
            try
            {
                var store = _project?.Store;
                if (store is null) return;
                var snapshot = await Task.Run(() => work(store)).ConfigureAwait(true);
                ApplySnapshot(snapshot);
                finished?.Invoke(null);
            }
            catch (StorageException ex)
            {
                _unreportedWriteError = ex.Message;
                SetStatus(ex.Message);
                finished?.Invoke(ex.Message);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // UI boundary: a failed write is shown in the status line and remembered for the close check; it must not leave the page's queue faulted.
                _unreportedWriteError = ex.Message;
                SetStatus(ex.Message);
            }
            finally
            {
                _storeGate.Release();
            }
        }
        catch (ObjectDisposedException) when (_disposed)
        {
            // The page was closed while this write waited: nothing to apply any more.
        }
        finally
        {
            Interlocked.Decrement(ref _pendingWrites);
        }
    }

    private Task RefreshFromStoreAsync()
    {
        _lastKnownIsOpen = _project?.IsOpen == true;
        _lastKnownVideoCount = _project?.Videos.Count ?? 0;
        if (_project?.Store is null)
        {
            CancelMiniPitchSilent();
            _isCurrentVideoBound = false;
            _activeMatchId = null;
            _activeMatch = null;
            _homeTeam = null;
            _awayTeam = null;
            _matchTitle = null;
            _periods = [];
            _attackingDirections = [];
            LoadBuiltInPreviewTemplates();
            RebuildTeamOptions(null, null, null);
            MissingEvents.Clear();
            RecentEvents.Clear();
            Timeline.ApplyData(
                _video.Info,
                _getPresentedFrame(),
                null,
                null,
                null,
                [],
                [],
                [],
                _selectedTemplate?.Id ?? Guid.Empty,
                _selectedTemplate?.Version ?? 1,
                _selectedTemplate?.Buttons ?? [],
                [],
                new Dictionary<(Guid, int, string), CodeButton?>());
            RaiseStatusProperties();
            return Task.CompletedTask;
        }

        var task = QueueStoreOperationAsync(store =>
        {
            store.EnsureBuiltInTemplates(ProjectViewModel.Actor);
            return ReadSnapshot(store);
        });
        _lastQueuedWrite = task;
        return task;
    }

    private StoreSnapshot ReadSnapshot(ProjectStore store)
    {
        var templates = store.ListTemplates()
            .Select(t => new TemplateOptionViewModel(t, store.ListButtons(t.Id)))
            .ToList();

        var isBound = _video.Info?.VideoId is { } vidHex && VideoId.TryParse(vidHex, out var vid) && store.GetVideo(vid) is not null;
        var match = ActiveMatchResolver.Resolve(store);
        Team? home = null;
        Team? away = null;
        IReadOnlyList<Player> homePlayers = [];
        IReadOnlyList<Player> awayPlayers = [];
        IReadOnlyList<Period> periods = [];
        IReadOnlyList<AttackingDirection> directions = [];
        IReadOnlyList<Event> events = [];
        var resolvedButtons = new Dictionary<(Guid, int, string), CodeButton?>();

        if (match is not null)
        {
            var teams = store.ListTeams().ToDictionary(t => t.Id);
            teams.TryGetValue(match.HomeTeamId, out home);
            teams.TryGetValue(match.AwayTeamId, out away);
            if (home is not null) homePlayers = store.ListPlayers(home.Id);
            if (away is not null) awayPlayers = store.ListPlayers(away.Id);
            periods = store.ListPeriods(match.Id);
            directions = store.ListAttackingDirections(match.Id);
            events = store.ListEvents(match.Id);
            foreach (var ev in events)
            {
                var key = (ev.TemplateId, ev.TemplateVersion, ev.Code);
                if (!resolvedButtons.ContainsKey(key))
                {
                    resolvedButtons[key] = store.GetButton(ev.TemplateId, ev.TemplateVersion, ev.Code);
                }
            }
        }

        return new StoreSnapshot(templates, isBound, match, home, away, homePlayers, awayPlayers, periods, directions, events, resolvedButtons);
    }

    private void ApplySnapshot(StoreSnapshot snapshot)
    {
        var previousTemplateId = _selectedTemplate?.Id;
        Templates.Clear();
        foreach (var t in snapshot.Templates) Templates.Add(t);

        var nextTemplate = (previousTemplateId is { } prevId ? Templates.FirstOrDefault(t => t.Id == prevId) : null)
                           ?? Templates.FirstOrDefault();
        _selectedTemplate = nextTemplate;
        if (_currentPageIndex >= PageCount) _currentPageIndex = 0;
        OnPropertyChanged(nameof(SelectedTemplate));
        RebuildVisibleButtons();

        _isCurrentVideoBound = snapshot.IsVideoBound;
        _activeMatchId = snapshot.Match?.Id;
        _activeMatch = snapshot.Match;
        _homeTeam = snapshot.HomeTeam;
        _awayTeam = snapshot.AwayTeam;
        _matchTitle = ActiveMatchResolver.IsPlaceholder(snapshot.Match) ? null : snapshot.Match!.Title;
        _homePlayers = snapshot.HomePlayers;
        _awayPlayers = snapshot.AwayPlayers;
        _periods = snapshot.Periods;
        _attackingDirections = snapshot.AttackingDirections;
        RebuildTeamOptions(snapshot.Match, snapshot.HomeTeam, snapshot.AwayTeam);

        RebuildEventLists(snapshot.Events, snapshot.ResolvedButtons);
        Timeline.ApplyData(
            _video.Info,
            _getPresentedFrame(),
            snapshot.Match,
            snapshot.HomeTeam,
            snapshot.AwayTeam,
            snapshot.HomePlayers,
            snapshot.AwayPlayers,
            snapshot.Periods,
            _selectedTemplate?.Id ?? Guid.Empty,
            _selectedTemplate?.Version ?? 1,
            _selectedTemplate?.Buttons ?? [],
            snapshot.Events,
            snapshot.ResolvedButtons);
        RaiseStatusProperties();
    }

    private void LoadBuiltInPreviewTemplates()
    {
        var prev = _selectedTemplate?.Id;
        Templates.Clear();
        foreach (var def in BuiltInTemplates.Definitions)
        {
            Templates.Add(new TemplateOptionViewModel(def.Template, def.Buttons));
        }

        _selectedTemplate = (prev is { } id ? Templates.FirstOrDefault(t => t.Id == id) : null) ?? Templates.FirstOrDefault();
        _currentPageIndex = 0;
        OnPropertyChanged(nameof(SelectedTemplate));
        RebuildVisibleButtons();
    }

    private void RebuildVisibleButtons()
    {
        VisibleButtons.Clear();
        if (_selectedTemplate is { } t)
        {
            var offset = _currentPageIndex * BuiltInTemplates.PageSize;
            var slice = t.Buttons.Skip(offset).Take(BuiltInTemplates.PageSize).ToList();
            for (var i = 0; i < slice.Count; i++)
            {
                VisibleButtons.Add(new CodeButtonViewModel(this, slice[i], i + 1, offset + i));
            }
        }

        OnPropertyChanged(nameof(HasMultiplePages));
        OnPropertyChanged(nameof(PageIndicatorText));
        NextPageCommand.RaiseCanExecuteChanged();
        if (IsKeyMapOverlayOpen) RebuildKeyMapRows(); // the pad map names the buttons of this page
    }

    private void RebuildTeamOptions(Match? match, Team? home, Team? away)
    {
        var prevTeamId = _selectedTeam.TeamId;
        TeamOptions.Clear();
        var none = new TeamChoiceViewModel(null, string.Empty);
        TeamOptions.Add(none);

        if (!ActiveMatchResolver.IsPlaceholder(match) && home is not null && away is not null)
        {
            TeamOptions.Add(new TeamChoiceViewModel(home.Id, home.Name, isHome: true));
            TeamOptions.Add(new TeamChoiceViewModel(away.Id, away.Name, isAway: true));
        }

        _selectedTeam = (prevTeamId is { } pid ? TeamOptions.FirstOrDefault(t => t.TeamId == pid) : null) ?? none;
        OnPropertyChanged(nameof(SelectedTeam));
        OnPropertyChanged(nameof(HasMatch));
        OnPropertyChanged(nameof(MatchStatusText));
        RebuildPlayerOptions();
        RefreshPadLanes();
    }

    private static string PlayerLabel(Player p) =>
        p.ShirtNumber.IsKnown
            ? string.Create(CultureInfo.InvariantCulture, $"#{p.ShirtNumber.Value} {p.DisplayName}")
            : p.DisplayName;

    private void RebuildPlayerOptions()
    {
        var prevPlayerId = _selectedPlayer.PlayerId;
        PlayerOptions.Clear();
        var none = new PlayerChoiceViewModel(null, string.Empty);
        PlayerOptions.Add(none);

        var players = _selectedTeam.IsHome ? _homePlayers : _selectedTeam.IsAway ? _awayPlayers : [];
        foreach (var p in players) PlayerOptions.Add(new PlayerChoiceViewModel(p.Id, PlayerLabel(p)));

        _selectedPlayer = (prevPlayerId is { } pid ? PlayerOptions.FirstOrDefault(p => p.PlayerId == pid) : null) ?? none;
        OnPropertyChanged(nameof(SelectedPlayer));
    }

    private void RebuildEventLists(IReadOnlyList<Event> events, IReadOnlyDictionary<(Guid TemplateId, int Version, string Code), CodeButton?> resolvedButtons)
    {
        MissingEvents.Clear();
        RecentEvents.Clear();

        // Only the open video's events (same rule as the timeline); with no video open nothing is filtered.
        if (_video.Info?.VideoId is { } openHex && VideoId.TryParse(openHex, out var openVideoId))
        {
            events = events.Where(e => e.VideoId == openVideoId).ToList();
        }

        var missingIdx = 0;
        foreach (var ev in events)
        {
            resolvedButtons.TryGetValue((ev.TemplateId, ev.TemplateVersion, ev.Code), out var btn);
            var missingLoc = btn?.RequiresLocation == true && !ev.Location.IsKnown;
            var missingOut = btn is { Outcomes.Count: > 0 } && !ev.Outcome.IsKnown;
            if (missingLoc || missingOut)
            {
                MissingEvents.Add(new EventRowViewModel(this, missingIdx++, ev, btn, missingLoc, missingOut, isMissingRow: true));
            }
        }

        var recentIdx = 0;
        foreach (var ev in events.OrderByDescending(e => e.CreatedAt).ThenByDescending(e => e.Span.Start).Take(30))
        {
            resolvedButtons.TryGetValue((ev.TemplateId, ev.TemplateVersion, ev.Code), out var btn);
            RecentEvents.Add(new EventRowViewModel(this, recentIdx++, ev, btn, false, false, isMissingRow: false));
        }

        OnPropertyChanged(nameof(MissingHeaderText));
        OnPropertyChanged(nameof(HasNoMissingEvents));
        OnPropertyChanged(nameof(RecentHeaderText));
    }

    private void RebuildKeyMapRows()
    {
        KeyMapRows.Clear();
        for (var i = 0; i < VisibleButtons.Count; i++)
        {
            var b = VisibleButtons[i];
            KeyMapRows.Add(new KeyMapRowViewModel(b.ShortcutText, b.PadText, $"{b.PrimaryLabel} ({b.SecondaryLabel})"));
        }

        foreach (var cmdId in new[] { "page.next", "team.a", "team.b", "player.next", "player.prev", "player.clear", "location.confirm", "location.skip", "playback.toggle", "step.back", "step.forward", "undo", "redo", "overlay.toggle" })
        {
            var def = _registry.Get(cmdId);
            var keys = string.Join(" / ", _registry.KeysOf(cmdId).Select(k => k.Label));
            var label = Loc.Instance.Language == AppLanguage.Thai ? def.NameTh : def.NameEn;
            KeyMapRows.Add(new KeyMapRowViewModel(keys, _registry.PadOf(cmdId)?.Label ?? "-", label));
        }

        RebuildPadMap();
    }

    private void ClearPendingDurationVisual()
    {
        _pendingDurations.Clear();
        foreach (var b in VisibleButtons) b.IsDurationActive = false;
    }

    /// <summary>A button shows as recording while any controller (or the keyboard) has its duration started.</summary>
    private void RefreshDurationVisuals()
    {
        foreach (var b in VisibleButtons) b.IsDurationActive = _pendingDurations.Values.Any(p => string.Equals(p.Button.Code, b.Code, StringComparison.Ordinal));
    }

    private void SetStatus(string? text)
    {
        _statusText = text;
        OnPropertyChanged(nameof(StatusText));
        OnPropertyChanged(nameof(HasStatusText));
    }

    private void RaiseStatusProperties()
    {
        OnPropertyChanged(nameof(CanTag));
        OnPropertyChanged(nameof(CanEditTemplate));
        OnPropertyChanged(nameof(StatusText));
        OnPropertyChanged(nameof(HasStatusText));
        OpenTemplateEditorCommand.RaiseCanExecuteChanged();
    }

    private void EnqueueTimelineEdit(Guid eventId, Func<Event, Event> change)
    {
        if (_project?.Store is null) return;
        if (IsOutcomePickerOpen) CommitOutcomePicker();
        var cmdId = Guid.NewGuid();
        var undoGroupId = Guid.NewGuid();
        QueueStoreOperation(store =>
        {
            // Apply the change to the NEWEST stored event (like OnMiniPitchConfirm): a queued outcome or location write must not be undone by a stale timeline copy.
            var stored = store.GetEvent(eventId);
            if (stored is null || stored.IsDeleted) return ReadSnapshot(store);
            var updated = change(stored);
            if (!ReferenceEquals(updated, stored) && updated != stored)
            {
                store.EditEvent(new EditEventCommand(cmdId, undoGroupId, ProjectViewModel.Actor, updated));
            }

            return ReadSnapshot(store);
        });
    }

    private void EnqueueTimelineDelete(Guid eventId)
    {
        if (_project?.Store is null) return;
        if (IsOutcomePickerOpen) CommitOutcomePicker();
        var cmdId = Guid.NewGuid();
        var undoGroupId = Guid.NewGuid();
        QueueStoreOperation(store =>
        {
            store.DeleteEvent(new DeleteEventCommand(cmdId, undoGroupId, ProjectViewModel.Actor, eventId));
            return ReadSnapshot(store);
        });
    }

    private void OnVideoChanged(object? sender, PropertyChangedEventArgs e)
    {
        // A cleared video says "everything changed" (an empty name), which the branches below do not cover.
        if (e.PropertyName is not nameof(VideoViewModel.PresentedFrame)) EventFill.FollowVideo();
        if (e.PropertyName is nameof(VideoViewModel.PresentedFrame))
        {
            Timeline.UpdatePlayhead(_getPresentedFrame());
        }
        else if (e.PropertyName is nameof(VideoViewModel.Info) or nameof(VideoViewModel.HasVideo))
        {
            CancelMiniPitchSilent();
            ClearPendingDurationVisual();
            Timeline.UpdateVideo(_video.Info, _getPresentedFrame());
            _ = RefreshFromStoreAsync();
        }
    }

    private void OnProjectChanged(object? sender, PropertyChangedEventArgs e)
    {
        EventFill.FollowVideo();
        var openNow = _project?.IsOpen == true;
        var countNow = _project?.Videos.Count ?? 0;
        if (e.PropertyName is nameof(ProjectViewModel.IsOpen) or nameof(ProjectViewModel.Videos)
            || openNow != _lastKnownIsOpen || countNow != _lastKnownVideoCount)
        {
            CancelMiniPitchSilent();
            ClearPendingDurationVisual();
            _ = RefreshFromStoreAsync();
        }
    }
}
