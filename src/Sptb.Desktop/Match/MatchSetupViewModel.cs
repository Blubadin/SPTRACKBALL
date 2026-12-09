using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using Sptb.Desktop.Localization;
using Sptb.Desktop.Mvvm;
using Sptb.Desktop.Project;
using Sptb.Desktop.Resources;
using Sptb.Desktop.Video;
using Sptb.Domain;
using Sptb.Storage;
using DomainMatch = Sptb.Domain.Match;

namespace Sptb.Desktop.MatchSetup;

/// <summary>
/// View model for T07 Match Setup: metadata, Home/Away teams, kit colours (custom colour picker + video frame eyedropper),
/// player rosters with duplicate-jersey warnings, periods validated against bound videos, attacking directions, and reusable teams library.
/// All <see cref="ProjectStore"/> and <see cref="SavedTeamsStore"/> I/O runs off the UI thread via <see cref="Task.Run"/>.
/// </summary>
public sealed class MatchSetupViewModel : LocalizedObject, IDisposable
{
    /// <summary>The neutral grey the picker shows for a slot nobody has picked yet, so nothing looks pre-picked. Showing it picks nothing: a team's colour stays UNKNOWN until the user changes the picker or uses the eyedropper (F-33).</summary>
    private static readonly Rgb PickerStartColor = new(0x80, 0x80, 0x80);

    private readonly ProjectViewModel _project;
    private readonly VideoViewModel _video;
    private readonly ISavedTeamsStore _savedTeams;
    private readonly List<int> _deletedPeriodIndices = [];

    private ProjectStore? _loadedStore;
    private Guid _matchId = Guid.NewGuid();
    private string _matchTitle = string.Empty;
    private string _dateText = string.Empty;
    private string _competitionText = string.Empty;
    private string _venueText = string.Empty;
    private string _pitchLengthText = string.Empty;
    private string _pitchWidthText = string.Empty;
    private KitColorSlot _activeColorSlot;
    private KitColorSlot _eyedropperSlot;
    private SavedTeamEntry? _selectedSavedTeam;
    private bool _isBusy;
    private Task? _pendingLoad;
    private Func<string>? _status;
    private Func<string>? _error;
    private string? _errorDetail;
    private bool _disposed;

    /// <summary>Creates the Match Setup view model.</summary>
    public MatchSetupViewModel(ProjectViewModel project, VideoViewModel video, ISavedTeamsStore? savedTeams = null)
    {
        _project = project ?? throw new ArgumentNullException(nameof(project));
        _video = video ?? throw new ArgumentNullException(nameof(video));
        _savedTeams = savedTeams ?? new SavedTeamsStore(SavedTeamsStore.DefaultPath);

        DirectionChoices =
        [
            new(PlayDirectionOption.Unknown, Strings.MatchDirUnknown),
            new(PlayDirectionOption.TowardG2, Strings.MatchDirTowardG2),
            new(PlayDirectionOption.TowardG1, Strings.MatchDirTowardG1),
        ];

        HomeTeam = new TeamEditorViewModel("Home", Strings.MatchTeamHome, OpenColorPicker, StartEyedropper, t => _ = SaveTeamToLibraryAsync(t));
        AwayTeam = new TeamEditorViewModel("Away", Strings.MatchTeamAway, OpenColorPicker, StartEyedropper, t => _ = SaveTeamToLibraryAsync(t));

        SaveCommand = new AsyncRelayCommand(SaveAsync, ShowSaveFailure, () => CanSave);
        UseStandardPitchCommand = new RelayCommand(_ =>
        {
            PitchLengthText = "105";
            PitchWidthText = "68";
        });
        AddPeriodCommand = new RelayCommand(_ => AddNewPeriod(), _ => IsProjectOpen);
        CloseColorPickerCommand = new RelayCommand(_ => ActiveColorSlot = KitColorSlot.None);
        CancelEyedropperCommand = new RelayCommand(_ => CancelEyedropper(), _ => IsEyedropperActive);
        LoadSavedIntoHomeCommand = new RelayCommand(_ => LoadSelectedSavedTeam(HomeTeam), _ => SelectedSavedTeam is not null);
        LoadSavedIntoAwayCommand = new RelayCommand(_ => LoadSelectedSavedTeam(AwayTeam), _ => SelectedSavedTeam is not null);
        DeleteSavedTeamCommand = new AsyncRelayCommand(DeleteSelectedSavedTeamAsync, ShowSaveFailure, () => SelectedSavedTeam is not null && !IsBusy);

        _project.PropertyChanged += OnProjectPropertyChanged;
        _project.Videos.CollectionChanged += (_, _) => SyncAvailableVideos();
        _video.PropertyChanged += OnVideoPropertyChanged;
        _video.ColorSampled += OnVideoColorSampled;

        _ = LoadSavedTeamsLibraryAsync();
        SyncProjectState();
    }

    /// <summary>
    /// Brings the form in line with the project's active match (T32, S1-1); called every time the Import page is shown and before every save. When Tag has made the placeholder
    /// match since the form loaded, the form takes over its match id and team ids (what was typed stays) so the first save renames that match instead of making a second one;
    /// when another real match is active, the form is reloaded from the store. Never throws.
    /// </summary>
    public async Task RefreshAsync()
    {
        if (_disposed || _project.Store is not { } store)
        {
            return;
        }

        try
        {
            if (_pendingLoad is { IsCompleted: false } running)
            {
                await running.ConfigureAwait(true);
            }

            var active = await Task.Run(() => ActiveMatchResolver.Resolve(store)).ConfigureAwait(true);
            if (_disposed || !ReferenceEquals(_loadedStore, store) || active is null || active.Id == _matchId)
            {
                return;
            }

            if (ActiveMatchResolver.IsPlaceholder(active))
            {
                _matchId = active.Id;
                HomeTeam.TeamId = active.HomeTeamId;
                AwayTeam.TeamId = active.AwayTeamId;
                return;
            }

            _pendingLoad = LoadFromStoreAsync(store);
            await _pendingLoad.ConfigureAwait(true);
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            // UI boundary: a failed refresh is shown like a failed load; the page stays usable.
            SetError(() => Text[Strings.MatchErrorLoadFailed], error.Message);
        }
    }

    /// <summary>Gets the in-flight initial load task for the open project, if any.</summary>
    public Task? PendingLoad => _pendingLoad;

    /// <summary>Gets the shared video view model (for preview and eyedropper).</summary>
    public VideoViewModel Video => _video;

    /// <summary>Gets whether a project is currently open.</summary>
    public bool IsProjectOpen => _project.IsOpen;

    /// <summary>Gets whether the match setup can be saved now.</summary>
    public bool CanSave => IsProjectOpen && !IsBusy;

    /// <summary>Gets whether an async load or save is in progress.</summary>
    public bool IsBusy
    {
        get => _isBusy;
        private set
        {
            if (SetProperty(ref _isBusy, value))
            {
                OnPropertyChanged(nameof(CanSave));
                SaveCommand.RaiseCanExecuteChanged();
                DeleteSavedTeamCommand.RaiseCanExecuteChanged();
            }
        }
    }

    /// <summary>Optional test/diagnostic observer invoked immediately before each Storage call on its worker thread.</summary>
    public Action<string>? StorageCallObserver { get; set; }

    /// <summary>Gets the home team editor.</summary>
    public TeamEditorViewModel HomeTeam { get; }

    /// <summary>Gets the away team editor.</summary>
    public TeamEditorViewModel AwayTeam { get; }

    /// <summary>Gets the attacking-direction choices.</summary>
    public IReadOnlyList<PlayDirectionChoice> DirectionChoices { get; }

    /// <summary>Gets the bound videos available for period assignment.</summary>
    public ObservableCollection<PeriodVideoItem> AvailableVideos { get; } = [];

    /// <summary>Gets the match periods.</summary>
    public ObservableCollection<PeriodRowViewModel> Periods { get; } = [];

    /// <summary>Gets the saved reusable teams library.</summary>
    public ObservableCollection<SavedTeamEntry> SavedTeams { get; } = [];

    /// <summary>Gets or sets the selected saved team in the library list.</summary>
    public SavedTeamEntry? SelectedSavedTeam
    {
        get => _selectedSavedTeam;
        set
        {
            if (SetProperty(ref _selectedSavedTeam, value))
            {
                LoadSavedIntoHomeCommand.RaiseCanExecuteChanged();
                LoadSavedIntoAwayCommand.RaiseCanExecuteChanged();
                DeleteSavedTeamCommand.RaiseCanExecuteChanged();
            }
        }
    }

    /// <summary>Gets or sets the match title.</summary>
    public string MatchTitle
    {
        get => _matchTitle;
        set => SetProperty(ref _matchTitle, value ?? string.Empty);
    }

    /// <summary>Gets or sets the match date text (<c>yyyy-MM-dd</c>, empty = UNKNOWN).</summary>
    public string DateText
    {
        get => _dateText;
        set => SetProperty(ref _dateText, value ?? string.Empty);
    }

    /// <summary>Gets or sets the competition text (empty = UNKNOWN).</summary>
    public string CompetitionText
    {
        get => _competitionText;
        set => SetProperty(ref _competitionText, value ?? string.Empty);
    }

    /// <summary>Gets or sets the venue text (empty = UNKNOWN).</summary>
    public string VenueText
    {
        get => _venueText;
        set => SetProperty(ref _venueText, value ?? string.Empty);
    }

    /// <summary>Gets or sets the pitch length in metres (empty = UNKNOWN).</summary>
    public string PitchLengthText
    {
        get => _pitchLengthText;
        set
        {
            if (SetProperty(ref _pitchLengthText, value ?? string.Empty))
            {
                OnPropertyChanged(nameof(IsPitchConfirmed));
                OnPropertyChanged(nameof(PitchStatusText));
            }
        }
    }

    /// <summary>Gets or sets the pitch width in metres (empty = UNKNOWN).</summary>
    public string PitchWidthText
    {
        get => _pitchWidthText;
        set
        {
            if (SetProperty(ref _pitchWidthText, value ?? string.Empty))
            {
                OnPropertyChanged(nameof(IsPitchConfirmed));
                OnPropertyChanged(nameof(PitchStatusText));
            }
        }
    }

    /// <summary>Gets whether both pitch dimensions are confirmed positive numbers.</summary>
    public bool IsPitchConfirmed =>
        TryParsePositiveDouble(PitchLengthText, out _) && TryParsePositiveDouble(PitchWidthText, out _);

    /// <summary>Gets the localized pitch status ("assumed" when unconfirmed, or confirmed dimensions).</summary>
    public string PitchStatusText =>
        TryParsePositiveDouble(PitchLengthText, out var len) && TryParsePositiveDouble(PitchWidthText, out var wid)
            ? Text.Format(Strings.MatchPitchConfirmed, len.ToString("0.##", CultureInfo.InvariantCulture), wid.ToString("0.##", CultureInfo.InvariantCulture))
            : Text[Strings.MatchPitchAssumed];

    /// <summary>Gets the active kit colour slot being edited in the colour picker.</summary>
    public KitColorSlot ActiveColorSlot
    {
        get => _activeColorSlot;
        private set
        {
            if (SetProperty(ref _activeColorSlot, value))
            {
                OnPropertyChanged(nameof(IsColorPickerOpen));
                OnPropertyChanged(nameof(ActiveColorSlotTitle));
                OnPropertyChanged(nameof(PickerColor));
            }
        }
    }

    /// <summary>Gets whether the inline custom colour picker is open.</summary>
    public bool IsColorPickerOpen => _activeColorSlot != KitColorSlot.None;

    /// <summary>Gets the localized title of the open colour picker.</summary>
    public string ActiveColorSlotTitle => _activeColorSlot == KitColorSlot.None
        ? string.Empty
        : Text.Format(Strings.MatchColorPickerTitle, SlotDisplayLabel(_activeColorSlot));

    /// <summary>Gets or sets the colour in the custom colour picker for <see cref="ActiveColorSlot"/>.</summary>
    public Rgb PickerColor
    {
        get => GetSlotColor(_activeColorSlot) ?? PickerStartColor;
        set
        {
            if (_activeColorSlot == KitColorSlot.None)
            {
                return;
            }

            SetSlotColor(_activeColorSlot, value);
            OnPropertyChanged(nameof(PickerColor));
        }
    }

    /// <summary>Gets whether the video frame eyedropper is currently waiting for a frame click.</summary>
    public bool IsEyedropperActive => _eyedropperSlot != KitColorSlot.None && _video.IsEyedropperActive;

    /// <summary>Gets the localized status text.</summary>
    public string StatusText => !IsProjectOpen ? Text[Strings.MatchNeedsProject] : (_status?.Invoke() ?? string.Empty);

    /// <summary>Gets whether a validation or storage error is shown.</summary>
    public bool HasError => _error is not null;

    /// <summary>Gets the localized error message.</summary>
    public string ErrorText => _error?.Invoke() ?? string.Empty;

    /// <summary>Gets the technical detail of a storage failure, if any.</summary>
    public string? ErrorDetail => _errorDetail;

    /// <summary>Gets whether <see cref="ErrorDetail"/> is present.</summary>
    public bool HasErrorDetail => _errorDetail is not null;

    /// <summary>Saves the match setup to the open project via <see cref="Task.Run"/>.</summary>
    public AsyncRelayCommand SaveCommand { get; }

    /// <summary>Fills and confirms the standard 105 × 68 m pitch size.</summary>
    public RelayCommand UseStandardPitchCommand { get; }

    /// <summary>Adds a new period row.</summary>
    public RelayCommand AddPeriodCommand { get; }

    /// <summary>Closes the colour picker.</summary>
    public RelayCommand CloseColorPickerCommand { get; }

    /// <summary>Cancels active video frame eyedropper mode.</summary>
    public RelayCommand CancelEyedropperCommand { get; }

    /// <summary>Applies the selected saved team to the Home team editor.</summary>
    public RelayCommand LoadSavedIntoHomeCommand { get; }

    /// <summary>Applies the selected saved team to the Away team editor.</summary>
    public RelayCommand LoadSavedIntoAwayCommand { get; }

    /// <summary>Removes the selected saved team from <c>teams.json</c>.</summary>
    public AsyncRelayCommand DeleteSavedTeamCommand { get; }

    /// <inheritdoc/>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _project.PropertyChanged -= OnProjectPropertyChanged;
        _video.PropertyChanged -= OnVideoPropertyChanged;
        _video.ColorSampled -= OnVideoColorSampled;
    }

    private void OnProjectPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(ProjectViewModel.IsOpen) or nameof(ProjectViewModel.Store) or "" or null)
        {
            SyncProjectState();
        }
    }

    private void OnVideoPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(VideoViewModel.IsEyedropperActive) or "" or null)
        {
            if (!_video.IsEyedropperActive)
            {
                _eyedropperSlot = KitColorSlot.None;
            }

            OnPropertyChanged(nameof(IsEyedropperActive));
            CancelEyedropperCommand.RaiseCanExecuteChanged();
        }
    }

    private void OnVideoColorSampled(Rgb rgb)
    {
        if (_eyedropperSlot == KitColorSlot.None)
        {
            return;
        }

        var slot = _eyedropperSlot;
        _eyedropperSlot = KitColorSlot.None;
        SetSlotColor(slot, rgb);
        if (ActiveColorSlot == slot)
        {
            OnPropertyChanged(nameof(PickerColor));
        }

        OnPropertyChanged(nameof(IsEyedropperActive));
        CancelEyedropperCommand.RaiseCanExecuteChanged();
    }

    private void SyncProjectState()
    {
        OnPropertyChanged(nameof(IsProjectOpen));
        OnPropertyChanged(nameof(CanSave));
        SaveCommand.RaiseCanExecuteChanged();
        AddPeriodCommand.RaiseCanExecuteChanged();
        SyncAvailableVideos();

        var store = _project.Store;
        if (ReferenceEquals(_loadedStore, store))
        {
            return;
        }

        _loadedStore = store;
        ClearFeedback();
        ActiveColorSlot = KitColorSlot.None;
        CancelEyedropper();

        if (store is null)
        {
            ResetForm();
            return;
        }

        _pendingLoad = LoadFromStoreAsync(store);
    }

    private void SyncAvailableVideos()
    {
        var previousSelections = Periods.ToDictionary(p => p, p => p.SelectedVideo?.Video.Id);
        AvailableVideos.Clear();
        foreach (var row in _project.Videos)
        {
            AvailableVideos.Add(new PeriodVideoItem(row.Video));
        }

        foreach (var period in Periods)
        {
            if (previousSelections.TryGetValue(period, out var id) && id is { } vid)
            {
                period.SelectedVideo = AvailableVideos.FirstOrDefault(v => v.Video.Id == vid);
            }
            else if (period.SelectedVideo is null && AvailableVideos.Count > 0)
            {
                period.SelectedVideo = AvailableVideos[0];
            }
        }
    }

    private async Task LoadFromStoreAsync(ProjectStore store)
    {
        IsBusy = true;
        try
        {
            var loaded = await Task.Run(() =>
            {
                StorageCallObserver?.Invoke("LoadMatchSetup");
                var match = ActiveMatchResolver.Resolve(store);
                if (match is null)
                {
                    return (MatchSnapshot?)null;
                }

                var home = store.GetTeam(match.HomeTeamId);
                var away = store.GetTeam(match.AwayTeamId);
                var homePlayers = home is not null ? store.ListPlayers(home.Id) : [];
                var awayPlayers = away is not null ? store.ListPlayers(away.Id) : [];
                var periods = store.ListPeriods(match.Id);
                var directions = store.ListAttackingDirections(match.Id);
                return new MatchSnapshot(match, home, away, homePlayers, awayPlayers, periods, directions);
            }).ConfigureAwait(true);

            if (_disposed || !ReferenceEquals(_loadedStore, store))
            {
                return;
            }

            if (loaded is null)
            {
                ResetForm();
            }
            else
            {
                ApplySnapshot(loaded);
            }
        }
        catch (Exception error)
        {
            SetError(() => Text[Strings.MatchErrorLoadFailed], error.Message);
        }
        finally
        {
            IsBusy = false;
        }
    }

    private void ApplySnapshot(MatchSnapshot s)
    {
        _matchId = s.Match.Id;
        MatchTitle = ActiveMatchResolver.IsPlaceholder(s.Match) ? string.Empty : s.Match.Title;
        DateText = s.Match.Date.TryGetValue(out var d) ? d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : string.Empty;
        CompetitionText = s.Match.Competition.TryGetValue(out var comp) ? comp : string.Empty;
        VenueText = s.Match.Venue.TryGetValue(out var venue) ? venue : string.Empty;
        PitchLengthText = s.Match.PitchLength.TryGetValue(out var len) ? len.ToString("0.##", CultureInfo.InvariantCulture) : string.Empty;
        PitchWidthText = s.Match.PitchWidth.TryGetValue(out var wid) ? wid.ToString("0.##", CultureInfo.InvariantCulture) : string.Empty;

        var isPlaceholder = ActiveMatchResolver.IsPlaceholder(s.Match);
        if (s.Home is not null)
        {
            HomeTeam.LoadFrom(s.Home, s.HomePlayers);
            ForgetMadeUpPlaceholderKit(HomeTeam, isPlaceholder, ActiveMatchResolver.LegacyPlaceholderHomeKit);
        }
        else
        {
            HomeTeam.Reset();
        }

        if (s.Away is not null)
        {
            AwayTeam.LoadFrom(s.Away, s.AwayPlayers);
            ForgetMadeUpPlaceholderKit(AwayTeam, isPlaceholder, ActiveMatchResolver.LegacyPlaceholderAwayKit);
        }
        else
        {
            AwayTeam.Reset();
        }

        _deletedPeriodIndices.Clear();
        Periods.Clear();
        foreach (var p in s.Periods.OrderBy(x => x.Index))
        {
            var row = new PeriodRowViewModel(p.Index, AvailableVideos, DirectionChoices, RemovePeriod)
            {
                SelectedVideo = AvailableVideos.FirstOrDefault(v => v.Video.Id == p.VideoId),
                StartFrameText = p.Span.Start.TryGetValue(out var st) ? st.ToString(CultureInfo.InvariantCulture) : string.Empty,
                EndFrameText = p.Span.End.TryGetValue(out var en) ? en.ToString(CultureInfo.InvariantCulture) : string.Empty,
                HomeDirection = DirectionFor(s.Directions, p.Index, HomeTeam.TeamId),
                AwayDirection = DirectionFor(s.Directions, p.Index, AwayTeam.TeamId),
            };
            Periods.Add(row);
        }
    }

    private static PlayDirectionOption DirectionFor(IReadOnlyList<AttackingDirection> dirs, int periodIndex, Guid teamId)
    {
        var match = dirs.FirstOrDefault(d => d.PeriodIndex == periodIndex && d.TeamId == teamId);
        if (match is null || !match.Direction.TryGetValue(out var dir))
        {
            return PlayDirectionOption.Unknown;
        }

        return dir switch
        {
            PlayDirection.TowardG2 => PlayDirectionOption.TowardG2,
            PlayDirection.TowardG1 => PlayDirectionOption.TowardG1,
            _ => PlayDirectionOption.Unknown,
        };
    }

    private void ResetForm()
    {
        _matchId = Guid.NewGuid();
        MatchTitle = string.Empty;
        DateText = string.Empty;
        CompetitionText = string.Empty;
        VenueText = string.Empty;
        PitchLengthText = string.Empty;
        PitchWidthText = string.Empty;
        HomeTeam.Reset();
        AwayTeam.Reset();
        _deletedPeriodIndices.Clear();
        Periods.Clear();
    }

    private async Task SaveAsync()
    {
        if (_project.Store is not { } store)
        {
            return;
        }

        ClearFeedback();
        await RefreshAsync().ConfigureAwait(true);
        if (!TryBuildRequest(out var request, out var errorKey, out var errorArgs))
        {
            SetError(() => errorArgs is null ? Text[errorKey!] : Text.Format(errorKey!, errorArgs), null);
            return;
        }

        IsBusy = true;
        try
        {
            await Task.Run(() =>
            {
                StorageCallObserver?.Invoke("SaveMatchSetup");
                store.SaveMatchSetup(request!, ProjectViewModel.Actor);
            }).ConfigureAwait(true);

            HomeTeam.ClearDeletedIds();
            AwayTeam.ClearDeletedIds();
            _deletedPeriodIndices.Clear();
            _status = () => Text[Strings.MatchSaved];
            OnPropertyChanged(nameof(StatusText));
        }
        catch (Exception error)
        {
            ShowSaveFailure(error);
        }
        finally
        {
            IsBusy = false;
        }
    }

    private bool TryBuildRequest(out MatchSetupSaveRequest? request, out string? errorKey, out object[]? errorArgs)
    {
        request = null;
        errorArgs = null;

        if (string.IsNullOrWhiteSpace(MatchTitle))
        {
            errorKey = Strings.MatchErrorTitleRequired;
            return false;
        }

        Known<DateOnly> matchDate;
        if (string.IsNullOrWhiteSpace(DateText))
        {
            matchDate = Known.Unknown<DateOnly>(UnknownReason.NotTagged);
        }
        else if (DateOnly.TryParseExact(DateText.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsedDate))
        {
            matchDate = Known.Of(parsedDate);
        }
        else
        {
            errorKey = Strings.MatchErrorDateFormat;
            return false;
        }

        var lenBlank = string.IsNullOrWhiteSpace(PitchLengthText);
        var widBlank = string.IsNullOrWhiteSpace(PitchWidthText);
        Known<double> pitchLength;
        Known<double> pitchWidth;
        if (lenBlank && widBlank)
        {
            pitchLength = Known.Unknown<double>(UnknownReason.NotTagged);
            pitchWidth = Known.Unknown<double>(UnknownReason.NotTagged);
        }
        else if (TryParsePositiveDouble(PitchLengthText, out var len) && TryParsePositiveDouble(PitchWidthText, out var wid))
        {
            pitchLength = Known.Of(len);
            pitchWidth = Known.Of(wid);
        }
        else
        {
            errorKey = Strings.MatchErrorPitchDimensions;
            return false;
        }

        if (string.IsNullOrWhiteSpace(HomeTeam.Name) || string.IsNullOrWhiteSpace(HomeTeam.ShortName)
            || string.IsNullOrWhiteSpace(AwayTeam.Name) || string.IsNullOrWhiteSpace(AwayTeam.ShortName))
        {
            errorKey = Strings.MatchErrorTeamRequired;
            return false;
        }

        var players = new List<Player>();
        foreach (var team in new[] { HomeTeam, AwayTeam })
        {
            foreach (var row in team.Players)
            {
                if (string.IsNullOrWhiteSpace(row.DisplayName))
                {
                    errorKey = Strings.MatchErrorPlayerNameRequired;
                    return false;
                }

                if (!row.TryParseShirtNumber(out var shirtNum))
                {
                    errorKey = Strings.MatchErrorPlayerShirtInvalid;
                    return false;
                }

                players.Add(new Player
                {
                    Id = row.Id,
                    TeamId = team.TeamId,
                    DisplayName = row.DisplayName.Trim(),
                    ShirtNumber = shirtNum is { } sn ? Known.Of(sn) : Known.Unknown<int>(UnknownReason.NotTagged),
                    Position = string.IsNullOrWhiteSpace(row.PositionText)
                        ? Known.Unknown<string>(UnknownReason.NotTagged)
                        : Known.Of(row.PositionText.Trim()),
                });
            }
        }

        var periods = new List<Period>();
        var directions = new List<AttackingDirection>();
        foreach (var row in Periods)
        {
            if (row.SelectedVideo is null)
            {
                errorKey = Strings.MatchErrorPeriodVideoRequired;
                return false;
            }

            var frameCount = row.SelectedVideo.Video.FrameCount;
            if (!TryParseOptionalFrame(row.StartFrameText, frameCount, out var startKnown)
                || !TryParseOptionalFrame(row.EndFrameText, frameCount, out var endKnown)
                || (startKnown.TryGetValue(out var s) && endKnown.TryGetValue(out var e) && e < s))
            {
                errorKey = Strings.MatchErrorPeriodFrameRange;
                errorArgs = [row.Index.ToString(CultureInfo.InvariantCulture), (frameCount - 1).ToString(CultureInfo.InvariantCulture)];
                return false;
            }

            periods.Add(new Period
            {
                MatchId = _matchId,
                Index = row.Index,
                VideoId = row.SelectedVideo.Video.Id,
                Span = new KnownFrameSpan(startKnown, endKnown),
            });

            directions.Add(new AttackingDirection
            {
                MatchId = _matchId,
                PeriodIndex = row.Index,
                TeamId = HomeTeam.TeamId,
                Direction = ToKnownDirection(row.HomeDirection),
            });
            directions.Add(new AttackingDirection
            {
                MatchId = _matchId,
                PeriodIndex = row.Index,
                TeamId = AwayTeam.TeamId,
                Direction = ToKnownDirection(row.AwayDirection),
            });
        }

        var homeDomain = HomeTeam.ToDomainTeam();
        var awayDomain = AwayTeam.ToDomainTeam();
        var match = new DomainMatch
        {
            Id = _matchId,
            Title = MatchTitle.Trim(),
            Date = matchDate,
            Competition = string.IsNullOrWhiteSpace(CompetitionText) ? Known.Unknown<string>(UnknownReason.NotTagged) : Known.Of(CompetitionText.Trim()),
            Venue = string.IsNullOrWhiteSpace(VenueText) ? Known.Unknown<string>(UnknownReason.NotTagged) : Known.Of(VenueText.Trim()),
            PitchLength = pitchLength,
            PitchWidth = pitchWidth,
            HomeTeamId = homeDomain.Id,
            AwayTeamId = awayDomain.Id,
        };

        var deletedPlayers = HomeTeam.DeletedPlayerIds.Concat(AwayTeam.DeletedPlayerIds).Distinct().ToList();
        var deletedPeriods = _deletedPeriodIndices.Distinct().ToList();
        request = new MatchSetupSaveRequest(match, homeDomain, awayDomain, players, periods, directions, deletedPlayers, deletedPeriods);
        errorKey = null;
        return true;
    }

    private static Known<PlayDirection> ToKnownDirection(PlayDirectionOption option) => option switch
    {
        PlayDirectionOption.TowardG2 => Known.Of(PlayDirection.TowardG2),
        PlayDirectionOption.TowardG1 => Known.Of(PlayDirection.TowardG1),
        _ => Known.Unknown<PlayDirection>(UnknownReason.NotTagged),
    };

    private static bool TryParseOptionalFrame(string text, long frameCount, out Known<long> result)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            result = Known.Unknown<long>(UnknownReason.NotTagged);
            return true;
        }

        if (long.TryParse(text.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var frame) && frame >= 0 && frame < frameCount)
        {
            result = Known.Of(frame);
            return true;
        }

        result = default;
        return false;
    }

    /// <summary>
    /// Builds before T33 gave the teams of the placeholder match (made by Tag) a made-up orange and light blue. Those were never picked by anyone, so when such an old placeholder is opened the
    /// editor shows the colour as not picked (F-33). Only the placeholder match is touched: a colour on a real match is the user's, whatever it is.
    /// </summary>
    private static void ForgetMadeUpPlaceholderKit(TeamEditorViewModel team, bool isPlaceholder, Rgb madeUp)
    {
        if (isPlaceholder && team.KitPrimary == madeUp)
        {
            team.KitPrimary = null;
        }
    }

    private static bool TryParsePositiveDouble(string text, out double value)
    {
        value = 0;
        return !string.IsNullOrWhiteSpace(text)
            && double.TryParse(text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out value)
            && double.IsFinite(value)
            && value > 0;
    }

    private void AddNewPeriod()
    {
        var nextIndex = Periods.Count == 0 ? 1 : Periods.Max(p => p.Index) + 1;
        var row = new PeriodRowViewModel(nextIndex, AvailableVideos, DirectionChoices, RemovePeriod)
        {
            SelectedVideo = AvailableVideos.FirstOrDefault(),
        };
        Periods.Add(row);
    }

    private void RemovePeriod(PeriodRowViewModel row)
    {
        if (Periods.Remove(row))
        {
            _deletedPeriodIndices.Add(row.Index);
        }
    }

    private void OpenColorPicker(TeamEditorViewModel team, KitColorSlot slot)
    {
        // The secondary and goalkeeper pickers start from the main colour when one was picked; an unknown main colour is never turned into a made-up start colour.
        if (slot is KitColorSlot.HomeSecondary or KitColorSlot.AwaySecondary or KitColorSlot.HomeGoalkeeper or KitColorSlot.AwayGoalkeeper
            && GetSlotColor(slot) is null
            && team.KitPrimary is { } primary)
        {
            SetSlotColor(slot, primary);
        }

        ActiveColorSlot = slot;
    }

    private void StartEyedropper(TeamEditorViewModel team, KitColorSlot slot)
    {
        _eyedropperSlot = slot;
        _video.IsEyedropperActive = true;
        OnPropertyChanged(nameof(IsEyedropperActive));
        CancelEyedropperCommand.RaiseCanExecuteChanged();
    }

    private void CancelEyedropper()
    {
        _eyedropperSlot = KitColorSlot.None;
        _video.IsEyedropperActive = false;
        OnPropertyChanged(nameof(IsEyedropperActive));
        CancelEyedropperCommand.RaiseCanExecuteChanged();
    }

    private Rgb? GetSlotColor(KitColorSlot slot) => slot switch
    {
        KitColorSlot.HomePrimary => HomeTeam.KitPrimary,
        KitColorSlot.HomeSecondary => HomeTeam.KitSecondary,
        KitColorSlot.HomeGoalkeeper => HomeTeam.GoalkeeperKit,
        KitColorSlot.AwayPrimary => AwayTeam.KitPrimary,
        KitColorSlot.AwaySecondary => AwayTeam.KitSecondary,
        KitColorSlot.AwayGoalkeeper => AwayTeam.GoalkeeperKit,
        _ => null,
    };

    private void SetSlotColor(KitColorSlot slot, Rgb value)
    {
        switch (slot)
        {
            case KitColorSlot.HomePrimary:
                HomeTeam.KitPrimary = value;
                break;
            case KitColorSlot.HomeSecondary:
                HomeTeam.KitSecondary = value;
                break;
            case KitColorSlot.HomeGoalkeeper:
                HomeTeam.GoalkeeperKit = value;
                break;
            case KitColorSlot.AwayPrimary:
                AwayTeam.KitPrimary = value;
                break;
            case KitColorSlot.AwaySecondary:
                AwayTeam.KitSecondary = value;
                break;
            case KitColorSlot.AwayGoalkeeper:
                AwayTeam.GoalkeeperKit = value;
                break;
        }
    }

    private string SlotDisplayLabel(KitColorSlot slot) => slot switch
    {
        KitColorSlot.HomePrimary => $"{Text[Strings.MatchTeamHome]} · {Text[Strings.MatchTeamKitPrimary]}",
        KitColorSlot.HomeSecondary => $"{Text[Strings.MatchTeamHome]} · {Text[Strings.MatchTeamKitSecondary]}",
        KitColorSlot.HomeGoalkeeper => $"{Text[Strings.MatchTeamHome]} · {Text[Strings.MatchTeamKitGoalkeeper]}",
        KitColorSlot.AwayPrimary => $"{Text[Strings.MatchTeamAway]} · {Text[Strings.MatchTeamKitPrimary]}",
        KitColorSlot.AwaySecondary => $"{Text[Strings.MatchTeamAway]} · {Text[Strings.MatchTeamKitSecondary]}",
        KitColorSlot.AwayGoalkeeper => $"{Text[Strings.MatchTeamAway]} · {Text[Strings.MatchTeamKitGoalkeeper]}",
        _ => string.Empty,
    };

    private async Task LoadSavedTeamsLibraryAsync()
    {
        try
        {
            var list = await Task.Run(() => _savedTeams.Load()).ConfigureAwait(true);
            if (_disposed)
            {
                return;
            }

            SavedTeams.Clear();
            foreach (var item in list)
            {
                SavedTeams.Add(item);
            }
        }
        catch (Exception)
        {
            // Library is convenience data; leave empty if unreadable.
        }
    }

    private async Task SaveTeamToLibraryAsync(TeamEditorViewModel team)
    {
        ClearFeedback();
        if (string.IsNullOrWhiteSpace(team.Name) || string.IsNullOrWhiteSpace(team.ShortName))
        {
            SetError(() => Text[Strings.MatchErrorTeamRequired], null);
            return;
        }

        team.IsSavedForReuse = true;
        var existing = SavedTeams.FirstOrDefault(t => string.Equals(t.Name, team.Name.Trim(), StringComparison.OrdinalIgnoreCase));
        var entry = team.ToSavedTeamEntry(existing?.Id ?? Guid.NewGuid());
        try
        {
            var updated = await Task.Run(() =>
            {
                _savedTeams.Save(entry);
                return _savedTeams.Load();
            }).ConfigureAwait(true);

            SavedTeams.Clear();
            foreach (var item in updated)
            {
                SavedTeams.Add(item);
            }

            SelectedSavedTeam = SavedTeams.FirstOrDefault(t => t.Id == entry.Id);
            _status = () => Text.Format(Strings.MatchTeamSavedToLibrary, entry.Name);
            OnPropertyChanged(nameof(StatusText));
        }
        catch (Exception error)
        {
            ShowSaveFailure(error);
        }
    }

    private void LoadSelectedSavedTeam(TeamEditorViewModel target)
    {
        if (SelectedSavedTeam is { } entry)
        {
            target.ApplySavedTeam(entry);
        }
    }

    private async Task DeleteSelectedSavedTeamAsync()
    {
        if (SelectedSavedTeam is not { } entry)
        {
            return;
        }

        try
        {
            var updated = await Task.Run(() =>
            {
                _savedTeams.Remove(entry.Id);
                return _savedTeams.Load();
            }).ConfigureAwait(true);

            SavedTeams.Clear();
            foreach (var item in updated)
            {
                SavedTeams.Add(item);
            }

            SelectedSavedTeam = null;
        }
        catch (Exception error)
        {
            ShowSaveFailure(error);
        }
    }

    private void ShowSaveFailure(Exception error) => SetError(() => Text[Strings.MatchErrorSaveFailed], error.Message);

    private void SetError(Func<string> text, string? detail)
    {
        _error = text;
        _errorDetail = detail;
        OnPropertyChanged(nameof(HasError));
        OnPropertyChanged(nameof(ErrorText));
        OnPropertyChanged(nameof(HasErrorDetail));
        OnPropertyChanged(nameof(ErrorDetail));
    }

    private void ClearFeedback()
    {
        _status = null;
        _error = null;
        _errorDetail = null;
        OnPropertyChanged(nameof(StatusText));
        OnPropertyChanged(nameof(HasError));
        OnPropertyChanged(nameof(ErrorText));
        OnPropertyChanged(nameof(HasErrorDetail));
        OnPropertyChanged(nameof(ErrorDetail));
    }

    private sealed record MatchSnapshot(
        DomainMatch Match,
        Team? Home,
        Team? Away,
        IReadOnlyList<Player> HomePlayers,
        IReadOnlyList<Player> AwayPlayers,
        IReadOnlyList<Period> Periods,
        IReadOnlyList<AttackingDirection> Directions);
}
