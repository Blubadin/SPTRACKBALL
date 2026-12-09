using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.Windows.Input;
using Sptb.Desktop.Input;
using Sptb.Desktop.Localization;
using Sptb.Desktop.Mvvm;
using Sptb.Desktop.Resources;
using Sptb.Desktop.Video;
using Sptb.Domain;
using Sptb.Input;

namespace Sptb.Desktop.Pages;

/// <summary>One cell of the on-screen gamepad map (T09, spec section 7): a group heading, or a face button with the event it tags in that group.</summary>
public sealed class PadMapCellViewModel : ObservableObject
{
    private bool _isActive;

    internal PadMapCellViewModel(bool isHeader, int groupIndex, string controlText, string eventText, bool isActive, PadHold hold = PadHold.None)
    {
        IsHeader = isHeader;
        GroupIndex = groupIndex;
        ControlText = controlText;
        EventText = eventText;
        _isActive = isActive;
        Hold = hold;
    }

    /// <summary>Gets whether the cell is a group heading.</summary>
    public bool IsHeader { get; }

    /// <summary>Gets the group (0 face buttons, 1 LB held, 2 View held, 3 Menu held).</summary>
    public int GroupIndex { get; }

    /// <summary>Gets the pad control label from the registry (for example LB+A); empty for a heading.</summary>
    public string ControlText { get; }

    /// <summary>Gets the event name in the current language, or the heading text.</summary>
    public string EventText { get; }

    /// <summary>Gets the hold buttons this cell's binding needs (what the hold buttons of the group are in the registry now).</summary>
    internal PadHold Hold { get; }

    /// <summary>Gets or sets whether this cell's group is the one the held hold-button selects now.</summary>
    public bool IsActive
    {
        get => _isActive;
        internal set => SetProperty(ref _isActive, value);
    }
}

/// <summary>One line of the "which gamepad tags which team" panel (T34), shown while two gamepads are connected.</summary>
public sealed class PadLaneRowViewModel(TagPageViewModel owner, int lane) : LocalizedObject
{
    /// <summary>Gets the controller number, 0 or 1 (shown as 1 and 2).</summary>
    public int Lane { get; } = lane;

    /// <summary>Gets the line: the gamepad, its team and its draft player.</summary>
    public string LineText => owner.PadLaneText(Lane);

    internal void Refresh() => OnPropertyChanged(string.Empty);
}

/// <summary>The gamepad (T09, T34) side of the Tag page: what a pad result does, two gamepads, the lost-pad bar, the on-screen pad map and the gamepad settings.</summary>
public sealed partial class TagPageViewModel
{
    private const string EmptyPadCell = "—";
    private const int PadLaneCount = 2;
    private const int UiSource = -1;
    private static readonly string[] PadGroupTitleKeys = [Strings.TagPadGroupNone, Strings.TagPadGroupLeftBumper, Strings.TagPadGroupView, Strings.TagPadGroupMenu];

    private sealed class PadLaneState
    {
        public bool EverConnected { get; set; }

        public bool Connected { get; set; }

        public bool Lost { get; set; }

        public Guid? PlayerId { get; set; }

        public PadHold Hold { get; set; }
    }

    private readonly PadScrubber _padScrubber = new();
    private readonly PadLaneState[] _padLanes = [new(), new()];
    private IReadOnlyList<double>? _padSpeedValues;
    private bool _padSlowActive;
    private SpeedOption? _speedBeforePadSlow;
    private PadHold _padHold;
    private int? _padOwner;
    private int? _padScrubOwner;
    private int? _padSlowOwner;
    private int? _activePadLane;
    private IPadConfigStore? _padStore;
    private PadSettings _padSettings = PadSettings.Default;
    private bool _padTeamSwap;
    private PadSettingsDialogViewModel? _padSettingsDialog;
    private Func<ITagTimer> _padCaptureTimerFactory = () => new DispatcherTagTimer();

    /// <summary>Gets the cells of the on-screen gamepad map (inside the Ctrl+/ overlay): four headings, then the five face buttons in each of the four groups.</summary>
    public ObservableCollection<PadMapCellViewModel> PadMapCells { get; } = [];

    /// <summary>Gets the lines of the "which gamepad tags which team" panel (one per gamepad; the panel shows while both are connected).</summary>
    public ObservableCollection<PadLaneRowViewModel> PadLaneRows { get; } = [];

    /// <summary>Gets whether a controller that was connected has been lost (the warning bar shows). False for a controller that never connected.</summary>
    public bool IsGamepadDisconnected => _padLanes.Any(l => l.Lost);

    /// <summary>Gets whether two gamepads are connected now: each one then tags its own team, with its own draft player (F-34). With one gamepad everything works as in T09.</summary>
    public bool IsMultiPad => _padLanes[0].Connected && _padLanes[1].Connected;

    /// <summary>Gets whether controller 1 tags the away team and controller 2 the home team (the person swapped them in the gamepad settings).</summary>
    public bool PadTeamSwap => _padTeamSwap;

    /// <summary>Gets the text of the lost-controller warning bar: the one gamepad lost (number and team) when two were in use, else the T09 text.</summary>
    public string GamepadBannerText
    {
        get
        {
            var lost = Enumerable.Range(0, PadLaneCount).Where(l => _padLanes[l].Lost).ToList();
            if (lost.Count == 0 || !_padLanes[1].EverConnected) return Text[Strings.TagPadDisconnected];
            return string.Join(Environment.NewLine, lost.Select(l => Text.Format(Strings.TagPadLaneLost, (l + 1).ToString(CultureInfo.InvariantCulture), PadTeamText(l))));
        }
    }

    /// <summary>Gets the hold buttons (LB / View / Menu) held on the pad now.</summary>
    public PadHold ActivePadHold => _padHold;

    /// <summary>Gets the open gamepad settings dialog, or null.</summary>
    public PadSettingsDialogViewModel? PadSettingsDialog
    {
        get => _padSettingsDialog;
        private set
        {
            if (SetProperty(ref _padSettingsDialog, value))
            {
                OnPropertyChanged(nameof(IsPadSettingsOpen));
                OnPropertyChanged(nameof(IsModalDialogOpen));
            }
        }
    }

    /// <summary>Gets whether the gamepad settings dialog is open.</summary>
    public bool IsPadSettingsOpen => _padSettingsDialog is not null;

    /// <summary>Gets whether the gamepad settings wait for a button: every gamepad then only watches for the binding instead of running commands.</summary>
    internal bool IsPadCaptureActive => _padSettingsDialog is { IsCapturing: true };

    internal CommandLayer PadLayer => CurrentLayer;

    /// <summary>Gets whether the window started closing (the shutdown flush began): the pad then tags and opens nothing more.</summary>
    internal bool IsShutdownStarted { get; private set; }

    internal void MarkShutdownStarted() => IsShutdownStarted = true;

    /// <summary>Raised when the pad asks to move the focus inside a dialog (the view moves it).</summary>
    internal event Action<FocusNavigationDirection>? DialogMoveRequested;

    /// <summary>
    /// Takes over the saved pad configuration (T34): the pad bindings the person changed, which gamepad tags which team and the store later changes are saved to. A file that could not
    /// be used leaves the spec defaults and says so in the status line.
    /// </summary>
    internal void ConfigurePad(IPadConfigStore store, PadConfigLoad load)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(load);
        _padStore = store;
        var problem = load.Problem;
        if (problem == PadFileProblem.None && !_registry.ApplyPadOverrides(load.Config.Bindings))
        {
            problem = PadFileProblem.Invalid; // a hand-edited file with a clash or a binding the pad cannot make: the table stays as it was (the spec)
            store.KeepBackupOfCurrentFile();
        }

        _padSettings = problem == PadFileProblem.None ? load.Config.Settings : PadSettings.Default;
        _padTeamSwap = problem == PadFileProblem.None && load.Config.SwapTeams;
        if (problem != PadFileProblem.None) SetStatus(Text[problem == PadFileProblem.NewerVersion ? Strings.TagPadFileNewer : Strings.TagPadFileBad]);
        RefreshShortcutBadges();
        RefreshPadLanes();
        OnPropertyChanged(nameof(PadTeamSwap));
    }

    /// <summary>Gets the stick and trigger thresholds in use (the file's, or the spec's when the file could not be used).</summary>
    internal PadSettings PadSettingsInUse => _padSettings;

    /// <summary>Makes the timer that ends a wait for a button in the gamepad settings (tests give a manual one).</summary>
    internal void UsePadCaptureTimer(Func<ITagTimer> factory) => _padCaptureTimerFactory = factory ?? throw new ArgumentNullException(nameof(factory));

    private void OpenPadSettings()
    {
        PadSettingsDialog = new PadSettingsDialogViewModel(
            _registry,
            new PadSettingsHost(PersistPadConfig, PadTeamsText, SwapPadTeams, RefreshShortcutBadges, () => PadSettingsDialog = null),
            _padCaptureTimerFactory());
    }

    private string? PersistPadConfig()
    {
        if (_padStore is null) return null;
        try
        {
            _padStore.SaveConfig(new PadConfig(_padSettings, _registry.ExportPadOverrides(), _padTeamSwap));
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return ex.Message;
        }
    }

    private void SwapPadTeams()
    {
        _padTeamSwap = !_padTeamSwap;
        if (IsMultiPad)
        {
            // Each gamepad now tags the other team: its draft player belonged to the old team, and a duration it started belonged to the old team too.
            foreach (var lane in _padLanes) lane.PlayerId = null;
            if (_pendingDurations.Count > 0) SetStatus(Text[Strings.TagPadDurationDropped]);
            ClearPendingDurationVisual();
        }

        RefreshPadLanes(); // the dialog saves the file after this call (once)
        OnPropertyChanged(nameof(PadTeamSwap));
    }

    private string PadTeamsText() => Text.Format(Strings.TagPadSettingsTeams, PadTeamText(0), PadTeamText(1));

    /// <summary>A controller's captured binding for the gamepad settings. Only the gamepad that owns the open dialog may give it.</summary>
    internal void OnPadChordCaptured(int lane, PadChord chord)
    {
        if (_padSettingsDialog is not { IsCapturing: true } dialog) return;
        if (_padOwner is { } owner && owner != lane) return;
        _padOwner ??= lane;
        dialog.SubmitChord(chord);
    }

    /// <summary>Runs one thing the pad asked for (controller 1). Called on the UI thread.</summary>
    internal void HandlePadResult(PadDispatchResult result) => HandlePadResult(0, result);

    /// <summary>Runs one thing controller <paramref name="lane"/> (0 or 1) asked for. Called on the UI thread.</summary>
    internal void HandlePadResult(int lane, PadDispatchResult result)
    {
        var id = result.Command.Id;

        // The window is closing and saving: the pad must not tag or open anything now (only let go of what it was doing).
        if (IsShutdownStarted && result.Kind != PadDispatchKind.Ended) return;

        // A key is being captured in the key dialog: only the pad's Cancel may close it, and the pad is never captured as a key. Letting go still gets through, so a slow motion
        // or scrub that was running does not stay stuck.
        if (KeyRebindDialog is { IsCapturingKey: true } && id != "dialog.cancel" && result.Kind != PadDispatchKind.Ended) return;

        // The gamepad settings wait for a button: the pad is read as a binding then (never as a command).
        if (IsPadCaptureActive && result.Kind != PadDispatchKind.Ended) return;

        // The gamepad that opened the picker, the mini pitch or a dialog owns it until it closes: the other gamepad cannot press into it (F-34, two people must not fight over it).
        if (result.Kind != PadDispatchKind.Ended && CurrentLayer != CommandLayer.Normal && _padOwner is { } owner && owner != lane)
        {
            // Refused, but not silently: the person at the other pad is told who to wait for (not for a held stick or a repeat, only for a press).
            if (result.Kind == PadDispatchKind.Fired) SetStatus(WaitText(lane, owner));
            return;
        }

        var before = _activePadLane;
        _activePadLane = lane;
        try
        {
            switch (result.Kind)
            {
                case PadDispatchKind.Fired or PadDispatchKind.Repeated:
                    switch (id)
                    {
                        case "dialog.move.left": DialogMoveRequested?.Invoke(FocusNavigationDirection.Left); break;
                        case "dialog.move.right": DialogMoveRequested?.Invoke(FocusNavigationDirection.Right); break;
                        case "dialog.move.up" when _padSettingsDialog is { } up: up.MoveSelection(-1); break;
                        case "dialog.move.down" when _padSettingsDialog is { } down: down.MoveSelection(1); break;
                        case "dialog.move.up": DialogMoveRequested?.Invoke(FocusNavigationDirection.Up); break;
                        case "dialog.move.down": DialogMoveRequested?.Invoke(FocusNavigationDirection.Down); break;
                        default: ExecuteCommand(result.Command, result.TimestampTicks, KeyModifiers.None); break;
                    }

                    break;
                case PadDispatchKind.Analog:
                    ApplyPadAnalog(lane, result);
                    break;
                case PadDispatchKind.Ended:
                    EndPadAnalog(lane, id);
                    break;
            }
        }
        finally
        {
            _activePadLane = before;
        }

        if (result.Kind != PadDispatchKind.Ended && CurrentLayer != CommandLayer.Normal) _padOwner ??= lane;
    }

    private string WaitText(int lane, int owner)
    {
        var key = IsOutcomePickerOpen ? Strings.TagPadWaitPicker : IsMiniPitchOpen ? Strings.TagPadWaitMiniPitch : Strings.TagPadWaitDialog;
        return Text.Format(key, (lane + 1).ToString(CultureInfo.InvariantCulture), (owner + 1).ToString(CultureInfo.InvariantCulture));
    }

    /// <summary>The pad appeared or went away (controller 1).</summary>
    internal void OnGamepadConnectionChanged(bool connected, bool tagPageShown = true) => OnGamepadConnectionChanged(0, connected, tagPageShown);

    /// <summary>
    /// Controller <paramref name="lane"/> appeared or went away. A lost controller shows the bar naming it; the video is paused only when no controller is left; the draft (team,
    /// player) and the open picker are left alone, but a layer the lost controller owned goes to whoever presses next.
    /// </summary>
    internal void OnGamepadConnectionChanged(int lane, bool connected, bool tagPageShown = true)
    {
        var state = _padLanes[lane];
        var wasMulti = IsMultiPad;
        if (connected)
        {
            state.EverConnected = true;
            state.Connected = true;
            state.Lost = false;
            SetStatus(Text.Format(Strings.TagPadLaneConnected, (lane + 1).ToString(CultureInfo.InvariantCulture), PadTeamTextForStatus(lane)));
        }
        else
        {
            if (!state.EverConnected) return;
            state.Connected = false;
            EndPadAnalog(lane, null);
            if (_padOwner == lane) _padOwner = null;
            if (tagPageShown && !_padLanes.Any(l => l.Connected)) _video.Pause(); // one gamepad still working: the video goes on; the video of another page is not ours to stop
            state.Lost = true;
            state.Hold = PadHold.None;
            UpdatePadHoldCells();
        }

        OnPadModeChanged(wasMulti, lane, connected);
        OnPropertyChanged(nameof(IsGamepadDisconnected));
        OnPropertyChanged(nameof(GamepadBannerText));
    }

    /// <summary>A hold button (LB / View / Menu) of controller 1 changed: the pad map highlights the group it selects.</summary>
    internal void OnPadHoldChanged(PadHold hold) => OnPadHoldChanged(0, hold);

    /// <summary>A hold button of controller <paramref name="lane"/> changed.</summary>
    internal void OnPadHoldChanged(int lane, PadHold hold)
    {
        _padLanes[lane].Hold = hold;
        _padHold = hold;
        OnPropertyChanged(nameof(ActivePadHold));
        UpdatePadHoldCells();
    }

    private void UpdatePadHoldCells()
    {
        var holds = _padLanes.Where(l => l.Connected).Select(l => l.Hold).ToList();
        if (holds.Count == 0) holds.Add(_padHold);
        foreach (var cell in PadMapCells) cell.IsActive = holds.Contains(cell.Hold);
    }

    // ------------------------------------------------------------------ two gamepads (F-34)

    private bool LaneIsHome(int lane) => (lane == 0) != _padTeamSwap;

    private TeamChoiceViewModel? PadTeamChoice(int lane) =>
        TeamOptions.FirstOrDefault(t => LaneIsHome(lane) ? t.IsHome : t.IsAway);

    private Guid? PadTeamId(int lane) => PadTeamChoice(lane)?.TeamId;

    /// <summary>The team a pad tags, for the status line: its own team with two pads, else the team picked on the page (the only pad follows the page).</summary>
    private string PadTeamTextForStatus(int lane) => IsMultiPad ? PadTeamText(lane) : _selectedTeam.DisplayName;

    private string PadTeamText(int lane) =>
        PadTeamChoice(lane) is { TeamId: not null } team ? team.DisplayName : Text[LaneIsHome(lane) ? Strings.TagPadLaneHome : Strings.TagPadLaneAway];

    private IReadOnlyList<Player> PlayersOfLane(int lane) =>
        PadTeamChoice(lane) is null ? [] : LaneIsHome(lane) ? _homePlayers : _awayPlayers;

    internal string PadLaneText(int lane)
    {
        var playerId = _padLanes[lane].PlayerId;
        var player = playerId is { } id ? PlayersOfLane(lane).FirstOrDefault(p => p.Id == id) : null;
        var playerText = player is null ? Text[Strings.TagDraftPlayerOptional] : PlayerLabel(player);
        return Text.Format(Strings.TagPadLaneRow, (lane + 1).ToString(CultureInfo.InvariantCulture), PadTeamText(lane), playerText);
    }

    private void RefreshPadLanes()
    {
        if (PadLaneRows.Count == 0)
        {
            for (var lane = 0; lane < PadLaneCount; lane++) PadLaneRows.Add(new PadLaneRowViewModel(this, lane));
        }

        foreach (var row in PadLaneRows) row.Refresh();
        OnPropertyChanged(nameof(IsMultiPad));
        OnPropertyChanged(nameof(GamepadBannerText));
    }

    /// <summary>
    /// The number of connected gamepads changed between one and two: the draft is handed over so nothing jumps (a gamepad that was alone keeps its player when the second one joins,
    /// and the one that stays alone continues with its own team and player on the page), and a duration that was waiting for its end is dropped.
    /// </summary>
    private void OnPadModeChanged(bool wasMulti, int changedLane, bool connected)
    {
        var isMulti = IsMultiPad;
        if (wasMulti != isMulti)
        {
            var dropped = _pendingDurations.Count > 0;
            if (dropped) ClearPendingDurationVisual();

            string? modeText = null;
            if (isMulti)
            {
                // The gamepad that was already connected keeps the player of the page draft, if it belongs to its team.
                var existing = 1 - changedLane;
                _padLanes[existing].PlayerId = PadTeamId(existing) is { } team && team == _selectedTeam.TeamId ? _selectedPlayer.PlayerId : null;
                modeText = Text.Format(Strings.TagPadModeTwo, PadTeamText(0), PadTeamText(1));
            }
            else if (!connected && _padLanes.FirstOrDefault(l => l.Connected) is { } remaining)
            {
                var lane = Array.IndexOf(_padLanes, remaining);
                SelectedTeam = PadTeamChoice(lane) ?? TeamOptions[0];
                SelectedPlayer = PlayerOptions.FirstOrDefault(p => p.PlayerId is not null && p.PlayerId == remaining.PlayerId) ?? PlayerOptions[0];
                modeText = Text.Format(Strings.TagPadModeOne, (lane + 1).ToString(CultureInfo.InvariantCulture), _selectedTeam.DisplayName);
            }

            // Say who tags what now (and that a started duration was dropped, if one was).
            if (modeText is not null) SetStatus(dropped ? modeText + " " + Text[Strings.TagPadDurationDropped] : modeText);
            else if (dropped) SetStatus(Text[Strings.TagPadDurationDropped]);
        }

        RefreshPadLanes();
    }

    /// <summary>The team, draft player and where a duration is kept for what is being tagged now: the pad's own team when two gamepads are connected, else the page draft.</summary>
    private (Guid? TeamId, Guid? PlayerId, int Source) ResolveDraft()
    {
        if (_activePadLane is { } lane && IsMultiPad) return (PadTeamId(lane), _padLanes[lane].PlayerId, lane);
        return (_selectedTeam.TeamId, _selectedPlayer.PlayerId, UiSource);
    }

    private bool InPadLaneDraft() => _activePadLane is not null && IsMultiPad;

    private void CyclePadPlayer(int lane, int delta)
    {
        var players = PlayersOfLane(lane);
        if (players.Count == 0) return;
        var ids = new List<Guid?> { null };
        ids.AddRange(players.Select(p => (Guid?)p.Id));
        var index = Math.Max(0, ids.IndexOf(_padLanes[lane].PlayerId));
        _padLanes[lane].PlayerId = ids[(index + delta + ids.Count) % ids.Count];
        PadLaneRows[lane].Refresh();
    }

    private void ClearPadPlayer(int lane)
    {
        _padLanes[lane].PlayerId = null;
        PadLaneRows[lane].Refresh();
    }

    // ------------------------------------------------------------------ the layer owner

    private void OnLayerPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(IsOutcomePickerOpen) or nameof(IsMiniPitchOpen) or nameof(IsModalDialogOpen) && CurrentLayer == CommandLayer.Normal) _padOwner = null;
    }

    // ------------------------------------------------------------------ playback by pad

    private void ApplyPadAnalog(int lane, PadDispatchResult result)
    {
        switch (result.Command.Id)
        {
            case "scrub.back" or "scrub.forward":
                if (_padScrubOwner is { } scrubOwner && scrubOwner != lane) return; // one gamepad scrubs the video at a time
                _padScrubOwner = lane;
                if (_video.Info is not { } info) return;
                var fps = info.FrameRateNumerator / (double)info.FrameRateDenominator;
                var signed = result.Command.Id == "scrub.back" ? -result.Pressure : result.Pressure;
                var frames = _padScrubber.Advance(signed, result.TimestampMs, fps);
                if (frames != 0) _ = _video.StepAsync(frames);
                break;
            case "speed.slow":
                if (_padSlowOwner is { } slowOwner && slowOwner != lane) return;
                _padSlowOwner = lane;
                ApplyPadSlow(result.Pressure);
                break;
        }
    }

    private void ApplyPadSlow(double pressure)
    {
        var speeds = _video.Speeds;
        _padSpeedValues ??= [.. speeds.Select(s => s.Value)];
        if (!_padSlowActive)
        {
            _padSlowActive = true;
            _speedBeforePadSlow = _video.SelectedSpeed;
        }

        var target = PadAnalog.SlowSpeed(pressure, _padSpeedValues);
        var option = speeds.FirstOrDefault(s => Math.Abs(s.Value - target) < 1e-9);
        if (option is not null && !ReferenceEquals(option, _video.SelectedSpeed)) _video.SelectedSpeed = option;
    }

    /// <summary>Ends the pad scrub and slow motion of controller <paramref name="lane"/> (<paramref name="commandId"/> null: both). A controller that does not own it changes nothing.</summary>
    private void EndPadAnalog(int lane, string? commandId)
    {
        if (commandId is null or "scrub.back" or "scrub.forward")
        {
            if (_padScrubOwner == lane)
            {
                _padScrubber.Reset();
                _padScrubOwner = null;
            }
        }

        if (commandId is null or "speed.slow" && _padSlowOwner == lane)
        {
            _padSlowOwner = null;
            if (_padSlowActive)
            {
                _padSlowActive = false;
                if (_speedBeforePadSlow is { } before) _video.SelectedSpeed = before;
                _speedBeforePadSlow = null;
            }
        }
    }

    // ------------------------------------------------------------------ the pad map

    private PadHold PadHoldOfSlot(int slot) => _registry.PadOf($"event.{slot:D2}")?.Hold ?? PadHold.None;

    /// <summary>Rebuilds the pad map from the registry (pad labels, as the person set them) and the button page (event names), in the current language.</summary>
    private void RebuildPadMap()
    {
        PadMapCells.Clear();
        var holds = new List<PadHold>();
        for (var group = 0; group < 4; group++)
        {
            var hold = PadHoldOfSlot((group * 5) + 1);
            holds.Add(hold);
            PadMapCells.Add(new PadMapCellViewModel(true, group, string.Empty, Text[PadGroupTitleKeys[group]], hold == _padHold, hold));
        }

        for (var position = 0; position < 5; position++)
        {
            for (var group = 0; group < 4; group++)
            {
                var slot = (group * 5) + position + 1;
                var chord = _registry.PadOf($"event.{slot:D2}");
                var name = slot <= VisibleButtons.Count ? VisibleButtons[slot - 1].PrimaryLabel : EmptyPadCell;
                PadMapCells.Add(new PadMapCellViewModel(false, group, chord?.Label ?? string.Empty, name, (chord?.Hold ?? PadHold.None) == _padHold, chord?.Hold ?? PadHold.None));
            }
        }

        UpdatePadHoldCells();
    }
}
