using System.Collections.ObjectModel;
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
/// <param name="Opening">Ends the page's tagging sessions (outcome picker, mini-pitch) before the panel opens; completes when what they saved is written.</param>
/// <param name="IsTagging">True while such a session is open: nothing is queued for writing then.</param>
/// <param name="Status">The page's status line, for what the panel can no longer show.</param>
public sealed record EventFillHost(
    Func<ProjectStore?> Store,
    Func<VideoId?> VideoId,
    Func<Action<ProjectStore>, Task> Write,
    Func<long, Task> Seek,
    Func<long, string> TimeText,
    string Actor,
    Func<Task>? Opening = null,
    Func<bool>? IsTagging = null,
    Action<string>? Status = null);

/// <summary>One button that names the player of an event.</summary>
public sealed record EventFillSuggestionViewModel(string Text, RelayCommand Command, string AutomationId);

/// <summary>The texts and buttons of a row.</summary>
internal sealed record EventFillRowContent(
    string TitleText, string OutcomeText, string CauseText, bool ShowAsk, RelayCommand? AskCommand, RelayCommand JumpCommand,
    IReadOnlyList<EventFillSuggestionViewModel> Suggestions, bool ShowIdentityNote);

/// <summary>One event of the preview. Its texts and buttons are made when first asked for, so only the rows on screen cost anything.</summary>
public sealed class EventFillRowViewModel
{
    private readonly Lazy<EventFillRowContent> _content;

    internal EventFillRowViewModel(int index, Guid eventId, Func<EventFillRowContent> content)
    {
        Index = index;
        EventId = eventId;
        _content = new Lazy<EventFillRowContent>(content);
        AutomationId = AutomationIds.TagEventFillRow(index);
        AskAutomationId = AutomationIds.TagEventFillAsk(index);
        PlayersAutomationId = AutomationIds.TagEventFillSuggestions(index);
    }

    internal int Index { get; }

    /// <summary>Gets the event.</summary>
    public Guid EventId { get; }

    /// <summary>Gets the button name and time.</summary>
    public string TitleText => _content.Value.TitleText;

    /// <summary>Gets what saving would do.</summary>
    public string OutcomeText => _content.Value.OutcomeText;

    /// <summary>Gets why.</summary>
    public string CauseText => _content.Value.CauseText;

    /// <summary>Gets a value indicating whether there is a cause.</summary>
    public bool HasCause => CauseText.Length > 0;

    /// <summary>Gets a value indicating whether the person can ask CV for this location button.</summary>
    public bool ShowAsk => _content.Value.ShowAsk;

    /// <summary>Gets the command of that button.</summary>
    public RelayCommand? AskCommand => _content.Value.AskCommand;

    /// <summary>Gets the command that shows the event in the video.</summary>
    public RelayCommand JumpCommand => _content.Value.JumpCommand;

    /// <summary>Gets the offered players.</summary>
    public IReadOnlyList<EventFillSuggestionViewModel> Suggestions => _content.Value.Suggestions;

    /// <summary>Gets a value indicating whether an unidentified player was near the ball.</summary>
    public bool ShowIdentityNote => _content.Value.ShowIdentityNote;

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
    private CancellationTokenSource? _saving;
    private int _operation;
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

    /// <summary>Gets a value indicating whether the panel's buttons can be used.</summary>
    public bool IsIdle => !_isBusy;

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
    public string MessageText => _message() is { Length: > 0 } message ? message : _isBusy ? Text[Strings.TagFillWorking] : string.Empty;

    /// <summary>Gets the counts of the preview.</summary>
    public string SummaryText { get; private set; } = string.Empty;

    /// <summary>Gets the rows.</summary>
    public ObservableCollection<EventFillRowViewModel> Rows { get; private set; } = [];

    /// <summary>Gets a value indicating whether saving would change something.</summary>
    public bool CanSave => !_isBusy && _load?.Preview is { } preview && preview.Plan.Events.Any(EventFillService.Changes);

    /// <summary>
    /// Gets the task of the saves that were pressed and have not ended (closing the window waits for it, not for a load): null when all of them were written,
    /// otherwise why one was not.
    /// </summary>
    internal Task<Func<string>?> PendingSave { get; private set; } = Task.FromResult<Func<string>?>(null);

    /// <summary>Gets the task of the latest load or write (tests).</summary>
    internal Task Running => _running;

    /// <summary>Runs beside the queue before a pressed Save plans again (tests: a slow or hanging plan).</summary>
    internal Action<CancellationToken>? Replanning { get; set; }

    /// <summary>Gets what is shown (tests).</summary>
    internal EventFillLoad? Shown => _load;

    /// <summary>Opens the panel and plans.</summary>
    public void Open()
    {
        var ended = _host.Opening?.Invoke();
        _isOpen = true;
        _openedFor = (_host.Store(), _host.VideoId());
        _requested.Clear();
        _recompute = false;
        OnPropertyChanged(string.Empty);
        _running = LoadAsync(after: ended); // plans what the sessions just saved, not what was there before
    }

    /// <summary>
    /// After an undo or redo changed the events: plans the open panel again, which also drops the result line of an earlier save. A pressed save that has not
    /// ended is left alone; it says how it ended and reloads itself.
    /// </summary>
    public void FollowUndo()
    {
        if (_isOpen && PendingSave.IsCompleted) Reload();
    }

    /// <summary>Closes the panel and drops a running load. A save already pressed still runs.</summary>
    public void Close()
    {
        _operation++;
        _loading?.Cancel();
        _isOpen = false;
        _isBusy = false;
        _load = null;
        _message = () => string.Empty;
        Show();
        OnPropertyChanged(string.Empty);
    }

    /// <summary>Gives up a save that is still planning (closing the window waited long enough); one already in the write queue runs.</summary>
    public void CancelPendingSave() => _saving?.Cancel();

    /// <summary>Shows a refusal or a note of the page in the panel, when it is open.</summary>
    public void ShowNote(Func<string> note)
    {
        if (!_isOpen) return;
        _message = note;
        OnPropertyChanged(nameof(MessageText));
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
        _saving?.Cancel();
    }

    /// <inheritdoc/>
    protected override void OnLanguageChanged()
    {
        Show();
        OnPropertyChanged(string.Empty);
    }

    private void Reload() => _running = LoadAsync();

    /// <summary>Starts an operation: what an earlier one finds after this is dropped.</summary>
    private int Begin()
    {
        _loading?.Cancel();
        _message = () => string.Empty;
        SetBusy(true);
        return ++_operation;
    }

    private async Task LoadAsync(Func<string>? result = null, Task? after = null)
    {
        var operation = Begin();
        if (result is not null) ShowNote(result);
        var loading = _loading = new CancellationTokenSource();
        var cancel = loading.Token;
        var store = _host.Store();
        var videoId = _host.VideoId();
        var requested = _requested.ToHashSet();
        var recompute = _recompute;
        try
        {
            if (after is not null) await after.ConfigureAwait(true);
            var load = await Task.Run(() => EventFillService.Load(store, videoId, requested, recompute, cancel: cancel), cancel).ConfigureAwait(true);
            if (operation != _operation) return;
            _load = load;
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            // A superseded or cancelled load (or one that lost its project while being cancelled) is nobody's error.
            if (operation != _operation || cancel.IsCancellationRequested) return;
            _load = null;
            _message = () => Join(result?.Invoke(), Text.Format(Strings.TagFillFailed, error.Message));
        }

        SetBusy(false);
        Show();
    }

    private static string Join(string? first, string second) => first is null ? second : first + Environment.NewLine + second;

    private void Save()
    {
        if (!CanSave || _load?.Preview is not { } shown) return;
        var settled = new TaskCompletionSource<Func<string>?>();
        PendingSave = PendingSave.IsCompleted ? settled.Task : FirstLostAsync(PendingSave, settled.Task);
        _running = SaveAsync(shown, settled);
    }

    /// <summary>
    /// Plans again beside the tagging queue and, when that is still what was shown, queues only the write. How it ended is always said: in the panel, or, when the panel
    /// is closed or busy with something else, in the page's status line. <paramref name="settled"/> gets null when the preview was written, otherwise why it was not.
    /// </summary>
    private async Task SaveAsync(EventFillPreview shown, TaskCompletionSource<Func<string>?> settled)
    {
        var operation = Begin();
        var context = _context.Token;
        var saving = _saving = CancellationTokenSource.CreateLinkedTokenSource(context);
        var cancel = saving.Token;
        var store = _host.Store();
        var replanning = Replanning;
        try
        {
            var now = await Task.Run(() =>
            {
                replanning?.Invoke(cancel);
                return EventFillService.Load(store, shown.VideoId, shown.Requested, shown.Recompute, cancel: cancel);
            }, cancel).ConfigureAwait(true);
            cancel.ThrowIfCancellationRequested();
            if (now.Preview is not { } fresh || !EventFillService.SameAsShown(shown, fresh))
            {
                Func<string> changed = () => Text[Strings.TagFillChanged];
                settled.TrySetResult(changed);
                if (operation != _operation)
                {
                    Say(changed);
                    return;
                }

                _load = now;
                _message = changed;
                SetBusy(false);
                Show();
                return;
            }

            // A tag made while this was planning may have its picker or mini-pitch open: it writes again in the undo step of its event, which a write in between would break.
            EventFillSave? saved = null;
            string? failure = null;
            if (_host.IsTagging?.Invoke() != true)
            {
                var commandId = Guid.NewGuid();
                failure = await WriteAsync(s => saved = EventFillService.Apply(s, fresh, commandId, _host.Actor), context).ConfigureAwait(true);
            }

            Func<string> outcome = saved switch
            {
                null when failure is not null => () => Text.Format(Strings.TagFillNotSavedError, failure),
                null => () => Text[Strings.TagFillNotSaved],
                { Stale: true } => () => Text[Strings.TagFillChanged],
                _ => () => Text.Format(Strings.TagFillSaved, Number(saved.Filled), Number(saved.Unknown), Number(saved.Skipped)),
            };
            settled.TrySetResult(saved is { Stale: false } ? null : outcome);
            if (operation != _operation)
            {
                Say(outcome);
            }
            else if (saved is null)
            {
                _message = outcome;
                SetBusy(false);
            }
            else
            {
                await LoadAsync(outcome).ConfigureAwait(true);
            }
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            Func<string> outcome = cancel.IsCancellationRequested ? () => Text[Strings.TagFillNotSaved] : () => Text.Format(Strings.TagFillNotSavedError, error.Message);
            settled.TrySetResult(outcome);
            if (operation != _operation)
            {
                Say(outcome);
                return;
            }

            _message = outcome;
            SetBusy(false);
        }
    }

    private void Say(Func<string> what) => _host.Status?.Invoke(what());

    private static async Task<Func<string>?> FirstLostAsync(Task<Func<string>?> earlier, Task<Func<string>?> later) =>
        (await Task.WhenAll(earlier, later).ConfigureAwait(true)).FirstOrDefault(lost => lost is not null);

    /// <summary>Runs <paramref name="write"/> in the page's queue, unless the video or project changed meanwhile; returns the store's words when it refused.</summary>
    private async Task<string?> WriteAsync(Action<ProjectStore> write, CancellationToken context)
    {
        string? failure = null;
        await _host.Write(store =>
        {
            if (context.IsCancellationRequested) return;
            try
            {
                write(store);
            }
            catch (Exception error)
            {
                failure = error.Message;
                throw; // the page's queue also shows it in the status line and remembers it for the close check
            }
        }).ConfigureAwait(true);
        return failure;
    }

    private void Refused(string? failure)
    {
        _message = failure is null ? () => Text[Strings.TagFillNotSaved] : () => Text.Format(Strings.TagFillNotSavedError, failure);
        SetBusy(false);
    }

    private async Task ConfirmAsync(Guid eventId, Guid playerId, Guid? teamId)
    {
        var operation = Begin();
        var context = _context.Token;
        var command = new ConfirmEventPlayerCommand(Guid.NewGuid(), Guid.NewGuid(), _host.Actor, eventId, playerId, teamId);
        var done = false;
        var failure = await WriteAsync(store =>
        {
            store.ConfirmEventPlayer(command);
            done = true;
        }, context).ConfigureAwait(true);
        if (context.IsCancellationRequested || operation != _operation) return;
        if (!done)
        {
            Refused(failure);
            return;
        }

        await ReplanAsync(eventId).ConfigureAwait(true);
    }

    /// <summary>Plans one event again and replaces its row, leaving the list where it is. Everything is planned again when the data under the preview changed.</summary>
    private async Task ReplanAsync(Guid eventId)
    {
        if (_load?.Preview is not { } shown)
        {
            await LoadAsync().ConfigureAwait(true);
            return;
        }

        var operation = Begin();
        var loading = _loading = new CancellationTokenSource();
        var cancel = loading.Token;
        var store = _host.Store();
        var videoId = _host.VideoId();
        var requested = _requested.ToHashSet();
        try
        {
            var one = await Task.Run(() => EventFillService.Load(store, videoId, requested, shown.Recompute, eventId, cancel), cancel).ConfigureAwait(true);
            if (operation != _operation) return;
            if (one.Preview is not { } fresh || fresh.Revision != shown.Revision || fresh.Fingerprint != shown.Fingerprint)
            {
                await LoadAsync().ConfigureAwait(true);
                return;
            }

            var merged = EventFillService.Merge(shown, fresh);
            _load = new EventFillLoad(null, merged);
            SetBusy(false);
            ShowRow(merged, eventId);
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            if (operation != _operation || cancel.IsCancellationRequested) return;
            _message = () => Text.Format(Strings.TagFillFailed, error.Message);
            SetBusy(false);
        }
    }

    private void SetBusy(bool busy)
    {
        _isBusy = busy;
        OnPropertyChanged(nameof(IsBusy));
        OnPropertyChanged(nameof(IsIdle));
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
            Rows = new ObservableCollection<EventFillRowViewModel>(BuildRows(preview));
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

    private static bool HasRow(EventFillResult result) =>
        result.Outcome != EventFillOutcome.Skipped || result.Skip == EventSkipReason.RequiresLocation || result.Suggestions.Count > 0 || result.TracksNeedingIdentity.Count > 0;

    private List<EventFillRowViewModel> BuildRows(EventFillPreview preview) =>
        preview.Plan.Events.Where(HasRow).Select((result, index) => Row(preview, result, index)).ToList();

    private void ShowRow(EventFillPreview preview, Guid eventId)
    {
        var result = preview.Plan.Events.Single(r => r.Event.Id == eventId);
        var old = Rows.FirstOrDefault(r => r.EventId == eventId);
        if (old is null)
        {
            Show();
            return;
        }

        if (HasRow(result)) Rows[Rows.IndexOf(old)] = Row(preview, result, old.Index);
        else Rows.Remove(old);
        SummaryText = Summary(preview.Plan);
        OnPropertyChanged(nameof(SummaryText));
        OnPropertyChanged(nameof(CanSave));
        SaveCommand.RaiseCanExecuteChanged();
    }

    private EventFillRowViewModel Row(EventFillPreview preview, EventFillResult result, int index) => new(index, result.Event.Id, () => Content(preview, result, index));

    private EventFillRowContent Content(EventFillPreview preview, EventFillResult result, int index)
    {
        var thai = Loc.Instance.Language == AppLanguage.Thai;
        var ask = result.Skip == EventSkipReason.RequiresLocation;
        var e = result.Event;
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
                new RelayCommand(_ =>
                {
                    if (!IsBusy) _running = ConfirmAsync(eventId, playerId, team);
                }),
                AutomationIds.TagEventFillSuggestion(index, suggestions.Count)));
        }

        return new EventFillRowContent(
            Text.Format(Strings.TagFillRowTitle, label, _host.TimeText(start)),
            outcome,
            cause,
            ask,
            ask ? new RelayCommand(_ => Ask(eventId)) : null,
            new RelayCommand(_ => _ = _host.Seek(start)),
            suggestions,
            result.TracksNeedingIdentity.Count > 0);
    }

    private void Ask(Guid eventId)
    {
        if (IsBusy) return;
        _requested.Add(eventId);
        _running = ReplanAsync(eventId);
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
