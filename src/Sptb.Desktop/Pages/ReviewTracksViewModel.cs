using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using Sptb.CvHost;
using Sptb.Desktop.Localization;
using Sptb.Desktop.Mvvm;
using Sptb.Desktop.Project;
using Sptb.Desktop.Projection;
using Sptb.Desktop.Resources;
using Sptb.Desktop.Review;
using Sptb.Desktop.Shell;
using Sptb.Desktop.Video;
using Sptb.Domain;
using Sptb.Media.Playback;
using Sptb.Storage;

namespace Sptb.Desktop.Pages;

/// <summary>Device option presented on the Review Tracks page.</summary>
public sealed class ReviewDeviceChoice : LocalizedObject
{
    private readonly string _labelKey;

    internal ReviewDeviceChoice(CvDevice device, string labelKey)
    {
        Device = device;
        _labelKey = labelKey;
    }

    /// <summary>Gets the CV device passed to <c>sptb_cv --device</c>.</summary>
    public CvDevice Device { get; }

    /// <summary>Gets the localized display label.</summary>
    public string Label => Text[_labelKey];

    /// <inheritdoc/>
    public override string ToString() => Label;
}

/// <summary>Bound-video choice shown in the Review Tracks selector.</summary>
public sealed class ReviewBoundVideoItem : LocalizedObject
{
    internal ReviewBoundVideoItem(BoundVideoViewModel bound)
    {
        Bound = bound ?? throw new ArgumentNullException(nameof(bound));
    }

    /// <summary>Gets the underlying bound video item.</summary>
    public BoundVideoViewModel Bound { get; }

    /// <summary>Gets the video id.</summary>
    public VideoId VideoId => Bound.VideoId;

    /// <summary>Gets whether the video has a variable frame rate.</summary>
    public bool HasVfrWarning => Bound.HasVfrWarning;

    /// <summary>Gets a readable display text (file name + resolution/fps/CFR-VFR).</summary>
    public string DisplayText => $"{Path.GetFileName(Bound.PathText)} · {Bound.SummaryText}";

    /// <inheritdoc/>
    public override string ToString() => DisplayText;
}

/// <summary>
/// View model for the Review Tracks workspace: runs CV on a bound CFR video (with match team kit references,
/// device &amp; frame-range options, per-stage progress, ETA, cancel/partial-import/resume, TH+EN diagnostics + log button)
/// and renders team-coloured bounding boxes + track IDs for <see cref="VideoSurface.PresentedFrame"/> off the UI thread.
/// </summary>
public sealed class ReviewTracksViewModel : LocalizedObject, IDisposable
{
    private enum StageKind
    {
        Idle,
        Verifying,
        Hash,
        Index,
        Detect,
        Track,
        Team,
        Write,
        Importing,
    }

    private sealed record ResumableRunState(
        CvRunLayout Layout,
        string VideoPath,
        CvConfigOptions ConfigOptions,
        CvDevice Device,
        CvTeamMapping Mapping,
        VerifiedVideo VerifiedVideo);

    private readonly VideoViewModel _video;
    private readonly ProjectViewModel? _project;
    private readonly ICvRunService _cvService;
    private readonly string? _cvRunsRoot;
    private readonly Action<string> _openLogFile;
    private readonly TrackOverlayCache _overlayCache = new();
    private readonly PitchProjectionService _projection;
    private readonly bool _ownsProjection;
    private readonly Dictionary<VideoId, ResumableRunState> _resumableRuns = [];
    private readonly List<string> _seenStages = [];

    private ReviewBoundVideoItem? _selectedVideo;
    private ReviewDeviceChoice _selectedDevice;
    private bool _isOverlayVisible = true;
    private bool _isActive = true;

    private bool _isVerifying;
    private bool _isRunning;
    private bool _isImporting;
    private ICvRunHandle? _activeRun;
    private CancellationTokenSource? _verifyCts;
    private bool _cancelRequested;
    private bool _shuttingDown;
    private bool _disposed;

    private StageKind _stage = StageKind.Idle;
    private double? _progressFraction;
    private long? _progressDone;
    private long? _progressTotal;
    private double? _progressFps;
    private bool _progressIsBytes;
    private double? _etaSeconds;
    private string? _lastActiveDevice;

    private Func<string>? _statusText;
    private Func<string>? _warningText;
    private Func<string>? _errorText;
    private string? _errorDetail;
    private string? _lastLogPath;
    private string? _matchTeamSummary;
    private int _currentOverlayCount;
    private FrameOverlay? _currentOverlay; // the boxes and dots on screen: a click on the video picks the track whose box holds it (T18b)
    private long _overlayRequestSerial;
    private bool _isLoadingOverlays;
    private bool _overlayReadFailed;
    private CancellationTokenSource? _overlayReadCts;
    private CancellationTokenSource? _prefetchCts;
    private Task _prefetchTask = Task.CompletedTask;

    /// <summary>Creates the Review Tracks view model.</summary>
    public ReviewTracksViewModel(
        VideoViewModel video,
        ProjectViewModel? project,
        ICvRunService? cvService = null,
        string? cvRunsRoot = null,
        Action<string>? openLogFile = null,
        PitchProjectionService? projection = null)
    {
        _video = video ?? throw new ArgumentNullException(nameof(video));
        _project = project;
        _cvService = cvService ?? new CvHostRunService();
        _cvRunsRoot = cvRunsRoot;
        _openLogFile = openLogFile ?? OpenLogInShell;
        _ownsProjection = projection is null;
        _projection = projection ?? new PitchProjectionService(() => project?.Store, video.UiDispatcher);
        _projection.FramesWritten += OnPitchFramesWritten;
        _projection.PropertyChanged += OnProjectionPropertyChanged;

        Devices =
        [
            new(CvDevice.Dml, Strings.ReviewDeviceDirectMl),
            new(CvDevice.Cpu, Strings.ReviewDeviceCpu),
        ];
        _selectedDevice = Devices[0];

        RunCommand = new AsyncRelayCommand(() => StartRunAsync(resume: false), ShowUnhandledFailure, () => CanRun);
        ResumeCommand = new AsyncRelayCommand(() => StartRunAsync(resume: true), ShowUnhandledFailure, () => CanResume);
        CancelCommand = new RelayCommand(_ => CancelActiveRun(), _ => CanCancel);
        OpenSelectedVideoCommand = new AsyncRelayCommand(OpenSelectedVideoAsync, ShowUnhandledFailure, () => CanOpenSelectedVideo);
        OpenLogCommand = new RelayCommand(_ => OpenLog(), _ => HasLogFile);

        if (_project is not null)
        {
            _project.PropertyChanged += OnProjectPropertyChanged;
            _project.Videos.CollectionChanged += OnProjectVideosChanged;
        }

        _video.PropertyChanged += OnVideoPropertyChanged;

        Edit = new TrackEditViewModel(
            MiniMap,
            () => _project?.Store,
            () => _video.Info is { } info && VideoId.TryParse(info.VideoId, out var id) ? id : null,
            () => _video.PresentedFrame,
            AfterTrackEditAsync,
            frame => _video.GoToFrameAsync(frame));
        SeenBar = new SeenBarViewModel(video, MiniMap, () => _project?.Store);

        SyncBoundVideos();
        _ = RefreshMatchContextSummaryAsync();
    }

    /// <summary>Gets the workspace id.</summary>
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Performance", "CA1822:Mark members as static", Justification = "Instance property for view-model consistency across pages.")]
    public WorkspaceId Id => WorkspaceId.Review;

    /// <summary>Gets the page root AutomationId.</summary>
    public string AutomationId => AutomationIds.Page(Id);

    /// <summary>Gets the video surface AutomationId.</summary>
    public string SurfaceAutomationId => AutomationIds.PageVideo(Id);

    /// <summary>Gets the shared video view model.</summary>
    public VideoViewModel Video => _video;

    /// <summary>Gets the 2D pitch map of the shown frame (T16m).</summary>
    public MiniMapViewModel MiniMap { get; } = new();

    /// <summary>Gets the background calculation of pitch positions (T16m).</summary>
    public PitchProjectionService Projection => _projection;

    /// <summary>Gets whether a project is currently open.</summary>
    public bool HasOpenProject => _project?.IsOpen == true;

    /// <summary>Gets the bound videos in the open project.</summary>
    public ObservableCollection<ReviewBoundVideoItem> BoundVideos { get; } = [];

    /// <summary>Gets whether the open project has no bound videos.</summary>
    public bool HasNoVideos => !HasOpenProject || BoundVideos.Count == 0;

    /// <summary>Gets or sets the selected bound video.</summary>
    public ReviewBoundVideoItem? SelectedVideo
    {
        get => _selectedVideo;
        set
        {
            if (SetProperty(ref _selectedVideo, value))
            {
                RaiseSelectionProperties();
            }
        }
    }

    /// <summary>Gets whether the selected bound video is currently open in the player.</summary>
    public bool IsSelectedVideoOpenInPlayer =>
        _selectedVideo is not null
        && _video.Info is { } info
        && string.Equals(info.VideoId, _selectedVideo.VideoId.Hex, StringComparison.Ordinal);

    /// <summary>Gets whether the selected video can be opened in the player.</summary>
    public bool CanOpenSelectedVideo =>
        _selectedVideo is { Bound.FileFound: true } && !IsSelectedVideoOpenInPlayer && _project is { IsBusy: false };

    /// <summary>Gets whether the selected bound video is VFR (disables CV run).</summary>
    public bool HasVfrWarning => _selectedVideo?.HasVfrWarning == true;

    /// <summary>Gets the localized VFR refusal explanation (<c>CV-VFR-NOT-SUPPORTED</c>).</summary>
    public string VfrWarningText => Text[Strings.ReviewVfrWarning];

    /// <summary>Gets the available CV devices (DirectML / CPU).</summary>
    public IReadOnlyList<ReviewDeviceChoice> Devices { get; }

    /// <summary>Gets or sets the selected CV device.</summary>
    public ReviewDeviceChoice SelectedDevice
    {
        get => _selectedDevice;
        set
        {
            if (value is not null)
            {
                SetProperty(ref _selectedDevice, value);
            }
        }
    }

    /// <summary>
    /// Gets whether a frame range can be chosen: always false (T32, S2-1). The CV import refuses a run that covers only part of the video, so Review Tracks runs the whole
    /// video only; a range comes in a later version.
    /// </summary>
    public bool CanSelectCustomRange { get; }

    /// <summary>Gets the text that says the frame range is not available yet (Thai or English).</summary>
    public string RangeUnavailableText => Text[Strings.ReviewRangeComingSoon];

    /// <summary>Gets or sets whether CV runs on the full video: always true; setting it to false is ignored (see <see cref="CanSelectCustomRange"/>).</summary>
    public bool IsFullRange
    {
        get => true;
        set
        {
            OnPropertyChanged(nameof(IsFullRange));
            OnPropertyChanged(nameof(IsCustomRange));
        }
    }

    /// <summary>Gets or sets whether CV runs on a frame range: always false; setting it to true is ignored (see <see cref="CanSelectCustomRange"/>).</summary>
    public bool IsCustomRange
    {
        get => false;
        set
        {
            OnPropertyChanged(nameof(IsFullRange));
            OnPropertyChanged(nameof(IsCustomRange));
        }
    }

    /// <summary>Gets the summary of match team kit colours used for CV.</summary>
    public string TeamMappingSummaryText => _matchTeamSummary ?? Text[Strings.ReviewTeamsDisabled];

    /// <summary>Gets whether any CV phase (verifying, running Python, importing) is active.</summary>
    public bool IsCvRunActive => _isVerifying || _isRunning || _isImporting;

    /// <summary>Gets the active child process id while the CV process is running (diagnostics/tests).</summary>
    public int? ActiveProcessId => _activeRun?.ProcessId;

    /// <summary>Gets whether a fresh CV run can be started right now (max 1 run at a time, CFR bound video with file on disk).</summary>
    public bool CanRun =>
        !IsCvRunActive
        && HasOpenProject
        && _project is not null
        && _selectedVideo is { HasVfrWarning: false, Bound.FileFound: true }
        && (_project.TryGetVerifiedVideo(_selectedVideo.VideoId) is not null || _project.HasVerifier);

    /// <summary>Gets whether a cancelled/resumable run for the selected video can be resumed.</summary>
    public bool CanResume =>
        !IsCvRunActive
        && HasOpenProject
        && _selectedVideo is { HasVfrWarning: false, Bound.FileFound: true } sel
        && _resumableRuns.ContainsKey(sel.VideoId);

    /// <summary>Gets whether the active run can be cancelled.</summary>
    public bool CanCancel => (_isVerifying || _isRunning) && !_cancelRequested;

    /// <summary>Gets or sets whether track bounding-box overlays are shown over the video.</summary>
    public bool IsOverlayVisible
    {
        get => _isOverlayVisible;
        set
        {
            if (SetProperty(ref _isOverlayVisible, value))
            {
                if (!value)
                {
                    // Hidden: the reads that are still running are not needed, and nothing they bring back is drawn.
                    Interlocked.Increment(ref _overlayRequestSerial);
                    CancelOverlayReads();
                    _isLoadingOverlays = false;
                    _overlayReadFailed = false;
                    _video.ClearTrackOverlays();
                    MiniMap.ShowHidden();
                    _currentOverlay = null;
                    _currentOverlayCount = 0;
                    OnPropertyChanged(nameof(OverlayStatusText));
                }
                else if (_isActive)
                {
                    _ = RefreshOverlaysForPresentedFrameAsync();
                }
            }
        }
    }

    /// <summary>Gets the overlay status text for the currently presented frame.</summary>
    public string OverlayStatusText
    {
        get
        {
            if (!_isOverlayVisible)
            {
                return Text[Strings.ReviewOverlayStatusHidden];
            }

            if (!_video.HasVideo || _video.PresentedFrame < 0)
            {
                return Text[Strings.ReviewOverlayStatusNoVideo];
            }

            var frameText = _video.PresentedFrame.ToString(CultureInfo.InvariantCulture);
            if (_isLoadingOverlays)
            {
                return Text.Format(Strings.ReviewOverlayStatusLoading, frameText);
            }

            if (_overlayReadFailed)
            {
                return Text.Format(Strings.ReviewOverlayStatusFailed, frameText);
            }

            return _currentOverlayCount > 0
                ? Text.Format(Strings.ReviewOverlayStatusCount, frameText, _currentOverlayCount.ToString(CultureInfo.InvariantCulture))
                : Text.Format(Strings.ReviewOverlayStatusNoTracks, frameText);
        }
    }

    /// <summary>Gets whether progress bar should be shown.</summary>
    public bool IsProgressVisible => IsCvRunActive;

    /// <summary>Gets whether current stage progress is indeterminate.</summary>
    public bool IsProgressUnknown => IsCvRunActive && _progressFraction is null;

    /// <summary>Gets progress percentage (0..100).</summary>
    public double ProgressValue => _progressFraction is { } f ? Math.Clamp(Math.Floor(f * 100), 0, 100) : 0;

    /// <summary>Gets the localized current stage label.</summary>
    public string StageText => _stage switch
    {
        StageKind.Verifying => Text[Strings.ReviewStageVerifying],
        StageKind.Hash => Text[Strings.ReviewStageHash],
        StageKind.Index => Text[Strings.ReviewStageIndex],
        StageKind.Detect => Text[Strings.ReviewStageDetect],
        StageKind.Track => Text[Strings.ReviewStageTrack],
        StageKind.Team => Text[Strings.ReviewStageTeam],
        StageKind.Write => Text[Strings.ReviewStageWrite],
        StageKind.Importing => Text[Strings.ReviewStageImporting],
        _ => Text[Strings.ReviewStageIdle],
    };

    /// <summary>Gets the per-stage progression trail.</summary>
    public string StageStepsText => _seenStages.Count > 0
        ? Text.Format(Strings.ReviewStageStepsFormat, string.Join(" → ", _seenStages))
        : string.Empty;

    /// <summary>Gets the detailed progress text (frames/bytes, percentage, FPS).</summary>
    public string ProgressText
    {
        get
        {
            if (!IsCvRunActive || _progressDone is not { } done)
            {
                return string.Empty;
            }

            var pct = _progressFraction is { } f ? ((int)Math.Clamp(Math.Floor(f * 100), 0, 100)).ToString(CultureInfo.InvariantCulture) : "?";
            var doneStr = done.ToString(CultureInfo.InvariantCulture);
            var totalStr = _progressTotal?.ToString(CultureInfo.InvariantCulture) ?? "?";

            if (_progressIsBytes)
            {
                return Text.Format(Strings.ReviewProgressBytes, doneStr, totalStr, pct);
            }

            if (_progressFps is { } fps && double.IsFinite(fps) && fps > 0)
            {
                return Text.Format(Strings.ReviewProgressFramesFps, doneStr, totalStr, pct, fps.ToString("0.0", CultureInfo.InvariantCulture));
            }

            return Text.Format(Strings.ReviewProgressFrames, doneStr, totalStr, pct);
        }
    }

    /// <summary>Gets the localized ETA text ("ETA: Unknown" / "เวลาที่เหลือ: ไม่ทราบ" when unknown).</summary>
    public string EtaText
    {
        get
        {
            if (_etaSeconds is not { } eta || !double.IsFinite(eta) || eta < 0)
            {
                return Text[Strings.ReviewEtaUnknown];
            }

            var span = TimeSpan.FromSeconds(Math.Ceiling(eta));
            var formatted = span.TotalHours >= 1
                ? span.ToString(@"h\:mm\:ss", CultureInfo.InvariantCulture)
                : span.ToString(@"m\:ss", CultureInfo.InvariantCulture);
            return Text.Format(Strings.ReviewEtaValue, formatted);
        }
    }

    /// <summary>Gets the run status summary text.</summary>
    public string StatusText => _statusText?.Invoke() ?? string.Empty;

    /// <summary>Gets whether a non-fatal warning is shown.</summary>
    public bool HasWarning => _warningText is not null;

    /// <summary>Gets the warning text.</summary>
    public string WarningText => _warningText?.Invoke() ?? string.Empty;

    /// <summary>Gets whether an error is shown.</summary>
    public bool HasError => _errorText is not null;

    /// <summary>Gets the localized error text.</summary>
    public string ErrorText => _errorText?.Invoke() ?? string.Empty;

    /// <summary>Gets whether technical error details are present.</summary>
    public bool HasErrorDetail => !string.IsNullOrWhiteSpace(_errorDetail);

    /// <summary>Gets the technical error detail.</summary>
    public string? ErrorDetail => _errorDetail;

    /// <summary>Gets the path to the last stderr log file, if any.</summary>
    public string? LastLogPath => _lastLogPath;

    /// <summary>Gets whether a log file is available to open.</summary>
    public bool HasLogFile => !string.IsNullOrEmpty(_lastLogPath) && File.Exists(_lastLogPath);

    /// <summary>Gets the actual device reported by <c>started</c> (diagnostics).</summary>
    public string? LastActiveDevice => _lastActiveDevice;

    /// <summary>Gets the Run CV command.</summary>
    public AsyncRelayCommand RunCommand { get; }

    /// <summary>Gets the Resume CV command.</summary>
    public AsyncRelayCommand ResumeCommand { get; }

    /// <summary>Gets the Cancel CV command.</summary>
    public RelayCommand CancelCommand { get; }

    /// <summary>Gets the Open selected video command.</summary>
    public AsyncRelayCommand OpenSelectedVideoCommand { get; }

    /// <summary>Gets the Open log file command.</summary>
    public RelayCommand OpenLogCommand { get; }

    /// <summary>Gets the track editor of the page (T18b): selected track, merge / split / delete, identity, undo and redo, the review list and the CV colour groups.</summary>
    public TrackEditViewModel Edit { get; }

    /// <summary>Gets the "seen" bars of the page (T39): where each track was seen, filled in, missing or unknown, or edited by a person.</summary>
    public SeenBarViewModel SeenBar { get; }

    /// <summary>Gets whether a track edit is running (closing the program waits for it).</summary>
    public bool HasPendingTrackEditWork => Edit.HasPendingWork;

    /// <summary>Waits for the track edit that is running and refuses new ones (the program is closing).</summary>
    /// <returns>A task that ends when no track edit is running (or after 10 s).</returns>
    public Task PrepareTrackEditForShutdownAsync() => Edit.PrepareForShutdownAsync();

    /// <summary>A click on the video (T18b): selects the track whose box holds the point, or with <paramref name="second"/> marks it as the second track of a merge.</summary>
    /// <param name="x">Horizontal place in source pixels.</param>
    /// <param name="y">Vertical place in source pixels.</param>
    /// <param name="second">True for a Ctrl+click.</param>
    public void SelectTrackAtSource(double x, double y, bool second) => Edit.SelectAtSource(_currentOverlay, x, y, second);

    /// <summary>After a track edit: the frames the page holds are forgotten, the pitch positions are worked out again and the frame on screen is read again.</summary>
    private async Task AfterTrackEditAsync()
    {
        _overlayCache.Invalidate();
        SeenBar.Invalidate();
        _projection.RequestRecompute();
        if (_isActive && _isOverlayVisible && !_disposed && !_shuttingDown)
        {
            await RefreshOverlaysForPresentedFrameAsync(quiet: true).ConfigureAwait(true);
        }
    }

    /// <summary>Exposes the track overlay cache for tests.</summary>
    internal TrackOverlayCache OverlayCache => _overlayCache;

    /// <summary>Tests only: reads overlays from this source instead of the project store.</summary>
    internal ITrackOverlaySource? OverlaySourceOverride { get; set; }

    /// <summary>Called by the shell when entering or leaving the Review Tracks workspace.</summary>
    public void SetActive(bool active)
    {
        if (_isActive == active)
        {
            return;
        }

        _isActive = active;
        SeenBar.SetActive(active);
        if (active)
        {
            // The pitch size, the active match and the teams may have changed on another page while this one was away (Calibrate, Match Setup): what the cache holds of them is not trusted any more.
            _overlayCache.Invalidate();
            _ = RefreshMatchContextSummaryAsync();
            _ = Edit.RefreshAsync();
            if (_isOverlayVisible)
            {
                _ = RefreshOverlaysForPresentedFrameAsync();
            }
        }
        else
        {
            // Leaving the page: the reads still running (a miss, the read-ahead) stop, and nothing they read is drawn afterwards.
            Interlocked.Increment(ref _overlayRequestSerial);
            CancelOverlayReads();
            _isLoadingOverlays = false;
            _video.ClearTrackOverlays();
        }
    }

    /// <summary>Cancels and disposes any active CV run cleanly when the application is closing.</summary>
    public async Task StopForShutdownAsync()
    {
        _shuttingDown = true;
        await Edit.PrepareForShutdownAsync().ConfigureAwait(true);
        CancelOverlayReads();
        await WaitForPrefetchAsync().ConfigureAwait(true);
        await SeenBar.PrepareForShutdownAsync().ConfigureAwait(true);
        _verifyCts?.Cancel();

        var run = _activeRun;
        if (run is not null)
        {
            run.Cancel();
            var completed = await Task.WhenAny(run.Completion, Task.Delay(TimeSpan.FromSeconds(3))).ConfigureAwait(true);
            if (completed != run.Completion)
            {
                await run.DisposeAsync().ConfigureAwait(true);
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
        _shuttingDown = true;
        if (_project is not null)
        {
            _project.PropertyChanged -= OnProjectPropertyChanged;
            _project.Videos.CollectionChanged -= OnProjectVideosChanged;
        }

        _video.PropertyChanged -= OnVideoPropertyChanged;
        Edit.Dispose();
        SeenBar.Dispose();
        _projection.FramesWritten -= OnPitchFramesWritten;
        _projection.PropertyChanged -= OnProjectionPropertyChanged;
        if (_ownsProjection)
        {
            _projection.Dispose();
        }

        CancelOverlayReads();
        try
        {
            _prefetchTask.Wait(TimeSpan.FromSeconds(2)); // the read-ahead never touches the UI thread, so this cannot deadlock; it only lets a read that already started finish before the project closes
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            Debug.WriteLine("ReviewTracksViewModel prefetch wait error: " + error.Message);
        }

        _verifyCts?.Cancel();
        _verifyCts?.Dispose();
        _verifyCts = null;

        var run = _activeRun;
        if (run is not null)
        {
            try
            {
                Task.Run(() => run.DisposeAsync().AsTask()).GetAwaiter().GetResult();
            }
            catch (Exception error) when (error is not OutOfMemoryException)
            {
                Debug.WriteLine("ReviewTracksViewModel dispose error: " + error.Message);
            }
        }
    }

    /// <inheritdoc/>
    protected override void OnLanguageChanged()
    {
        base.OnLanguageChanged();
        _ = RefreshMatchContextSummaryAsync();
    }

    private async Task OpenSelectedVideoAsync()
    {
        if (_project is not null && _selectedVideo is { Bound: { } bound })
        {
            await _project.OpenVideoAsync(bound).ConfigureAwait(true);
        }
    }

    private void OpenLog()
    {
        if (!HasLogFile || _lastLogPath is null)
        {
            return;
        }

        try
        {
            _openLogFile(_lastLogPath);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or Win32Exception or InvalidOperationException)
        {
            SetError(() => Text[Strings.ReviewErrorOpenLog], error.Message);
            RaiseAllState();
        }
    }

    private static void OpenLogInShell(string path)
    {
        Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
    }

    private void CancelActiveRun()
    {
        if (_cancelRequested)
        {
            return;
        }

        _cancelRequested = true;
        _verifyCts?.Cancel();
        _activeRun?.Cancel();
        RaiseAllState();
    }

    private async Task StartRunAsync(bool resume)
    {
        if (IsCvRunActive || _project?.Store is not { } store || _selectedVideo is not { } selected)
        {
            return;
        }

        if (selected.HasVfrWarning)
        {
            SetError(() => Text[Strings.ReviewVfrWarning], CvHostErrorCodes.VfrNotSupported);
            RaiseAllState();
            return;
        }

        ClearFeedback();
        _seenStages.Clear();
        _etaSeconds = null;
        _progressFraction = null;
        _progressDone = null;
        _progressTotal = null;
        _progressFps = null;
        _cancelRequested = false;

        CvRunRequest request;
        CvTeamMapping mapping;
        VerifiedVideo verified;

        if (resume)
        {
            if (!_resumableRuns.TryGetValue(selected.VideoId, out var resumeState))
            {
                return;
            }

            verified = resumeState.VerifiedVideo;
            mapping = resumeState.Mapping;
            try
            {
                request = CvConfigBuilder.BuildRequest(
                    verified,
                    resumeState.VideoPath,
                    resumeState.Layout,
                    resumeState.ConfigOptions,
                    resumeState.Device,
                    resume: true);
            }
            catch (CvHostException error)
            {
                ApplyHostException(error);
                RaiseAllState();
                return;
            }
        }
        else
        {
            // 1. Obtain VerifiedVideo (cached or verified off UI thread via IVideoVerifier)
            _isVerifying = true;
            _stage = StageKind.Verifying;
            _verifyCts = new CancellationTokenSource();
            var verifyProgress = new Progress<double>(v =>
            {
                if (_isVerifying)
                {
                    _progressFraction = v;
                    _progressDone = null;
                    _progressTotal = null;
                    RaiseProgressProperties();
                }
            });
            RaiseAllState();

            try
            {
                var maybeVerified = await _project.VerifyBoundVideoAsync(selected.Bound, verifyProgress, _verifyCts.Token).ConfigureAwait(true);
                if (maybeVerified is null)
                {
                    SetError(() => Text[Strings.ReviewErrorVideoVerify], null);
                    return;
                }

                verified = maybeVerified;
            }
            catch (OperationCanceledException)
            {
                _statusText = () => Text[Strings.ReviewStatusCancelledNotImported];
                return;
            }
            catch (Exception error) when (error is not OutOfMemoryException)
            {
                SetError(() => Text[Strings.ReviewErrorVideoVerify], error.Message);
                return;
            }
            finally
            {
                _isVerifying = false;
                _verifyCts?.Dispose();
                _verifyCts = null;
                _progressFraction = null;
            }

            if (_shuttingDown || _disposed || !ReferenceEquals(_project?.Store, store))
            {
                return;
            }

            // 2. Read project info + match context off UI thread, then build typed config via CvConfigBuilder + MatchCvMapping
            ReviewCvBuildResult built;
            Guid projectId;
            try
            {
                var (pid, matchContext) = await Task.Run(() => (store.GetProjectInfo().Id, ReviewTracksConfigFactory.ReadMatchContext(store))).ConfigureAwait(true);
                projectId = pid;
                built = ReviewTracksConfigFactory.Build(verified, matchContext);
            }
            catch (CvHostException error)
            {
                ApplyHostException(error);
                RaiseAllState();
                return;
            }
            catch (Exception error) when (error is not OutOfMemoryException)
            {
                SetError(() => Text[Strings.ReviewErrorHost], error.Message);
                RaiseAllState();
                return;
            }

            mapping = built.TeamMapping;
            var layout = CvRunLayout.For(projectId, Guid.NewGuid(), _cvRunsRoot);
            var device = _selectedDevice.Device;
            _resumableRuns[selected.VideoId] = new ResumableRunState(
                layout,
                selected.Bound.PathText,
                built.ConfigOptions,
                device,
                mapping,
                verified);

            request = new CvRunRequest
            {
                VideoPath = selected.Bound.PathText,
                ConfigJson = built.ConfigJson,
                Layout = layout,
                Device = device,
                Resume = false,
            };
        }

        // 3. Launch CV process (non-blocking; Job Object owned by CvRun)
        _lastLogPath = request.Layout.StderrLogPath;
        ICvRunHandle runHandle;
        try
        {
            _isRunning = true;
            _stage = StageKind.Hash;
            RecordSeenStage("hash");
            RaiseAllState();

            var progress = new MarshaledProgress(e => OnCvEvent(runHandle: _activeRun, e), _video.UiDispatcher);
            runHandle = _cvService.Start(request, progress);
            _activeRun = runHandle;
        }
        catch (CvHostException error)
        {
            _isRunning = false;
            _stage = StageKind.Idle;
            ApplyHostException(error);
            RaiseAllState();
            return;
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            _isRunning = false;
            _stage = StageKind.Idle;
            SetError(() => Text[Strings.ReviewErrorHost], error.Message);
            RaiseAllState();
            return;
        }

        CvRunResult runResult;
        try
        {
            runResult = await runHandle.Completion.ConfigureAwait(true);
        }
        finally
        {
            if (ReferenceEquals(_activeRun, runHandle))
            {
                _activeRun = null;
            }

            _isRunning = false;
            await runHandle.DisposeAsync().ConfigureAwait(true);
        }

        _lastLogPath = runResult.StderrLogPath;

        if (_shuttingDown || _disposed || !ReferenceEquals(_project?.Store, store))
        {
            _stage = StageKind.Idle;
            RaiseAllState();
            return;
        }

        ApplyWarnings(runResult);

        // 4. Import if completed or cancelled (partial import)
        if (runResult.IsImportable)
        {
            if (runResult.Kind == CvRunOutcomeKind.Completed)
            {
                _resumableRuns.Remove(selected.VideoId);
            }
            else if (runResult.Resumable != true)
            {
                _resumableRuns.Remove(selected.VideoId);
            }

            _isImporting = true;
            _stage = StageKind.Importing;
            _progressFraction = null;
            RaiseAllState();

            CvImportOutcome importOutcome;
            try
            {
                importOutcome = await _cvService.ImportAsync(store, verified, runResult, mapping, ProjectViewModel.Actor, CancellationToken.None).ConfigureAwait(true);
            }
            finally
            {
                _isImporting = false;
                _stage = StageKind.Idle;
            }

            HandleImportOutcome(importOutcome, runResult);
            if (importOutcome.Status == CvImportStatus.Imported)
            {
                _overlayCache.Invalidate();
                SeenBar.Invalidate();
                _projection.RequestRecompute(); // the new points have no pitch position yet
                _ = Edit.RefreshAsync(); // a CV import ends the undo history of track edits and brings new proposals and colour groups
                if (_isActive && _isOverlayVisible)
                {
                    await RefreshOverlaysForPresentedFrameAsync().ConfigureAwait(true);
                }
            }
        }
        else
        {
            _stage = StageKind.Idle;
            if (runResult.Resumable != true && runResult.Kind != CvRunOutcomeKind.Failed)
            {
                _resumableRuns.Remove(selected.VideoId);
            }

            ApplyRunFailure(runResult);
        }

        RaiseAllState();
    }

    private void OnCvEvent(ICvRunHandle? runHandle, CvEvent ev)
    {
        if (_disposed || !_isRunning || (_activeRun is not null && !ReferenceEquals(_activeRun, runHandle)))
        {
            return;
        }

        switch (ev)
        {
            case CvProgress p:
                _stage = MapStage(p.Stage);
                RecordSeenStage(p.Stage);
                _progressFraction = p.Fraction;
                _progressIsBytes = p.Stage is "hash" or "index";
                _progressDone = p.Done ?? p.Frame;
                _progressTotal = p.Total;
                _progressFps = p.Fps;
                _etaSeconds = p.EtaSeconds is { } eta && double.IsFinite(eta) && eta >= 0 ? eta : null;
                RaiseProgressProperties();
                break;

            case CvStarted started:
                _lastActiveDevice = started.Device;
                OnPropertyChanged(nameof(LastActiveDevice));
                break;

            case CvWarning warning:
                if (string.Equals(warning.Code, "provider_fallback", StringComparison.Ordinal))
                {
                    _warningText = () => Text[Strings.ReviewWarningProviderFallback];
                    OnPropertyChanged(nameof(HasWarning));
                    OnPropertyChanged(nameof(WarningText));
                }
                break;

            case CvProtocolError:
                _warningText = () => Text.Format(Strings.ReviewWarningProtocolErrors, "1+");
                OnPropertyChanged(nameof(HasWarning));
                OnPropertyChanged(nameof(WarningText));
                break;
        }
    }

    private void ApplyWarnings(CvRunResult result)
    {
        var hasFallback = result.Warnings.Any(w => string.Equals(w.Code, "provider_fallback", StringComparison.Ordinal));
        if (result.ProtocolErrorCount > 0 && hasFallback)
        {
            var count = result.ProtocolErrorCount.ToString(CultureInfo.InvariantCulture);
            _warningText = () => Text[Strings.ReviewWarningProviderFallback] + " " + Text.Format(Strings.ReviewWarningProtocolErrors, count);
        }
        else if (result.ProtocolErrorCount > 0)
        {
            var count = result.ProtocolErrorCount.ToString(CultureInfo.InvariantCulture);
            _warningText = () => Text.Format(Strings.ReviewWarningProtocolErrors, count);
        }
        else if (hasFallback)
        {
            _warningText = () => Text[Strings.ReviewWarningProviderFallback];
        }
    }

    private void HandleImportOutcome(CvImportOutcome outcome, CvRunResult runResult)
    {
        if (outcome.Status == CvImportStatus.Imported && outcome.Result is { } imported)
        {
            var tracks = imported.TracksAdded.ToString(CultureInfo.InvariantCulture);
            var points = imported.PointsAdded.ToString(CultureInfo.InvariantCulture);
            var start = imported.FramesReplaced.Start.ToString(CultureInfo.InvariantCulture);
            var end = imported.FramesReplaced.End.ToString(CultureInfo.InvariantCulture);

            _statusText = imported.Status == CvRunStatus.Cancelled
                ? () => Text.Format(Strings.ReviewStatusCancelledImported, tracks, start, end)
                : () => Text.Format(Strings.ReviewStatusCompleted, tracks, points, start, end);
            return;
        }

        if (outcome.Status == CvImportStatus.Rejected)
        {
            var code = outcome.ErrorCode ?? StorageErrorCodes.IoError;
            _statusText = runResult.Kind == CvRunOutcomeKind.Cancelled
                ? () => Text[Strings.ReviewStatusCancelledNotImported]
                : null;
            ApplyStorageOrHostError(code, outcome.Message);
        }
    }

    private void ApplyRunFailure(CvRunResult result)
    {
        switch (result.Kind)
        {
            case CvRunOutcomeKind.Stalled:
                SetError(() => Text[Strings.ReviewErrorStalled], FormatDetail(result.FailureCode, result.Message));
                break;
            case CvRunOutcomeKind.CancelTimedOut:
                SetError(() => Text[Strings.ReviewErrorCancelTimeout], FormatDetail(result.FailureCode, result.Message));
                break;
            case CvRunOutcomeKind.UsageError:
                SetError(() => LocalizedCvCodeOrFallback(result.FailureCode ?? "usage", () => Text[Strings.ReviewErrorUsage]), FormatDetail(result.FailureCode, result.Message));
                break;
            case CvRunOutcomeKind.Failed:
                var code = result.FailureCode ?? "internal";
                SetError(() => LocalizedCvCodeOrFallback(code, () => Text.Format(Strings.ReviewErrorFailed, code)), FormatDetail(code, result.Message));
                break;
            default:
                SetError(() => Text[Strings.ReviewErrorCrashed], FormatDetail(result.FailureCode, result.Message));
                break;
        }
    }

    private void ApplyHostException(CvHostException error)
    {
        SetError(() => LocalizedCvCodeOrFallback(error.Code, () => Text.Format(Strings.ReviewErrorHost, error.Code)), error.Message);
    }

    private void ApplyStorageOrHostError(string code, string? detail)
    {
        if (code == CvHostErrorCodes.Io || CvHostErrorText.English(code) is not null)
        {
            SetError(() => LocalizedCvCodeOrFallback(code, () => Text.Format(Strings.ReviewErrorHost, code)), FormatDetail(code, detail));
            return;
        }

        var key = StorageErrorKeyFor(code);
        if (key is not null)
        {
            SetError(() => Text[key], FormatDetail(code, detail));
        }
        else
        {
            SetError(() => Text.Format(Strings.ReviewErrorImportRejected, code), FormatDetail(code, detail));
        }
    }

    private static string? StorageErrorKeyFor(string code) => code switch
    {
        StorageErrorCodes.CvIncompleteRun => Strings.ReviewStCvCoverage,
        StorageErrorCodes.CvVideoMismatch => Strings.ReviewStCvVideoMismatch,
        StorageErrorCodes.CvFrameCountUnverified => Strings.ReviewStCvFrameCount,
        StorageErrorCodes.CvManifestUnreadable => Strings.ReviewStCvManifest,
        StorageErrorCodes.CvContract => Strings.ReviewStCvContract,
        StorageErrorCodes.CvStatus => Strings.ReviewStCvStatus,
        StorageErrorCodes.CvPartInvalid => Strings.ReviewStCvPart,
        StorageErrorCodes.VideoNotBound => Strings.ReviewStVideoNotBound,
        _ => null,
    };

    private static string LocalizedCvCodeOrFallback(string code, Func<string> fallback)
    {
        var text = Loc.Instance.Language == AppLanguage.Thai
            ? CvHostErrorText.Thai(code)
            : CvHostErrorText.English(code);
        return text ?? fallback();
    }

    private static string? FormatDetail(string? code, string? message)
    {
        if (string.IsNullOrWhiteSpace(code)) return message;
        if (string.IsNullOrWhiteSpace(message)) return code;
        return message.Contains(code, StringComparison.Ordinal) ? message : $"{code}: {message}";
    }

    private async Task RefreshOverlaysForPresentedFrameAsync(bool quiet = false)
    {
        var serial = Interlocked.Increment(ref _overlayRequestSerial);
        CancelForegroundRead(); // a read that is still waiting for a frame the user has left is not needed any more
        _overlayReadFailed = false;
        if (!_isActive || !_isOverlayVisible || _project?.Store is not { } store || _video.Info is not { } info || _video.PresentedFrame < 0)
        {
            ClearOverlaysNow();
            return;
        }

        if (!VideoId.TryParse(info.VideoId, out var videoId))
        {
            ClearOverlaysNow();
            return;
        }

        var frame = _video.PresentedFrame;
        var source = OverlaySourceOverride ?? new ProjectStoreTrackOverlaySource(store);

        if (_overlayCache.TryGetCachedFrame(videoId, frame, out var cachedFrame))
        {
            ApplyOverlays(cachedFrame);
            StartPrefetchWhilePlaying(source, videoId, frame, info.FrameCount);
            return;
        }

        // S2-2: a miss. The boxes of the frame before must not stay on the screen while this frame's boxes are read: clear them at once and say they are loading.
        // A quiet refresh (the pitch positions of this window were just rewritten) keeps what is drawn until the new window arrives, so the boxes do not blink.
        if (!quiet)
        {
            _video.ClearTrackOverlays();
            _currentOverlayCount = 0;
            _isLoadingOverlays = true;
            MiniMap.ShowLoading();
            OnPropertyChanged(nameof(OverlayStatusText));
        }

        var readCts = new CancellationTokenSource();
        Interlocked.Exchange(ref _overlayReadCts, readCts);
        FrameOverlay shown;
        try
        {
            shown = await ReadFrameQuietlyAsync(source, videoId, frame, readCts.Token).ConfigureAwait(true);
        }
        catch (OperationCanceledException) when (readCts.IsCancellationRequested || serial != Interlocked.Read(ref _overlayRequestSerial))
        {
            return; // superseded, or the page was left or the boxes were hidden: whoever did that owns the state now
        }
        catch (OperationCanceledException)
        {
            // The cache lost its race with changes of the project again and again. A storm of writes is not a failed read: what is drawn stays (the last good result, or the loading text) and another try is
            // made a moment later (the writes also ask for a refresh of the shown frame when they finish). Only when that keeps happening round after round does the page say the frame could not be read.
            if (++_lostReadRounds < MaxLostReadRounds)
            {
                _ = RetryOverlayReadLaterAsync(serial);
                return;
            }

            MarkOverlayReadFailed(serial);
            return;
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            Debug.WriteLine("TrackOverlayCache read failed: " + error.Message);
            MarkOverlayReadFailed(serial);
            return;
        }

        _lostReadRounds = 0;

        // Only draw if this response still belongs to the latest request AND the presented frame has not moved (the user may have scrubbed on while it was read).
        if (_disposed
            || serial != Interlocked.Read(ref _overlayRequestSerial)
            || !_isActive
            || !_isOverlayVisible
            || _video.PresentedFrame != frame
            || _video.Info?.VideoId != info.VideoId)
        {
            return;
        }

        _isLoadingOverlays = false;
        ApplyOverlays(shown);
        StartPrefetchWhilePlaying(source, videoId, frame, info.FrameCount);
    }

    private const int QuietReadAttempts = 6;
    private const int MaxLostReadRounds = 3;
    private int _lostReadRounds;

    private void MarkOverlayReadFailed(long serial)
    {
        _lostReadRounds = 0;
        if (!_disposed && serial == Interlocked.Read(ref _overlayRequestSerial))
        {
            _isLoadingOverlays = false;
            _overlayReadFailed = true; // UNKNOWN: the frame's boxes could not be read, which is not the same as "no boxes"
            MiniMap.ShowFailed();
            OnPropertyChanged(nameof(OverlayStatusText));
        }
    }

    /// <summary>One frame from the cache; when the cache gives up after losing races with invalidations it is asked again a few times, with a short wait, before the caller treats it as a lost race.</summary>
    private async Task<FrameOverlay> ReadFrameQuietlyAsync(ITrackOverlaySource source, VideoId videoId, long frame, CancellationToken token)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                return await _overlayCache.GetFrameAsync(source, videoId, frame, token).ConfigureAwait(true);
            }
            catch (OperationCanceledException) when (!token.IsCancellationRequested && attempt < QuietReadAttempts)
            {
                await Task.Delay(TimeSpan.FromMilliseconds(30 * attempt), token).ConfigureAwait(true);
            }
        }
    }

    private async Task RetryOverlayReadLaterAsync(long serial)
    {
        try
        {
            await Task.Delay(TimeSpan.FromMilliseconds(500)).ConfigureAwait(true);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        if (!_disposed && !_shuttingDown && _isActive && _isOverlayVisible && serial == Interlocked.Read(ref _overlayRequestSerial))
        {
            await RefreshOverlaysForPresentedFrameAsync(quiet: true).ConfigureAwait(true);
        }
    }

    private void ApplyOverlays(FrameOverlay frame)
    {
        _isLoadingOverlays = false;
        _video.SetTrackOverlays(frame.Boxes);
        _video.SetBallOverlay(frame.EffectiveBallVideo);
        MiniMap.ShowFrame(frame);
        _currentOverlay = frame;
        _currentOverlayCount = frame.Boxes.Count;
        OnPropertyChanged(nameof(OverlayStatusText));
    }

    private void ClearOverlaysNow()
    {
        _isLoadingOverlays = false;
        _video.ClearTrackOverlays();
        if (_isOverlayVisible)
        {
            MiniMap.ShowNoVideo();
        }
        else
        {
            MiniMap.ShowHidden();
        }

        _currentOverlay = null;
        _currentOverlayCount = 0;
        OnPropertyChanged(nameof(OverlayStatusText));
    }

    /// <summary>
    /// The pitch positions of some frames were just written by the background calculation (pool thread): the cached windows that hold them are forgotten at once, and when the frame on screen is one
    /// of them it is read again without clearing what is drawn.
    /// </summary>
    internal void OnPitchFramesWritten(object? sender, PitchFramesWrittenEventArgs e)
    {
        _overlayCache.InvalidateFrames(e.VideoId, e.StartFrame, e.EndFrame);
        if (_disposed || _shuttingDown)
        {
            return;
        }

        _video.UiDispatcher.Post(() =>
        {
            if (_disposed || _shuttingDown || !_isActive || !_isOverlayVisible || _video.Info is not { } info || _video.PresentedFrame < 0)
            {
                return;
            }

            if (VideoId.TryParse(info.VideoId, out var videoId) && videoId == e.VideoId && _video.PresentedFrame >= e.StartFrame && _video.PresentedFrame <= e.EndFrame)
            {
                _ = RefreshOverlaysForPresentedFrameAsync(quiet: true);
            }
        });
    }

    private void CancelForegroundRead() => Interlocked.Exchange(ref _overlayReadCts, null)?.Cancel();

    /// <summary>Stops the read of the current miss and the read-ahead (page left, program closing). Never throws.</summary>
    private void CancelOverlayReads()
    {
        CancelForegroundRead();
        Interlocked.Exchange(ref _prefetchCts, null)?.Cancel();
    }

    private async Task WaitForPrefetchAsync()
    {
        try
        {
            await Task.WhenAny(_prefetchTask, Task.Delay(TimeSpan.FromSeconds(2))).ConfigureAwait(true);
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            Debug.WriteLine("ReviewTracksViewModel prefetch wait error: " + error.Message);
        }
    }

    /// <summary>During playback, once the frame is near the end of its window, the next window is read in the background (never on the UI thread).</summary>
    private void StartPrefetchWhilePlaying(ITrackOverlaySource source, VideoId videoId, long frame, long frameCount)
    {
        if (!_video.IsPlaying || _disposed || _shuttingDown || !_isActive || !_overlayCache.IsNearWindowEnd(frame))
        {
            return;
        }

        var cts = _prefetchCts;
        if (cts is null)
        {
            cts = new CancellationTokenSource();
            if (Interlocked.CompareExchange(ref _prefetchCts, cts, null) is { } existing)
            {
                cts = existing;
            }
        }

        // Keep the handle of a read that is still running: a call that starts nothing returns an already finished task, which must not hide the running one from the shutdown wait.
        var next = _overlayCache.PrefetchNextWindowAsync(source, videoId, frame, frameCount, cts.Token);
        if (!next.IsCompleted || _prefetchTask.IsCompleted)
        {
            _prefetchTask = next;
        }
    }

    private async Task RefreshMatchContextSummaryAsync()
    {
        var store = _project?.Store;
        if (store is null)
        {
            _matchTeamSummary = null;
            OnPropertyChanged(nameof(TeamMappingSummaryText));
            return;
        }

        try
        {
            var ctx = await Task.Run(() => ReviewTracksConfigFactory.ReadMatchContext(store)).ConfigureAwait(true);
            if (_disposed || !ReferenceEquals(_project?.Store, store))
            {
                return;
            }

            if (ctx.HasConfiguredMatch && ctx.HomeTeam is { } home && ctx.AwayTeam is { } away)
            {
                // F-33: the colours are used only when both main colours were picked; otherwise the CV groups the teams itself and the page says so.
                _matchTeamSummary = MatchSetup.MatchCvMapping.HasTeamReferences(home, away)
                    ? Text.Format(Strings.ReviewTeamsConfigured, home.ShortName, away.ShortName)
                    : Text[Strings.ReviewTeamsCvOwn];
            }
            else
            {
                _matchTeamSummary = null;
            }

            OnPropertyChanged(nameof(TeamMappingSummaryText));
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            Debug.WriteLine("ReadMatchContext failed: " + error.Message);
        }
    }

    private void OnProjectionPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(PitchProjectionService.IsBusy) or nameof(PitchProjectionService.ProgressPercent) or null or "")
        {
            MiniMap.SetProjection(_projection.Phase, _projection.IsBusy ? (int)_projection.ProgressPercent : null);
        }
    }

    private void OnProjectPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(ProjectViewModel.IsOpen) or nameof(ProjectViewModel.IsBusy) or "" or null)
        {
            if (_project is not { IsOpen: true })
            {
                _resumableRuns.Clear();
                _overlayCache.Invalidate();
                _video.ClearTrackOverlays();
                MiniMap.ShowNoVideo();
                _currentOverlay = null;
                _currentOverlayCount = 0;
                MiniMap.SelectTrack(null);
                MiniMap.SelectSecond(null);
                SeenBar.Invalidate();
            }
            else
            {
                _ = RefreshMatchContextSummaryAsync();
                SeenBar.Refresh(); // another project: its store is a new one, so everything is read again
            }

            _ = Edit.RefreshAsync();

            SyncBoundVideos();
            RaiseAllState();
        }
    }

    private void OnProjectVideosChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        SyncBoundVideos();
        RaiseAllState();
    }

    private void OnVideoPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(VideoViewModel.PresentedFrame) or nameof(VideoViewModel.Info) or "" or null)
        {
            OnPropertyChanged(nameof(IsSelectedVideoOpenInPlayer));
            OnPropertyChanged(nameof(CanOpenSelectedVideo));
            OpenSelectedVideoCommand.RaiseCanExecuteChanged();
            Edit.NotifyFrameChanged();
            if (e.PropertyName is nameof(VideoViewModel.Info) or "" or null)
            {
                AutoSelectOpenVideo();
                MiniMap.SelectSecond(null);
                _ = Edit.RefreshAsync();
            }

            if (_isActive && _isOverlayVisible)
            {
                _ = RefreshOverlaysForPresentedFrameAsync();
            }
            else
            {
                OnPropertyChanged(nameof(OverlayStatusText));
            }
        }
    }

    private void SyncBoundVideos()
    {
        var previousId = _selectedVideo?.VideoId;
        BoundVideos.Clear();
        if (_project is not null)
        {
            foreach (var v in _project.Videos)
            {
                BoundVideos.Add(new ReviewBoundVideoItem(v));
            }
        }

        ReviewBoundVideoItem? next = null;
        if (_video.Info?.VideoId is { } openHex)
        {
            next = BoundVideos.FirstOrDefault(v => string.Equals(v.VideoId.Hex, openHex, StringComparison.Ordinal));
        }

        if (next is null && previousId is { } prev)
        {
            next = BoundVideos.FirstOrDefault(v => v.VideoId == prev);
        }

        next ??= BoundVideos.FirstOrDefault();
        SelectedVideo = next;
    }

    private void AutoSelectOpenVideo()
    {
        if (_video.Info?.VideoId is { } openHex)
        {
            var match = BoundVideos.FirstOrDefault(v => string.Equals(v.VideoId.Hex, openHex, StringComparison.Ordinal));
            if (match is not null)
            {
                SelectedVideo = match;
            }
        }
    }

    private void RecordSeenStage(string stage)
    {
        if (!_seenStages.Contains(stage, StringComparer.Ordinal))
        {
            _seenStages.Add(stage);
            OnPropertyChanged(nameof(StageStepsText));
        }
    }

    private static StageKind MapStage(string stage) => stage switch
    {
        "hash" => StageKind.Hash,
        "index" => StageKind.Index,
        "detect" => StageKind.Detect,
        "track" => StageKind.Track,
        "team" => StageKind.Team,
        "write" => StageKind.Write,
        _ => StageKind.Detect,
    };

    private void ClearFeedback()
    {
        _statusText = null;
        _warningText = null;
        _errorText = null;
        _errorDetail = null;
    }

    private void SetError(Func<string> text, string? detail)
    {
        _errorText = text;
        _errorDetail = detail;
    }

    private void ShowUnhandledFailure(Exception error)
    {
        SetError(() => Text.Format(Strings.ReviewErrorHost, error.GetType().Name), error.Message);
        RaiseAllState();
    }

    private void RaiseSelectionProperties()
    {
        OnPropertyChanged(nameof(HasNoVideos));
        OnPropertyChanged(nameof(IsSelectedVideoOpenInPlayer));
        OnPropertyChanged(nameof(CanOpenSelectedVideo));
        OnPropertyChanged(nameof(HasVfrWarning));
        OnPropertyChanged(nameof(VfrWarningText));
        OnPropertyChanged(nameof(CanRun));
        OnPropertyChanged(nameof(CanResume));
        RunCommand.RaiseCanExecuteChanged();
        ResumeCommand.RaiseCanExecuteChanged();
        OpenSelectedVideoCommand.RaiseCanExecuteChanged();
    }

    private void RaiseProgressProperties()
    {
        OnPropertyChanged(nameof(IsProgressVisible));
        OnPropertyChanged(nameof(IsProgressUnknown));
        OnPropertyChanged(nameof(ProgressValue));
        OnPropertyChanged(nameof(StageText));
        OnPropertyChanged(nameof(StageStepsText));
        OnPropertyChanged(nameof(ProgressText));
        OnPropertyChanged(nameof(EtaText));
    }

    private void RaiseAllState()
    {
        OnPropertyChanged(string.Empty);
        RunCommand.RaiseCanExecuteChanged();
        ResumeCommand.RaiseCanExecuteChanged();
        CancelCommand.RaiseCanExecuteChanged();
        OpenSelectedVideoCommand.RaiseCanExecuteChanged();
        OpenLogCommand.RaiseCanExecuteChanged();
    }

    private sealed class MarshaledProgress(Action<CvEvent> callback, IUiDispatcher dispatcher) : IProgress<CvEvent>
    {
        public void Report(CvEvent value) => dispatcher.Post(() => callback(value));
    }
}
