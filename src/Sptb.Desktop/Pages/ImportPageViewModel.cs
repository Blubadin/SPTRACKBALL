using System.Globalization;
using Microsoft.Win32;
using Sptb.Desktop.Localization;
using Sptb.Desktop.MatchSetup;
using Sptb.Desktop.Mvvm;
using Sptb.Desktop.Project;
using Sptb.Desktop.Resources;
using Sptb.Desktop.Video;
using Sptb.Media.Ffmpeg;
using Sptb.Media.Playback;

namespace Sptb.Desktop.Pages;

/// <summary>Asks the user for a video file.</summary>
public interface IFilePicker
{
    /// <summary>Shows the dialog; returns the absolute path, or null when cancelled.</summary>
    string? PickVideoFile(string title, string filter);
}

/// <summary><see cref="IFilePicker"/> with the WPF open-file dialog.</summary>
public sealed class WpfFilePicker : IFilePicker
{
    /// <inheritdoc/>
    public string? PickVideoFile(string title, string filter)
    {
        var dialog = new OpenFileDialog { Title = title, Filter = filter, CheckFileExists = true, Multiselect = false };
        return dialog.ShowDialog() == true ? dialog.FileName : null;
    }
}

/// <summary>
/// Import page (F-07 page 1): choose a video file and show what the player read from it. With a <see cref="ProjectViewModel"/> the page also adds the shown video to the
/// open project (T31: the whole file is checked first) and opens the project's bound videos in the player.
/// Every shown value comes from <see cref="VideoInfo"/> or the player itself; nothing is guessed (UNKNOWN when the player does not say).
/// </summary>
public sealed class ImportPageViewModel : LocalizedObject, IDisposable
{
    private const int ShortHashLength = 16;

    private readonly IVideoPlayer _player;
    private readonly IFilePicker _picker;
    private readonly VideoViewModel _video;
    private readonly Func<Exception?>? _libraryCheck;
    private CancellationTokenSource? _opening;
    private string? _path;
    private VideoInfo? _info;
    private bool? _videoIdVerified;
    private double? _progress;
    private string _statusKey = Strings.ImportNoFile;
    private string? _errorDetail;

    /// <summary>Creates the page.</summary>
    /// <param name="player">The player that reads the file.</param>
    /// <param name="picker">The file dialog.</param>
    /// <param name="video">The shared video area that shows the opened file.</param>
    /// <param name="simulatedPlayer">True when the test player is in use (the page says so).</param>
    /// <param name="libraryCheck">
    /// Checks that the video library can be used (the LGPL FFmpeg DLLs: found and not refused by the licence guard); returns the problem or null. Run when the page is
    /// created, so a problem shows at once, and again before every open, so DLLs put in place later work without a restart. Null: no check.
    /// </param>
    /// <param name="project">The project the page adds videos to; null: the page only shows the file (no project section).</param>
    public ImportPageViewModel(IVideoPlayer player, IFilePicker picker, VideoViewModel video, bool simulatedPlayer, Func<Exception?>? libraryCheck = null, ProjectViewModel? project = null, ISavedTeamsStore? savedTeams = null)
    {
        _player = player ?? throw new ArgumentNullException(nameof(player));
        _picker = picker ?? throw new ArgumentNullException(nameof(picker));
        _video = video ?? throw new ArgumentNullException(nameof(video));
        _libraryCheck = libraryCheck;
        Project = project;
        ChooseFileCommand = new AsyncRelayCommand(ChooseFileAsync, ShowFailure, () => !IsBusy && Project is not { IsBusy: true });
        CancelCommand = new RelayCommand(_ => _opening?.Cancel(), _ => IsBusy);
        AddToProjectCommand = new AsyncRelayCommand(AddToProjectAsync, ShowFailure, () => CanAdd);
        ShowSimulatedNote = simulatedPlayer;
        if (project is not null)
        {
            MatchSetup = new MatchSetupViewModel(project, video, savedTeams);
            project.OpenVideoHandler = OpenBoundVideoAsync;
            project.VideoPageBusy = () => IsBusy;
            project.PropertyChanged += (_, _) =>
            {
                RefreshAdd();
                OnPropertyChanged(nameof(CanOpenMatchSetup));
            };
        }

        _ = LibraryReady();
    }

    /// <summary>Gets the player that reads the files (the Present page cuts clips with it).</summary>
    internal IVideoPlayer Player => _player;

    /// <summary>Gets the project section of the page, or null when the page has none.</summary>
    public ProjectViewModel? Project { get; }

    /// <summary>Gets the Match Setup view model when a project section exists, or null.</summary>
    public MatchSetupViewModel? MatchSetup { get; }

    /// <summary>Gets whether the Match Setup sub-tab can be opened (a project is open).</summary>
    public bool CanOpenMatchSetup => Project is { IsOpen: true };

    /// <summary>Gets a value indicating whether the page has a project section.</summary>
    public bool HasProject => Project is not null;

    /// <summary>Gets the command that adds the shown video to the open project (after the whole-file check).</summary>
    public AsyncRelayCommand AddToProjectCommand { get; }

    /// <summary>Gets why the video cannot be added yet (choose a file, open a project, already added, no checker), or an empty text when it can.</summary>
    public string AddHintText
    {
        get
        {
            if (Project is null)
            {
                return string.Empty;
            }

            if (_info is not { } info)
            {
                return Text[Strings.ProjectAddNeedsFile];
            }

            if (!Project.IsOpen)
            {
                return Text[Strings.ProjectAddNeedsProject];
            }

            if (!Project.HasVerifier)
            {
                return Text[Strings.ProjectAddNotAvailable];
            }

            return Project.IsVideoBound(info.VideoId) ? Text[Strings.ProjectAddAlready] : string.Empty;
        }
    }

    /// <summary>Gets the choose-file command.</summary>
    public AsyncRelayCommand ChooseFileCommand { get; }

    /// <summary>Gets the cancel command (while a file is being read).</summary>
    public RelayCommand CancelCommand { get; }

    /// <summary>Gets a value indicating whether the simulated-player note is shown.</summary>
    public bool ShowSimulatedNote { get; }

    /// <summary>Gets a value indicating whether a file is being read.</summary>
    public bool IsBusy => _opening is not null;

    /// <summary>Gets a value indicating whether the player has not reported index progress yet (the bar then runs without a percentage).</summary>
    public bool IsProgressUnknown => IsBusy && _progress is null;

    /// <summary>Gets the frame-index progress in whole percent (0-99 while reading; 100 is never shown before the open has finished), or null.</summary>
    public int? ProgressPercent => IsBusy && _progress is { } p ? (int)Math.Clamp(Math.Floor(p * 100), 0, 99) : null;

    /// <summary>Gets the progress bar value (0-100).</summary>
    public double ProgressValue => ProgressPercent ?? 0;

    /// <summary>Gets the progress line, e.g. "Building the frame index: 42%"; empty when no percentage is known.</summary>
    public string ProgressText => ProgressPercent is { } percent ? Text.Format(Strings.ImportProgress, N(percent)) : string.Empty;

    /// <summary>Gets a value indicating whether file information is shown.</summary>
    public bool HasInfo => _info is not null;

    /// <summary>Gets a value indicating whether the last attempt failed.</summary>
    public bool HasError => _errorDetail is not null;

    /// <summary>Gets the technical detail of the last failure (the exception message, not translated; shown as a second line), or null.</summary>
    public string? ErrorDetail => _errorDetail;

    /// <summary>Gets the status line (translated).</summary>
    public string StatusText => Text[_statusKey];

    /// <summary>Gets the opened file path.</summary>
    public string FileText => _path ?? string.Empty;

    /// <summary>Gets the picture size.</summary>
    public string SizeText => _info is { } i ? Text.Format(Strings.ImportValueSize, N(i.Width), N(i.Height)) : string.Empty;

    /// <summary>Gets the frame rate as a decimal and as the exact fraction.</summary>
    public string FrameRateText => _info is { } i
        ? Text.Format(
            Strings.ImportValueFrameRate,
            ((double)i.FrameRateNumerator / i.FrameRateDenominator).ToString("0.###", CultureInfo.InvariantCulture),
            N(i.FrameRateNumerator),
            N(i.FrameRateDenominator))
        : string.Empty;

    /// <summary>Gets the number of frames.</summary>
    public string FrameCountText => _info is { } i ? Text.Format(Strings.ImportValueFrameCount, N(i.FrameCount)) : string.Empty;

    /// <summary>Gets the duration.</summary>
    public string DurationText => _info is { } i ? Timecode.Format(i.Duration) : string.Empty;

    /// <summary>Gets CFR or VFR.</summary>
    public string RateModeText => _info is { } i ? Text[i.IsConstantFrameRate ? Strings.ImportValueCfr : Strings.ImportValueVfr] : string.Empty;

    /// <summary>Gets the stream time base as the exact fraction of a second (PTS x time base = seconds).</summary>
    public string TimeBaseText => _info is { } i ? Text.Format(Strings.ImportValueTimeBase, N(i.TimeBaseNumerator), N(i.TimeBaseDenominator)) : string.Empty;

    /// <summary>Gets the start of the PTS SHA-256 (the full value is <see cref="PtsHashFull"/>, shown as a tooltip).</summary>
    public string PtsHashText => _info?.PtsSha256 is { } h ? (h.Length > ShortHashLength ? h[..ShortHashLength] + "…" : h) : string.Empty;

    /// <summary>Gets the full PTS SHA-256 (cv-io-v1 §3).</summary>
    public string PtsHashFull => _info?.PtsSha256 ?? string.Empty;

    /// <summary>Gets the video ID (SHA-256 of the file).</summary>
    public string VideoIdText => _info?.VideoId ?? string.Empty;

    /// <summary>Gets whether the video ID is a full hash of the file (true), reused from an earlier open of the unchanged file (false), or UNKNOWN (null).</summary>
    public bool? VideoIdFullyVerified => _videoIdVerified;

    /// <summary>Gets the translated video ID check.</summary>
    public string VideoIdCheckText => _info is null
        ? string.Empty
        : Text[_videoIdVerified switch
        {
            true => Strings.ImportValueVideoIdFull,
            false => Strings.ImportValueVideoIdReused,
            null => Strings.ImportValueVideoIdUnknown,
        }];

    /// <summary>Asks for a file and opens it (not even the dialog when the video library cannot be used).</summary>
    public async Task ChooseFileAsync()
    {
        if (!LibraryReady())
        {
            return;
        }

        var path = _picker.PickVideoFile(Text[Strings.ImportDialogTitle], Text[Strings.ImportDialogFilter]);
        if (path is null)
        {
            return;
        }

        await OpenAsync(path).ConfigureAwait(true);
    }

    /// <summary>
    /// Checks the whole file that is shown (SHA-256 of every byte, every frame counted) and binds it to the open project. The id found must be the id shown on the page,
    /// so the page never binds another file than the one the user looked at.
    /// </summary>
    public async Task AddToProjectAsync()
    {
        if (!CanAdd || Project is null || _path is null || _info is null)
        {
            return;
        }

        await Project.AddVideoAsync(_path, _info.VideoId).ConfigureAwait(true);
        RefreshAdd();
    }

    /// <summary>
    /// Opens a video of the project in the player. When the file at the saved path is another video than the bound one (its id differs), it is not shown: the video area is
    /// cleared and the page says so.
    /// </summary>
    public async Task OpenBoundVideoAsync(BoundVideoViewModel row)
    {
        ArgumentNullException.ThrowIfNull(row);
        if (IsBusy)
        {
            return; // a file is being read: opening another would cancel it
        }

        await OpenAsync(row.PathText).ConfigureAwait(true);

        // Judge only the file that was just opened: when the open failed or was cancelled the page still shows an earlier file (or none).
        if (string.Equals(_path, row.PathText, StringComparison.OrdinalIgnoreCase)
            && _info is { } info && !string.Equals(info.VideoId, row.VideoIdText, StringComparison.Ordinal))
        {
            ShowFailure(
                new InvalidDataException($"The file at the saved path has video id {Short(info.VideoId)}, the project expects {Short(row.VideoIdText)}."),
                Strings.ProjectErrorWrongFile);
        }

        RefreshAdd();
    }

    /// <summary>Opens <paramref name="absolutePath"/> with the player and shows its information.</summary>
    public async Task OpenAsync(string absolutePath)
    {
        if (!LibraryReady())
        {
            return;
        }

        _opening?.Cancel();
        using var cts = new CancellationTokenSource();
        _opening = cts;
        _errorDetail = null;
        _progress = null;
        _statusKey = Strings.ImportOpening;
        Refresh();

        // Progress<T> posts to the UI thread (BeginInvoke); a report that arrives after this open has finished or was replaced is dropped.
        var progress = new Progress<double>(value =>
        {
            if (ReferenceEquals(_opening, cts))
            {
                _progress = value;
                OnPropertyChanged(nameof(IsProgressUnknown));
                OnPropertyChanged(nameof(ProgressPercent));
                OnPropertyChanged(nameof(ProgressValue));
                OnPropertyChanged(nameof(ProgressText));
            }
        });

        try
        {
            var info = await _player.OpenAsync(absolutePath, progress, cts.Token).ConfigureAwait(true);
            _path = absolutePath;
            _info = info;
            _videoIdVerified = PlayerDiagnostics.For(_player)?.VideoIdFullyVerified;
            _statusKey = Strings.ImportOpened;
            await _video.OnOpenedAsync(info).ConfigureAwait(true);
        }
        catch (OperationCanceledException)
        {
            _statusKey = Strings.ImportCancelled;
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            // UI boundary: whatever the player throws (decoder, I/O, format, rotation, missing DLL...) is shown, never lost.
            ShowFailure(error);
        }
        finally
        {
            if (ReferenceEquals(_opening, cts))
            {
                _opening = null;
            }

            _progress = null;
            Refresh();
        }
    }

    /// <summary>The message for a failure: missing or refused FFmpeg DLLs get their own clear text; everything else the general one.</summary>
    private static string FailureKey(Exception error) => error switch
    {
        FfmpegLicenseException => Strings.ImportLibraryRefused,
        DllNotFoundException => Strings.ImportLibraryMissing,
        _ => Strings.ImportFailed,
    };

    private static string N(long value) => value.ToString(CultureInfo.InvariantCulture);

    private static string Short(string id) => id.Length > ShortHashLength ? id[..ShortHashLength] + "…" : id;

    private bool CanAdd => Project is { CanAddVideo: true } project && !IsBusy && _info is { } info && !project.IsVideoBound(info.VideoId);

    private void RefreshAdd()
    {
        OnPropertyChanged(nameof(AddHintText));
        AddToProjectCommand.RaiseCanExecuteChanged();
        ChooseFileCommand.RaiseCanExecuteChanged();
    }

    /// <summary>Runs the library check; on a problem shows it (missing or refused) and returns false.</summary>
    private bool LibraryReady()
    {
        Exception? problem;
        try
        {
            problem = _libraryCheck?.Invoke();
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            problem = error; // UI boundary: a failing check is a problem to show, not a crash
        }

        if (problem is null)
        {
            return true;
        }

        ShowFailure(problem, problem is FfmpegLicenseException ? Strings.ImportLibraryRefused : Strings.ImportLibraryMissing);
        return false;
    }

    private void ShowFailure(Exception error) => ShowFailure(error, FailureKey(error));

    private void ShowFailure(Exception error, string key)
    {
        _errorDetail = error.Message;
        _statusKey = key;
        _path = null;
        _info = null;
        _videoIdVerified = null;
        _video.Clear();
        Refresh();
    }

    private void Refresh()
    {
        OnPropertyChanged(string.Empty);
        ChooseFileCommand.RaiseCanExecuteChanged();
        CancelCommand.RaiseCanExecuteChanged();
        AddToProjectCommand.RaiseCanExecuteChanged();
        Project?.NotifyVideoPageChanged();
    }

    /// <inheritdoc/>
    public void Dispose() => MatchSetup?.Dispose();
}
