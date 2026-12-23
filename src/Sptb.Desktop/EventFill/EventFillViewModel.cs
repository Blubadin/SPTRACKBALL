using System.Globalization;
using Sptb.Analytics.EventFill;
using Sptb.Desktop.Localization;
using Sptb.Desktop.Mvvm;
using Sptb.Desktop.Resources;
using Sptb.Desktop.Shell;
using Sptb.Domain;
using Sptb.Storage;

namespace Sptb.Desktop.EventFill;

/// <summary>What the panel needs from the page that owns it.</summary>
/// <param name="Store">The open project's store, or null.</param>
/// <param name="VideoId">The open video, or null.</param>
/// <param name="Write">Runs a write in the page's tagging queue (after the writes already queued); completes when it ran.</param>
/// <param name="Seek">Shows a frame.</param>
/// <param name="TimeText">The time of a frame as shown to people.</param>
/// <param name="Actor">The name written in the audit trail.</param>
public sealed record EventFillHost(
    Func<ProjectStore?> Store,
    Func<VideoId?> VideoId,
    Func<Action<ProjectStore>, Task> Write,
    Func<long, Task> Seek,
    Func<long, string> TimeText,
    string Actor);

/// <summary>One button that names the player of an event.</summary>
public sealed record EventFillSuggestionViewModel(string Text, RelayCommand Command, string AutomationId);

/// <summary>One event of the preview.</summary>
public sealed class EventFillRowViewModel
{
    internal EventFillRowViewModel(int index, Guid eventId)
    {
        EventId = eventId;
        AutomationId = AutomationIds.TagEventFillRow(index);
        AskAutomationId = AutomationIds.TagEventFillAsk(index);
        PlayersAutomationId = AutomationIds.TagEventFillSuggestions(index);
    }

    /// <summary>Gets the event.</summary>
    public Guid EventId { get; }

    /// <summary>Gets the button name and time.</summary>
    public string TitleText { get; init; } = string.Empty;

    /// <summary>Gets what saving would do.</summary>
    public string OutcomeText { get; init; } = string.Empty;

    /// <summary>Gets why.</summary>
    public string CauseText { get; init; } = string.Empty;

    /// <summary>Gets a value indicating whether there is a cause.</summary>
    public bool HasCause => CauseText.Length > 0;

    /// <summary>Gets a value indicating whether the person can ask CV for this location button.</summary>
    public bool ShowAsk { get; init; }

    /// <summary>Gets the command of that button.</summary>
    public RelayCommand? AskCommand { get; init; }

    /// <summary>Gets the command that shows the event in the video.</summary>
    public required RelayCommand JumpCommand { get; init; }

    /// <summary>Gets the offered players.</summary>
    public IReadOnlyList<EventFillSuggestionViewModel> Suggestions { get; init; } = [];

    /// <summary>Gets a value indicating whether an unidentified player was near the ball.</summary>
    public bool ShowIdentityNote { get; init; }

    /// <summary>Gets the AutomationId of the row.</summary>
    public string AutomationId { get; }

    /// <summary>Gets the AutomationId of the player buttons.</summary>
    public string PlayersAutomationId { get; }

    /// <summary>Gets the AutomationId of the ask button.</summary>
    public string AskAutomationId { get; }
}

/// <summary>The "fill locations from CV" panel of the Tag page (T19b). Opening it only plans and shows; only the two kinds of button write.</summary>
public sealed class EventFillViewModel : LocalizedObject, IDisposable
{
    private readonly EventFillHost _host;
    private readonly HashSet<Guid> _requested = [];
    private CancellationTokenSource _context = new();
    private CancellationTokenSource? _loading;
    private Task _running = Task.CompletedTask;
    private (ProjectStore? Store, VideoId? Video) _openedFor;
    private EventFillLoad? _load;
    private Func<string> _message = () => string.Empty;
    private bool _isOpen;
    private bool _isBusy;
    private bool _recompute;

    /// <summary>Creates the panel's view model.</summary>
    public EventFillViewModel(EventFillHost host)
    {
        _host = host ?? throw new ArgumentNullException(nameof(host));
        OpenCommand = new RelayCommand(_ => Open());
        CloseCommand = new RelayCommand(_ => Close());
        RefreshCommand = new RelayCommand(_ => Reload(), _ => !IsBusy);
        SaveCommand = new RelayCommand(_ => Save(), _ => CanSave);
    }

    /// <summary>Gets the command that opens the panel.</summary>
    public RelayCommand OpenCommand { get; }

    /// <summary>Gets the command that closes it.</summary>
    public RelayCommand CloseCommand { get; }

    /// <summary>Gets the command that plans again.</summary>
    public RelayCommand RefreshCommand { get; }

    /// <summary>Gets the command that saves what is shown.</summary>
    public RelayCommand SaveCommand { get; }

    /// <summary>Gets a value indicating whether the panel is shown.</summary>
    public bool IsOpen => _isOpen;

    /// <summary>Gets a value indicating whether it is reading or saving.</summary>
    public bool IsBusy => _isBusy;

    /// <summary>Gets or sets a value indicating whether locations CV filled before are planned again (off by default).</summary>
    public bool Recompute
    {
        get => _recompute;
        set
        {
            if (SetProperty(ref _recompute, value) && _isOpen) Reload();
        }
    }

    /// <summary>Gets the state or result line.</summary>
    public string MessageText => _isBusy ? Text[Strings.TagFillWorking] : _message();

    /// <summary>Gets the counts of the preview.</summary>
    public string SummaryText { get; private set; } = string.Empty;

    /// <summary>Gets the rows.</summary>
    public IReadOnlyList<EventFillRowViewModel> Rows { get; private set; } = [];

    /// <summary>Gets a value indicating whether saving would change something.</summary>
    public bool CanSave => !_isBusy && _load?.Preview is { } preview && preview.Plan.Events.Any(EventFillService.Changes);

    /// <summary>Gets the task of the latest load or write (tests).</summary>
    internal Task Running => _running;

    /// <summary>Gets what is shown (tests).</summary>
    internal EventFillLoad? Shown => _load;

    /// <summary>Opens the panel and plans.</summary>
    public void Open()
    {
        _isOpen = true;
        _openedFor = (_host.Store(), _host.VideoId());
        _requested.Clear();
        _recompute = false;
        OnPropertyChanged(string.Empty);
        Reload();
    }

    /// <summary>Closes the panel and drops a running load. A save already pressed still runs.</summary>
    public void Close()
    {
        _loading?.Cancel();
        _isOpen = false;
        _isBusy = false;
        _load = null;
        _message = () => string.Empty;
        Show();
        OnPropertyChanged(string.Empty);
    }

    /// <summary>After a video or project notice: when it is no longer the one the panel was opened for, closes, and a save still waiting in the queue writes nothing.</summary>
    public void FollowVideo()
    {
        if (ReferenceEquals(_openedFor.Store, _host.Store()) && _openedFor.Video == _host.VideoId()) return;
        _openedFor = (null, null);
        Abandon();
    }

    private void Abandon()
    {
        _context.Cancel();
        _context = new CancellationTokenSource();
        if (_isOpen) Close();
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        _context.Cancel();
        _loading?.Cancel();
    }

    /// <inheritdoc/>
    protected override void OnLanguageChanged()
    {
        Show();
        OnPropertyChanged(string.Empty);
    }

    private void Reload()
    {
        _message = () => string.Empty;
        _running = LoadAsync();
    }

    private async Task LoadAsync()
    {
        _loading?.Cancel();
        var loading = _loading = new CancellationTokenSource();
        var cancel = loading.Token;
        SetBusy(true);
        var store = _host.Store();
        var videoId = _host.VideoId();
        var requested = _requested.ToHashSet();
        var recompute = _recompute;
        try
        {
            var load = await Task.Run(() => EventFillService.Load(store, videoId, requested, recompute, cancel), cancel).ConfigureAwait(true);
            if (cancel.IsCancellationRequested) return;
            _load = load;
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            // A cancelled load (or one that lost its project while being cancelled) is nobody's error.
            if (cancel.IsCancellationRequested) return;
            _load = null;
            _message = () => Text.Format(Strings.TagFillFailed, error.Message);
        }

        SetBusy(false);
        Show();
    }

    private void Save()
    {
        if (_load?.Preview is { } shown) _running = SaveAsync(shown);
    }

    private async Task SaveAsync(EventFillPreview shown)
    {
        var context = _context.Token;
        _loading?.Cancel();
        SetBusy(true);
        EventFillSave? saved = null;
        var commandId = Guid.NewGuid();
        await _host.Write(store =>
        {
            if (!context.IsCancellationRequested) saved = EventFillService.Save(store, shown, commandId, _host.Actor, context);
        }).ConfigureAwait(true);
        if (context.IsCancellationRequested || !_isOpen) return;

        switch (saved)
        {
            case { Outcome: EventFillSaveOutcome.Saved } done:
                await LoadAsync().ConfigureAwait(true);
                _message = () => Text.Format(Strings.TagFillSaved, Number(done.Filled), Number(done.Unknown), Number(done.Skipped));
                break;
            case { Outcome: EventFillSaveOutcome.Changed } changed:
                _load = changed.Load;
                _message = () => Text[Strings.TagFillChanged];
                break;
            default:
                _message = () => Text[Strings.TagFillNotSaved]; // the queue shows the store's own words in the status line
                break;
        }

        SetBusy(false);
        Show();
    }

    private async Task ConfirmAsync(Guid eventId, Guid playerId, Guid? teamId)
    {
        var context = _context.Token;
        SetBusy(true);
        var done = false;
        var command = new ConfirmEventPlayerCommand(Guid.NewGuid(), Guid.NewGuid(), _host.Actor, eventId, playerId, teamId);
        await _host.Write(store =>
        {
            if (context.IsCancellationRequested) return;
            store.ConfirmEventPlayer(command);
            done = true;
        }).ConfigureAwait(true);
        if (context.IsCancellationRequested || !_isOpen) return;
        await LoadAsync().ConfigureAwait(true);
        if (!done)
        {
            _message = () => Text[Strings.TagFillNotSaved];
            OnPropertyChanged(nameof(MessageText));
        }
    }

    private void SetBusy(bool busy)
    {
        _isBusy = busy;
        OnPropertyChanged(nameof(IsBusy));
        OnPropertyChanged(nameof(MessageText));
        OnPropertyChanged(nameof(CanSave));
        RefreshCommand.RaiseCanExecuteChanged();
        SaveCommand.RaiseCanExecuteChanged();
    }

    /// <summary>Turns <see cref="_load"/> into texts and rows in the current language.</summary>
    private void Show()
    {
        if (_load?.Block is { } block)
        {
            SummaryText = Text[BlockKey(block)];
            Rows = [];
        }
        else if (_load?.Preview is { } preview)
        {
            SummaryText = Summary(preview.Plan);
            Rows = BuildRows(preview);
        }
        else
        {
            SummaryText = string.Empty;
            Rows = [];
        }

        OnPropertyChanged(nameof(SummaryText));
        OnPropertyChanged(nameof(Rows));
        OnPropertyChanged(nameof(MessageText));
        OnPropertyChanged(nameof(CanSave));
        SaveCommand.RaiseCanExecuteChanged();
    }

    private string Summary(EventFillPlan plan)
    {
        var lines = new List<string>
        {
            Text.Format(Strings.TagFillSummary,
                Number(plan.Summary.Filled.Values.Sum()), Number(plan.Summary.Unknown.Values.Sum()), Number(plan.Summary.Skipped.Values.Sum())),
        };
        lines.AddRange(plan.Summary.UnknownByDiagnostic.OrderByDescending(p => p.Value).ThenBy(p => p.Key)
            .Select(p => Text.Format(Strings.TagFillSummaryUnknown, Text[DiagnosticKey(p.Key)], Number(p.Value))));
        lines.AddRange(plan.Summary.Skipped.OrderByDescending(p => p.Value).ThenBy(p => p.Key)
            .Select(p => Text.Format(Strings.TagFillSummarySkipped, Text[SkipKey(p.Key)], Number(p.Value))));
        return string.Join(Environment.NewLine, lines);
    }

    private List<EventFillRowViewModel> BuildRows(EventFillPreview preview)
    {
        var rows = new List<EventFillRowViewModel>();
        var thai = Loc.Instance.Language == AppLanguage.Thai;
        foreach (var result in preview.Plan.Events)
        {
            var ask = result.Skip == EventSkipReason.RequiresLocation;
            if (result.Outcome == EventFillOutcome.Skipped && !ask && result.Suggestions.Count == 0 && result.TracksNeedingIdentity.Count == 0) continue;

            var e = result.Event;
            var index = rows.Count;
            var eventId = e.Id;
            var start = e.Span.Start;
            var label = preview.Buttons.TryGetValue(new EventButtonKey(e.TemplateId, e.TemplateVersion, e.Code), out var button)
                ? (thai ? button.LabelTh : button.LabelEn)
                : e.Code;
            var (outcome, cause) = result.Outcome switch
            {
                EventFillOutcome.Filled => (Text.Format(Strings.TagFillWillFill,
                    result.Location!.Value.X.ToString("0.0", CultureInfo.InvariantCulture), result.Location!.Value.Y.ToString("0.0", CultureInfo.InvariantCulture)), string.Empty),
                EventFillOutcome.Unknown => (
                    Text[e.LocationSource is { IsKnown: true, Value: Source.Inferred } ? Strings.TagFillWillClear : Strings.TagFillUnknown],
                    Text[DiagnosticKey(result.Diagnostic!.Value)]),
                _ => (Text[Strings.TagFillNotTouched], Text[SkipKey(result.Skip!.Value)]),
            };

            var suggestions = new List<EventFillSuggestionViewModel>();
            foreach (var suggestion in result.Suggestions)
            {
                if (preview.Players.FirstOrDefault(p => p.Id == suggestion.PlayerId) is not { } player) continue;
                var name = player.ShirtNumber.IsKnown ? $"{Number(player.ShirtNumber.Value)} {player.DisplayName}" : player.DisplayName;
                var metres = suggestion.DistanceMetres.ToString("0.0", CultureInfo.InvariantCulture);
                Guid? team = e.TeamId.IsKnown ? null : player.TeamId;
                var text = team is null
                    ? Text.Format(Strings.TagFillSuggest, name, metres)
                    : Text.Format(Strings.TagFillSuggestTeam, name, metres, preview.Teams.FirstOrDefault(t => t.Id == team)?.Name ?? string.Empty);
                var playerId = player.Id;
                suggestions.Add(new EventFillSuggestionViewModel(
                    text,
                    new RelayCommand(_ => _running = ConfirmAsync(eventId, playerId, team), _ => !IsBusy),
                    AutomationIds.TagEventFillSuggestion(index, suggestions.Count)));
            }

            rows.Add(new EventFillRowViewModel(index, eventId)
            {
                TitleText = Text.Format(Strings.TagFillRowTitle, label, _host.TimeText(start)),
                OutcomeText = outcome,
                CauseText = cause,
                ShowAsk = ask,
                AskCommand = ask ? new RelayCommand(_ => Ask(eventId), _ => !IsBusy) : null,
                JumpCommand = new RelayCommand(_ => _ = _host.Seek(start)),
                Suggestions = suggestions,
                ShowIdentityNote = result.TracksNeedingIdentity.Count > 0,
            });
        }

        return rows;
    }

    private void Ask(Guid eventId)
    {
        _requested.Add(eventId);
        Reload();
    }

    private static string Number(int value) => value.ToString(CultureInfo.InvariantCulture);

    internal static string BlockKey(EventFillBlock block) => block switch
    {
        EventFillBlock.NoProject => Strings.TagFillBlockNoProject,
        EventFillBlock.NoVideo => Strings.TagFillBlockNoVideo,
        EventFillBlock.NoEvents => Strings.TagFillBlockNoEvents,
        EventFillBlock.NoCalibration => Strings.TagFillBlockNoCalibration,
        EventFillBlock.PitchPending => Strings.TagFillBlockPitchPending,
        EventFillBlock.NoTracks => Strings.TagFillBlockNoTracks,
        EventFillBlock.NoBall => Strings.TagFillBlockNoBall,
        _ => throw new ArgumentOutOfRangeException(nameof(block)),
    };

    internal static string SkipKey(EventSkipReason skip) => skip switch
    {
        EventSkipReason.OtherVideo => Strings.TagFillSkipOtherVideo,
        EventSkipReason.Deleted => Strings.TagFillSkipDeleted,
        EventSkipReason.HumanLocation => Strings.TagFillSkipHuman,
        EventSkipReason.LocationOfUnknownSource => Strings.TagFillSkipUnknownSource,
        EventSkipReason.AlreadyInferred => Strings.TagFillSkipInferred,
        EventSkipReason.ButtonNotFound => Strings.TagFillSkipNoButton,
        EventSkipReason.RequiresLocation => Strings.TagFillSkipRequires,
        _ => throw new ArgumentOutOfRangeException(nameof(skip)),
    };

    internal static string DiagnosticKey(EventFillDiagnostic diagnostic) => diagnostic switch
    {
        EventFillDiagnostic.NotConstantFrameRate => Strings.TagFillWhyNotConstantRate,
        EventFillDiagnostic.NoFrameRate => Strings.TagFillWhyNoFrameRate,
        EventFillDiagnostic.PressOutsideVideo => Strings.TagFillWhyOutsideVideo,
        EventFillDiagnostic.BallNotSeen => Strings.TagFillWhyBallNotSeen,
        EventFillDiagnostic.NoPitchPosition => Strings.TagFillWhyNoPitchPosition,
        EventFillDiagnostic.LowBallConfidence => Strings.TagFillWhyLowBall,
        EventFillDiagnostic.NoBallConfidence => Strings.TagFillWhyNoBallConfidence,
        EventFillDiagnostic.ConflictingBallRows => Strings.TagFillWhyBallConflict,
        EventFillDiagnostic.NoTrackData => Strings.TagFillWhyNoTrackData,
        EventFillDiagnostic.ConflictingTrackRows => Strings.TagFillWhyTrackConflict,
        EventFillDiagnostic.NobodyNearBall => Strings.TagFillWhyNobodyNear,
        EventFillDiagnostic.Contested => Strings.TagFillWhyContested,
        EventFillDiagnostic.PossessionTooShort => Strings.TagFillWhyTooShort,
        EventFillDiagnostic.SeveralPlayers => Strings.TagFillWhySeveral,
        EventFillDiagnostic.PlayerNotConfirmed => Strings.TagFillWhyNotConfirmed,
        EventFillDiagnostic.OnlyOtherTeam => Strings.TagFillWhyOtherTeam,
        EventFillDiagnostic.NotTheTaggedPlayer => Strings.TagFillWhyNotTagged,
        EventFillDiagnostic.NoTrackConfidence => Strings.TagFillWhyNoTrackConfidence,
        EventFillDiagnostic.FallbackSpread => Strings.TagFillWhyFallbackSpread,
        EventFillDiagnostic.FallbackOtherTeam => Strings.TagFillWhyFallbackTeam,
        _ => throw new ArgumentOutOfRangeException(nameof(diagnostic)),
    };
}
