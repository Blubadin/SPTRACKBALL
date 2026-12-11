using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using Sptb.Analytics.Tagging;
using Sptb.Analytics.Tracking;
using Sptb.Desktop.Export;
using Sptb.Desktop.Localization;
using Sptb.Desktop.Mvvm;
using Sptb.Desktop.Project;
using Sptb.Desktop.Resources;
using Sptb.Desktop.Shell;
using Sptb.Domain;
using Sptb.Storage;

namespace Sptb.Desktop.Analyze;

/// <summary>What changed in the data the track statistics rest on (the shell reports it; every kind has the same effect: the page reads the project again).</summary>
public enum TrackDataChange
{
    /// <summary>Pitch positions of track points were written (a calibration changed).</summary>
    PitchPositions = 0,

    /// <summary>A track was edited, deleted or merged, or a player was confirmed.</summary>
    Tracks,

    /// <summary>A CV run was imported.</summary>
    CvImport,

    /// <summary>The halves, the attacking directions, the pitch size or the active match changed.</summary>
    MatchSetup,
}

/// <summary>
/// The "from tracks" tab of the Analyze page (T21b): the statistics of the tracks of the active match, drawn from <see cref="TrackStatsCalculator"/>. The tab never calculates a statistic itself.
/// <list type="bullet">
/// <item>Reading the project and calculating run on a worker thread, one run at a time. Requests that arrive while a run is going are merged into one more run; the result of a run that a newer request has
/// overtaken is never shown, so an old result can never replace a new one.</item>
/// <item>Three levels of work: a change of sort, heatmap choice, chart metric, coverage threshold or language builds the view again from the last result; a change of filter or speed zones calculates again from the
/// data already read; entering the tab, the Refresh button, a change of the project and <see cref="NotifyDataChanged"/> read the project again.</item>
/// <item>UNKNOWN is shown as a dash with its reason, never as zero.</item>
/// </list>
/// </summary>
public sealed class TrackAnalyzeViewModel : LocalizedObject, IDisposable
{
    private enum Level
    {
        Rebuild = 0,
        Compute = 1,
        Reload = 2,
    }

    private static readonly FilterOption<int> AllPeriods = new("all", string.Empty, Selector.Any<int>());
    private static readonly FilterOption<Guid> AllGuids = new("all", string.Empty, Selector.Any<Guid>());

    private readonly ProjectViewModel? _project;
    private readonly Func<TrackAnalyzeLoaded?>? _loaderOverride;
    private readonly Func<TrackStatsInput, TrackStatsOptions, TrackStatsResult> _compute;
    private readonly SynchronizationContext? _context = SynchronizationContext.Current;
    private readonly ObservableCollection<FilterOption<int>> _periodOptions = [];
    private readonly ObservableCollection<FilterOption<Guid>> _teamOptions = [];
    private readonly ObservableCollection<FilterOption<Guid>> _playerOptions = [];
    private readonly ObservableCollection<ChoiceItem> _heatmapChoices = [];
    private readonly ObservableCollection<ChoiceItem> _metricChoices = [];

    private TrackStatsInput? _input;
    private TrackAnalyzeSettingsValues _settings = TrackAnalyzeSettingsValues.Default;
    private TrackStatsResult? _result;
    private TrackAnalyzeView _view = TrackAnalyzeView.Empty;
    private FilterOption<int> _selectedPeriod = AllPeriods;
    private FilterOption<Guid> _selectedTeam = AllGuids;
    private FilterOption<Guid> _selectedPlayer = AllGuids;
    private string _windowStart = string.Empty;
    private string _windowEnd = string.Empty;
    private bool _includeReferees;
    private TrackSortKey _sortKey = TrackSortKey.Default;
    private bool _sortDescending;
    private string _heatmapKey = string.Empty;
    private ChoiceItem? _selectedHeatmap;
    private ShapeMetric _metric = ShapeMetric.Width;
    private ChoiceItem? _selectedMetric;
    private string _zone2 = string.Empty;
    private string _zone3 = string.Empty;
    private string _zone4 = string.Empty;
    private string _zone5 = string.Empty;
    private string _coveragePercent = string.Empty;
    private bool _showLimitations;
    private int _requestSeq;
    private int _doneSeq;
    private int _settingsVersion;
    private Level _needLevel = Level.Reload;
    private bool _running;
    private bool _applying;
    private bool _disposed;
    private bool _isBusy;
    private Task _loop = Task.CompletedTask;
    private string? _emptyKey;
    private string? _errorKey;
    private string? _errorDetail;
    private string? _jumpKey;
    private string? _windowErrorKey;
    private ZoneEditError? _zoneError;
    private string? _settingsFailedDetail;
    private bool _zonesSavedNote;
    private int _appliedCount;
    private TrackAnalyzeSettingsValues? _boxesFor;
    private int _dirty;
    private int _scheduled;
    private Task _pendingNotify = Task.CompletedTask;

    /// <summary>Creates the tab.</summary>
    /// <param name="project">The project the tab reads; null: the tab is empty.</param>
    /// <param name="loader">Reads the input on a worker thread; null: the active match of the project's store (tests give their own).</param>
    /// <param name="compute">Calculates the statistics; null: <see cref="TrackStatsCalculator.Compute"/>.</param>
    public TrackAnalyzeViewModel(ProjectViewModel? project, Func<TrackAnalyzeLoaded?>? loader = null, Func<TrackStatsInput, TrackStatsOptions, TrackStatsResult>? compute = null)
    {
        _project = project;
        _loaderOverride = loader;
        _compute = compute ?? ((input, options) => TrackStatsCalculator.Compute(input, options));
        RefreshCommand = new RelayCommand(_ => _ = RefreshAsync());
        ClearFiltersCommand = new RelayCommand(_ => ClearFilters());
        SortCommand = new RelayCommand(p => SortBy(p));
        JumpCommand = new RelayCommand(p => _ = JumpAsync(p), p => p is ShapePoint);
        ToggleLimitationsCommand = new RelayCommand(_ => ShowLimitations = !ShowLimitations);
        ApplySettingsCommand = new AsyncRelayCommand(ApplySettingsAsync, ShowSettingsFailure);
        RestoreDefaultsCommand = new AsyncRelayCommand(RestoreDefaultsAsync, ShowSettingsFailure);
        FillMetricChoices();
        FillZoneTexts(_settings);
        if (_project is not null)
        {
            _project.PropertyChanged += OnProjectChanged;
        }
    }

    // ------------------------------------------------------------------ identity and state

    /// <summary>Gets or sets what opens the video of an instant on the Tag page (the shell sets it, the same as the Analyze page). Returns false when the video cannot be opened.</summary>
    public Func<VideoId, long, Task<bool>>? JumpHandler { get; set; }

    /// <summary>Gets or sets the raw data export panel (T23) that the tab also shows; the shell sets it.</summary>
    public DataExportViewModel? Export { get; set; }

    /// <summary>Gets or sets how long <see cref="NotifyDataChanged"/> waits for more changes before the tab reads the project again (a calibration change writes thousands of batches).</summary>
    public TimeSpan DataChangeDebounce { get; set; } = TimeSpan.FromMilliseconds(500);

    /// <summary>Gets a value indicating whether the tab is shown (it reads the project again when it is shown).</summary>
    public bool IsActive { get; private set; }

    /// <summary>Gets what the tab shows now (replaced as a whole after each run).</summary>
    public TrackAnalyzeView View
    {
        get => _view;
        private set => SetProperty(ref _view, value);
    }

    /// <summary>Gets how many views have been shown since the tab was made (a run whose result was overtaken is not counted).</summary>
    public int AppliedCount => _appliedCount;

    /// <summary>Gets how many times the statistics were calculated (for tests).</summary>
    public int ComputeCount { get; private set; }

    /// <summary>Gets how many times the project was read (for tests).</summary>
    public int LoadCount { get; private set; }

    /// <summary>Gets how long the UI thread spent putting the last view on the tab (swap the view and tell the bindings; WPF's layout that follows is not included).</summary>
    public double LastApplyMilliseconds { get; private set; }

    /// <summary>Milliseconds the last run spent on its worker thread reading the project, calculating, and building the view (0: the step was not needed). For the speed measurements.</summary>
    public (double Read, double Compute, double Build) LastWorkMilliseconds { get; private set; }

    /// <summary>Gets the result of the last calculation that was kept (for tests and the export of the screen's numbers).</summary>
    public TrackStatsResult? LastResult => _result;

    /// <summary>Gets the settings the numbers on the screen were made with.</summary>
    public TrackAnalyzeSettingsValues Settings => _settings;

    /// <summary>Raised on the UI thread each time a new <see cref="View"/> is shown.</summary>
    public event EventHandler? ViewApplied;

    /// <summary>Gets a value indicating whether a run is going.</summary>
    public bool IsBusy
    {
        get => _isBusy;
        private set => SetProperty(ref _isBusy, value);
    }

    /// <summary>Gets a task that ends when no run is going and none is waiting.</summary>
    public Task WhenIdleAsync() => _loop;

    // ------------------------------------------------------------------ texts and view parts

    /// <summary>Gets the line "Home vs Away", the people and the pitch.</summary>
    public string StatusText => View.HasMatch ? View.StatusText : string.Empty;

    /// <summary>Gets the message shown instead of numbers (no project, no match, no tracks), or an empty string.</summary>
    public string EmptyText => _emptyKey is null ? string.Empty : Text[_emptyKey];

    /// <summary>Gets a value indicating whether <see cref="EmptyText"/> is shown.</summary>
    public bool HasEmptyText => _emptyKey is not null;

    /// <summary>Gets a value indicating whether the numbers are shown.</summary>
    public bool HasData => View.HasMatch && _emptyKey is null;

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

    /// <summary>Gets the message about the time window the person typed, or an empty string.</summary>
    public string WindowErrorText => _windowErrorKey is null ? string.Empty : Text[_windowErrorKey];

    /// <summary>Gets a value indicating whether <see cref="WindowErrorText"/> is shown.</summary>
    public bool HasWindowError => _windowErrorKey is not null;

    /// <summary>Gets the column headings of the physical table.</summary>
    public IReadOnlyList<TrackColumnHeader> Headers => View.Headers;

    /// <summary>Gets the rows of the physical table.</summary>
    public IReadOnlyList<TrackTableRow> Rows => View.Rows;

    /// <summary>Gets a value indicating whether the physical table has rows.</summary>
    public bool HasRows => View.Rows.Count > 0;

    /// <summary>Gets the sort marks of the column headings (an arrow on the sorted column).</summary>
    public IReadOnlyDictionary<string, string> SortMarks => Enum.GetNames<TrackSortKey>().ToDictionary(
        n => n,
        n => Enum.Parse<TrackSortKey>(n) == _sortKey && _sortKey != TrackSortKey.Default ? (_sortDescending ? "▼" : "▲") : string.Empty,
        StringComparer.Ordinal);

    /// <summary>Gets the coverage and limitations.</summary>
    public TrackCoverageView Coverage => View.Coverage;

    /// <summary>Gets or sets a value indicating whether the long limitations text is shown.</summary>
    public bool ShowLimitations
    {
        get => _showLimitations;
        set => SetProperty(ref _showLimitations, value);
    }

    /// <summary>Gets the heatmap.</summary>
    public HeatmapView Heatmap => View.Heatmap;

    /// <summary>Gets the mean positions.</summary>
    public MeanMapView MeanPositions => View.MeanPositions;

    /// <summary>Gets the team shape chart.</summary>
    public ShapeView Shape => View.Shape;

    /// <summary>Gets the choices of the heatmap.</summary>
    public ObservableCollection<ChoiceItem> HeatmapChoices => _heatmapChoices;

    /// <summary>Gets or sets the person or team the heatmap shows.</summary>
    public ChoiceItem? SelectedHeatmap
    {
        get => _selectedHeatmap;
        set
        {
            if (value is null || ReferenceEquals(value, _selectedHeatmap) || _applying)
            {
                return;
            }

            _selectedHeatmap = value;
            _heatmapKey = value.Key;
            OnPropertyChanged();
            _ = Request(Level.Rebuild);
        }
    }

    /// <summary>Gets the choices of the chart metric.</summary>
    public ObservableCollection<ChoiceItem> MetricChoices => _metricChoices;

    /// <summary>Gets or sets the metric of the team shape chart.</summary>
    public ChoiceItem? SelectedMetric
    {
        get => _selectedMetric;
        set
        {
            if (value is null || ReferenceEquals(value, _selectedMetric) || _applying)
            {
                return;
            }

            _selectedMetric = value;
            _metric = Enum.Parse<ShapeMetric>(value.Key);
            OnPropertyChanged();
            _ = Request(Level.Rebuild);
        }
    }

    // ------------------------------------------------------------------ filters, sort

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

    /// <summary>Gets or sets the start of the time window in minutes from the start of the chosen half (empty: the start of the half).</summary>
    public string WindowStartText
    {
        get => _windowStart;
        set
        {
            if (SetProperty(ref _windowStart, value ?? string.Empty) && !_applying)
            {
                _ = Request(Level.Compute);
            }
        }
    }

    /// <summary>Gets or sets the end of the time window in minutes from the start of the chosen half (empty: the end of the half).</summary>
    public string WindowEndText
    {
        get => _windowEnd;
        set
        {
            if (SetProperty(ref _windowEnd, value ?? string.Empty) && !_applying)
            {
                _ = Request(Level.Compute);
            }
        }
    }

    /// <summary>Gets a value indicating whether the time window can be used (one half is chosen).</summary>
    public bool CanUseWindow => _selectedPeriod.Selector.Kind == SelectorKind.Is;

    /// <summary>Gets or sets a value indicating whether referees are counted (default: no).</summary>
    public bool IncludeReferees
    {
        get => _includeReferees;
        set
        {
            if (SetProperty(ref _includeReferees, value) && !_applying)
            {
                _ = Request(Level.Compute);
            }
        }
    }

    /// <summary>Gets the filter every part of the tab uses, as far as it does not depend on the data (the time window needs the half's frames; see <see cref="BuildFilter"/>).</summary>
    public TrackStatsFilter Filter => new()
    {
        Period = _selectedPeriod.Selector,
        Team = _selectedTeam.Selector,
        Player = _selectedPlayer.Selector,
        Roles = _includeReferees ? [TrackRole.Player, TrackRole.Goalkeeper, TrackRole.Referee] : null,
    };

    /// <summary>Gets the sorted column of the physical table.</summary>
    public TrackSortKey SortKey => _sortKey;

    /// <summary>Gets a value indicating whether the physical table is sorted in reverse.</summary>
    public bool SortDescending => _sortDescending;

    /// <summary>Gets the command that calculates again from the project.</summary>
    public RelayCommand RefreshCommand { get; }

    /// <summary>Gets the command that clears the filters.</summary>
    public RelayCommand ClearFiltersCommand { get; }

    /// <summary>Gets the command that sorts the physical table (parameter: a column name of <see cref="TrackSortKey"/>).</summary>
    public RelayCommand SortCommand { get; }

    /// <summary>Gets the command that opens an instant of the chart in the video (parameter: a <see cref="ShapePoint"/>).</summary>
    public RelayCommand JumpCommand { get; }

    /// <summary>Gets the command that shows or hides the long limitations text.</summary>
    public RelayCommand ToggleLimitationsCommand { get; }

    /// <summary>Gets the command that checks and saves the speed zones and the coverage threshold typed in the boxes.</summary>
    public AsyncRelayCommand ApplySettingsCommand { get; }

    /// <summary>Gets the command that puts the default speed zones and coverage threshold back.</summary>
    public AsyncRelayCommand RestoreDefaultsCommand { get; }

    // ------------------------------------------------------------------ the speed zone editor

    /// <summary>Gets the text of the first zone's lower bound: it is always 0 and cannot be edited.</summary>
#pragma warning disable CA1822 // an instance property: WPF binds to it
    public string Zone1Text => ZoneFirst;
#pragma warning restore CA1822

    private const string ZoneFirst = "0";

    /// <summary>Gets or sets the lower bound of zone 2 (km/h).</summary>
    public string Zone2Text
    {
        get => _zone2;
        set => SetZone(ref _zone2, value);
    }

    /// <summary>Gets or sets the lower bound of zone 3 (km/h).</summary>
    public string Zone3Text
    {
        get => _zone3;
        set => SetZone(ref _zone3, value);
    }

    /// <summary>Gets or sets the lower bound of zone 4 (km/h).</summary>
    public string Zone4Text
    {
        get => _zone4;
        set => SetZone(ref _zone4, value);
    }

    /// <summary>Gets or sets the lower bound of zone 5 (km/h).</summary>
    public string Zone5Text
    {
        get => _zone5;
        set => SetZone(ref _zone5, value);
    }

    /// <summary>Gets or sets the coverage threshold in percent (0 to 100).</summary>
    public string CoveragePercentText
    {
        get => _coveragePercent;
        set => SetZone(ref _coveragePercent, value);
    }

    /// <summary>Gets the names of the five zones with their default names (a hint beside each box).</summary>
    public IReadOnlyList<string> ZoneNames => [.. TrackStatsOptions.DefaultSpeedZones.Select(z => Text[ZoneKey(z.Name)])];

    /// <summary>Gets the message about the zones or the threshold (an error or "saved"), or an empty string.</summary>
    public string ZoneMessageText => _zoneError is { } e
        ? e.Zone > 0 ? Text.Format(e.Key, e.Zone.ToString(CultureInfo.InvariantCulture)) : Text[e.Key]
        : _settingsFailedDetail is not null ? Text.Format(Strings.TrackZonesSaveFailed, _settingsFailedDetail)
        : _zonesSavedNote ? Text[Strings.TrackZonesSaved] : string.Empty;

    /// <summary>Gets a value indicating whether <see cref="ZoneMessageText"/> is an error.</summary>
    public bool ZoneMessageIsError => _zoneError is not null || _settingsFailedDetail is not null;

    /// <summary>Gets a value indicating whether <see cref="ZoneMessageText"/> has text.</summary>
    public bool HasZoneMessage => ZoneMessageText.Length > 0;

    private static string ZoneKey(string zoneName) => zoneName switch
    {
        "walk" => Strings.TrackAnalyzeZoneWalk,
        "jog" => Strings.TrackAnalyzeZoneJog,
        "run" => Strings.TrackAnalyzeZoneRun,
        "high_speed" => Strings.TrackAnalyzeZoneHighSpeed,
        _ => Strings.TrackAnalyzeZoneSprint,
    };

    private void SetZone(ref string field, string? value, [System.Runtime.CompilerServices.CallerMemberName] string? name = null)
    {
        if (SetProperty(ref field, value ?? string.Empty, name))
        {
            _zoneError = null;
            _settingsFailedDetail = null;
            _zonesSavedNote = false;
            RaiseZoneMessage();
        }
    }

    private void FillZoneTexts(TrackAnalyzeSettingsValues values)
    {
        string Bound(int i) => values.Zones[i].LowerKmh.ToString("0.##", CultureInfo.InvariantCulture);
        _zone2 = Bound(1);
        _zone3 = Bound(2);
        _zone4 = Bound(3);
        _zone5 = Bound(4);
        _coveragePercent = (values.CoverageMinFraction * 100).ToString("0.##", CultureInfo.InvariantCulture);
        OnPropertyChanged(nameof(Zone2Text));
        OnPropertyChanged(nameof(Zone3Text));
        OnPropertyChanged(nameof(Zone4Text));
        OnPropertyChanged(nameof(Zone5Text));
        OnPropertyChanged(nameof(CoveragePercentText));
    }

    private void RaiseZoneMessage()
    {
        OnPropertyChanged(nameof(ZoneMessageText));
        OnPropertyChanged(nameof(ZoneMessageIsError));
        OnPropertyChanged(nameof(HasZoneMessage));
    }

    private static double? ParseNumber(string text) =>
        double.TryParse(text.Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var value) && double.IsFinite(value) ? value : null;

    /// <summary>Checks the boxes; when they are fine saves the zones and the threshold in the project and calculates again with them. A bad value is refused with a message and nothing is saved.</summary>
    /// <returns>A task that ends when the numbers are up to date (or the values were refused).</returns>
    public async Task ApplySettingsAsync()
    {
        _zonesSavedNote = false;
        _settingsFailedDetail = null;
        double?[] bounds = [0, ParseNumber(_zone2), ParseNumber(_zone3), ParseNumber(_zone4), ParseNumber(_zone5)];
        var error = TrackAnalyzeSettings.ValidateZones(bounds);
        double? percent = ParseNumber(_coveragePercent);
        if (error is null && (percent is null || percent < 0 || percent > 100))
        {
            error = new ZoneEditError(Strings.TrackZonesErrorCoverage, 0);
        }

        _zoneError = error;
        if (error is not null)
        {
            RaiseZoneMessage();
            return;
        }

        var values = new TrackAnalyzeSettingsValues { Zones = TrackAnalyzeSettings.WithBounds([.. bounds.Select(b => b!.Value)]), CoverageMinFraction = percent!.Value / 100.0 };
        await SaveSettingsAsync(values, zonesAreDefault: false).ConfigureAwait(true);
    }

    /// <summary>Puts the default speed zones and coverage threshold back (the project forgets what it had saved).</summary>
    /// <returns>A task that ends when the numbers are up to date.</returns>
    public async Task RestoreDefaultsAsync()
    {
        _zoneError = null;
        _zonesSavedNote = false;
        _settingsFailedDetail = null;
        await SaveSettingsAsync(TrackAnalyzeSettingsValues.Default, zonesAreDefault: true).ConfigureAwait(true);
    }

    private async Task SaveSettingsAsync(TrackAnalyzeSettingsValues values, bool zonesAreDefault)
    {
        var old = _settings;
        var store = _loaderOverride is null ? _project?.Store : null;
        if (store is not null)
        {
            await Task.Run(() =>
            {
                if (zonesAreDefault)
                {
                    TrackAnalyzeSettings.ResetZones(store);
                    store.DeleteSetting(TrackAnalyzeSettings.CoverageKey, TrackAnalyzeSettings.Actor);
                }
                else
                {
                    TrackAnalyzeSettings.SaveZones(store, [.. values.Zones.Select(z => z.LowerKmh)]);
                    TrackAnalyzeSettings.SaveCoverage(store, values.CoverageMinFraction);
                }
            }).ConfigureAwait(true);
        }

        _settingsVersion++;
        _settings = values;
        _zonesSavedNote = true;
        FillZoneTexts(values);
        RaiseZoneMessage();
        var zonesChanged = !TrackAnalyzeSettings.Format(old.Zones).Equals(TrackAnalyzeSettings.Format(values.Zones), StringComparison.Ordinal);
        await Request(zonesChanged ? Level.Compute : Level.Rebuild).ConfigureAwait(true);
    }

    private void ShowSettingsFailure(Exception error)
    {
        _zoneError = null;
        _zonesSavedNote = false;
        _settingsFailedDetail = error.Message;
        RaiseZoneMessage();
    }

    // ------------------------------------------------------------------ requests

    /// <summary>The tab is shown: reads the project and calculates.</summary>
    /// <returns>A task that ends when the tab is up to date.</returns>
    public Task ActivateAsync()
    {
        IsActive = true;
        _jumpKey = null;
        RaiseTexts();
        return Request(Level.Reload);
    }

    /// <summary>The tab is left.</summary>
    public void Deactivate() => IsActive = false;

    /// <summary>Reads the project and calculates again.</summary>
    /// <returns>A task that ends when no run is going and none is waiting.</returns>
    public Task RefreshAsync() => Request(Level.Reload);

    /// <summary>
    /// Tells the tab that the data changed (pitch positions written after a calibration change, a CV import, an edit of tracks, a change of halves or directions). Safe to call from any thread, as often as needed: the
    /// calls are merged, and after <see cref="DataChangeDebounce"/> the tab reads the project again if it is shown (a tab that is not shown reads when it is shown next).
    /// </summary>
    /// <param name="kind">What changed (every kind is handled the same way).</param>
    /// <returns>A task that ends when the change was handed to the tab (not when the numbers are calculated: use <see cref="WhenIdleAsync"/> for that).</returns>
    public Task NotifyDataChanged(TrackDataChange kind)
    {
        _ = kind;
        Volatile.Write(ref _dirty, 1);
        if (Interlocked.Exchange(ref _scheduled, 1) == 1)
        {
            return _pendingNotify;
        }

        var delay = DataChangeDebounce;
        _pendingNotify = Task.Run(async () =>
        {
            if (delay > TimeSpan.Zero)
            {
                await Task.Delay(delay).ConfigureAwait(false);
            }

            Interlocked.Exchange(ref _scheduled, 0);
            Post(OnDataChanged);
        });
        return _pendingNotify;
    }

    private void Post(Action action)
    {
        if (_context is null)
        {
            action();
        }
        else
        {
            _context.Post(_ => action(), null);
        }
    }

    private void OnDataChanged()
    {
        if (_disposed || Interlocked.Exchange(ref _dirty, 0) == 0)
        {
            return;
        }

        if (IsActive)
        {
            _ = Request(Level.Reload);
        }
    }

    private Task Request(Level level)
    {
        if (_disposed)
        {
            return Task.CompletedTask;
        }

        _requestSeq++;
        if (level > _needLevel)
        {
            _needLevel = level;
        }

        if (!_running)
        {
            _running = true;
            _loop = RunLoopAsync();
        }

        return _loop;
    }

    private sealed record Run(Level Level, int SettingsVersion, TrackStatsInput? Input, TrackAnalyzeSettingsValues Settings, TrackStatsResult? Result, TrackAnalyzeView? View, string? WindowErrorKey);

    private sealed record FilterSnapshot(Selector<int> Period, Selector<Guid> Team, Selector<Guid> Player, string Start, string End, bool IncludeReferees);

    private async Task RunLoopAsync()
    {
        IsBusy = true;
        try
        {
            while (_doneSeq != _requestSeq && !_disposed)
            {
                var seq = _requestSeq;
                var store = _project?.Store;
                var level = _needLevel;
                if (_result is null || _input is null || (_loaderOverride is null && store is null))
                {
                    level = Level.Reload;
                }

                _needLevel = Level.Rebuild;
                var settingsVersion = _settingsVersion;
                var settings = _settings;
                var filter = new FilterSnapshot(_selectedPeriod.Selector, _selectedTeam.Selector, _selectedPlayer.Selector, _windowStart, _windowEnd, _includeReferees);
                var spec = new TrackViewSpec(_sortKey, _sortDescending, _heatmapKey, _metric, settings.CoverageMinFraction, _selectedTeam.Key);
                var culture = Text.Culture;
                var loader = _loaderOverride ?? (store is null ? null : () => TrackAnalyzeDataSource.Load(store));
                var input = _input;
                var result = _result;
                Run? run = null;
                string? failure = null;
                string? failureDetail = null;
                try
                {
                    run = await Task.Run(() => Work(level, settingsVersion, loader, input, settings, result, filter, spec, culture)).ConfigureAwait(true);
                }
                catch (Exception error) when (error is not (OperationCanceledException or OutOfMemoryException))
                {
                    // UI boundary: a failure to read the project (or a bug in a calculation) is shown on the tab, never lost, and never leaves the loop faulted.
                    failure = Strings.TrackAnalyzeFailed;
                    failureDetail = error.Message;
                }

                if (failure is not null)
                {
                    // The cache may be older than the project now: the next run, whatever asked for it, must read again, or it would show old numbers.
                    _needLevel = Level.Reload;
                }

                _doneSeq = seq;
                if (run is not null)
                {
                    // The data of a run is newer than the cache even when its view is overtaken, and runs end in order, so the cache never goes back in time.
                    if (run.Level == Level.Reload)
                    {
                        _input = run.Input;
                        if (run.SettingsVersion == _settingsVersion)
                        {
                            _settings = run.Settings;
                        }
                    }

                    if (run.Level >= Level.Compute && run.Result is not null)
                    {
                        _result = run.Result;
                    }
                    else if (run.Level == Level.Reload && run.Input is null)
                    {
                        _result = null;
                    }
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

    private Run Work(Level level, int settingsVersion, Func<TrackAnalyzeLoaded?>? loader, TrackStatsInput? input, TrackAnalyzeSettingsValues settings, TrackStatsResult? result, FilterSnapshot filter, TrackViewSpec spec, CultureInfo culture)
    {
        double readMs = 0, computeMs = 0;
        var clock = System.Diagnostics.Stopwatch.StartNew();
        if (level == Level.Reload)
        {
            LoadCount++;
            var loaded = loader?.Invoke();
            readMs = clock.Elapsed.TotalMilliseconds;
            clock.Restart();
            input = loaded?.Input;
            if (loaded is not null && settingsVersion == _settingsVersion)
            {
                settings = loaded.Settings;
            }
        }

        if (input is null)
        {
            return new Run(level, settingsVersion, null, settings, null, TrackAnalyzeView.Empty, null);
        }

        if (level >= Level.Compute)
        {
            var (built, errorKey) = BuildFilter(input, filter.Period, filter.Team, filter.Player, filter.Start, filter.End, filter.IncludeReferees);
            if (built is null)
            {
                // The time window is not valid: nothing is calculated, the old numbers stay, and the tab says why.
                return new Run(level, settingsVersion, input, settings, null, null, errorKey);
            }

            ComputeCount++;
            clock.Restart();
            result = _compute(input with { Filter = built }, settings.ToOptions());
            computeMs = clock.Elapsed.TotalMilliseconds;
        }

        if (result is null)
        {
            return new Run(level, settingsVersion, input, settings, null, TrackAnalyzeView.Empty, null);
        }

        clock.Restart();
        var view = TrackAnalyzeViewBuilder.Build(input, result, spec with { CoverageMin = settings.CoverageMinFraction }, key => Loc.Instance.Get(key), culture);
        LastWorkMilliseconds = (readMs, computeMs, clock.Elapsed.TotalMilliseconds);
        return new Run(level, settingsVersion, input, settings, result, view, null);
    }

    /// <summary>
    /// Makes the filter of the statistics library from the choices on the tab. The time window is minutes from the start of the chosen half: it needs one half whose frames are known, and becomes a span of frames of
    /// the half's video (the frame rate of the video gives the minutes).
    /// </summary>
    /// <param name="input">The data (halves and videos).</param>
    /// <param name="period">The half choice.</param>
    /// <param name="team">The team choice.</param>
    /// <param name="player">The player choice.</param>
    /// <param name="startText">Start minute, or empty.</param>
    /// <param name="endText">End minute, or empty.</param>
    /// <param name="includeReferees">True to count referees.</param>
    /// <returns>The filter, or null and the resource key of why the window is not valid.</returns>
    public static (TrackStatsFilter? Filter, string? ErrorKey) BuildFilter(TrackStatsInput input, Selector<int> period, Selector<Guid> team, Selector<Guid> player, string startText, string endText, bool includeReferees)
    {
        ArgumentNullException.ThrowIfNull(input);
        var filter = new TrackStatsFilter
        {
            Period = period,
            Team = team,
            Player = player,
            Roles = includeReferees ? [TrackRole.Player, TrackRole.Goalkeeper, TrackRole.Referee] : null,
        };
        if (string.IsNullOrWhiteSpace(startText) && string.IsNullOrWhiteSpace(endText))
        {
            return (filter, null);
        }

        if (period.Kind != SelectorKind.Is)
        {
            return (null, Strings.TrackAnalyzeWindowNeedsHalf);
        }

        var start = string.IsNullOrWhiteSpace(startText) ? 0 : ParseNumber(startText);
        double? end = string.IsNullOrWhiteSpace(endText) ? null : ParseNumber(endText);
        if (start is null || start < 0 || (!string.IsNullOrWhiteSpace(endText) && end is null) || (end is { } e && start is { } s && e <= s))
        {
            return (null, Strings.TrackAnalyzeWindowInvalid);
        }

        var index = period.Value;
        var half = input.Periods.FirstOrDefault(p => p.Index == index && p.Span.Start.IsKnown && p.Span.End.IsKnown);
        var video = half is null ? null : input.Videos.FirstOrDefault(v => v.Id == half.VideoId);
        if (half is null || video is null || video.FrameRateDen <= 0)
        {
            return (null, Strings.TrackAnalyzeWindowUnknownHalf);
        }

        var fps = (double)video.FrameRateNum / video.FrameRateDen;
        var first = half.Span.Start.Value;
        var last = half.Span.End.Value;
        var from = first + (long)Math.Round(start.Value * 60 * fps, MidpointRounding.AwayFromZero);
        var to = end is { } endMinute ? Math.Min(last, first + (long)Math.Round(endMinute * 60 * fps, MidpointRounding.AwayFromZero) - 1) : last;
        if (from > last || to < from)
        {
            return (null, Strings.TrackAnalyzeWindowInvalid);
        }

        return (filter with { Window = new TrackTimeWindow(half.VideoId, new FrameSpan(from, to)) }, null);
    }

    private void Apply(Run run)
    {
        var timer = System.Diagnostics.Stopwatch.StartNew();
        if (run.Level >= Level.Compute)
        {
            _windowErrorKey = run.WindowErrorKey; // a view that is only built again says nothing new about the window
        }

        if (run.View is null)
        {
            RaiseViewTexts();
            LastApplyMilliseconds = timer.Elapsed.TotalMilliseconds;
            return;
        }

        _errorKey = null;
        _errorDetail = null;
        _emptyKey = !HasProjectSource ? Strings.AnalyzeNoProject
            : !run.View.HasMatch ? Strings.AnalyzeNoMatch
            : run.Input?.Tracks.Count == 0 ? Strings.TrackAnalyzeNoTracks
            : null;

        _applying = true;
        try
        {
            RebuildOptions(run.View);
            View = run.View;
            SyncChoices(run.View);
        }
        finally
        {
            _applying = false;
        }

        if (!ReferenceEquals(_boxesFor, _settings))
        {
            _boxesFor = _settings; // the project had other settings than the boxes show (another project, or an old file): show them
            FillZoneTexts(_settings);
        }

        _appliedCount++;
        RaiseViewTexts();
        LastApplyMilliseconds = timer.Elapsed.TotalMilliseconds;
        ViewApplied?.Invoke(this, EventArgs.Empty);
        if (SelectionFellBack)
        {
            SelectionFellBack = false;
            _ = Request(Level.Compute);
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
            View = TrackAnalyzeView.Empty;
        }
        else
        {
            _errorKey = key;
            _errorDetail = detail;
        }

        RaiseViewTexts();
    }

    private void FillMetricChoices()
    {
        var keep = _selectedMetric?.Key ?? nameof(ShapeMetric.Width);
        _metricChoices.Clear();
        _metricChoices.Add(new ChoiceItem(nameof(ShapeMetric.Width), Text[Strings.TrackAnalyzeMetricWidth]));
        _metricChoices.Add(new ChoiceItem(nameof(ShapeMetric.Length), Text[Strings.TrackAnalyzeMetricLength]));
        _metricChoices.Add(new ChoiceItem(nameof(ShapeMetric.Area), Text[Strings.TrackAnalyzeMetricArea]));
        _metricChoices.Add(new ChoiceItem(nameof(ShapeMetric.DefensiveLine), Text[Strings.TrackAnalyzeMetricDefensiveLine]));
        _selectedMetric = _metricChoices.First(c => c.Key == keep);
        OnPropertyChanged(nameof(SelectedMetric));
    }

    private void SyncChoices(TrackAnalyzeView view)
    {
        _heatmapChoices.Clear();
        foreach (var choice in view.HeatmapChoices)
        {
            _heatmapChoices.Add(choice);
        }

        _selectedHeatmap = _heatmapChoices.FirstOrDefault(c => c.Key == view.HeatmapKey);
        _heatmapKey = view.HeatmapKey;
        OnPropertyChanged(nameof(SelectedHeatmap));
    }

    private void RebuildOptions(TrackAnalyzeView view)
    {
        Fill(_periodOptions, view.PeriodOptions);
        Fill(_teamOptions, view.TeamOptions);
        Fill(_playerOptions, view.PlayerOptions);
        _selectedPeriod = Reselect(_selectedPeriod, _periodOptions, AllPeriods);
        _selectedTeam = Reselect(_selectedTeam, _teamOptions, AllGuids);
        _selectedPlayer = Reselect(_selectedPlayer, _playerOptions, AllGuids);
        OnPropertyChanged(nameof(CanUseWindow));
    }

    private static void Fill<T>(ObservableCollection<FilterOption<T>> target, IReadOnlyList<FilterOption<T>> source)
        where T : struct
    {
        // In place: an option whose key and text are the same stays, so a refresh that changes nothing here does not touch the combo boxes.
        for (var i = 0; i < source.Count; i++)
        {
            if (i >= target.Count)
            {
                target.Add(source[i]);
            }
            else if (!string.Equals(target[i].Key, source[i].Key, StringComparison.Ordinal) || !string.Equals(target[i].DisplayName, source[i].DisplayName, StringComparison.Ordinal))
            {
                target[i] = source[i];
            }
        }

        while (target.Count > source.Count)
        {
            target.RemoveAt(target.Count - 1);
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

        // The chosen half, team or player is no longer in the data: fall back to "all" and calculate again.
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
        if (name == nameof(SelectedPeriod))
        {
            OnPropertyChanged(nameof(CanUseWindow));
        }

        if (!_applying)
        {
            if (name == nameof(SelectedTeam) && _selectedPlayer.Key != "all")
            {
                // The player list belongs to the chosen team: a player of another team would show nothing.
                ResetPlayerKeyOnly();
            }

            _ = Request(Level.Compute);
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

        if (_windowStart.Length > 0 || _windowEnd.Length > 0 || _includeReferees)
        {
            _windowStart = string.Empty;
            _windowEnd = string.Empty;
            _includeReferees = false;
            changed = true;
        }

        if (changed)
        {
            OnPropertyChanged(nameof(SelectedPeriod));
            OnPropertyChanged(nameof(SelectedTeam));
            OnPropertyChanged(nameof(SelectedPlayer));
            OnPropertyChanged(nameof(WindowStartText));
            OnPropertyChanged(nameof(WindowEndText));
            OnPropertyChanged(nameof(IncludeReferees));
            OnPropertyChanged(nameof(CanUseWindow));
            _ = Request(Level.Compute);
        }
    }

    private void SortBy(object? parameter)
    {
        if (parameter is not string name || !Enum.TryParse<TrackSortKey>(name, out var key) || key == TrackSortKey.Default)
        {
            return;
        }

        if (key == _sortKey)
        {
            // Ascending, then descending, then back to the order of the statistics.
            if (!_sortDescending)
            {
                _sortDescending = true;
            }
            else
            {
                _sortKey = TrackSortKey.Default;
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
        _ = Request(Level.Rebuild);
    }

    // ------------------------------------------------------------------ jump

    /// <summary>Opens an instant of the chart in the video: the shell shows the Tag page at the video and frame. Never throws; a failure is shown on the tab.</summary>
    /// <param name="target">A <see cref="ShapePoint"/>.</param>
    /// <returns>True when the video was opened.</returns>
    public async Task<bool> JumpAsync(object? target)
    {
        if (target is not ShapePoint point)
        {
            return false;
        }

        var ok = false;
        try
        {
            ok = JumpHandler is not null && await JumpHandler(point.VideoId, point.Frame).ConfigureAwait(true);
        }
        catch (Exception error) when (error is not (OperationCanceledException or OutOfMemoryException))
        {
            // UI boundary: the player or the project can fail while a video is opened; the tab says so.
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
            // The store is gone: show an empty tab at once (no store call is made).
            _input = null;
            _result = null;
            _emptyKey = Strings.AnalyzeNoProject;
            _errorKey = null;
            _applying = true;
            try
            {
                View = TrackAnalyzeView.Empty;
                RebuildOptions(TrackAnalyzeView.Empty);
                SyncChoices(TrackAnalyzeView.Empty);
            }
            finally
            {
                _applying = false;
            }

            RaiseViewTexts();
            _ = Request(Level.Reload); // overtakes a run that is still reading the closed project
            return;
        }

        if (IsActive)
        {
            _ = Request(Level.Reload);
        }
    }

    /// <inheritdoc/>
    protected override void OnLanguageChanged()
    {
        _applying = true;
        try
        {
            FillMetricChoices();
        }
        finally
        {
            _applying = false;
        }

        base.OnLanguageChanged();
        if (_result is not null && !_disposed)
        {
            _ = Request(Level.Rebuild);
        }
    }

    private void RaiseViewTexts()
    {
        foreach (var name in new[]
        {
            nameof(StatusText), nameof(EmptyText), nameof(HasEmptyText), nameof(HasData), nameof(ErrorText), nameof(ErrorDetailText), nameof(HasError), nameof(JumpText), nameof(HasJumpText),
            nameof(WindowErrorText), nameof(HasWindowError), nameof(Headers), nameof(Rows), nameof(HasRows), nameof(SortMarks), nameof(Coverage), nameof(Heatmap), nameof(MeanPositions), nameof(Shape),
            nameof(IsBusy), nameof(ZoneNames), nameof(ZoneMessageText), nameof(HasZoneMessage), nameof(ZoneMessageIsError),
        })
        {
            OnPropertyChanged(name);
        }
    }

    private void RaiseTexts() => RaiseViewTexts();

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
