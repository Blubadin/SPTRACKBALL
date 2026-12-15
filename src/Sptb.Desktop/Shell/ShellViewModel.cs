using System.ComponentModel;
using System.Globalization;
using Sptb.Desktop.Analyze;
using Sptb.Desktop.Export;
using Sptb.Desktop.Input;
using Sptb.Desktop.Localization;
using Sptb.Desktop.Mvvm;
using Sptb.Desktop.Pages;
using Sptb.Desktop.Present;
using Sptb.Desktop.Project;
using Sptb.Desktop.Resources;
using Sptb.Desktop.Projection;
using Sptb.Desktop.Review;
using Sptb.Desktop.Theming;
using Sptb.Desktop.Video;
using Sptb.Domain;

namespace Sptb.Desktop.Shell;

/// <summary>An item of the bottom page bar.</summary>
public sealed class WorkspaceItemViewModel : LocalizedObject
{
    private readonly ShellViewModel _shell;
    private readonly string _titleKey;

    internal WorkspaceItemViewModel(ShellViewModel shell, WorkspaceId id, string titleKey, string glyph)
    {
        _shell = shell;
        Id = id;
        _titleKey = titleKey;
        Glyph = glyph;
    }

    /// <summary>Gets the workspace.</summary>
    public WorkspaceId Id { get; }

    /// <summary>Gets the icon glyph (Segoe Fluent Icons / MDL2).</summary>
    public string Glyph { get; }

    /// <summary>Gets the page name.</summary>
    public string Title => Text[_titleKey];

    /// <summary>Gets the shortcut label, e.g. Ctrl+1.</summary>
    public string ShortcutText => Text.Format(Strings.NavShortcut, Number);

    /// <summary>Gets the tooltip / accessible name with the shortcut.</summary>
    public string HelpText => Text.Format(Strings.NavPageHelp, Title, Number);

    /// <summary>Gets the UI Automation id.</summary>
    public string AutomationId => AutomationIds.NavPage(Id);

    /// <summary>Gets or sets a value indicating whether this page is shown; setting it to true selects the page (page-bar radio button).</summary>
    public bool IsActive
    {
        get => _shell.Current == Id;
        set
        {
            if (value)
            {
                _shell.Select(Id);
            }
        }
    }

    private string Number => ((int)Id).ToString(CultureInfo.InvariantCulture);

    internal void RaiseIsActive() => OnPropertyChanged(nameof(IsActive));
}

/// <summary>
/// The shell (F-07 Resolve-like workspaces): page bar, header with theme and language switches, status bar. Pages: Import (real), Tag and Review Tracks (shared video
/// area), Calibrate, Analyze (T20b) and Present.
/// </summary>
public sealed class ShellViewModel : LocalizedObject, IDisposable
{
    private readonly IThemeService _theme;
    private readonly bool _simulatedPlayer;
    private readonly ProjectViewModel? _project;
    private readonly TagPageViewModel _tagPage;
    private readonly ReviewTracksViewModel _reviewPage;
    private readonly PresentPageViewModel _presentPage;
    private readonly CalibratePageViewModel _calibratePage;
    private readonly AnalyzeViewModel _analyzePage;
    private readonly DataExportViewModel _dataExport;
    private readonly TrackAnalyzeViewModel _trackAnalyze;
    private readonly PitchProjectionService _projection;
    private readonly Dictionary<WorkspaceId, object> _pages;
    private WorkspaceId _current = WorkspaceId.Import;

    /// <summary>Creates the shell.</summary>
    public ShellViewModel(
        VideoViewModel video,
        ImportPageViewModel import,
        IThemeService theme,
        bool simulatedPlayer,
        IKeyBindingsStore? keyBindings = null,
        ICvRunService? cvService = null,
        string? cvRunsRoot = null,
        PitchProjectionService? projection = null)
    {
        Video = video ?? throw new ArgumentNullException(nameof(video));
        ArgumentNullException.ThrowIfNull(import);
        _project = import.Project;
        _theme = theme ?? throw new ArgumentNullException(nameof(theme));
        _simulatedPlayer = simulatedPlayer;
        _tagPage = new TagPageViewModel(video, _project, keyBindings: keyBindings);
        _projection = projection ?? new PitchProjectionService(() => _project?.Store, video.UiDispatcher);
        _reviewPage = new ReviewTracksViewModel(video, _project, cvService, cvRunsRoot, projection: _projection);
        _reviewPage.SetActive(false);
        _presentPage = new PresentPageViewModel(video, _project, import.Player);
        _calibratePage = new CalibratePageViewModel(video, _project) { ProjectionInputsChanged = _projection.RequestRecompute };
        _dataExport = new DataExportViewModel(_project) { ProjectionPending = () => _projection.HasPendingWork };
        _analyzePage = new AnalyzeViewModel(_project) { Export = _dataExport, JumpHandler = JumpToEventAsync, StageScheduler = AnalyzeViewModel.DispatcherScheduler(System.Windows.Threading.Dispatcher.CurrentDispatcher) };
        _trackAnalyze = new TrackAnalyzeViewModel(_project) { Export = _dataExport, JumpHandler = JumpToEventAsync };
        _analyzePage.TrackAnalyze = _trackAnalyze;
        _projection.FramesWritten += OnProjectionFramesWritten;
        _projection.PropertyChanged += OnProjectionPropertyChanged;
        Workspaces =
        [
            new(this, WorkspaceId.Import, Strings.NavPageImport, ""),
            new(this, WorkspaceId.Calibrate, Strings.NavPageCalibrate, ""),
            new(this, WorkspaceId.Tag, Strings.NavPageTag, ""),
            new(this, WorkspaceId.Review, Strings.NavPageReview, ""),
            new(this, WorkspaceId.Analyze, Strings.NavPageAnalyze, ""),
            new(this, WorkspaceId.Present, Strings.NavPagePresent, ""),
        ];
        _pages = new Dictionary<WorkspaceId, object>
        {
            [WorkspaceId.Import] = import,
            [WorkspaceId.Calibrate] = _calibratePage,
            [WorkspaceId.Tag] = _tagPage,
            [WorkspaceId.Review] = _reviewPage,
            [WorkspaceId.Analyze] = _analyzePage,
            [WorkspaceId.Present] = _presentPage,
        };
        SelectWorkspaceCommand = new RelayCommand(p => Select(p is WorkspaceId id ? id : WorkspaceId.Import));
        ToggleThemeCommand = new RelayCommand(_ =>
        {
            _theme.Apply(_theme.Current == ThemeKind.Dark ? ThemeKind.Light : ThemeKind.Dark);
            OnPropertyChanged(nameof(ThemeToggleText));
            OnPropertyChanged(nameof(CurrentTheme));
        });
        ToggleLanguageCommand = new RelayCommand(_ => Loc.Instance.Language = Loc.Instance.Language == AppLanguage.Thai ? AppLanguage.English : AppLanguage.Thai);
        Video.PropertyChanged += OnVideoChanged;
        if (_project is not null)
        {
            _project.PropertyChanged += (_, _) => OnPropertyChanged(nameof(ProjectText));
            _project.PropertyChanged += OnProjectOpenChanged;
        }
    }

    /// <summary>Gets the background calculation of pitch positions (T16m).</summary>
    public PitchProjectionService Projection => _projection;

    /// <summary>Gets whether the pitch position calculation is still running (the window must stop and wait for it before it closes).</summary>
    public bool HasPendingProjectionWork => _projection.HasPendingWork;

    /// <summary>Stops the pitch position calculation and waits (at most 10 s) until it has ended. Never throws.</summary>
    public Task PrepareProjectionForShutdownAsync() => _projection.PrepareForShutdownAsync();

    /// <summary>Gets whether a track edit (T18b) is running; it is one transaction, so closing waits for it instead of cutting it off.</summary>
    public bool HasPendingTrackEditWork => _reviewPage.HasPendingTrackEditWork;

    /// <summary>Waits (at most 10 s) for the track edit that is running and refuses new ones. Never throws.</summary>
    public Task PrepareTrackEditForShutdownAsync() => _reviewPage.PrepareTrackEditForShutdownAsync();

    private void OnProjectOpenChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(ProjectViewModel.IsOpen) or "" or null)
        {
            if (_project is { IsOpen: true })
            {
                _projection.RequestRecompute(); // a project that was opened: make the positions current (a video whose inputs did not change is skipped)
            }
            else
            {
                _projection.Stop(); // the project is closing: its store goes away
            }
        }
    }

    /// <summary>Gets the Review Tracks page view model.</summary>
    public ReviewTracksViewModel ReviewPage => _reviewPage;

    /// <summary>Gets whether a CV analysis job is currently running.</summary>
    public bool IsCvRunActive => _reviewPage.IsCvRunActive;

    /// <summary>Gets the Tag page view model (the gamepad service of T09 drives it).</summary>
    public TagPageViewModel TagPage => _tagPage;

    /// <summary>Gets the Calibrate page view model (T16).</summary>
    public CalibratePageViewModel CalibratePage => _calibratePage;

    /// <summary>Gets whether the Calibrate page still has a save or delete running that the window must wait for before it closes.</summary>
    public bool HasPendingCalibrateWork => _calibratePage.HasPendingWork;

    /// <summary>Waits (at most 10 s) for what Calibrate is still writing. Never throws.</summary>
    public Task PrepareCalibrateForShutdownAsync() => _calibratePage.PrepareForShutdownAsync();

    /// <summary>Gets the Analyze page view model (T20b).</summary>
    public AnalyzeViewModel AnalyzePage => _analyzePage;

    /// <summary>Gets the "from tracks" tab of the Analyze page (T21b).</summary>
    public TrackAnalyzeViewModel TrackAnalyzePage => _trackAnalyze;

    // A pitch projection started or ended (raised on the UI thread): while it writes positions batch by batch the statistics tab does not read the points, and reads once when it has ended.
    private void OnProjectionPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e) => _trackAnalyze.SetProjectionBusy(_projection.HasPendingWork);

    // Pitch positions were written (a calibration changed): the track statistics rest on them. Raised on a pool thread; the tab merges the calls and reads again when it is shown.
    private void OnProjectionFramesWritten(object? sender, PitchFramesWrittenEventArgs e) => _ = _trackAnalyze.NotifyDataChanged(TrackDataChange.PitchPositions);

    /// <summary>Gets the Present page view model (the gamepad service of T34 drives it).</summary>
    public PresentPageViewModel PresentPage => _presentPage;

    /// <summary>Gets whether the Tag page still has something to save before the window may close (an open picker or a write in progress).</summary>
    public bool HasPendingTagWork => _tagPage.HasPendingWork;

    /// <summary>Saves what Tag still holds (T32, S2-6); returns an error message, or null when everything was saved. Never throws.</summary>
    public Task<string?> PrepareTagForShutdownAsync() => _tagPage.PrepareForShutdownAsync();

    /// <summary>Gets a value indicating whether the Present page is writing MP4 clips (the window waits for the running clip to be cleaned up before it closes).</summary>
    public bool IsClipExportRunning => _presentPage.IsExportRunning;

    /// <summary>Gets a value indicating whether the raw data export of the Analyze page (T23) is running (the window waits for its temporary folder to be removed before it closes).</summary>
    public bool IsDataExportRunning => _dataExport.IsRunning;

    /// <summary>Gets a value indicating whether any export (clips or raw data) is running: closing the window must ask first (F-32).</summary>
    public bool IsExportRunning => IsClipExportRunning || IsDataExportRunning;

    /// <summary>Cancels a running clip export and a running data export on application shutdown and waits (at most <paramref name="timeout"/> each) until the unfinished files are removed. Never throws.</summary>
    /// <param name="timeout">The longest wait.</param>
    /// <returns>A task that ends when the exports have stopped or the wait ran out.</returns>
    public async Task StopExportForShutdownAsync(TimeSpan timeout)
    {
        await _presentPage.StopForShutdownAsync(timeout).ConfigureAwait(true);
        await _dataExport.StopForShutdownAsync(timeout).ConfigureAwait(true);
    }

    /// <summary>Cancels and disposes any active CV run cleanly on application shutdown.</summary>
    public Task StopCvForShutdownAsync() => _reviewPage.StopForShutdownAsync();

    /// <summary>Gets the shared video area.</summary>
    public VideoViewModel Video { get; }

    /// <summary>Gets the page-bar items in F-07 order.</summary>
    public IReadOnlyList<WorkspaceItemViewModel> Workspaces { get; }

    /// <summary>Gets the current workspace.</summary>
    public WorkspaceId Current => _current;

    /// <summary>Gets the view model of the current page.</summary>
    public object CurrentPage => _pages[_current];

    /// <summary>Gets the title of the current page.</summary>
    public string PageTitle => Workspaces[(int)_current - 1].Title;

    /// <summary>Gets the app title.</summary>
    public string AppTitle => Text[Strings.AppTitle];

    /// <summary>Gets the theme in use (the window follows it with its title bar).</summary>
    public ThemeKind CurrentTheme => _theme.Current;

    /// <summary>Gets the label of the theme switch (names the theme it switches to).</summary>
    public string ThemeToggleText => Text[_theme.Current == ThemeKind.Dark ? Strings.ShellThemeToLight : Strings.ShellThemeToDark];

    /// <summary>Gets the label of the language switch (the other language, named in itself).</summary>
    public string LanguageToggleText => Text[Strings.ShellLanguageOther];

    /// <summary>Gets the status-bar project text.</summary>
    public string ProjectText => Text.Format(Strings.StatusProject, _project?.ProjectName ?? Text[Strings.StatusNoProject]);

    /// <summary>Gets the status-bar frame text: the presented frame (what tagging will use).</summary>
    public string FrameText => Video.PresentedFrame >= 0
        ? Text.Format(Strings.StatusFrame, Video.PresentedFrame.ToString(CultureInfo.InvariantCulture))
        : Text[Strings.StatusFrameNone];

    /// <summary>Gets the status-bar time of the presented frame; UNKNOWN when the video is not CFR.</summary>
    public string TimecodeText
    {
        get
        {
            if (Video.PresentedFrame < 0)
            {
                return Text[Strings.StatusTimecodeNone];
            }

            return Timecode.FrameTime(Video.PresentedFrame, Video.Info) is { } time
                ? Text.Format(Strings.StatusTimecode, Timecode.Format(time))
                : Text[Strings.StatusTimecodeUnknown];
        }
    }

    /// <summary>Gets the status-bar GPU text (placeholder until T15).</summary>
    public string GpuText => Text[Strings.StatusGpu];

    /// <summary>Gets the status-bar player text.</summary>
    public string PlayerText => Text[_simulatedPlayer ? Strings.StatusPlayerSimulated : Strings.StatusPlayerReal];

    /// <summary>Gets the select-workspace command (parameter: <see cref="WorkspaceId"/>).</summary>
    public RelayCommand SelectWorkspaceCommand { get; }

    /// <summary>Gets the theme switch.</summary>
    public RelayCommand ToggleThemeCommand { get; }

    /// <summary>Gets the language switch.</summary>
    public RelayCommand ToggleLanguageCommand { get; }

    /// <summary>Shows workspace <paramref name="id"/>.</summary>
    public void Select(WorkspaceId id)
    {
        if (!Enum.IsDefined(id) || id == _current)
        {
            return;
        }

        if (_current == WorkspaceId.Tag)
        {
            _tagPage.ReleaseAllHeldKeys();
        }

        if (_current == WorkspaceId.Present)
        {
            _presentPage.Deactivate();
        }

        if (_current == WorkspaceId.Calibrate)
        {
            _calibratePage.Deactivate();
        }

        if (_current == WorkspaceId.Analyze)
        {
            _analyzePage.Deactivate();
        }

        _current = id;
        OnPropertyChanged(nameof(Current));
        OnPropertyChanged(nameof(CurrentPage));
        OnPropertyChanged(nameof(PageTitle));
        foreach (var item in Workspaces)
        {
            item.RaiseIsActive();
        }

        if (id == WorkspaceId.Tag)
        {
            _ = _tagPage.ActivateAsync();
        }

        if (id == WorkspaceId.Present)
        {
            _ = _presentPage.ActivateAsync();
        }

        if (id == WorkspaceId.Calibrate)
        {
            _ = _calibratePage.ActivateAsync();
        }

        if (id == WorkspaceId.Analyze)
        {
            _ = _analyzePage.ActivateAsync();
        }

        if (id == WorkspaceId.Import && _pages[WorkspaceId.Import] is ImportPageViewModel { MatchSetup: { } matchSetup })
        {
            // T32 (S1-1): every time the Import page is shown, Match Setup lines up with the project's active match (Tag may have made the placeholder meanwhile).
            _ = matchSetup.RefreshAsync();
        }

        if (id is WorkspaceId.Review or WorkspaceId.Calibrate)
        {
            // Match Setup (Import page) can change the pitch size or the active match without telling anybody: when a page that shows pitch positions is opened the positions are checked again
            // (cheap: a video whose inputs did not change is skipped by its fingerprint).
            _projection.RequestRecompute();
        }

        _reviewPage.SetActive(id == WorkspaceId.Review);
    }

    /// <summary>
    /// Shows the Tag page at <paramref name="frame"/> of <paramref name="videoId"/> (a click on a row or a point of the Analyze page). The video is opened from the project's list when another one
    /// is in the player. Nothing changes (the page stays) when the video is not in the project or its file is missing; the result is false then.
    /// </summary>
    /// <param name="videoId">The video of the event.</param>
    /// <param name="frame">The frame to show.</param>
    /// <returns>True when the Tag page is shown at that video.</returns>
    public async Task<bool> JumpToEventAsync(VideoId videoId, long frame)
    {
        if (!string.Equals(Video.Info?.VideoId, videoId.Hex, StringComparison.Ordinal))
        {
            if (_project?.Videos.FirstOrDefault(v => v.VideoId == videoId) is not { FileFound: true } bound)
            {
                return false;
            }

            await _project.OpenVideoAsync(bound).ConfigureAwait(true);
            if (!string.Equals(Video.Info?.VideoId, videoId.Hex, StringComparison.Ordinal))
            {
                return false;
            }
        }

        Select(WorkspaceId.Tag);
        await Video.GoToFrameAsync(frame).ConfigureAwait(true);
        return true;
    }

    /// <summary>Runs a resolved shell shortcut; returns true when it was handled.</summary>
    public bool Run(ShortcutAction action)
    {
        switch (action.Kind)
        {
            case ShortcutKind.Workspace when action.Workspace is { } id:
                Select(id);
                return true;
            case ShortcutKind.PlayPause:
                Video.TogglePlay();
                return true;
            case ShortcutKind.Consume:
                return true;
            default:
                return false;
        }
    }

    private void OnVideoChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(VideoViewModel.PresentedFrame) or nameof(VideoViewModel.Info) or "" or null)
        {
            OnPropertyChanged(nameof(FrameText));
            OnPropertyChanged(nameof(TimecodeText));
        }
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        _projection.FramesWritten -= OnProjectionFramesWritten;
        _projection.PropertyChanged -= OnProjectionPropertyChanged;
        _projection.Dispose();
        _trackAnalyze.Dispose();
        _reviewPage.Dispose();
        _presentPage.Dispose();
        _analyzePage.Dispose();
        _calibratePage.Dispose();
        _tagPage.Dispose();
    }
}
