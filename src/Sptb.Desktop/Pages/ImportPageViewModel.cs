using System.Globalization;
using Microsoft.Win32;
using Sptb.Desktop.Localization;
using Sptb.Desktop.Mvvm;
using Sptb.Desktop.Resources;
using Sptb.Desktop.Video;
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
/// Import page (F-07 page 1): choose a video file and show what the player read from it. Nothing is saved: adding the video to a project is T06.
/// Every shown value comes from <see cref="VideoInfo"/>; nothing is guessed.
/// </summary>
public sealed class ImportPageViewModel : LocalizedObject
{
    private readonly IVideoPlayer _player;
    private readonly IFilePicker _picker;
    private readonly VideoViewModel _video;
    private CancellationTokenSource? _opening;
    private string? _path;
    private VideoInfo? _info;
    private string _statusKey = Strings.ImportNoFile;
    private string? _errorDetail;

    /// <summary>Creates the page.</summary>
    /// <param name="player">The player that reads the file.</param>
    /// <param name="picker">The file dialog.</param>
    /// <param name="video">The shared video area that shows the opened file.</param>
    /// <param name="simulatedPlayer">True while the test player stands in for T05m (the page says so).</param>
    public ImportPageViewModel(IVideoPlayer player, IFilePicker picker, VideoViewModel video, bool simulatedPlayer)
    {
        _player = player ?? throw new ArgumentNullException(nameof(player));
        _picker = picker ?? throw new ArgumentNullException(nameof(picker));
        _video = video ?? throw new ArgumentNullException(nameof(video));
        ShowSimulatedNote = simulatedPlayer;
        ChooseFileCommand = new AsyncRelayCommand(ChooseFileAsync, ShowFailure, () => !IsBusy);
        CancelCommand = new RelayCommand(_ => _opening?.Cancel(), _ => IsBusy);
    }

    /// <summary>Gets the choose-file command.</summary>
    public AsyncRelayCommand ChooseFileCommand { get; }

    /// <summary>Gets the cancel command (while a file is being read).</summary>
    public RelayCommand CancelCommand { get; }

    /// <summary>Gets a value indicating whether the simulated-player note is shown.</summary>
    public bool ShowSimulatedNote { get; }

    /// <summary>Gets a value indicating whether a file is being read.</summary>
    public bool IsBusy => _opening is not null;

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

    /// <summary>Gets the video ID (SHA-256 of the file).</summary>
    public string VideoIdText => _info?.VideoId ?? string.Empty;

    /// <summary>Asks for a file and opens it.</summary>
    public async Task ChooseFileAsync()
    {
        var path = _picker.PickVideoFile(Text[Strings.ImportDialogTitle], Text[Strings.ImportDialogFilter]);
        if (path is null)
        {
            return;
        }

        await OpenAsync(path).ConfigureAwait(true);
    }

    /// <summary>Opens <paramref name="absolutePath"/> with the player and shows its information.</summary>
    public async Task OpenAsync(string absolutePath)
    {
        _opening?.Cancel();
        using var cts = new CancellationTokenSource();
        _opening = cts;
        _errorDetail = null;
        _statusKey = Strings.ImportOpening;
        Refresh();
        try
        {
            // After the T00 v1.1 merge: pass an IProgress<double> here and show the index-build percentage (follow-up, see handoff).
            var info = await _player.OpenAsync(absolutePath, cts.Token).ConfigureAwait(true);
            _path = absolutePath;
            _info = info;
            _statusKey = Strings.ImportOpened;
            await _video.OnOpenedAsync(info).ConfigureAwait(true);
        }
        catch (OperationCanceledException)
        {
            _statusKey = Strings.ImportCancelled;
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            // UI boundary: whatever the player throws (decoder, I/O, format, rotation...) is shown, never lost.
            ShowFailure(error);
        }
        finally
        {
            if (ReferenceEquals(_opening, cts))
            {
                _opening = null;
            }

            Refresh();
        }
    }

    private void ShowFailure(Exception error)
    {
        _errorDetail = error.Message;
        _statusKey = Strings.ImportFailed;
        _path = null;
        _info = null;
        _video.Clear();
        Refresh();
    }

    private static string N(long value) => value.ToString(CultureInfo.InvariantCulture);

    private void Refresh()
    {
        OnPropertyChanged(string.Empty);
        ChooseFileCommand.RaiseCanExecuteChanged();
        CancelCommand.RaiseCanExecuteChanged();
    }
}
