using System.Collections.ObjectModel;
using System.Windows.Input;
using Sptb.Desktop.Localization;
using Sptb.Desktop.Mvvm;
using Sptb.Desktop.Resources;
using Sptb.Desktop.Video;
using Sptb.Input;

namespace Sptb.Desktop.Pages;

/// <summary>One cell of the on-screen gamepad map (T09, spec section 7): a group heading, or a face button with the event it tags in that group.</summary>
public sealed class PadMapCellViewModel : ObservableObject
{
    private bool _isActive;

    internal PadMapCellViewModel(bool isHeader, int groupIndex, string controlText, string eventText, bool isActive)
    {
        IsHeader = isHeader;
        GroupIndex = groupIndex;
        ControlText = controlText;
        EventText = eventText;
        _isActive = isActive;
    }

    /// <summary>Gets whether the cell is a group heading.</summary>
    public bool IsHeader { get; }

    /// <summary>Gets the group (0 face buttons, 1 LB held, 2 View held, 3 Menu held).</summary>
    public int GroupIndex { get; }

    /// <summary>Gets the pad control label from the registry (for example LB+A); empty for a heading.</summary>
    public string ControlText { get; }

    /// <summary>Gets the event name in the current language, or the heading text.</summary>
    public string EventText { get; }

    /// <summary>Gets or sets whether this cell's group is the one the held hold-button selects now.</summary>
    public bool IsActive
    {
        get => _isActive;
        internal set => SetProperty(ref _isActive, value);
    }
}

/// <summary>The gamepad (T09) side of the Tag page: what a pad result does, the lost-pad bar and the on-screen pad map.</summary>
public sealed partial class TagPageViewModel
{
    private const string EmptyPadCell = "—";
    private static readonly string[] PadGroupTitleKeys = [Strings.TagPadGroupNone, Strings.TagPadGroupLeftBumper, Strings.TagPadGroupView, Strings.TagPadGroupMenu];

    private readonly PadScrubber _padScrubber = new();
    private IReadOnlyList<double>? _padSpeedValues;
    private bool _padEverConnected;
    private bool _isGamepadDisconnected;
    private bool _padSlowActive;
    private SpeedOption? _speedBeforePadSlow;
    private PadHold _padHold;

    /// <summary>Gets the cells of the on-screen gamepad map (inside the Ctrl+/ overlay): four headings, then the five face buttons in each of the four groups.</summary>
    public ObservableCollection<PadMapCellViewModel> PadMapCells { get; } = [];

    /// <summary>Gets whether a controller that was connected has been lost (the warning bar shows). False for a controller that never connected.</summary>
    public bool IsGamepadDisconnected
    {
        get => _isGamepadDisconnected;
        private set
        {
            if (SetProperty(ref _isGamepadDisconnected, value)) OnPropertyChanged(nameof(GamepadBannerText));
        }
    }

    /// <summary>Gets the text of the lost-controller warning bar.</summary>
    public string GamepadBannerText => Text[Strings.TagPadDisconnected];

    /// <summary>Gets the hold buttons (LB / View / Menu) held on the pad now.</summary>
    public PadHold ActivePadHold => _padHold;

    internal CommandLayer PadLayer => CurrentLayer;

    /// <summary>Gets whether the window started closing (the shutdown flush began): the pad then tags and opens nothing more.</summary>
    internal bool IsShutdownStarted { get; private set; }

    internal void MarkShutdownStarted() => IsShutdownStarted = true;

    /// <summary>Raised when the pad asks to move the focus inside a dialog (the view moves it).</summary>
    internal event Action<FocusNavigationDirection>? DialogMoveRequested;

    /// <summary>Runs one thing the pad asked for. Called on the UI thread.</summary>
    internal void HandlePadResult(PadDispatchResult result)
    {
        var id = result.Command.Id;

        // The window is closing and saving: the pad must not tag or open anything now (only let go of what it was doing).
        if (IsShutdownStarted && result.Kind != PadDispatchKind.Ended) return;

        // A key is being captured in the key dialog: only the pad's Cancel may close it, and the pad is never captured as a key. Letting go still gets through, so a slow motion
        // or scrub that was running does not stay stuck.
        if (KeyRebindDialog is { IsCapturingKey: true } && id != "dialog.cancel" && result.Kind != PadDispatchKind.Ended) return;

        switch (result.Kind)
        {
            case PadDispatchKind.Fired or PadDispatchKind.Repeated:
                switch (id)
                {
                    case "dialog.move.left": DialogMoveRequested?.Invoke(FocusNavigationDirection.Left); break;
                    case "dialog.move.right": DialogMoveRequested?.Invoke(FocusNavigationDirection.Right); break;
                    case "dialog.move.up": DialogMoveRequested?.Invoke(FocusNavigationDirection.Up); break;
                    case "dialog.move.down": DialogMoveRequested?.Invoke(FocusNavigationDirection.Down); break;
                    default: ExecuteCommand(result.Command, result.TimestampTicks, KeyModifiers.None); break;
                }

                break;
            case PadDispatchKind.Analog:
                ApplyPadAnalog(result);
                break;
            case PadDispatchKind.Ended:
                EndPadAnalog(id);
                break;
        }
    }

    /// <summary>The pad appeared or went away. A pad that was lost pauses the video and shows the bar; the draft (team, player) and the open picker are left alone.</summary>
    internal void OnGamepadConnectionChanged(bool connected, bool tagPageShown = true)
    {
        if (connected)
        {
            _padEverConnected = true;
            if (IsGamepadDisconnected)
            {
                IsGamepadDisconnected = false;
                SetStatus(Text[Strings.TagPadReconnected]);
            }

            return;
        }

        if (!_padEverConnected) return;
        EndPadAnalog(null);
        if (tagPageShown) _video.Pause(); // the video of another page is not ours to stop
        IsGamepadDisconnected = true;
    }

    /// <summary>The hold buttons changed: the pad map highlights the group they select.</summary>
    internal void OnPadHoldChanged(PadHold hold)
    {
        _padHold = hold;
        OnPropertyChanged(nameof(ActivePadHold));
        var holds = PadGroupHolds();
        foreach (var cell in PadMapCells) cell.IsActive = holds[cell.GroupIndex] == hold;
    }

    private void ApplyPadAnalog(PadDispatchResult result)
    {
        switch (result.Command.Id)
        {
            case "scrub.back" or "scrub.forward":
                if (_video.Info is not { } info) return;
                var fps = info.FrameRateNumerator / (double)info.FrameRateDenominator;
                var signed = result.Command.Id == "scrub.back" ? -result.Pressure : result.Pressure;
                var frames = _padScrubber.Advance(signed, result.TimestampMs, fps);
                if (frames != 0) _ = _video.StepAsync(frames);
                break;
            case "speed.slow":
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

    /// <summary>Ends the pad scrub and slow motion (<paramref name="commandId"/> null: both).</summary>
    private void EndPadAnalog(string? commandId)
    {
        if (commandId is null or "scrub.back" or "scrub.forward") _padScrubber.Reset();
        if (commandId is null or "speed.slow" && _padSlowActive)
        {
            _padSlowActive = false;
            if (_speedBeforePadSlow is { } before) _video.SelectedSpeed = before;
            _speedBeforePadSlow = null;
        }
    }

    private PadHold[] PadGroupHolds()
    {
        var holds = new PadHold[4];
        for (var group = 0; group < 4; group++) holds[group] = _registry.Get($"event.{(group * 5) + 1:D2}").Pad?.Hold ?? PadHold.None;
        return holds;
    }

    /// <summary>Rebuilds the pad map from the registry (pad labels) and the button page (event names), in the current language.</summary>
    private void RebuildPadMap()
    {
        PadMapCells.Clear();
        var holds = PadGroupHolds();
        for (var group = 0; group < 4; group++)
        {
            PadMapCells.Add(new PadMapCellViewModel(true, group, string.Empty, Text[PadGroupTitleKeys[group]], holds[group] == _padHold));
        }

        for (var position = 0; position < 5; position++)
        {
            for (var group = 0; group < 4; group++)
            {
                var slot = (group * 5) + position + 1;
                var control = _registry.Get($"event.{slot:D2}").Pad?.Label ?? string.Empty;
                var name = slot <= VisibleButtons.Count ? VisibleButtons[slot - 1].PrimaryLabel : EmptyPadCell;
                PadMapCells.Add(new PadMapCellViewModel(false, group, control, name, holds[group] == _padHold));
            }
        }
    }
}
