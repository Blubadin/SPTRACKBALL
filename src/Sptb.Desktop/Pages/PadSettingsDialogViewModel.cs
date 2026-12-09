using System.Collections.ObjectModel;
using Sptb.Desktop.Localization;
using Sptb.Desktop.Mvvm;
using Sptb.Desktop.Resources;
using Sptb.Input;

namespace Sptb.Desktop.Pages;

/// <summary>One command row of the gamepad settings (T34): its name, the modes it is read in and the pad binding now in use.</summary>
public sealed class PadBindingRowViewModel : LocalizedObject
{
    private readonly CommandRegistry _registry;

    internal PadBindingRowViewModel(CommandDefinition command, CommandRegistry registry)
    {
        Command = command;
        _registry = registry;
    }

    /// <summary>Gets the command.</summary>
    public CommandDefinition Command { get; }

    /// <summary>Gets the command id.</summary>
    public string Id => Command.Id;

    /// <summary>Gets the name in the language of the program.</summary>
    public string DisplayName => Loc.Instance.Language == AppLanguage.Thai ? Command.NameTh : Command.NameEn;

    /// <summary>Gets the modes (layers) the command is read in, in the language of the program.</summary>
    public string LayerText => string.Join(", ", Command.Layers.Select(LayerName));

    /// <summary>Gets the pad binding now in use (the spec binding unless the person changed it).</summary>
    public string PadText => _registry.PadOf(Command.Id)?.Label ?? "-";

    internal void Refresh() => OnPropertyChanged(string.Empty);

    private string LayerName(CommandLayer layer) => Text[layer switch
    {
        CommandLayer.Normal => Strings.TagLayerNormal,
        CommandLayer.OutcomePicker => Strings.TagLayerOutcomePicker,
        CommandLayer.MiniPitch => Strings.TagLayerMiniPitch,
        CommandLayer.Dialog => Strings.TagLayerDialog,
        _ => Strings.TagLayerPresent,
    }];
}

/// <summary>What the gamepad settings need from the Tag page.</summary>
/// <param name="Save">Writes pad.json; returns null when saved, else the reason it was not.</param>
/// <param name="GetTeamsText">Says which gamepad tags which team now.</param>
/// <param name="SwapTeams">Swaps the teams of the two gamepads.</param>
/// <param name="Changed">The bindings changed (badges, pad map).</param>
/// <param name="Close">Closes the dialog.</param>
internal sealed record PadSettingsHost(Func<string?> Save, Func<string> GetTeamsText, Action SwapTeams, Action Changed, Action Close);

/// <summary>
/// The gamepad settings (T34, F-34): every command with its pad binding; "Change" waits for the next button (or hold-button chord) pressed on a gamepad and gives it to the command.
/// A binding another command already uses in the same mode is refused and nothing is saved (never taken from the other command), so every command always keeps a binding and the
/// OK / Cancel of a dialog and the way out of the picker and the mini pitch stay pressable. Each change is saved at once to pad.json.
/// </summary>
public sealed class PadSettingsDialogViewModel : LocalizedObject
{
    /// <summary>How long "Change" waits for a button before it gives up.</summary>
    public static readonly TimeSpan CaptureTimeout = TimeSpan.FromSeconds(10);

    private readonly CommandRegistry _registry;
    private readonly PadSettingsHost _host;
    private readonly ITagTimer _timeout;
    private PadBindingRowViewModel? _selected;
    private bool _isCapturing;
    private Func<string>? _feedback;

    internal PadSettingsDialogViewModel(CommandRegistry registry, PadSettingsHost host, ITagTimer timeout)
    {
        _registry = registry;
        _host = host;
        _timeout = timeout;
        _timeout.Tick += (_, _) => CancelCapture(timedOut: true);
        Commands = [.. registry.Commands.Select(c => new PadBindingRowViewModel(c, registry))];
        _selected = Commands.FirstOrDefault();

        StartCaptureCommand = new RelayCommand(_ => BeginCapture(), _ => SelectedCommand is not null && !IsCapturing);
        CancelCaptureCommand = new RelayCommand(_ => CancelCapture(timedOut: false), _ => IsCapturing);
        SwapTeamsCommand = new RelayCommand(_ => SwapTeams());
        ResetDefaultsCommand = new RelayCommand(_ => ResetToDefaults());
        CloseCommand = new RelayCommand(_ => Close());
    }

    /// <summary>Gets every command in registry order.</summary>
    public ObservableCollection<PadBindingRowViewModel> Commands { get; }

    /// <summary>Gets or sets the selected row.</summary>
    public PadBindingRowViewModel? SelectedCommand
    {
        get => _selected;
        set
        {
            if (SetProperty(ref _selected, value))
            {
                StopCapture();
                _feedback = null;
                RaiseAll();
            }
        }
    }

    /// <summary>Gets whether the dialog waits for a button on the gamepad.</summary>
    public bool IsCapturing => _isCapturing;

    /// <summary>Gets the message about the last change or refusal.</summary>
    public string FeedbackText => _feedback?.Invoke() ?? string.Empty;

    /// <summary>Gets whether there is a message.</summary>
    public bool HasFeedback => _feedback is not null;

    /// <summary>Gets which gamepad tags which team.</summary>
    public string TeamsText => _host.GetTeamsText();

    /// <summary>Gets the command that waits for the next button.</summary>
    public RelayCommand StartCaptureCommand { get; }

    /// <summary>Gets the command that stops waiting.</summary>
    public RelayCommand CancelCaptureCommand { get; }

    /// <summary>Gets the command that swaps the teams of the two gamepads.</summary>
    public RelayCommand SwapTeamsCommand { get; }

    /// <summary>Gets the command that returns every binding to the spec.</summary>
    public RelayCommand ResetDefaultsCommand { get; }

    /// <summary>Gets the command that closes the dialog.</summary>
    public RelayCommand CloseCommand { get; }

    /// <summary>Starts waiting for the next button on the selected row.</summary>
    public void BeginCapture()
    {
        if (SelectedCommand is null || IsCapturing) return;
        _isCapturing = true;
        _feedback = () => Text[Strings.TagPadSettingsPressButton];
        _timeout.Start(CaptureTimeout);
        RaiseAll();
    }

    /// <summary>Stops waiting; nothing changes.</summary>
    public void CancelCapture(bool timedOut)
    {
        if (!IsCapturing) return;
        StopCapture();
        _feedback = timedOut ? () => Text[Strings.TagPadSettingsTimedOut] : null;
        RaiseAll();
    }

    /// <summary>Gives the selected command the binding the person just made on the gamepad.</summary>
    public void SubmitChord(PadChord chord)
    {
        if (!IsCapturing || SelectedCommand is not { } row) return;
        StopCapture();
        var result = _registry.TryRebindPad(row.Id, chord);
        switch (result.Status)
        {
            case PadRebindStatus.Applied:
                var label = chord.Label;
                if (_host.Save() is { } error)
                {
                    _feedback = () => Text.Format(Strings.TagPadSettingsSaveFailed, error);
                }
                else
                {
                    _feedback = () => Text.Format(Strings.TagPadSettingsApplied, label);
                }

                RefreshRows();
                _host.Changed();
                break;
            case PadRebindStatus.Conflict:
                var other = _registry.Get(result.ConflictCommandId!);
                var attempted = chord.Label;
                _feedback = () => Text.Format(Strings.TagPadSettingsConflict, attempted, Loc.Instance.Language == AppLanguage.Thai ? other.NameTh : other.NameEn);
                break;
            default:
                _feedback = () => Text[Strings.TagPadSettingsInvalid];
                break;
        }

        RaiseAll();
    }

    /// <summary>Moves the selected row up (-1) or down (1) without wrapping (the gamepad's cross).</summary>
    public void MoveSelection(int delta)
    {
        if (Commands.Count == 0) return;
        var index = _selected is null ? -1 : Commands.IndexOf(_selected);
        var next = Math.Clamp(index + delta, 0, Commands.Count - 1);
        SelectedCommand = Commands[next];
    }

    private void SwapTeams()
    {
        _host.SwapTeams();
        _feedback = SaveMessage(() => Text[Strings.TagPadSettingsTeamsSwapped]);
        RaiseAll();
    }

    private void ResetToDefaults()
    {
        StopCapture();
        _registry.ResetPadToDefaults();
        _feedback = SaveMessage(() => Text[Strings.TagPadSettingsResetDone]);
        RefreshRows();
        _host.Changed();
        RaiseAll();
    }

    private Func<string> SaveMessage(Func<string> ok)
    {
        var error = _host.Save();
        return error is null ? ok : () => Text.Format(Strings.TagPadSettingsSaveFailed, error);
    }

    private void Close()
    {
        StopCapture();
        _timeout.Dispose();
        _host.Close();
    }

    private void StopCapture()
    {
        _isCapturing = false;
        _timeout.Cancel();
    }

    private void RefreshRows()
    {
        foreach (var row in Commands) row.Refresh();
    }

    private void RaiseAll()
    {
        OnPropertyChanged(string.Empty);
        StartCaptureCommand.RaiseCanExecuteChanged();
        CancelCaptureCommand.RaiseCanExecuteChanged();
    }
}
