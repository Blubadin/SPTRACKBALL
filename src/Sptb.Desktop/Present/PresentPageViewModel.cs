using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using Sptb.Desktop.Localization;
using Sptb.Desktop.MatchSetup;
using Sptb.Desktop.Mvvm;
using Sptb.Desktop.Project;
using Sptb.Desktop.Resources;
using Sptb.Desktop.Shell;
using Sptb.Desktop.Timeline;
using Sptb.Desktop.Video;
using Sptb.Domain;
using Sptb.Media;
using Sptb.Media.Playback;
using Sptb.Storage;

namespace Sptb.Desktop.Present;

/// <summary>
/// The Present page (T11): the events of the active match as clips, filtered like the timeline, collected into playlists that are kept in the project, played one clip after
/// another in the video area and exported as MP4 files, one clip at a time.
/// <list type="bullet">
/// <item>The clip of an event is its stored span widened by its button's lead/lag (<see cref="ClipPlanBuilder"/>); the stored span is never changed.</item>
/// <item>Every <see cref="ProjectStore"/> call runs on a worker thread, one at a time. A playlist change is worked out inside that queued call from the newest stored playlist, never
/// from the list on screen; an export reads every event again right before it cuts it (T32 pattern: nothing stale is written back or cut).</item>
/// <item>Export runs off the UI thread, with progress and cancel; a clip that did not finish leaves no file (see <see cref="ClipExportBatch"/>).</item>
/// </list>
/// </summary>
public sealed partial class PresentPageViewModel : LocalizedObject, IDisposable
{
    private static readonly ClipEncoder[] EncoderOrder = [ClipEncoder.MediaFoundation, ClipEncoder.Nvenc, ClipEncoder.Amf, ClipEncoder.Qsv];

    private readonly VideoViewModel _video;
    private readonly ProjectViewModel? _project;
    private readonly IVideoPlayer? _player;
    private readonly IFolderPicker _folderPicker;
    private readonly string _exportRoot;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private Task _tail = Task.CompletedTask;
    private bool _active;
    private bool _applying;
    private bool _disposed;
    private int _totalEventCount;

    // filters
    private TimelineCodeOption _filterCode = new(null, null, null);
    private TimelineTeamOption _filterTeam = new(null, false, null);
    private TimelinePlayerOption _filterPlayer = new(null, true, null);
    private TimelineOutcomeOption _filterOutcome = new(null, false);
    private TimelinePeriodOption _filterPeriod = new(null, null);
    private bool _filterMissingOnly;

    // playlists
    private Playlist? _selectedPlaylist;
    private PlaylistItemViewModel? _selectedItem;
    private string _playlistNameInput = string.Empty;
    private Func<string>? _playlistError;
    private Guid? _itemToSelect;

    // playback
    private List<PlayStep>? _steps;
    private int _stepIndex;
    private long _stepStart;
    private long _stepEnd;
    private bool _stepReady;
    private bool _stepArmed;
    private bool _isPlaying;
    private Func<string>? _playbackText;

    // export
    private EncoderOption _selectedEncoder;
    private string _exportFolder;
    private bool _folderEdited;
    private bool _isExporting;
    private CancellationTokenSource? _exportCts;
    private Task _exportTask = Task.CompletedTask;
    private double _exportProgressValue;
    private Func<string>? _exportProgressText;
    private Func<string>? _exportStatus;
    private Func<string>? _exportError;
    private Func<string>? _exportResult;

    /// <summary>Creates the page.</summary>
    /// <param name="video">The shared video area (clips are played in it).</param>
    /// <param name="project">The project the page reads and writes; null: the page is empty.</param>
    /// <param name="player">The player that cuts the clips; null: export is not available.</param>
    /// <param name="folderPicker">The folder dialog; null: the WPF dialog.</param>
    /// <param name="defaultExportRoot">The folder under which each playlist gets a default export folder; null: <c>%SPTB_DATA_DIR%\exports</c>.</param>
    public PresentPageViewModel(VideoViewModel video, ProjectViewModel? project, IVideoPlayer? player, IFolderPicker? folderPicker = null, string? defaultExportRoot = null)
    {
        _video = video ?? throw new ArgumentNullException(nameof(video));
        _project = project;
        _player = player;
        _folderPicker = folderPicker ?? new WpfFolderPicker();
        _exportRoot = defaultExportRoot ?? Path.Combine(MediaPaths.DataDir, "exports");
        _exportFolder = _exportRoot;
        Encoders = [.. EncoderOrder.Select(e => new EncoderOption(e))];
        _selectedEncoder = Encoders[0];
        FilterCodeOptions = [_filterCode];
        FilterTeamOptions = [_filterTeam];
        FilterPlayerOptions = [_filterPlayer];
        FilterOutcomeOptions = [_filterOutcome];
        FilterPeriodOptions = [_filterPeriod];

        ClearFiltersCommand = new RelayCommand(_ => ClearFilters());
        CheckAllCommand = new RelayCommand(_ => SetAllChecked(true), _ => Clips.Count > 0);
        UncheckAllCommand = new RelayCommand(_ => SetAllChecked(false), _ => Clips.Any(c => c.IsChecked));
        NewPlaylistCommand = new AsyncRelayCommand(NewPlaylistAsync, ShowPlaylistFailure, () => !NeedsProject);
        RenamePlaylistCommand = new AsyncRelayCommand(RenamePlaylistAsync, ShowPlaylistFailure, () => _selectedPlaylist is not null && !string.IsNullOrWhiteSpace(_playlistNameInput));
        DeletePlaylistCommand = new AsyncRelayCommand(DeletePlaylistAsync, ShowPlaylistFailure, () => _selectedPlaylist is not null);
        AddCheckedCommand = new AsyncRelayCommand(AddCheckedAsync, ShowPlaylistFailure, () => _selectedPlaylist is not null && Clips.Any(c => c.IsChecked));
        MoveUpCommand = new AsyncRelayCommand(() => MoveSelectedAsync(-1), ShowPlaylistFailure, () => _selectedItem is { Index: > 0 });
        MoveDownCommand = new AsyncRelayCommand(() => MoveSelectedAsync(1), ShowPlaylistFailure, () => _selectedItem is { } item && item.Index < Items.Count - 1);
        RemoveItemCommand = new AsyncRelayCommand(RemoveSelectedAsync, ShowPlaylistFailure, () => _selectedItem is not null);
        PlayPlaylistCommand = new AsyncRelayCommand(PlayPlaylistAsync, ShowPlaybackFailure, () => !NeedsProject && Items.Count > 0 && !IsExporting);
        StopPlaybackCommand = new RelayCommand(_ => StopPlayback(), _ => _isPlaying);
        BrowseCommand = new RelayCommand(_ => Browse(), _ => !IsExporting);
        ExportCommand = new AsyncRelayCommand(ExportAsync, ShowExportFailure, () => CanExport);
        CancelExportCommand = new RelayCommand(_ => _exportCts?.Cancel(), _ => IsExporting);

        _video.PropertyChanged += OnVideoChanged;
        if (_project is not null)
        {
            _project.PropertyChanged += OnProjectChanged;
        }
    }

    // ------------------------------------------------------------------ identity

    /// <summary>Gets the page id for UI Automation.</summary>
    public string AutomationId { get; } = AutomationIds.Page(WorkspaceId.Present);

    /// <summary>Gets the id of the video surface on this page.</summary>
    public string SurfaceAutomationId { get; } = AutomationIds.PageVideo(WorkspaceId.Present);

    /// <summary>Gets the shared video area.</summary>
    public VideoViewModel Video => _video;

    /// <summary>Gets a value indicating whether no project is open.</summary>
    public bool NeedsProject => _project?.IsOpen != true;

    // ------------------------------------------------------------------ clip list and filters

    /// <summary>Gets the events of the active match that pass the filters, in frame order.</summary>
    public ObservableCollection<ClipRowViewModel> Clips { get; } = [];

    /// <summary>Gets a value indicating whether a project is open but no event passes the filters.</summary>
    public bool HasNoClips => !NeedsProject && Clips.Count == 0;

    /// <summary>Gets "n of m events".</summary>
    public string ClipCountText => Text.Format(Strings.PresentClipCount, Clips.Count.ToString(CultureInfo.InvariantCulture), _totalEventCount.ToString(CultureInfo.InvariantCulture));

    /// <summary>Gets the code filter choices.</summary>
    public ObservableCollection<TimelineCodeOption> FilterCodeOptions { get; }

    /// <summary>Gets the team filter choices.</summary>
    public ObservableCollection<TimelineTeamOption> FilterTeamOptions { get; }

    /// <summary>Gets the player filter choices.</summary>
    public ObservableCollection<TimelinePlayerOption> FilterPlayerOptions { get; }

    /// <summary>Gets the outcome filter choices.</summary>
    public ObservableCollection<TimelineOutcomeOption> FilterOutcomeOptions { get; }

    /// <summary>Gets the period filter choices.</summary>
    public ObservableCollection<TimelinePeriodOption> FilterPeriodOptions { get; }

    /// <summary>Gets or sets the code filter.</summary>
    public TimelineCodeOption SelectedFilterCode
    {
        get => _filterCode;
        set => SetFilter(ref _filterCode, value);
    }

    /// <summary>Gets or sets the team filter.</summary>
    public TimelineTeamOption SelectedFilterTeam
    {
        get => _filterTeam;
        set => SetFilter(ref _filterTeam, value);
    }

    /// <summary>Gets or sets the player filter.</summary>
    public TimelinePlayerOption SelectedFilterPlayer
    {
        get => _filterPlayer;
        set => SetFilter(ref _filterPlayer, value);
    }

    /// <summary>Gets or sets the outcome filter.</summary>
    public TimelineOutcomeOption SelectedFilterOutcome
    {
        get => _filterOutcome;
        set => SetFilter(ref _filterOutcome, value);
    }

    /// <summary>Gets or sets the period filter.</summary>
    public TimelinePeriodOption SelectedFilterPeriod
    {
        get => _filterPeriod;
        set => SetFilter(ref _filterPeriod, value);
    }

    /// <summary>Gets or sets a value indicating whether only events that still miss a location or an outcome are listed.</summary>
    public bool FilterMissingOnly
    {
        get => _filterMissingOnly;
        set
        {
            if (SetProperty(ref _filterMissingOnly, value) && !_applying)
            {
                _ = QueueReload(rebuildOptions: false);
            }
        }
    }

    /// <summary>Gets the clear-filters command.</summary>
    public RelayCommand ClearFiltersCommand { get; }

    /// <summary>Gets the command that checks every listed clip.</summary>
    public RelayCommand CheckAllCommand { get; }

    /// <summary>Gets the command that unchecks every clip.</summary>
    public RelayCommand UncheckAllCommand { get; }

    // ------------------------------------------------------------------ playlists

    /// <summary>Gets the playlists of the project (deleted ones are not listed), in creation order.</summary>
    public ObservableCollection<Playlist> Playlists { get; } = [];

    /// <summary>Gets or sets the playlist that is shown and played.</summary>
    public Playlist? SelectedPlaylist
    {
        get => _selectedPlaylist;
        set
        {
            if (SetProperty(ref _selectedPlaylist, value))
            {
                RaisePlaylistState();
                if (!_applying)
                {
                    StopPlayback();
                    _ = QueueReload(rebuildOptions: false);
                }
            }
        }
    }

    /// <summary>Gets the items of the selected playlist in order.</summary>
    public ObservableCollection<PlaylistItemViewModel> Items { get; } = [];

    /// <summary>Gets or sets the selected item.</summary>
    public PlaylistItemViewModel? SelectedItem
    {
        get => _selectedItem;
        set
        {
            if (SetProperty(ref _selectedItem, value))
            {
                RaiseItemCommands();
            }
        }
    }

    /// <summary>Gets or sets the name typed for a new playlist or for renaming.</summary>
    public string PlaylistNameInput
    {
        get => _playlistNameInput;
        set
        {
            if (SetProperty(ref _playlistNameInput, value ?? string.Empty))
            {
                RenamePlaylistCommand.RaiseCanExecuteChanged();
            }
        }
    }

    /// <summary>Gets a value indicating whether a playlist is selected and has no item.</summary>
    public bool HasNoItems => _selectedPlaylist is not null && Items.Count == 0;

    /// <summary>Gets a value indicating whether no playlist exists.</summary>
    public bool HasNoPlaylists => !NeedsProject && Playlists.Count == 0;

    /// <summary>Gets the message of the last playlist change that failed, or null.</summary>
    public string? PlaylistErrorText => _playlistError?.Invoke();

    /// <summary>Gets the command that creates a playlist with the typed name.</summary>
    public AsyncRelayCommand NewPlaylistCommand { get; }

    /// <summary>Gets the command that renames the selected playlist to the typed name.</summary>
    public AsyncRelayCommand RenamePlaylistCommand { get; }

    /// <summary>Gets the command that deletes the selected playlist.</summary>
    public AsyncRelayCommand DeletePlaylistCommand { get; }

    /// <summary>Gets the command that adds the checked clips to the selected playlist.</summary>
    public AsyncRelayCommand AddCheckedCommand { get; }

    /// <summary>Gets the command that moves the selected item one place up.</summary>
    public AsyncRelayCommand MoveUpCommand { get; }

    /// <summary>Gets the command that moves the selected item one place down.</summary>
    public AsyncRelayCommand MoveDownCommand { get; }

    /// <summary>Gets the command that removes the selected item from the playlist (the event stays).</summary>
    public AsyncRelayCommand RemoveItemCommand { get; }

    // ------------------------------------------------------------------ playback

    /// <summary>Gets a value indicating whether clips are being played one after another.</summary>
    public bool IsPlaylistPlaying
    {
        get => _isPlaying;
        private set
        {
            if (SetProperty(ref _isPlaying, value))
            {
                StopPlaybackCommand.RaiseCanExecuteChanged();
            }
        }
    }

    /// <summary>Gets what the player is doing: which clip is playing, or how it ended.</summary>
    public string PlaybackText => _playbackText?.Invoke() ?? string.Empty;

    /// <summary>Gets the command that plays the playlist from its first clip.</summary>
    public AsyncRelayCommand PlayPlaylistCommand { get; }

    /// <summary>Gets the command that stops playing.</summary>
    public RelayCommand StopPlaybackCommand { get; }

    // ------------------------------------------------------------------ export

    /// <summary>Gets the encoders that can be chosen.</summary>
    public IReadOnlyList<EncoderOption> Encoders { get; }

    /// <summary>Gets or sets the encoder that is tried first (default: Media Foundation).</summary>
    public EncoderOption SelectedEncoder
    {
        get => _selectedEncoder;
        set
        {
            if (value is not null)
            {
                SetProperty(ref _selectedEncoder, value);
            }
        }
    }

    /// <summary>Gets or sets the folder the clips are written to.</summary>
    public string ExportFolder
    {
        get => _exportFolder;
        set
        {
            if (SetProperty(ref _exportFolder, value ?? string.Empty))
            {
                if (!_applying)
                {
                    _folderEdited = true;
                }

                ExportCommand.RaiseCanExecuteChanged();
            }
        }
    }

    /// <summary>Gets a value indicating whether the playlist can be exported now.</summary>
    public bool CanExport => !NeedsProject && !IsExporting && _selectedPlaylist is not null && Items.Count > 0 && !string.IsNullOrWhiteSpace(_exportFolder);

    /// <summary>Gets a value indicating whether an export is running.</summary>
    public bool IsExporting
    {
        get => _isExporting;
        private set
        {
            if (SetProperty(ref _isExporting, value))
            {
                RaiseExportCommands();
            }
        }
    }

    /// <summary>Gets a value indicating whether an export is running (the window waits for it on close).</summary>
    public bool IsExportRunning => _isExporting;

    /// <summary>Gets the progress of the whole export, 0 to 100.</summary>
    public double ExportProgressValue
    {
        get => _exportProgressValue;
        private set => SetProperty(ref _exportProgressValue, value);
    }

    /// <summary>Gets "Clip n of m: p%" while exporting.</summary>
    public string ExportProgressText => _exportProgressText?.Invoke() ?? string.Empty;

    /// <summary>Gets how the last export ended.</summary>
    public string ExportStatusText => _exportStatus?.Invoke() ?? string.Empty;

    /// <summary>Gets what went wrong in the last export (every encoder tried and its message), or an empty text.</summary>
    public string ExportErrorText => _exportError?.Invoke() ?? string.Empty;

    /// <summary>Gets a value indicating whether the last export failed.</summary>
    public bool HasExportError => _exportError is not null;

    /// <summary>Gets one line per clip of the last export: the file and the encoder that really wrote it, or why it was left out.</summary>
    public string ExportResultText => _exportResult?.Invoke() ?? string.Empty;

    /// <summary>Gets a value indicating whether the last export has a result to show.</summary>
    public bool HasExportResult => _exportResult is not null;

    /// <summary>Gets the command that asks for the export folder.</summary>
    public RelayCommand BrowseCommand { get; }

    /// <summary>Gets the command that exports the selected playlist.</summary>
    public AsyncRelayCommand ExportCommand { get; }

    /// <summary>Gets the command that cancels the running export.</summary>
    public RelayCommand CancelExportCommand { get; }

    // ------------------------------------------------------------------ life cycle

    /// <summary>Reads the project again and shows it; call it every time the page is shown.</summary>
    public Task ActivateAsync()
    {
        _active = true;
        return QueueReload(rebuildOptions: true);
    }

    /// <summary>The page is no longer shown: playback stops (an export goes on).</summary>
    public void Deactivate()
    {
        _active = false;
        StopPlayback();
    }

    /// <summary>Waits for every queued store call (for tests and for closing).</summary>
    public async Task FlushAsync()
    {
        Task seen;
        do
        {
            seen = _tail;
            await seen.ConfigureAwait(true);
        }
        while (!ReferenceEquals(seen, _tail));
    }

    /// <summary>Cancels a running export and waits (at most <paramref name="timeout"/>) until its last clip is cleaned up. Never throws.</summary>
    public async Task StopForShutdownAsync(TimeSpan timeout)
    {
        try
        {
            StopPlayback();
            _exportCts?.Cancel();
            await _exportTask.WaitAsync(timeout).ConfigureAwait(true);
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            // Closing must go on to Tag's flush whatever happened to the export (timeout, cancel, a store failure, a cts that was disposed a moment ago).
            // The window closes anyway; the player removes the unfinished file when it is disposed. The reason is kept on the page for the log of the session.
            if (error is not (TimeoutException or OperationCanceledException))
            {
                var message = error.Message;
                _exportError = () => Text.Format(Strings.PresentExportClipFailed, ExportFolder, message);
                RaiseExportState();
            }
        }
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _video.PropertyChanged -= OnVideoChanged;
        if (_project is not null)
        {
            _project.PropertyChanged -= OnProjectChanged;
        }

        _steps = null;
        _exportCts?.Cancel();
    }

    // ------------------------------------------------------------------ reading the store

    private sealed record ClipData(Event Event, CodeButton? Button, ClipPlan Plan, string? TeamName, string? PlayerName);

    private sealed record ItemData(PlaylistEntry Entry, CodeButton? Button, ClipPlan Plan);

    private sealed record Snapshot(
        Match? Match,
        Team? Home,
        Team? Away,
        IReadOnlyList<Player> Players,
        IReadOnlyList<Period> Periods,
        IReadOnlyList<Event> AllEvents,
        IReadOnlyDictionary<(Guid, int, string), CodeButton?> Buttons,
        IReadOnlyList<ClipData> Clips,
        IReadOnlyList<Playlist> Playlists,
        Guid? SelectedPlaylistId,
        IReadOnlyList<ItemData> Items);

    private static string PlayerLabel(Player player) =>
        player.ShirtNumber.IsKnown ? string.Create(CultureInfo.InvariantCulture, $"#{player.ShirtNumber.Value} {player.DisplayName}") : player.DisplayName;

    private static Snapshot ReadAll(ProjectStore store, EventQueryFilter filter, Guid? wantedPlaylist)
    {
        var match = ActiveMatchResolver.Resolve(store);
        Team? home = null;
        Team? away = null;
        var players = new List<Player>();
        IReadOnlyList<Period> periods = [];
        IReadOnlyList<Event> all = [];
        IReadOnlyList<Event> listed = [];
        if (match is not null)
        {
            var teams = store.ListTeams().ToDictionary(t => t.Id);
            teams.TryGetValue(match.HomeTeamId, out home);
            teams.TryGetValue(match.AwayTeamId, out away);
            if (home is not null)
            {
                players.AddRange(store.ListPlayers(home.Id));
            }

            if (away is not null)
            {
                players.AddRange(store.ListPlayers(away.Id));
            }

            periods = store.ListPeriods(match.Id);
            all = store.ListEvents(match.Id);
            listed = store.ListEvents(match.Id, filter);
        }

        var buttons = new Dictionary<(Guid, int, string), CodeButton?>();
        var videos = new Dictionary<VideoId, Domain.Video?>();
        CodeButton? ButtonOf(Event ev)
        {
            var key = (ev.TemplateId, ev.TemplateVersion, ev.Code);
            if (!buttons.TryGetValue(key, out var button))
            {
                button = store.GetButton(ev.TemplateId, ev.TemplateVersion, ev.Code);
                buttons[key] = button;
            }

            return button;
        }

        Domain.Video? VideoOf(Event ev)
        {
            if (!videos.TryGetValue(ev.VideoId, out var video))
            {
                video = store.GetVideo(ev.VideoId);
                videos[ev.VideoId] = video;
            }

            return video;
        }

        foreach (var ev in all)
        {
            _ = ButtonOf(ev);
        }

        var playerNames = players.ToDictionary(p => p.Id, PlayerLabel);
        var clips = listed.Select(ev =>
        {
            string? team = null;
            if (ev.TeamId.IsKnown)
            {
                team = ev.TeamId.Value == home?.Id ? home.Name : ev.TeamId.Value == away?.Id ? away.Name : null;
            }

            var player = ev.PlayerId.IsKnown && playerNames.TryGetValue(ev.PlayerId.Value, out var name) ? name : null;
            var button = ButtonOf(ev);
            return new ClipData(ev, button, ClipPlanBuilder.Plan(ev, button, VideoOf(ev)), team, player);
        }).ToList();

        var playlists = store.ListPlaylists();
        var selected = playlists.FirstOrDefault(p => p.Id == wantedPlaylist) ?? (playlists.Count > 0 ? playlists[0] : null);
        var items = new List<ItemData>();
        if (selected is not null && store.GetPlaylist(selected.Id) is { } detail)
        {
            foreach (var entry in detail.Entries)
            {
                var button = ButtonOf(entry.Event);
                items.Add(new ItemData(entry, button, ClipPlanBuilder.Plan(entry.Event, button, VideoOf(entry.Event))));
            }
        }

        return new Snapshot(match, home, away, players, periods, all, buttons, clips, playlists, selected?.Id, items);
    }

    private EventQueryFilter BuildFilter() => new()
    {
        Code = _filterCode.Code,
        TeamId = _filterTeam.TeamId,
        UnassignedTeamOnly = _filterTeam.IsUnassignedChoice,
        PlayerId = _filterPlayer.PlayerId,
        Outcome = _filterOutcome.Outcome,
        UnknownOutcomeOnly = _filterOutcome.IsUnknownChoice,
        PeriodIndex = _filterPeriod.PeriodIndex,
        MissingOnly = _filterMissingOnly,
    };

    // ------------------------------------------------------------------ the store queue

    private Task<bool> QueueReload(bool rebuildOptions) => RunAsync(_ => null, rebuildOptions);

    /// <summary>
    /// Runs <paramref name="write"/> (it may be a no-op that only reads) on a worker thread and then shows what the store holds. One call at a time. The filters and the selected playlist are read
    /// when the call runs, not when it was queued. <paramref name="write"/> returns the playlist to select afterwards (null: keep the selection). The task is true when it ran without a failure.
    /// </summary>
    private Task<bool> RunAsync(Func<ProjectStore, Guid?> write, bool rebuildOptions = false)
    {
        var task = RunCoreAsync(write, rebuildOptions);
        _tail = task;
        return task;
    }

    private async Task<bool> RunCoreAsync(Func<ProjectStore, Guid?> write, bool rebuildOptions)
    {
        await _gate.WaitAsync().ConfigureAwait(true);
        try
        {
            if (_disposed)
            {
                return false;
            }

            var store = _project?.Store;
            if (store is null)
            {
                ShowEmpty();
                return true;
            }

            var filter = BuildFilter();
            var current = _selectedPlaylist?.Id;
            var snapshot = await Task.Run(() =>
            {
                var select = write(store) ?? current;
                return ReadAll(store, filter, select);
            }).ConfigureAwait(true);
            Apply(snapshot, rebuildOptions);
            return true;
        }
        catch (Exception error) when (error is not (OperationCanceledException or OutOfMemoryException))
        {
            // UI boundary: a store failure is shown in the playlist area and never leaves the queue faulted.
            ShowPlaylistFailure(error);
            return false;
        }
        finally
        {
            _gate.Release();
        }
    }

    private void Apply(Snapshot snapshot, bool rebuildOptions)
    {
        _applying = true;
        try
        {
            _totalEventCount = snapshot.AllEvents.Count;
            if (rebuildOptions)
            {
                RebuildFilterOptions(snapshot);
            }

            var checkedIds = Clips.Where(c => c.IsChecked).Select(c => c.Event.Id).ToHashSet();
            var pickedId = _selectedClip?.Event.Id;
            Clips.Clear();
            for (var i = 0; i < snapshot.Clips.Count; i++)
            {
                var data = snapshot.Clips[i];
                Clips.Add(new ClipRowViewModel(this, i, data.Event, data.Button, data.Plan, data.TeamName, data.PlayerName) { IsChecked = checkedIds.Contains(data.Event.Id) });
            }

            _selectedClip = pickedId is { } picked ? Clips.FirstOrDefault(c => c.Event.Id == picked) : null;
            OnPropertyChanged(nameof(SelectedClip));

            Playlists.Clear();
            foreach (var playlist in snapshot.Playlists)
            {
                Playlists.Add(playlist);
            }

            SelectedPlaylist = snapshot.Playlists.FirstOrDefault(p => p.Id == snapshot.SelectedPlaylistId);
            var keep = _itemToSelect ?? _selectedItem?.Entry.Item.Id;
            _itemToSelect = null;
            Items.Clear();
            for (var i = 0; i < snapshot.Items.Count; i++)
            {
                Items.Add(new PlaylistItemViewModel(i, snapshot.Items[i].Entry, snapshot.Items[i].Button, snapshot.Items[i].Plan));
            }

            SelectedItem = keep is { } id ? Items.FirstOrDefault(i => i.Entry.Item.Id == id) : null;
            if (!_folderEdited)
            {
                ExportFolder = _selectedPlaylist is { } selected ? Path.Combine(_exportRoot, SafeFolderName(selected.Name)) : _exportRoot;
            }
        }
        finally
        {
            _applying = false;
        }

        RaiseListState();
    }

    private void ShowEmpty()
    {
        _applying = true;
        try
        {
            _totalEventCount = 0;
            Clips.Clear();
            _selectedClip = null;
            OnPropertyChanged(nameof(SelectedClip));
            Playlists.Clear();
            Items.Clear();
            SelectedItem = null;
            SelectedPlaylist = null;
            ResetFilterOptions();
        }
        finally
        {
            _applying = false;
        }

        StopPlayback();
        RaiseListState();
    }

    private void ResetFilterOptions()
    {
        _filterCode = new TimelineCodeOption(null, null, null);
        _filterTeam = new TimelineTeamOption(null, false, null);
        _filterPlayer = new TimelinePlayerOption(null, true, null);
        _filterOutcome = new TimelineOutcomeOption(null, false);
        _filterPeriod = new TimelinePeriodOption(null, null);
        FilterCodeOptions.Clear();
        FilterCodeOptions.Add(_filterCode);
        FilterTeamOptions.Clear();
        FilterTeamOptions.Add(_filterTeam);
        FilterPlayerOptions.Clear();
        FilterPlayerOptions.Add(_filterPlayer);
        FilterOutcomeOptions.Clear();
        FilterOutcomeOptions.Add(_filterOutcome);
        FilterPeriodOptions.Clear();
        FilterPeriodOptions.Add(_filterPeriod);
        RaiseFilterSelections();
    }

    private void RaiseFilterSelections()
    {
        OnPropertyChanged(nameof(SelectedFilterCode));
        OnPropertyChanged(nameof(SelectedFilterTeam));
        OnPropertyChanged(nameof(SelectedFilterPlayer));
        OnPropertyChanged(nameof(SelectedFilterOutcome));
        OnPropertyChanged(nameof(SelectedFilterPeriod));
    }

    /// <summary>Rebuilds the choices of the filters from the match's events (the same lists the timeline offers) and keeps what was chosen when it still exists.</summary>
    private void RebuildFilterOptions(Snapshot snapshot)
    {
        var code = _filterCode.Code;
        var teamId = _filterTeam.TeamId;
        var unassigned = _filterTeam.IsUnassignedChoice;
        var playerId = _filterPlayer.PlayerId;
        var outcome = _filterOutcome.Outcome;
        var unknownOutcome = _filterOutcome.IsUnknownChoice;
        var periodIndex = _filterPeriod.PeriodIndex;

        FilterCodeOptions.Clear();
        FilterCodeOptions.Add(new TimelineCodeOption(null, null, null));
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var ev in snapshot.AllEvents)
        {
            if (seen.Add(ev.Code))
            {
                snapshot.Buttons.TryGetValue((ev.TemplateId, ev.TemplateVersion, ev.Code), out var button);
                FilterCodeOptions.Add(new TimelineCodeOption(ev.Code, button?.LabelTh, button?.LabelEn));
            }
        }

        _filterCode = FilterCodeOptions.FirstOrDefault(o => o.Code is not null && o.Code == code) ?? FilterCodeOptions[0];

        FilterTeamOptions.Clear();
        var allTeams = new TimelineTeamOption(null, false, null);
        var unassignedTeam = new TimelineTeamOption(null, true, null);
        FilterTeamOptions.Add(allTeams);
        FilterTeamOptions.Add(unassignedTeam);
        if (snapshot.Home is not null)
        {
            FilterTeamOptions.Add(new TimelineTeamOption(snapshot.Home.Id, false, snapshot.Home.Name));
        }

        if (snapshot.Away is not null)
        {
            FilterTeamOptions.Add(new TimelineTeamOption(snapshot.Away.Id, false, snapshot.Away.Name));
        }

        _filterTeam = unassigned ? unassignedTeam : (teamId is { } tid ? FilterTeamOptions.FirstOrDefault(t => t.TeamId == tid) : null) ?? allTeams;

        FilterPlayerOptions.Clear();
        var allPlayers = new TimelinePlayerOption(null, true, null);
        FilterPlayerOptions.Add(allPlayers);
        foreach (var player in snapshot.Players)
        {
            FilterPlayerOptions.Add(new TimelinePlayerOption(player.Id, false, PlayerLabel(player)));
        }

        _filterPlayer = (playerId is { } pid ? FilterPlayerOptions.FirstOrDefault(p => p.PlayerId == pid) : null) ?? allPlayers;

        FilterOutcomeOptions.Clear();
        var allOutcomes = new TimelineOutcomeOption(null, false);
        var unknownOutcomes = new TimelineOutcomeOption(null, true);
        FilterOutcomeOptions.Add(allOutcomes);
        FilterOutcomeOptions.Add(unknownOutcomes);
        var outcomes = new HashSet<string>(StringComparer.Ordinal);
        foreach (var button in snapshot.Buttons.Values)
        {
            if (button is null)
            {
                continue;
            }

            foreach (var o in button.Outcomes)
            {
                if (outcomes.Add(o))
                {
                    FilterOutcomeOptions.Add(new TimelineOutcomeOption(o, false));
                }
            }
        }

        foreach (var ev in snapshot.AllEvents)
        {
            if (ev.Outcome.IsKnown && outcomes.Add(ev.Outcome.Value))
            {
                FilterOutcomeOptions.Add(new TimelineOutcomeOption(ev.Outcome.Value, false));
            }
        }

        _filterOutcome = unknownOutcome ? unknownOutcomes : (outcome is not null ? FilterOutcomeOptions.FirstOrDefault(o => o.Outcome == outcome) : null) ?? allOutcomes;

        FilterPeriodOptions.Clear();
        var allPeriods = new TimelinePeriodOption(null, null);
        FilterPeriodOptions.Add(allPeriods);
        foreach (var period in snapshot.Periods)
        {
            FilterPeriodOptions.Add(new TimelinePeriodOption(period.Index, period));
        }

        _filterPeriod = (periodIndex is { } idx ? FilterPeriodOptions.FirstOrDefault(p => p.PeriodIndex == idx) : null) ?? allPeriods;
        RaiseFilterSelections();
    }

    private void SetFilter<T>(ref T field, T value, [System.Runtime.CompilerServices.CallerMemberName] string? name = null)
        where T : class
    {
        if (value is null || ReferenceEquals(field, value))
        {
            return;
        }

        field = value;
        OnPropertyChanged(name);
        if (!_applying)
        {
            _ = QueueReload(rebuildOptions: false);
        }
    }

    private void ClearFilters()
    {
        _filterCode = FilterCodeOptions.FirstOrDefault(o => o.Code is null) ?? _filterCode;
        _filterTeam = FilterTeamOptions.FirstOrDefault(o => o.TeamId is null && !o.IsUnassignedChoice) ?? _filterTeam;
        _filterPlayer = FilterPlayerOptions.FirstOrDefault(o => o.PlayerId is null) ?? _filterPlayer;
        _filterOutcome = FilterOutcomeOptions.FirstOrDefault(o => o.Outcome is null && !o.IsUnknownChoice) ?? _filterOutcome;
        _filterPeriod = FilterPeriodOptions.FirstOrDefault(o => o.PeriodIndex is null) ?? _filterPeriod;
        _filterMissingOnly = false;
        RaiseFilterSelections();
        OnPropertyChanged(nameof(FilterMissingOnly));
        _ = QueueReload(rebuildOptions: false);
    }

    // ------------------------------------------------------------------ playlist commands

    private void SetAllChecked(bool value)
    {
        foreach (var clip in Clips)
        {
            clip.IsChecked = value;
        }
    }

    internal void OnCheckedChanged()
    {
        if (_applying)
        {
            return;
        }

        AddCheckedCommand.RaiseCanExecuteChanged();
        UncheckAllCommand.RaiseCanExecuteChanged();
    }

    private async Task NewPlaylistAsync()
    {
        var typed = _playlistNameInput.Trim();
        var name = typed.Length > 0
            ? (typed.Length > Playlist.MaxNameLength ? typed[..Playlist.MaxNameLength] : typed)
            : Text.Format(Strings.PresentDefaultName, (Playlists.Count + 1).ToString(CultureInfo.InvariantCulture));
        var id = Guid.NewGuid();
        if (await RunAsync(store =>
            {
                store.CreatePlaylist(new CreatePlaylistCommand(Guid.NewGuid(), Guid.NewGuid(), ProjectViewModel.Actor, id, name));
                return id;
            }).ConfigureAwait(true))
        {
            ClearPlaylistError();
            PlaylistNameInput = string.Empty;
        }
    }

    private async Task RenamePlaylistAsync()
    {
        if (_selectedPlaylist is not { } playlist)
        {
            return;
        }

        var name = _playlistNameInput.Trim();
        if (await RunAsync(store =>
            {
                store.RenamePlaylist(new RenamePlaylistCommand(Guid.NewGuid(), Guid.NewGuid(), ProjectViewModel.Actor, playlist.Id, name));
                return playlist.Id;
            }).ConfigureAwait(true))
        {
            ClearPlaylistError();
        }
    }

    private async Task DeletePlaylistAsync()
    {
        if (_selectedPlaylist is not { } playlist)
        {
            return;
        }

        StopPlayback();
        if (await RunAsync(store =>
            {
                store.DeletePlaylist(new DeletePlaylistCommand(Guid.NewGuid(), Guid.NewGuid(), ProjectViewModel.Actor, playlist.Id));
                return Guid.Empty; // not the deleted one: the first remaining playlist is shown
            }).ConfigureAwait(true))
        {
            ClearPlaylistError();
        }
    }

    private async Task AddCheckedAsync()
    {
        if (_selectedPlaylist is not { } playlist)
        {
            return;
        }

        var ids = Clips.Where(c => c.IsChecked).Select(c => c.Event.Id).ToList();
        if (ids.Count == 0)
        {
            return;
        }

        if (await RunAsync(store =>
            {
                store.AddPlaylistItems(new AddPlaylistItemsCommand(Guid.NewGuid(), Guid.NewGuid(), ProjectViewModel.Actor, playlist.Id, ids));
                return playlist.Id;
            }).ConfigureAwait(true))
        {
            ClearPlaylistError();
            SetAllChecked(false);
        }
    }

    private async Task RemoveSelectedAsync()
    {
        if (_selectedPlaylist is not { } playlist || _selectedItem is not { } item)
        {
            return;
        }

        var itemId = item.Entry.Item.Id;
        if (await RunAsync(store =>
            {
                store.RemovePlaylistItems(new RemovePlaylistItemsCommand(Guid.NewGuid(), Guid.NewGuid(), ProjectViewModel.Actor, playlist.Id, [itemId]));
                return playlist.Id;
            }).ConfigureAwait(true))
        {
            ClearPlaylistError();
        }
    }

    private Task MoveSelectedAsync(int delta) =>
        _selectedItem is { } item ? MoveCoreAsync(item.Entry.Item.Id, from => from + delta) : Task.CompletedTask;

    /// <summary>Moves the item to place <paramref name="newIndex"/> (0 is first; past the end means last). Works on the newest stored playlist; a drag in the list calls this.</summary>
    /// <param name="itemId">The playlist item to move.</param>
    /// <param name="newIndex">Where it goes.</param>
    /// <returns>A task that ends when the move is stored and shown.</returns>
    public Task MoveItemAsync(Guid itemId, int newIndex) => MoveCoreAsync(itemId, _ => newIndex);

    private async Task MoveCoreAsync(Guid itemId, Func<int, int> target)
    {
        if (_selectedPlaylist is not { } playlist)
        {
            return;
        }

        _itemToSelect = itemId;
        if (await RunAsync(store =>
            {
                // The order is worked out here, from the playlist as it is stored right now, not from the list on screen.
                var detail = store.GetPlaylist(playlist.Id) ?? throw new InvalidOperationException("The playlist no longer exists.");
                var ids = detail.Entries.Select(e => e.Item.Id).ToList();
                var from = ids.IndexOf(itemId);
                if (from < 0)
                {
                    return playlist.Id; // the item is gone (removed meanwhile): nothing to move
                }

                ids.RemoveAt(from);
                ids.Insert(Math.Clamp(target(from), 0, ids.Count), itemId);
                if (!ids.SequenceEqual(detail.Entries.Select(e => e.Item.Id)))
                {
                    store.ReorderPlaylist(new ReorderPlaylistCommand(Guid.NewGuid(), Guid.NewGuid(), ProjectViewModel.Actor, playlist.Id, ids));
                }

                return playlist.Id;
            }).ConfigureAwait(true))
        {
            ClearPlaylistError();
        }
    }

    internal void ShowPlaylistFailure(Exception error)
    {
        var message = error.Message;
        _playlistError = () => Text.Format(Strings.PresentPlaylistError, message);
        OnPropertyChanged(nameof(PlaylistErrorText));
    }

    private void ClearPlaylistError()
    {
        if (_playlistError is not null)
        {
            _playlistError = null;
            OnPropertyChanged(nameof(PlaylistErrorText));
        }
    }

    // ------------------------------------------------------------------ playback

    private sealed record PlayStep(VideoId VideoId, long Start, long End, string Label);

    internal Task PreviewClipAsync(ClipRowViewModel row) =>
        StartPlaybackAsync([row.Event.Id]);

    private Task PlayPlaylistAsync() =>
        StartPlaybackAsync([.. Items.Select(i => i.Entry.Item.EventId)]);

    private async Task StartPlaybackAsync(IReadOnlyList<Guid> eventIds)
    {
        StopPlayback();
        if (_project?.Store is not { } store)
        {
            return;
        }

        List<PlayStep> steps;
        await _gate.WaitAsync().ConfigureAwait(true);
        try
        {
            steps = await Task.Run(() =>
            {
                var list = new List<PlayStep>();
                foreach (var id in eventIds)
                {
                    var resolved = ResolvedClip.Read(store, id);
                    if (resolved is { Event: { } ev, Plan: { IsPlayable: true, Range: { } range } })
                    {
                        list.Add(new PlayStep(ev.VideoId, range.Span.Start, range.Span.End, ev.Code));
                    }
                }

                return list;
            }).ConfigureAwait(true);
        }
        finally
        {
            _gate.Release();
        }

        if (steps.Count == 0)
        {
            _playbackText = () => Text[Strings.PresentPlayNothing];
            OnPropertyChanged(nameof(PlaybackText));
            return;
        }

        _steps = steps;
        _stepIndex = -1;
        IsPlaylistPlaying = true;
        await AdvanceAsync().ConfigureAwait(true);
    }

    /// <summary>Shows the next clip: opens its video when needed, seeks to its first frame and (see <see cref="TryArm"/>) plays from there.</summary>
    private async Task AdvanceAsync()
    {
        if (_steps is not { } steps)
        {
            return;
        }

        _stepArmed = false;
        _stepReady = false;
        _stepIndex++;
        if (_stepIndex >= steps.Count)
        {
            FinishPlayback(Strings.PresentPlayFinished);
            return;
        }

        var step = steps[_stepIndex];
        var number = (_stepIndex + 1).ToString(CultureInfo.InvariantCulture);
        var count = steps.Count.ToString(CultureInfo.InvariantCulture);
        _playbackText = () => Text.Format(Strings.PresentPlaying, number, count, step.Label);
        OnPropertyChanged(nameof(PlaybackText));
        _stepStart = step.Start;
        _stepEnd = step.End;
        if (!await EnsureVideoOpenAsync(step.VideoId).ConfigureAwait(true))
        {
            if (ReferenceEquals(_steps, steps))
            {
                FinishPlayback(Strings.PresentVideoUnavailable);
            }

            return;
        }

        if (!ReferenceEquals(_steps, steps) || steps[_stepIndex] != step)
        {
            return; // stopped or moved on while the video opened
        }

        await _video.GoToFrameAsync(step.Start).ConfigureAwait(true);
        if (!ReferenceEquals(_steps, steps) || steps[_stepIndex] != step)
        {
            return;
        }

        _stepReady = true;
        TryArm();
    }

    /// <summary>Starts playing once the first frame of the clip is the frame on screen (a frame painted from before the seek must not count).</summary>
    private void TryArm()
    {
        if (_steps is null || _stepArmed || !_stepReady || _video.PresentedFrame != _stepStart)
        {
            return;
        }

        _stepArmed = true;
        _video.TogglePlay();
    }

    private void OnVideoChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (_steps is null || e.PropertyName is not (nameof(VideoViewModel.PresentedFrame) or "" or null))
        {
            return;
        }

        if (!_stepArmed)
        {
            TryArm();
            return;
        }

        if (_video.PresentedFrame >= _stepEnd)
        {
            _stepArmed = false;
            _video.Pause();
            _ = AdvanceAsync();
        }
    }

    internal void ShowPlaybackFailure(Exception error)
    {
        StopPlayback();
        var message = error.Message;
        _playbackText = () => Text.Format(Strings.PresentPlaylistError, message);
        OnPropertyChanged(nameof(PlaybackText));
    }

    private void StopPlayback()
    {
        if (_steps is null && !_isPlaying)
        {
            return;
        }

        var wasPlaying = _steps is not null;
        _steps = null;
        _stepArmed = false;
        IsPlaylistPlaying = false;
        if (wasPlaying)
        {
            _video.Pause();
            _playbackText = () => Text[Strings.PresentPlayStopped];
            OnPropertyChanged(nameof(PlaybackText));
        }
    }

    private void FinishPlayback(string textKey)
    {
        _steps = null;
        _stepArmed = false;
        IsPlaylistPlaying = false;
        _video.Pause();
        _playbackText = () => Text[textKey];
        OnPropertyChanged(nameof(PlaybackText));
    }

    /// <summary>Makes <paramref name="videoId"/> the video in the player: already open, or opened from the project's list of videos (the same open the Import page does).</summary>
    private async Task<bool> EnsureVideoOpenAsync(VideoId videoId)
    {
        if (string.Equals(_video.Info?.VideoId, videoId.Hex, StringComparison.Ordinal))
        {
            return true;
        }

        if (_project?.Videos.FirstOrDefault(v => v.VideoId == videoId) is not { FileFound: true } bound)
        {
            return false;
        }

        await _project.OpenVideoAsync(bound).ConfigureAwait(true);
        return string.Equals(_video.Info?.VideoId, videoId.Hex, StringComparison.Ordinal);
    }

    // ------------------------------------------------------------------ export

    private async Task ExportAsync()
    {
        if (_project?.Store is not { } store || _selectedPlaylist is not { } playlist)
        {
            return;
        }

        var player = _player;
        ClearExportState();
        var folder = _exportFolder.Trim();
        if (!Path.IsPathFullyQualified(folder))
        {
            _exportError = () => Text[Strings.PresentExportFolderInvalid];
            RaiseExportState();
            return;
        }

        if (player is null)
        {
            _exportError = () => Text[Strings.PresentExportNeedsRealPlayer];
            RaiseExportState();
            return;
        }

        StopPlayback();
        var preferred = _selectedEncoder.Encoder;
        var cts = new CancellationTokenSource();
        _exportCts = cts;
        IsExporting = true;
        ExportProgressValue = 0;
        var ui = SynchronizationContext.Current;
        var progress = new Progress<ClipExportProgress>(p =>
        {
            if (!ReferenceEquals(_exportCts, cts))
            {
                return;
            }

            ExportProgressValue = Math.Round(p.OverallFraction * 100, 1);
            var number = (p.JobIndex + 1).ToString(CultureInfo.InvariantCulture);
            var count = p.JobCount.ToString(CultureInfo.InvariantCulture);
            var percent = ((int)(p.JobFraction * 100)).ToString(CultureInfo.InvariantCulture);
            _exportProgressText = () => Text.Format(Strings.PresentExportProgress, number, count, percent);
            OnPropertyChanged(nameof(ExportProgressText));
        });
        var work = RunExportAsync(store, playlist.Id, folder, preferred, player, ui, progress, cts.Token);
        _exportTask = work;
        try
        {
            await work.ConfigureAwait(true);
        }
        finally
        {
            _exportCts = null;
            cts.Dispose();
            IsExporting = false;
            _exportProgressText = null;
            OnPropertyChanged(nameof(ExportProgressText));
            RaiseExportState();
        }
    }

    private async Task RunExportAsync(ProjectStore store, Guid playlistId, string folder, ClipEncoder preferred, IVideoPlayer player, SynchronizationContext? ui, IProgress<ClipExportProgress> progress, CancellationToken token)
    {
        // Plan on a worker thread. Every event is read again here, so a span edited after the list was shown is the one that is cut.
        ClipExportPlan plan;
        await _gate.WaitAsync(CancellationToken.None).ConfigureAwait(true);
        try
        {
            plan = await Task.Run(() =>
            {
                var detail = store.GetPlaylist(playlistId) ?? throw new InvalidOperationException("The playlist no longer exists.");
                return ClipExportPlan.Build(store, detail.Entries, folder);
            }).ConfigureAwait(true);
        }
        finally
        {
            _gate.Release();
        }

        if (plan.Jobs.Count == 0)
        {
            _exportStatus = () => Text[Strings.PresentExportNothing];
            _exportResult = () => ResultText(plan, null, preferred);
            RaiseExportState();
            return;
        }

        var queue = new ClipExportBatch((job, encoder, jobProgress, ct) => ExportOneAsync(player, ui, job, encoder, jobProgress, ct));
        var summary = await Task.Run(() => queue.RunAsync(plan.Jobs, preferred, progress, token), CancellationToken.None).ConfigureAwait(true);
        ShowSummary(plan, summary, folder, preferred);
    }

    private async Task<ClipEncoder> ExportOneAsync(IVideoPlayer player, SynchronizationContext? ui, ClipExportJob job, ClipEncoder preferred, IProgress<double>? progress, CancellationToken token)
    {
        // Opening a video touches the player and the video area, so it runs on the UI thread; the cutting itself does not.
        var ready = await OnUiAsync(ui, () => EnsureVideoOpenAsync(job.VideoId)).ConfigureAwait(false);
        if (!ready || !string.Equals(player.Info?.VideoId, job.VideoId.Hex, StringComparison.Ordinal))
        {
            // Checked right before the cut: the player must have this clip's video open, never another file.
            throw new ClipSourceUnavailableException(job.VideoId);
        }

        return await player.ExportClipAsync(job.StartFrame, job.EndFrame, job.OutputPath, preferred, progress, token).ConfigureAwait(false);
    }

    private static Task<T> OnUiAsync<T>(SynchronizationContext? ui, Func<Task<T>> work)
    {
        if (ui is null)
        {
            return work();
        }

        var source = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        ui.Post(
            async _ =>
            {
                try
                {
                    source.SetResult(await work().ConfigureAwait(true));
                }
                catch (Exception error)
                {
                    source.SetException(error);
                }
            },
            null);
        return source.Task;
    }

    private void ShowSummary(ClipExportPlan plan, ClipExportSummary summary, string folder, ClipEncoder preferred)
    {
        var done = summary.DoneCount.ToString(CultureInfo.InvariantCulture);
        var total = plan.Jobs.Count.ToString(CultureInfo.InvariantCulture);
        if (summary.DoneCount == plan.Jobs.Count)
        {
            ExportProgressValue = 100;
        }

        if (summary.WasCancelled)
        {
            _exportStatus = () => Text.Format(Strings.PresentExportCancelled, done, total);
        }
        else if (summary.Results.Any(r => r.Status == ClipJobStatus.Failed))
        {
            _exportStatus = summary.StoppedAfterRepeatedFailure
                ? () => Text.Format(Strings.PresentExportRepeatedFailure, done, total)
                : () => Text.Format(Strings.PresentExportFailed, done, total);
            var failed = summary.Results.Where(r => r.Status == ClipJobStatus.Failed).ToList();
            _exportError = () => string.Join(Environment.NewLine, failed.Select(r => ErrorText(r)()).Distinct(StringComparer.Ordinal));
        }
        else
        {
            _exportStatus = () => Text.Format(Strings.PresentExportDone, done, total, folder);
        }

        _exportResult = () => ResultText(plan, summary, preferred);
        RaiseExportState();
    }

    /// <summary>One-line reason of a failed clip, in the current language (every encoder tried, for a clip that no encoder could write).</summary>
    private string ReasonText(Exception? error) => error switch
    {
        ClipExportException all => string.Join("; ", all.Attempts.Select(a => $"{RowText.EncoderName(a.Encoder)}: {a.Error}")),
        NotSupportedException => Text[Strings.PresentExportNeedsRealPlayer],
        ClipSourceUnavailableException => Text[Strings.PresentVideoUnavailable],
        { } other => other.Message,
        null => string.Empty,
    };

    private Func<string> ErrorText(ClipJobResult failed) => () => failed.Error switch
    {
        ClipExportException all => Text.Format(Strings.PresentExportAllFailed, failed.Job.FileName) + Environment.NewLine
            + string.Join(Environment.NewLine, all.Attempts.Select(a => $"{RowText.EncoderName(a.Encoder)}: {a.Error}")),
        NotSupportedException => Text[Strings.PresentExportNeedsRealPlayer],
        ClipSourceUnavailableException => Text[Strings.PresentVideoUnavailable],
        { } other => Text.Format(Strings.PresentExportClipFailed, failed.Job.FileName, other.Message),
        null => string.Empty,
    };

    private string ResultText(ClipExportPlan plan, ClipExportSummary? summary, ClipEncoder preferred)
    {
        var lines = new List<string>();
        foreach (var result in summary?.Results ?? [])
        {
            lines.Add(result.Status switch
            {
                ClipJobStatus.Done => Text.Format(Strings.PresentExportLineDone, result.Job.FileName, RowText.EncoderName(result.EncoderUsed ?? preferred)),
                ClipJobStatus.Failed => Text.Format(Strings.PresentExportLineFailed, result.Job.FileName, ReasonText(result.Error)),
                ClipJobStatus.Cancelled => Text.Format(Strings.PresentExportLineCancelled, result.Job.FileName),
                _ => Text.Format(Strings.PresentExportLineNotStarted, result.Job.FileName),
            });
        }

        foreach (var skipped in plan.Skipped)
        {
            lines.Add(Text.Format(Strings.PresentExportLineSkipped, skipped.Code, RowText.Problem(skipped.Problem)));
        }

        return string.Join('\n', lines);
    }

    private void ClearExportState()
    {
        _exportStatus = null;
        _exportError = null;
        _exportResult = null;
        _exportProgressText = null;
        ExportProgressValue = 0;
        RaiseExportState();
    }

    internal void ShowExportFailure(Exception error)
    {
        var message = error.Message;
        _exportError = () => Text.Format(Strings.PresentExportClipFailed, ExportFolder, message);
        RaiseExportState();
    }

    private void Browse()
    {
        var picked = _folderPicker.PickFolder(Text[Strings.PresentFolderDialogTitle], _exportFolder);
        if (!string.IsNullOrWhiteSpace(picked))
        {
            ExportFolder = picked;
        }
    }

    private static string SafeFolderName(string name)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var cleaned = new string([.. name.Trim().Select(c => invalid.Contains(c) || char.IsControl(c) ? '_' : c)]);
        if (cleaned.Length > MaxFolderNameLength)
        {
            cleaned = cleaned[..MaxFolderNameLength];
        }

        cleaned = cleaned.TrimEnd('.', ' ');
        if (cleaned.Length == 0)
        {
            return "playlist";
        }

        // Windows device names (also with an extension: "aux.txt") cannot be folder names.
        var stem = cleaned.Split('.')[0].TrimEnd(' ');
        return ReservedDeviceName().IsMatch(stem) ? "_" + cleaned : cleaned;
    }

    private const int MaxFolderNameLength = 80;

    [System.Text.RegularExpressions.GeneratedRegex("^(CON|PRN|AUX|NUL|COM[1-9]|LPT[1-9])$", System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant)]
    private static partial System.Text.RegularExpressions.Regex ReservedDeviceName();

    // ------------------------------------------------------------------ change notification

    private void OnProjectChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (_disposed || e.PropertyName is not (nameof(ProjectViewModel.IsOpen) or nameof(ProjectViewModel.Videos) or "" or null))
        {
            return;
        }

        if (_project?.IsOpen != true)
        {
            // The store is gone: show an empty page at once (no store call is made).
            StopPlayback();
            ShowEmpty();
            return;
        }

        if (_active)
        {
            _ = QueueReload(rebuildOptions: true);
        }
    }

    private void RaiseListState()
    {
        OnPropertyChanged(nameof(NeedsProject));
        OnPropertyChanged(nameof(HasNoClips));
        OnPropertyChanged(nameof(HasNoPlaylists));
        OnPropertyChanged(nameof(HasNoItems));
        OnPropertyChanged(nameof(ClipCountText));
        RaisePlaylistState();
        CheckAllCommand.RaiseCanExecuteChanged();
        UncheckAllCommand.RaiseCanExecuteChanged();
        RaiseItemCommands();
        RaiseExportCommands();
    }

    private void RaisePlaylistState()
    {
        OnPropertyChanged(nameof(HasNoItems));
        NewPlaylistCommand.RaiseCanExecuteChanged();
        RenamePlaylistCommand.RaiseCanExecuteChanged();
        DeletePlaylistCommand.RaiseCanExecuteChanged();
        AddCheckedCommand.RaiseCanExecuteChanged();
        PlayPlaylistCommand.RaiseCanExecuteChanged();
        ExportCommand.RaiseCanExecuteChanged();
    }

    private void RaiseItemCommands()
    {
        MoveUpCommand.RaiseCanExecuteChanged();
        MoveDownCommand.RaiseCanExecuteChanged();
        RemoveItemCommand.RaiseCanExecuteChanged();
    }

    private void RaiseExportCommands()
    {
        OnPropertyChanged(nameof(CanExport));
        OnPropertyChanged(nameof(IsExportRunning));
        ExportCommand.RaiseCanExecuteChanged();
        CancelExportCommand.RaiseCanExecuteChanged();
        PlayPlaylistCommand.RaiseCanExecuteChanged();
        BrowseCommand.RaiseCanExecuteChanged();
        foreach (var clip in Clips)
        {
            clip.RaiseCanPreview();
        }
    }

    private void RaiseExportState()
    {
        OnPropertyChanged(nameof(ExportStatusText));
        OnPropertyChanged(nameof(ExportErrorText));
        OnPropertyChanged(nameof(HasExportError));
        OnPropertyChanged(nameof(ExportResultText));
        OnPropertyChanged(nameof(HasExportResult));
        RaiseExportCommands();
    }
}

/// <summary>The video of a clip is not open and could not be opened for the export.</summary>
public sealed class ClipSourceUnavailableException : Exception
{
    /// <summary>Initializes a new instance of the <see cref="ClipSourceUnavailableException"/> class.</summary>
    public ClipSourceUnavailableException()
        : base("The video of the clip is not available.")
    {
    }

    /// <summary>Initializes a new instance of the <see cref="ClipSourceUnavailableException"/> class with a message.</summary>
    /// <param name="message">What happened.</param>
    public ClipSourceUnavailableException(string message)
        : base(message)
    {
    }

    /// <summary>Initializes a new instance of the <see cref="ClipSourceUnavailableException"/> class with a message and a cause.</summary>
    /// <param name="message">What happened.</param>
    /// <param name="innerException">The cause.</param>
    public ClipSourceUnavailableException(string message, Exception innerException)
        : base(message, innerException)
    {
    }

    /// <summary>Initializes a new instance of the <see cref="ClipSourceUnavailableException"/> class for a video.</summary>
    /// <param name="videoId">The video that could not be opened.</param>
    public ClipSourceUnavailableException(VideoId videoId)
        : base($"The video {videoId.Hex} of the clip is not open and could not be opened.")
    {
    }
}
