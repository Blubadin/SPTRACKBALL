using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using Sptb.Analytics.Tagging;
using Sptb.Desktop.Localization;
using Sptb.Desktop.Mvvm;
using Sptb.Desktop.Project;
using Sptb.Desktop.Resources;
using Sptb.Desktop.Shell;
using Sptb.Domain;

namespace Sptb.Desktop.Analyze;

/// <summary>
/// The Analyze page (T20b): the statistics of the tagged events of the active match, drawn from <see cref="TagStatsCalculator"/>. The page never counts anything itself.
/// <list type="bullet">
/// <item>Reading the project and calculating run on a worker thread, one run at a time. Requests that arrive while a run is going are merged into one more run; the result of a run that a
/// newer request has overtaken is never shown, so an old result can never replace a new one.</item>
/// <item>A change of filter, sort order or language only builds the view again from the last calculation (no re-read). Showing the page, the Refresh button and a change of the project read again.</item>
/// <item>UNKNOWN values are counted and shown (unknown-team card, unknown lines, not-drawn counts); xG is shown as a dash because no model exists yet (F-38).</item>
/// </list>
/// </summary>
public sealed class AnalyzeViewModel : LocalizedObject, IDisposable
{
    private readonly ProjectViewModel? _project;
    private readonly Func<TagStatsInput?>? _loaderOverride;
    private readonly Func<TagStatsInput, TagStatsResult> _compute;
    private readonly ObservableCollection<FilterOption<int>> _periodOptions = [];
    private readonly ObservableCollection<FilterOption<Guid>> _teamOptions = [];
    private readonly ObservableCollection<FilterOption<Guid>> _playerOptions = [];

    private TagStatsInput? _input;
    private TagStatsResult? _result;
    private AnalyzeView _view = AnalyzeView.Empty;
    private FilterOption<int> _selectedPeriod = AllPeriods;
    private FilterOption<Guid> _selectedTeam = AllGuids;
    private FilterOption<Guid> _selectedPlayer = AllGuids;
    private EventSortKey _sortKey = EventSortKey.Time;
    private bool _sortDescending;
    private EventRowItem? _selectedRow;
    private int _requestSeq;
    private int _doneSeq;
    private bool _needReload;
    private bool _running;
    private bool _applying;
    private bool _disposed;
    private bool _isBusy;
    private Task _loop = Task.CompletedTask;
    private string? _emptyKey;
    private string? _errorKey;
    private string? _errorDetail;
    private string? _jumpKey;
    private int _appliedCount;

    private static readonly FilterOption<int> AllPeriods = new("all", string.Empty, Selector.Any<int>());
    private static readonly FilterOption<Guid> AllGuids = new("all", string.Empty, Selector.Any<Guid>());

    /// <summary>Creates the page.</summary>
    /// <param name="project">The project the page reads; null: the page is empty.</param>
    /// <param name="loader">Reads the input on a worker thread; null: the active match of the project's store (tests give their own).</param>
    /// <param name="compute">Calculates the statistics; null: <see cref="TagStatsCalculator.Compute"/> without an xG model.</param>
    public AnalyzeViewModel(ProjectViewModel? project, Func<TagStatsInput?>? loader = null, Func<TagStatsInput, TagStatsResult>? compute = null)
    {
        _project = project;
        _loaderOverride = loader;
        _compute = compute ?? (input => TagStatsCalculator.Compute(input));
        RefreshCommand = new RelayCommand(_ => _ = RefreshAsync());
        ClearFiltersCommand = new RelayCommand(_ => ClearFilters());
        SortCommand = new RelayCommand(p => SortBy(p));
        JumpCommand = new RelayCommand(p => _ = JumpAsync(p), p => p is EventRowItem or ShotDot or PassArrow);
        OpenSelectedCommand = new RelayCommand(_ => _ = JumpAsync(_selectedRow), _ => _selectedRow is not null);
        if (_project is not null)
        {
            _project.PropertyChanged += OnProjectChanged;
        }
    }

    // ------------------------------------------------------------------ identity and state

    /// <summary>Gets the page id for UI Automation.</summary>
    public string AutomationId { get; } = AutomationIds.Page(WorkspaceId.Analyze);

    /// <summary>Gets or sets what opens the video of an event on the Tag page (the shell sets it). Returns false when the video cannot be opened.</summary>
    public Func<VideoId, long, Task<bool>>? JumpHandler { get; set; }

    /// <summary>Gets a value indicating whether the page is shown (it reads the project again when it is shown).</summary>
    public bool IsActive { get; private set; }

    /// <summary>Gets what the page shows now (replaced as a whole after each run).</summary>
    public AnalyzeView View
    {
        get => _view;
        private set => SetProperty(ref _view, value);
    }

    /// <summary>Gets how many views have been shown since the page was made (a run whose result was overtaken is not counted).</summary>
    public int AppliedCount => _appliedCount;

    /// <summary>Raised on the UI thread each time a new <see cref="View"/> is shown.</summary>
    public event EventHandler? ViewApplied;

    /// <summary>Gets a value indicating whether a run is going.</summary>
    public bool IsBusy
    {
        get => _isBusy;
        private set => SetProperty(ref _isBusy, value);
    }

    /// <summary>Gets how long the UI thread spent putting the last view on the page (swap the view and tell the bindings; the layout that follows is WPF's and is not included).</summary>
    public double LastApplyMilliseconds { get; private set; }

    /// <summary>Gets a task that ends when no run is going and none is waiting.</summary>
    public Task WhenIdleAsync() => _loop;

    // ------------------------------------------------------------------ texts

    /// <summary>Gets the line "Home vs Away" and how many events were counted.</summary>
    public string StatusText => !View.HasMatch || View.Diagnostics is not { } d
        ? string.Empty
        : View.MatchText + " - " + Text.Format(Strings.AnalyzeStatusCounted, Num(d.EventsCounted)) + " - " + View.PitchText;

    /// <summary>Gets what was left out of the count and roster warnings, or an empty string.</summary>
    public string DetailText
    {
        get
        {
            if (View.Diagnostics is not { } d)
            {
                return string.Empty;
            }

            var parts = new List<string>();
            if (d.ExcludedDeleted > 0 || d.ExcludedOtherMatch > 0)
            {
                parts.Add(Text.Format(Strings.AnalyzeStatusLeftOut, Num(d.ExcludedDeleted), Num(d.ExcludedOtherMatch)));
            }

            if (d.PlayerNotInRoster > 0 || d.PlayerTeamMismatch > 0)
            {
                parts.Add(Text.Format(Strings.AnalyzeStatusRoster, Num(d.PlayerNotInRoster), Num(d.PlayerTeamMismatch)));
            }

            return string.Join("; ", parts);
        }
    }

    /// <summary>Gets a value indicating whether <see cref="DetailText"/> has text.</summary>
    public bool HasDetail => DetailText.Length > 0;

    /// <summary>Gets the message shown instead of numbers (no project, no match, no events), or an empty string.</summary>
    public string EmptyText => _emptyKey is null ? string.Empty : Text[_emptyKey];

    /// <summary>Gets a value indicating whether <see cref="EmptyText"/> is shown.</summary>
    public bool HasEmptyText => _emptyKey is not null;

    /// <summary>Gets a value indicating whether the numbers are shown (a project with a match is open).</summary>
    public bool HasData => View.HasMatch;

    /// <summary>Gets the translated message of a failure, or an empty string.</summary>
    public string ErrorText => _errorKey is null ? string.Empty : Text[_errorKey];

    /// <summary>Gets the technical detail of a failure (not translated).</summary>
    public string ErrorDetailText => _errorDetail ?? string.Empty;

    /// <summary>Gets a value indicating whether a failure is shown.</summary>
    public bool HasError => _errorKey is not null;

    /// <summary>Gets the message of a jump that did not work, or an empty string.</summary>
    public string JumpText => _jumpKey is null ? string.Empty : Text[_jumpKey];

    /// <summary>Gets a value indicating whether <see cref="JumpText"/> is shown.</summary>
    public bool HasJumpText => _jumpKey is not null;

    /// <summary>Gets the line that counts what the shown events lack.</summary>
    public string CompletenessText
    {
        get
        {
            var c = View.Completeness;
            return Text.Format(Strings.AnalyzeCompleteLine, Num(c.Total), Num(c.NoTeam), Num(c.NoPlayer), Num(c.NoOutcome), Num(c.NoLocation), Num(c.NoHalf));
        }
    }

    /// <summary>Gets "n shots; m drawn".</summary>
    public string ShotMapStatusText => Text.Format(Strings.AnalyzeShotMapCounts, Num(View.ShotMap.ShotCount), Num(View.ShotMap.Dots.Count));

    /// <summary>Gets the count of the shots that are not drawn and why.</summary>
    public string ShotMapNotDrawnText => Text.Format(Strings.AnalyzeShotMapNotDrawn, Num(View.ShotMap.NoLocation), Num(View.ShotMap.NoDirection));

    /// <summary>Gets the xG line: a dash and why (no model yet, F-38). xG is never calculated here.</summary>
    public string XgText => Text.Format(Strings.AnalyzeShotMapXg, AnalyzeViewBuilder.Dash) + " " + Text[Strings.AnalyzeXgWhy];

    /// <summary>Gets the meaning of the shapes and colours of the shot map.</summary>
    public string ShotMapLegendText => Text[Strings.AnalyzeShotMapLegend];

    /// <summary>Gets "n passes; m drawn; k without an end point".</summary>
    public string PassMapStatusText => Text.Format(Strings.AnalyzePassMapCounts, Num(View.PassMap.PassCount), Num(View.PassMap.Arrows.Count), Num(View.PassMap.NoEnd));

    /// <summary>Gets the count of passes that are not drawn.</summary>
    public string PassMapNotDrawnText => Text.Format(Strings.AnalyzePassMapNotDrawn, Num(View.PassMap.NoStart));

    /// <summary>Gets the meaning of the arrows of the pass map.</summary>
    public string PassMapLegendText => Text[Strings.AnalyzePassMapLegend];

    /// <summary>Gets the pass network line: no receiver data yet (the receiver is never guessed).</summary>
    public string PassNetworkText => Text.Format(View.PassMap.NetworkKnown ? Strings.AnalyzePassNetworkKnown : Strings.AnalyzePassNetworkNone, Num(View.PassMap.PassCount));

    /// <summary>Gets a value indicating whether the pitch size is assumed (a note is shown).</summary>
    public bool HasPitchNote => View.HasMatch && View.ShotMap.PitchAssumed;

    /// <summary>Gets the note that the pitch size is not known.</summary>
    public string PitchNoteText => Text[Strings.AnalyzePitchAssumed];

    /// <summary>Gets "n events" for the event table.</summary>
    public string EventsCountText => Text.Format(Strings.AnalyzeEventsCount, Num(View.Rows.Count));

    /// <summary>Gets a value indicating whether the event table has rows.</summary>
    public bool HasRows => View.Rows.Count > 0;

    /// <summary>Gets the sort marks of the column headers (an arrow on the sorted column).</summary>
    public IReadOnlyDictionary<string, string> SortMarks => Enum.GetNames<EventSortKey>().ToDictionary(
        n => n,
        n => Enum.Parse<EventSortKey>(n) == _sortKey && _sortKey != EventSortKey.Time ? (_sortDescending ? "▼" : "▲") : string.Empty,
        StringComparer.Ordinal);

    // ------------------------------------------------------------------ filters, sort, selection

    /// <summary>Gets the half choices.</summary>
    public ObservableCollection<FilterOption<int>> PeriodOptions => _periodOptions;

    /// <summary>Gets the team choices.</summary>
    public ObservableCollection<FilterOption<Guid>> TeamOptions => _teamOptions;

    /// <summary>Gets the player choices.</summary>
    public ObservableCollection<FilterOption<Guid>> PlayerOptions => _playerOptions;

    /// <summary>Gets or sets the half filter.</summary>
    public FilterOption<int> SelectedPeriod
    {
        get => _selectedPeriod;
        set => SetFilter(ref _selectedPeriod, value);
    }

    /// <summary>Gets or sets the team filter.</summary>
    public FilterOption<Guid> SelectedTeam
    {
        get => _selectedTeam;
        set => SetFilter(ref _selectedTeam, value);
    }

    /// <summary>Gets or sets the player filter.</summary>
    public FilterOption<Guid> SelectedPlayer
    {
        get => _selectedPlayer;
        set => SetFilter(ref _selectedPlayer, value);
    }

    /// <summary>Gets the filter every part of the page uses.</summary>
    public TagStatsFilter Filter => new(_selectedPeriod.Selector, _selectedTeam.Selector, _selectedPlayer.Selector);

    /// <summary>Gets the sorted column of the event table.</summary>
    public EventSortKey SortKey => _sortKey;

    /// <summary>Gets a value indicating whether the event table is sorted in reverse.</summary>
    public bool SortDescending => _sortDescending;

    /// <summary>Gets or sets the selected row of the event table.</summary>
    public EventRowItem? SelectedRow
    {
        get => _selectedRow;
        set
        {
            if (SetProperty(ref _selectedRow, value))
            {
                OpenSelectedCommand.RaiseCanExecuteChanged();
            }
        }
    }

    /// <summary>Gets the command that calculates again.</summary>
    public RelayCommand RefreshCommand { get; }

    /// <summary>Gets the command that clears the three filters.</summary>
    public RelayCommand ClearFiltersCommand { get; }

    /// <summary>Gets the command that sorts the event table (parameter: a column name of <see cref="EventSortKey"/>).</summary>
    public RelayCommand SortCommand { get; }

    /// <summary>Gets the command that opens an event, a shot or a pass in the video (parameter: the row, shot or pass).</summary>
    public RelayCommand JumpCommand { get; }

    /// <summary>Gets the command that opens the selected row in the video.</summary>
    public RelayCommand OpenSelectedCommand { get; }

    // ------------------------------------------------------------------ requests

    /// <summary>The page is shown: reads the project and calculates.</summary>
    /// <returns>A task that ends when the page is up to date.</returns>
    public Task ActivateAsync()
    {
        IsActive = true;
        _jumpKey = null;
        RaiseTexts();
        return Request(reload: true);
    }

    /// <summary>The page is left.</summary>
    public void Deactivate() => IsActive = false;

    /// <summary>Reads the project and calculates again (events, halves or directions may have changed).</summary>
    /// <returns>A task that ends when no run is going and none is waiting.</returns>
    public Task RefreshAsync() => Request(reload: true);

    private Task Request(bool reload)
    {
        if (_disposed)
        {
            return Task.CompletedTask;
        }

        _requestSeq++;
        _needReload |= reload;
        if (!_running)
        {
            _running = true;
            _loop = RunLoopAsync();
        }

        return _loop;
    }

    private async Task RunLoopAsync()
    {
        IsBusy = true;
        try
        {
            while (_doneSeq != _requestSeq && !_disposed)
            {
                var seq = _requestSeq;
                var store = _project?.Store;
                var reload = _needReload || _result is null || (_loaderOverride is null && store is null);
                _needReload = false;
                var filter = Filter;
                var sort = _sortKey;
                var descending = _sortDescending;
                var culture = Text.Culture;
                var loader = _loaderOverride ?? (store is null ? null : () => AnalyzeDataSource.Load(store));
                var input = _input;
                var result = _result;
                Run? run = null;
                string? failure = null;
                string? failureDetail = null;
                try
                {
                    run = await Task.Run(() => Work(reload, loader, input, result, filter, sort, descending, culture)).ConfigureAwait(true);
                }
                catch (Exception error) when (error is not (OperationCanceledException or OutOfMemoryException))
                {
                    // UI boundary: a failure to read the project (or a bug in a calculation) is shown on the page, never lost, and never leaves the loop faulted.
                    failure = Strings.AnalyzeFailed;
                    failureDetail = error.Message;
                }

                _doneSeq = seq;
                if (run is not null && run.Reloaded)
                {
                    // The data of a run is newer than the cache even when its view is overtaken, and runs end in order, so the cache never goes back in time.
                    _input = run.Input;
                    _result = run.Result;
                }

                if (_disposed || seq != _requestSeq)
                {
                    continue;
                }

                if (run is not null)
                {
                    Apply(run);
                }
                else
                {
                    ShowFailure(failure!, failureDetail);
                }
            }
        }
        finally
        {
            _running = false;
            IsBusy = false;
        }
    }

    private sealed record Run(bool Reloaded, TagStatsInput? Input, TagStatsResult? Result, AnalyzeView View);

    private Run Work(bool reload, Func<TagStatsInput?>? loader, TagStatsInput? input, TagStatsResult? result, TagStatsFilter filter, EventSortKey sort, bool descending, CultureInfo culture)
    {
        if (reload)
        {
            input = loader?.Invoke();
            result = input is null ? null : _compute(input);
        }

        if (input is null || result is null)
        {
            return new Run(reload, null, null, AnalyzeView.Empty);
        }

        var view = AnalyzeViewBuilder.Build(input, result, filter, sort, descending, key => Loc.Instance.Get(key), culture);
        return new Run(reload, input, result, view);
    }

    private void Apply(Run run)
    {
        var timer = System.Diagnostics.Stopwatch.StartNew();
        _errorKey = null;
        _errorDetail = null;
        _emptyKey = !HasProjectSource ? Strings.AnalyzeNoProject
            : !run.View.HasMatch ? Strings.AnalyzeNoMatch
            : run.View.Rows.Count == 0 && run.View.Diagnostics?.EventsCounted == 0 ? Strings.AnalyzeNoEvents
            : null;

        _applying = true;
        try
        {
            RebuildOptions(run.View);
            View = run.View;
            if (_selectedRow is not null && run.View.Rows.FirstOrDefault(r => r.EventId == _selectedRow.EventId) is { } same)
            {
                _selectedRow = same;
            }
            else
            {
                _selectedRow = null;
            }
        }
        finally
        {
            _applying = false;
        }

        _appliedCount++;
        OnPropertyChanged(string.Empty);
        OpenSelectedCommand.RaiseCanExecuteChanged();
        LastApplyMilliseconds = timer.Elapsed.TotalMilliseconds;
        ViewApplied?.Invoke(this, EventArgs.Empty);
        if (SelectionFellBack)
        {
            SelectionFellBack = false;
            _ = Request(reload: false);
        }
    }

    private bool SelectionFellBack { get; set; }

    private bool HasProjectSource => _loaderOverride is not null || _project?.IsOpen == true;

    private void ShowFailure(string key, string? detail)
    {
        if (!HasProjectSource)
        {
            _emptyKey = Strings.AnalyzeNoProject;
            _errorKey = null;
            _errorDetail = null;
            _input = null;
            _result = null;
            View = AnalyzeView.Empty;
        }
        else
        {
            _errorKey = key;
            _errorDetail = detail;
        }

        OnPropertyChanged(string.Empty);
    }

    private void RebuildOptions(AnalyzeView view)
    {
        Fill(_periodOptions, view.PeriodOptions);
        Fill(_teamOptions, view.TeamOptions);
        Fill(_playerOptions, view.PlayerOptions);
        _selectedPeriod = Reselect(_selectedPeriod, _periodOptions, AllPeriods);
        _selectedTeam = Reselect(_selectedTeam, _teamOptions, AllGuids);
        _selectedPlayer = Reselect(_selectedPlayer, _playerOptions, AllGuids);
    }

    private static void Fill<T>(ObservableCollection<FilterOption<T>> target, IReadOnlyList<FilterOption<T>> source)
        where T : struct
    {
        target.Clear();
        foreach (var option in source)
        {
            target.Add(option);
        }
    }

    private FilterOption<T> Reselect<T>(FilterOption<T> current, ObservableCollection<FilterOption<T>> options, FilterOption<T> allMarker)
        where T : struct
    {
        if (options.Count == 0)
        {
            return current;
        }

        if (options.FirstOrDefault(o => string.Equals(o.Key, current.Key, StringComparison.Ordinal)) is { } same)
        {
            return same;
        }

        // The chosen half, team or player is no longer in the data (a player left the roster, the project changed): fall back to "all" and build the view again.
        SelectionFellBack = true;
        return options.First(o => string.Equals(o.Key, allMarker.Key, StringComparison.Ordinal));
    }

    private void SetFilter<T>(ref FilterOption<T> field, FilterOption<T> value, [System.Runtime.CompilerServices.CallerMemberName] string? name = null)
        where T : struct
    {
        if (value is null || ReferenceEquals(field, value))
        {
            return;
        }

        field = value;
        OnPropertyChanged(name);
        if (!_applying)
        {
            if (name == nameof(SelectedTeam) && _selectedPlayer.Key != "all")
            {
                // The player list belongs to the chosen team: a player of another team would show nothing.
                ResetPlayerKeyOnly();
            }

            _ = Request(reload: false);
        }
    }

    private void ResetPlayerKeyOnly()
    {
        if (_playerOptions.FirstOrDefault(o => o.Key == "all") is { } all)
        {
            _selectedPlayer = all;
            OnPropertyChanged(nameof(SelectedPlayer));
        }
    }

    private void ClearFilters()
    {
        var changed = false;
        if (_periodOptions.FirstOrDefault(o => o.Key == "all") is { } period && !ReferenceEquals(period, _selectedPeriod))
        {
            _selectedPeriod = period;
            changed = true;
        }

        if (_teamOptions.FirstOrDefault(o => o.Key == "all") is { } team && !ReferenceEquals(team, _selectedTeam))
        {
            _selectedTeam = team;
            changed = true;
        }

        if (_playerOptions.FirstOrDefault(o => o.Key == "all") is { } player && !ReferenceEquals(player, _selectedPlayer))
        {
            _selectedPlayer = player;
            changed = true;
        }

        if (changed)
        {
            OnPropertyChanged(nameof(SelectedPeriod));
            OnPropertyChanged(nameof(SelectedTeam));
            OnPropertyChanged(nameof(SelectedPlayer));
            _ = Request(reload: false);
        }
    }

    private void SortBy(object? parameter)
    {
        if (parameter is not string name || !Enum.TryParse<EventSortKey>(name, out var key))
        {
            return;
        }

        if (key == _sortKey)
        {
            // Time -> ascending only; other columns: ascending, then descending, then back to time order.
            if (!_sortDescending && key != EventSortKey.Time)
            {
                _sortDescending = true;
            }
            else
            {
                _sortKey = EventSortKey.Time;
                _sortDescending = false;
            }
        }
        else
        {
            _sortKey = key;
            _sortDescending = false;
        }

        OnPropertyChanged(nameof(SortKey));
        OnPropertyChanged(nameof(SortDescending));
        OnPropertyChanged(nameof(SortMarks));
        _ = Request(reload: false);
    }

    // ------------------------------------------------------------------ jump

    /// <summary>Opens an event, a shot or a pass in the video: the shell shows the Tag page at the video and frame of the event. Never throws; a failure is shown on the page.</summary>
    /// <param name="target">An <see cref="EventRowItem"/>, <see cref="ShotDot"/> or <see cref="PassArrow"/>.</param>
    /// <returns>True when the video was opened.</returns>
    public async Task<bool> JumpAsync(object? target)
    {
        (VideoId Video, long Frame)? where = target switch
        {
            EventRowItem r => (r.VideoId, r.Frame),
            ShotDot s => (s.VideoId, s.Frame),
            PassArrow p => (p.VideoId, p.Frame),
            _ => null,
        };
        if (where is not { } w)
        {
            return false;
        }

        var ok = false;
        try
        {
            ok = JumpHandler is not null && await JumpHandler(w.Video, w.Frame).ConfigureAwait(true);
        }
        catch (Exception error) when (error is not (OperationCanceledException or OutOfMemoryException))
        {
            // UI boundary: the player or the project can fail while a video is opened; the page says so.
            _ = error;
        }

        _jumpKey = ok ? null : Strings.AnalyzeJumpFailed;
        OnPropertyChanged(nameof(JumpText));
        OnPropertyChanged(nameof(HasJumpText));
        return ok;
    }

    // ------------------------------------------------------------------ project and language

    private void OnProjectChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (_disposed || e.PropertyName is not (nameof(ProjectViewModel.IsOpen) or nameof(ProjectViewModel.Videos) or "" or null))
        {
            return;
        }

        if (_project?.IsOpen != true)
        {
            // The store is gone: show an empty page at once (no store call is made).
            _input = null;
            _result = null;
            _emptyKey = Strings.AnalyzeNoProject;
            _errorKey = null;
            _selectedRow = null;
            _applying = true;
            try
            {
                View = AnalyzeView.Empty;
                RebuildOptions(AnalyzeView.Empty);
            }
            finally
            {
                _applying = false;
            }

            OnPropertyChanged(string.Empty);
            _ = Request(reload: true); // overtakes a run that is still reading the closed project
            return;
        }

        if (IsActive)
        {
            _ = Request(reload: true);
        }
    }

    /// <inheritdoc/>
    protected override void OnLanguageChanged()
    {
        base.OnLanguageChanged();
        if (_result is not null && !_disposed)
        {
            _ = Request(reload: false);
        }
    }

    private void RaiseTexts() => OnPropertyChanged(string.Empty);

    private static string Num(long value) => value.ToString(CultureInfo.InvariantCulture);

    /// <inheritdoc/>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        if (_project is not null)
        {
            _project.PropertyChanged -= OnProjectChanged;
        }
    }
}
