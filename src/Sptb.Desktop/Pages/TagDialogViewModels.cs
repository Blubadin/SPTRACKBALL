using System.Collections.ObjectModel;
using System.Globalization;
using Sptb.Desktop.Input;
using Sptb.Desktop.Localization;
using Sptb.Desktop.Mvvm;
using Sptb.Desktop.Resources;
using Sptb.Desktop.Shell;
using Sptb.Domain;
using Sptb.Input;

namespace Sptb.Desktop.Pages;

/// <summary>One command row in the 3-way key rebind dialog.</summary>
public sealed class KeyBindingRowViewModel : LocalizedObject
{
    private readonly CommandRegistry _registry;

    internal KeyBindingRowViewModel(CommandDefinition command, CommandRegistry registry)
    {
        Command = command;
        _registry = registry;
    }

    /// <summary>Gets the underlying command definition.</summary>
    public CommandDefinition Command { get; }

    /// <summary>Gets the command id.</summary>
    public string Id => Command.Id;

    /// <summary>Gets the command display name in the active language.</summary>
    public string DisplayName => Loc.Instance.Language == AppLanguage.Thai ? Command.NameTh : Command.NameEn;

    /// <summary>Gets the layers text.</summary>
    public string LayerText => string.Join(", ", Command.Layers);

    /// <summary>Gets the current key label(s) from <see cref="CommandRegistry"/>.</summary>
    public string KeyText
    {
        get
        {
            var keys = _registry.KeysOf(Command.Id);
            return keys.Count == 0 ? Text[Strings.TagRebindUnbound] : string.Join(" / ", keys.Select(k => k.Label));
        }
    }

    /// <summary>Gets the pad label from <see cref="CommandRegistry"/>.</summary>
    public string PadText => _registry.PadOf(Command.Id)?.Label ?? "-";

    /// <summary>Refreshes displayed properties after a rebind or language change.</summary>
    public void Refresh() => OnPropertyChanged(string.Empty);
}

/// <summary>ViewModel for the 3-way key rebind modal dialog (Swap / Replace / Cancel, spec §5).</summary>
public sealed class KeyRebindDialogViewModel : LocalizedObject
{
    private readonly CommandRegistry _registry;
    private readonly IKeyBindingsStore? _store;
    private readonly Action _onChanged;
    private readonly Action _onClose;
    private KeyBindingRowViewModel? _selectedCommand;
    private RebindAttempt? _pendingAttempt;
    private bool _isCapturingKey;
    private string? _feedbackText;

    internal KeyRebindDialogViewModel(CommandRegistry registry, IKeyBindingsStore? store, Action onChanged, Action onClose)
    {
        _registry = registry;
        _store = store;
        _onChanged = onChanged;
        _onClose = onClose;
        Commands = [.. registry.Commands.Where(c => !CommandRegistry.IsPadOnly(c)).Select(c => new KeyBindingRowViewModel(c, registry))]; // the Present page has no keyboard layer (T34)
        _selectedCommand = Commands.FirstOrDefault();

        StartCaptureCommand = new RelayCommand(_ => BeginCapture(), _ => SelectedCommand is not null);
        ResolveSwapCommand = new RelayCommand(_ => Resolve(RebindChoice.Swap), _ => CanSwap);
        ResolveReplaceCommand = new RelayCommand(_ => Resolve(RebindChoice.Replace), _ => HasConflict);
        ResolveCancelCommand = new RelayCommand(_ => Resolve(RebindChoice.Cancel), _ => HasConflict);
        ResetDefaultsCommand = new RelayCommand(_ => ResetToDefaults());
        CloseCommand = new RelayCommand(_ => Close());
    }

    /// <summary>Gets all commands in registry order.</summary>
    public ObservableCollection<KeyBindingRowViewModel> Commands { get; }

    /// <summary>Gets or sets the selected command row.</summary>
    public KeyBindingRowViewModel? SelectedCommand
    {
        get => _selectedCommand;
        set
        {
            if (SetProperty(ref _selectedCommand, value))
            {
                _pendingAttempt = null;
                _isCapturingKey = false;
                _feedbackText = null;
                RaiseAll();
            }
        }
    }

    /// <summary>Gets whether the dialog is currently waiting for a key press.</summary>
    public bool IsCapturingKey => _isCapturingKey;

    /// <summary>Gets whether a key conflict is awaiting Swap / Replace / Cancel.</summary>
    public bool HasConflict => _pendingAttempt?.Status == RebindStatus.Conflict;

    /// <summary>Gets whether Swap is allowed for the current conflict.</summary>
    public bool CanSwap => _pendingAttempt is { Status: RebindStatus.Conflict, CanSwap: true };

    /// <summary>Gets the translated conflict message naming the clashing command(s).</summary>
    public string ConflictSummaryText
    {
        get
        {
            if (_pendingAttempt is not { Status: RebindStatus.Conflict } attempt) return string.Empty;
            var names = attempt.Conflicts.Select(c =>
            {
                var def = _registry.Get(c.CommandId);
                return Loc.Instance.Language == AppLanguage.Thai ? def.NameTh : def.NameEn;
            });
            return Text.Format(Strings.TagRebindConflictPrompt, attempt.Chord.Label, string.Join(", ", names));
        }
    }

    /// <summary>Gets status/validation feedback text.</summary>
    public string FeedbackText => _feedbackText ?? string.Empty;

    /// <summary>Gets whether feedback text is non-empty.</summary>
    public bool HasFeedback => !string.IsNullOrEmpty(_feedbackText);

    /// <summary>Starts listening for a key press.</summary>
    public RelayCommand StartCaptureCommand { get; }

    /// <summary>Chooses Swap on a conflict.</summary>
    public RelayCommand ResolveSwapCommand { get; }

    /// <summary>Chooses Replace on a conflict.</summary>
    public RelayCommand ResolveReplaceCommand { get; }

    /// <summary>Chooses Cancel on a conflict.</summary>
    public RelayCommand ResolveCancelCommand { get; }

    /// <summary>Resets all keys to spec defaults.</summary>
    public RelayCommand ResetDefaultsCommand { get; }

    /// <summary>Closes the dialog.</summary>
    public RelayCommand CloseCommand { get; }

    /// <summary>Begins capturing a new key for the selected command.</summary>
    public void BeginCapture()
    {
        if (SelectedCommand is null) return;
        _pendingAttempt = null;
        _feedbackText = Text[Strings.TagRebindPressKey];
        _isCapturingKey = true;
        RaiseAll();
    }

    /// <summary>Submits a key chord for the selected command.</summary>
    public void SubmitKey(KeyChord chord)
    {
        if (SelectedCommand is null) return;
        _isCapturingKey = false;
        if (!chord.IsBindable)
        {
            _feedbackText = Text[Strings.TagRebindInvalidKey];
            RaiseAll();
            return;
        }

        var attempt = _registry.TryRebindKey(SelectedCommand.Id, 0, chord);
        switch (attempt.Status)
        {
            case RebindStatus.Applied:
                _pendingAttempt = null;
                _feedbackText = Text.Format(Strings.TagRebindApplied, chord.Label);
                PersistAndNotify();
                break;
            case RebindStatus.Conflict:
                _pendingAttempt = attempt;
                _feedbackText = null;
                break;
            default:
                _pendingAttempt = null;
                _feedbackText = Text[Strings.TagRebindInvalidKey];
                break;
        }

        RaiseAll();
    }

    private void Resolve(RebindChoice choice)
    {
        if (_pendingAttempt is null) return;
        var result = _registry.Resolve(_pendingAttempt, choice);
        _pendingAttempt = null;
        if (result.Status == RebindStatus.Applied)
        {
            _feedbackText = Text[Strings.TagRebindUpdated];
            PersistAndNotify();
        }
        else if (result.Status == RebindStatus.Cancelled)
        {
            _feedbackText = Text[Strings.TagRebindCancelled];
        }
        else
        {
            _feedbackText = result.Message;
        }

        RaiseAll();
    }

    private void ResetToDefaults()
    {
        _registry.ResetToDefaults();
        _pendingAttempt = null;
        _isCapturingKey = false;
        _feedbackText = Text[Strings.TagRebindResetDone];
        PersistAndNotify();
        RaiseAll();
    }

    private void Close()
    {
        _isCapturingKey = false;
        _pendingAttempt = null;
        _onClose();
    }

    private void PersistAndNotify()
    {
        _store?.Save(_registry);
        foreach (var row in Commands) row.Refresh();
        _onChanged();
    }

    private void RaiseAll()
    {
        OnPropertyChanged(string.Empty);
        StartCaptureCommand.RaiseCanExecuteChanged();
        ResolveSwapCommand.RaiseCanExecuteChanged();
        ResolveReplaceCommand.RaiseCanExecuteChanged();
        ResolveCancelCommand.RaiseCanExecuteChanged();
    }
}

/// <summary>One editable button row inside <see cref="TemplateEditorViewModel"/>.</summary>
public sealed class EditableButtonViewModel : ObservableObject
{
    private int _index;
    private string _code;
    private string _labelTh;
    private string _labelEn;
    private ButtonKind _kind;
    private int _leadMs;
    private int _lagMs;
    private bool _requiresLocation;
    private string _outcomesText;
    private string _descriptorsText;
    private Known<string> _spadlType;
    private bool _allowsEndLocation;

    internal EditableButtonViewModel(int index, CodeButton source)
    {
        _index = index;
        _code = source.Code;
        _labelTh = source.LabelTh;
        _labelEn = source.LabelEn;
        _kind = source.Kind;
        _leadMs = source.LeadMs;
        _lagMs = source.LagMs;
        _requiresLocation = source.RequiresLocation;
        _allowsEndLocation = source.AllowsEndLocation;
        _outcomesText = string.Join(", ", source.Outcomes);
        _descriptorsText = string.Join(", ", source.Descriptors);
        _spadlType = source.SpadlType;
    }

    /// <summary>Gets or sets the zero-based row index (drives AutomationIds).</summary>
    public int Index
    {
        get => _index;
        set
        {
            if (SetProperty(ref _index, value)) OnPropertyChanged(string.Empty);
        }
    }

    /// <summary>Gets or sets the ASCII button code.</summary>
    public string Code { get => _code; set => SetProperty(ref _code, value ?? string.Empty); }

    /// <summary>Gets or sets the Thai label.</summary>
    public string LabelTh { get => _labelTh; set => SetProperty(ref _labelTh, value ?? string.Empty); }

    /// <summary>Gets or sets the English label.</summary>
    public string LabelEn { get => _labelEn; set => SetProperty(ref _labelEn, value ?? string.Empty); }

    /// <summary>Gets or sets whether the button is Instant or Duration.</summary>
    public ButtonKind Kind { get => _kind; set => SetProperty(ref _kind, value); }

    /// <summary>Gets or sets clip lead in milliseconds.</summary>
    public int LeadMs { get => _leadMs; set => SetProperty(ref _leadMs, value); }

    /// <summary>Gets or sets clip lag in milliseconds.</summary>
    public int LagMs { get => _lagMs; set => SetProperty(ref _lagMs, value); }

    /// <summary>Gets or sets whether a pitch location is required.</summary>
    public bool RequiresLocation { get => _requiresLocation; set => SetProperty(ref _requiresLocation, value); }

    /// <summary>Gets or sets comma-separated outcomes.</summary>
    public string OutcomesText { get => _outcomesText; set => SetProperty(ref _outcomesText, value ?? string.Empty); }

    /// <summary>Gets or sets comma-separated descriptors.</summary>
    public string DescriptorsText { get => _descriptorsText; set => SetProperty(ref _descriptorsText, value ?? string.Empty); }

    /// <summary>AutomationIds for row controls.</summary>
    public string CodeId => AutomationIds.TagEditorRow(Index, "Code");
    public string LabelThId => AutomationIds.TagEditorRow(Index, "LabelTh");
    public string LabelEnId => AutomationIds.TagEditorRow(Index, "LabelEn");
    public string KindId => AutomationIds.TagEditorRow(Index, "Kind");
    public string LeadId => AutomationIds.TagEditorRow(Index, "Lead");
    public string LagId => AutomationIds.TagEditorRow(Index, "Lag");
    public string LocationId => AutomationIds.TagEditorRow(Index, "Location");
    public string OutcomesId => AutomationIds.TagEditorRow(Index, "Outcomes");
    public string UpId => AutomationIds.TagEditorRow(Index, "Up");
    public string DownId => AutomationIds.TagEditorRow(Index, "Down");
    public string RemoveId => AutomationIds.TagEditorRow(Index, "Remove");

    internal CodeButton ToDomain(Guid templateId) => new()
    {
        TemplateId = templateId,
        Code = Code.Trim(),
        LabelTh = LabelTh.Trim(),
        LabelEn = LabelEn.Trim(),
        Kind = Kind,
        LeadMs = LeadMs,
        LagMs = LagMs,
        RequiresLocation = RequiresLocation,
        AllowsEndLocation = _allowsEndLocation,
        Outcomes = SplitList(OutcomesText),
        Descriptors = SplitList(DescriptorsText),
        SpadlType = _spadlType,
        Hotkey = null,
        PadBinding = null,
    };

    private static string[] SplitList(string text) =>
        [.. text.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Where(s => s.Length > 0)];
}

/// <summary>ViewModel for editing a template (copy-on-write Custom template versioning per F-14).</summary>
public sealed class TemplateEditorViewModel : LocalizedObject
{
    private readonly Func<Guid, IReadOnlyList<CodeButton>, string?, Task> _saveAsync;
    private readonly Action _onClose;
    private EditableButtonViewModel? _selectedButton;
    private string _customName;
    private string? _errorText;
    private bool _isSaving;

    internal TemplateEditorViewModel(CodeTemplate template, IReadOnlyList<CodeButton> buttons, Func<Guid, IReadOnlyList<CodeButton>, string?, Task> saveAsync, Action onClose)
    {
        OriginalTemplate = template;
        _saveAsync = saveAsync;
        _onClose = onClose;
        _customName = template.Level == TemplateLevel.Custom ? template.Name : template.Name + " (custom)";
        Buttons = new ObservableCollection<EditableButtonViewModel>(buttons.Select((b, i) => new EditableButtonViewModel(i, b)));
        _selectedButton = Buttons.FirstOrDefault();

        AddButtonCommand = new RelayCommand(_ => AddButton());
        RemoveButtonCommand = new RelayCommand(p => RemoveButton(p as EditableButtonViewModel ?? SelectedButton), _ => Buttons.Count > 1);
        MoveUpCommand = new RelayCommand(p => MoveButton(p as EditableButtonViewModel ?? SelectedButton, -1));
        MoveDownCommand = new RelayCommand(p => MoveButton(p as EditableButtonViewModel ?? SelectedButton, 1));
        SaveCommand = new AsyncRelayCommand(SaveCoreAsync, ex => { _errorText = ex.Message; OnPropertyChanged(string.Empty); }, () => !_isSaving);
        CancelCommand = new RelayCommand(_ => _onClose(), _ => !_isSaving);
    }

    /// <summary>Gets the template being edited.</summary>
    public CodeTemplate OriginalTemplate { get; }

    /// <summary>Gets whether the original template is built-in (saving creates a new Custom copy).</summary>
    public bool IsCreatingCustomCopy => OriginalTemplate.Level != TemplateLevel.Custom;

    /// <summary>Gets the copy-on-write explanation notice in the active language.</summary>
    public string NoticeText => IsCreatingCustomCopy
        ? Text.Format(Strings.TagEditorBuiltInNotice, OriginalTemplate.Name)
        : Text.Format(Strings.TagEditorCustomVersionNotice, OriginalTemplate.Name, OriginalTemplate.Version.ToString(CultureInfo.InvariantCulture), (OriginalTemplate.Version + 1).ToString(CultureInfo.InvariantCulture));

    /// <summary>Gets or sets the custom template name when creating a Custom copy.</summary>
    public string CustomName { get => _customName; set => SetProperty(ref _customName, value ?? string.Empty); }

    /// <summary>Gets the editable buttons.</summary>
    public ObservableCollection<EditableButtonViewModel> Buttons { get; }

    /// <summary>Gets the button kind options.</summary>
    public IReadOnlyList<ButtonKind> Kinds { get; } = [ButtonKind.Instant, ButtonKind.Duration];

    /// <summary>Gets or sets the selected button row.</summary>
    public EditableButtonViewModel? SelectedButton
    {
        get => _selectedButton;
        set => SetProperty(ref _selectedButton, value);
    }

    /// <summary>Gets any validation error message.</summary>
    public string ErrorText => _errorText ?? string.Empty;

    /// <summary>Gets whether an error is shown.</summary>
    public bool HasError => !string.IsNullOrEmpty(_errorText);

    public RelayCommand AddButtonCommand { get; }
    public RelayCommand RemoveButtonCommand { get; }
    public RelayCommand MoveUpCommand { get; }
    public RelayCommand MoveDownCommand { get; }
    public AsyncRelayCommand SaveCommand { get; }
    public RelayCommand CancelCommand { get; }

    private void AddButton()
    {
        var n = Buttons.Count + 1;
        var code = "CUSTOM_" + n.ToString(CultureInfo.InvariantCulture);
        while (Buttons.Any(b => string.Equals(b.Code, code, StringComparison.Ordinal)))
        {
            n++;
            code = "CUSTOM_" + n.ToString(CultureInfo.InvariantCulture);
        }

        var item = new EditableButtonViewModel(Buttons.Count, new CodeButton
        {
            TemplateId = OriginalTemplate.Id,
            Code = code,
            LabelTh = "เหตุการณ์ " + n.ToString(CultureInfo.InvariantCulture),
            LabelEn = "Event " + n.ToString(CultureInfo.InvariantCulture),
            Kind = ButtonKind.Instant,
            LeadMs = 5000,
            LagMs = 3000,
            RequiresLocation = false,
            AllowsEndLocation = false,
            Outcomes = [],
            Descriptors = [],
            SpadlType = Known.Unknown<string>(UnknownReason.NotApplicable),
            Hotkey = null,
            PadBinding = null,
        });
        Buttons.Add(item);
        SelectedButton = item;
        Reindex();
    }

    private void RemoveButton(EditableButtonViewModel? item)
    {
        if (item is null || Buttons.Count <= 1) return;
        Buttons.Remove(item);
        SelectedButton = Buttons.FirstOrDefault();
        Reindex();
    }

    private void MoveButton(EditableButtonViewModel? item, int delta)
    {
        if (item is null) return;
        var idx = Buttons.IndexOf(item);
        var target = idx + delta;
        if (idx < 0 || target < 0 || target >= Buttons.Count) return;
        Buttons.Move(idx, target);
        Reindex();
    }

    private void Reindex()
    {
        for (var i = 0; i < Buttons.Count; i++) Buttons[i].Index = i;
        RemoveButtonCommand.RaiseCanExecuteChanged();
    }

    private async Task SaveCoreAsync()
    {
        _errorText = Validate();
        if (_errorText is not null)
        {
            OnPropertyChanged(nameof(ErrorText));
            OnPropertyChanged(nameof(HasError));
            return;
        }

        _isSaving = true;
        SaveCommand.RaiseCanExecuteChanged();
        CancelCommand.RaiseCanExecuteChanged();
        try
        {
            var built = Buttons.Select(b => b.ToDomain(OriginalTemplate.Id)).ToList();
            await _saveAsync(OriginalTemplate.Id, built, IsCreatingCustomCopy ? CustomName : null).ConfigureAwait(true);
            _onClose();
        }
        finally
        {
            _isSaving = false;
            SaveCommand.RaiseCanExecuteChanged();
            CancelCommand.RaiseCanExecuteChanged();
        }
    }

    private string? Validate()
    {
        if (Buttons.Count == 0) return Text[Strings.TagEditorErrEmpty];
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var b in Buttons)
        {
            var code = b.Code.Trim();
            if (code.Length == 0 || code.Any(ch => ch < '!' || ch > '~')) return Text[Strings.TagEditorErrCodeAscii];
            if (!seen.Add(code)) return Text.Format(Strings.TagEditorErrDuplicateCode, code);
            if (string.IsNullOrWhiteSpace(b.LabelTh) || string.IsNullOrWhiteSpace(b.LabelEn)) return Text[Strings.TagEditorErrLabels];
            if (b.LeadMs < 0 || b.LagMs < 0) return Text[Strings.TagEditorErrLeadLag];
        }

        return null;
    }
}
