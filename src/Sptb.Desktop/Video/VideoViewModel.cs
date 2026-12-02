using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Sptb.Desktop.Localization;
using Sptb.Desktop.Mvvm;
using Sptb.Desktop.Resources;
using Sptb.Media.Playback;

namespace Sptb.Desktop.Video;

/// <summary>A playback speed choice.</summary>
/// <param name="Value">Speed multiplier.</param>
/// <param name="Text">Shown text, e.g. <c>0.5×</c> (a number and a symbol, the same in every language).</param>
public sealed record SpeedOption(double Value, string Text);

/// <summary>
/// State of the video area shared by the Tag and Review Tracks pages (one player, one picture). Frames arrive on the player's background thread: the handler only copies
/// them (<see cref="FrameMailbox"/>) and queues a paint with BeginInvoke; the paint writes the <see cref="WriteableBitmap"/> on the UI thread and only then sets
/// <see cref="PresentedFrame"/>. Tagging (T08) must read <see cref="PresentedFrame"/>, never <see cref="IVideoPlayer.CurrentFrame"/> (contract review R1).
/// </summary>
public sealed class VideoViewModel : LocalizedObject, IDisposable
{
    /// <summary>Glyph of the play icon (Segoe Fluent Icons / MDL2 Play).</summary>
    public const string PlayGlyph = "";

    /// <summary>Glyph of the pause icon (Segoe Fluent Icons / MDL2 Pause).</summary>
    public const string PauseGlyph = "";

    private static readonly double[] SpeedValues = [0.25, 0.5, 1.0, 1.5, 2.0];
    private readonly IVideoPlayer _player;
    private readonly IUiDispatcher _ui;
    private readonly Func<VideoInfo, IReadOnlyList<OverlayBox>>? _overlays;
    private readonly FrameMailbox _mailbox = new();
    private int _paintQueued;
    private WriteableBitmap? _bitmap;
    private long _presentedFrame = -1;
    private VideoInfo? _info;
    private bool _isPlaying;
    private string _frameInput = string.Empty;
    private (string Key, long Max)? _inputError;
    private SpeedOption _selectedSpeed;
    private bool _disposed;

    /// <summary>Creates the view model and starts listening to <paramref name="player"/>.</summary>
    /// <param name="player">The player (the test player until T05m is merged).</param>
    /// <param name="ui">Queues the paints on the UI thread.</param>
    /// <param name="overlays">Overlay boxes to show for an opened video (the test player's marker boxes; T18 brings real tracks).</param>
    public VideoViewModel(IVideoPlayer player, IUiDispatcher ui, Func<VideoInfo, IReadOnlyList<OverlayBox>>? overlays = null)
    {
        _player = player ?? throw new ArgumentNullException(nameof(player));
        _ui = ui ?? throw new ArgumentNullException(nameof(ui));
        _overlays = overlays;
        Speeds = [.. SpeedValues.Select(v => new SpeedOption(v, string.Create(CultureInfo.InvariantCulture, $"{v:0.##}×")))];
        _selectedSpeed = Speeds[2];
        PlayPauseCommand = new RelayCommand(_ => TogglePlay(), _ => HasVideo);
        StepBackCommand = new RelayCommand(_ => _ = StepAsync(-1), _ => HasVideo);
        StepForwardCommand = new RelayCommand(_ => _ = StepAsync(1), _ => HasVideo);
        StepBack10Command = new RelayCommand(_ => _ = StepAsync(-10), _ => HasVideo);
        StepForward10Command = new RelayCommand(_ => _ = StepAsync(10), _ => HasVideo);
        GoToFrameCommand = new RelayCommand(_ => _ = GoToTypedFrameAsync(), _ => HasVideo);
        _player.FrameShown += OnFrameShown;
    }

    /// <summary>Gets the picture last painted (null before the first frame).</summary>
    public ImageSource? Frame => _bitmap;

    /// <summary>Gets the frame index of the picture that was last painted on the UI thread; -1 before the first paint (UNKNOWN).</summary>
    public long PresentedFrame
    {
        get => _presentedFrame;
        private set
        {
            if (SetProperty(ref _presentedFrame, value))
            {
                OnPropertyChanged(nameof(FrameText));
            }
        }
    }

    /// <summary>Gets the opened video, or null.</summary>
    public VideoInfo? Info => _info;

    /// <summary>Gets a value indicating whether a video is open.</summary>
    public bool HasVideo => _info is not null;

    /// <summary>Gets the width of the source frame in pixels (0 when unknown).</summary>
    public int SourceWidth => _bitmap?.PixelWidth ?? _info?.Width ?? 0;

    /// <summary>Gets the height of the source frame in pixels (0 when unknown).</summary>
    public int SourceHeight => _bitmap?.PixelHeight ?? _info?.Height ?? 0;

    /// <summary>Gets a value indicating whether the player is playing.</summary>
    public bool IsPlaying
    {
        get => _isPlaying;
        private set
        {
            if (SetProperty(ref _isPlaying, value))
            {
                OnPropertyChanged(nameof(PlayPauseGlyph));
                OnPropertyChanged(nameof(PlayPauseText));
            }
        }
    }

    /// <summary>Gets the glyph of the play/pause button.</summary>
    public string PlayPauseGlyph => IsPlaying ? PauseGlyph : PlayGlyph;

    /// <summary>Gets the name and tooltip of the play/pause button.</summary>
    public string PlayPauseText => Text[IsPlaying ? Strings.VideoPause : Strings.VideoPlay];

    /// <summary>Gets the message shown over the video area when there is no picture (empty otherwise).</summary>
    public string Message => HasVideo ? string.Empty : Text[Strings.VideoNoVideo];

    /// <summary>Gets the "Frame n / count" text of the presented frame.</summary>
    public string FrameText => HasVideo && PresentedFrame >= 0
        ? Text.Format(Strings.VideoFrameShown, PresentedFrame.ToString(CultureInfo.InvariantCulture), _info!.FrameCount.ToString(CultureInfo.InvariantCulture))
        : string.Empty;

    /// <summary>Gets or sets the frame number typed by the user.</summary>
    public string FrameInput
    {
        get => _frameInput;
        set => SetProperty(ref _frameInput, value ?? string.Empty);
    }

    /// <summary>Gets the message for a typed frame number that cannot be shown, or null.</summary>
    public string? InputError => _inputError is { } e ? Text.Format(e.Key, e.Max.ToString(CultureInfo.InvariantCulture)) : null;

    /// <summary>Gets the speed choices.</summary>
    public IReadOnlyList<SpeedOption> Speeds { get; }

    /// <summary>Gets or sets the playback speed.</summary>
    public SpeedOption SelectedSpeed
    {
        get => _selectedSpeed;
        set
        {
            if (value is not null && SetProperty(ref _selectedSpeed, value))
            {
                _player.Speed = value.Value;
            }
        }
    }

    /// <summary>Gets the boxes drawn over the video, in source pixels.</summary>
    public ObservableCollection<OverlayBox> Overlays { get; } = [];

    /// <summary>Gets the play/pause command (also Space).</summary>
    public RelayCommand PlayPauseCommand { get; }

    /// <summary>Gets the one-frame-back command.</summary>
    public RelayCommand StepBackCommand { get; }

    /// <summary>Gets the one-frame-forward command.</summary>
    public RelayCommand StepForwardCommand { get; }

    /// <summary>Gets the ten-frames-back command.</summary>
    public RelayCommand StepBack10Command { get; }

    /// <summary>Gets the ten-frames-forward command.</summary>
    public RelayCommand StepForward10Command { get; }

    /// <summary>Gets the go-to-typed-frame command.</summary>
    public RelayCommand GoToFrameCommand { get; }

    /// <summary>Takes a newly opened video and shows its first frame.</summary>
    public async Task OnOpenedAsync(VideoInfo info)
    {
        ArgumentNullException.ThrowIfNull(info);
        _info = info;
        _inputError = null;
        Overlays.Clear();
        foreach (var box in _overlays?.Invoke(info) ?? [])
        {
            Overlays.Add(box);
        }

        OnPropertyChanged(string.Empty);
        RaiseCommands();
        await GoToFrameAsync(0).ConfigureAwait(true);
    }

    /// <summary>Moves by <paramref name="delta"/> frames from the decoder's frame, stopping at the first and last frame. Pauses first.</summary>
    public Task StepAsync(int delta)
    {
        if (_info is not { } info)
        {
            return Task.CompletedTask;
        }

        var from = Math.Max(0, _player.CurrentFrame);
        var target = Math.Clamp(from + delta, 0, info.FrameCount - 1);
        return GoToFrameAsync(target);
    }

    /// <summary>Shows exactly <paramref name="frame"/> (ignored when outside the video).</summary>
    public async Task GoToFrameAsync(long frame)
    {
        if (_info is not { } info || frame < 0 || frame >= info.FrameCount)
        {
            return;
        }

        if (_player.IsPlaying)
        {
            _player.Pause();
            IsPlaying = false;
        }

        try
        {
            await _player.SeekAsync(frame, CancellationToken.None).ConfigureAwait(true);
        }
        catch (OperationCanceledException)
        {
            // superseded by a newer seek (IVideoPlayer v1.1 rule): the newer one shows its frame
        }
    }

    /// <summary>Shows the frame typed into <see cref="FrameInput"/>, or sets <see cref="InputError"/>.</summary>
    public Task GoToTypedFrameAsync()
    {
        if (_info is not { } info)
        {
            return Task.CompletedTask;
        }

        if (!long.TryParse(FrameInput.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var frame) || frame >= info.FrameCount)
        {
            _inputError = (Strings.VideoBadFrame, info.FrameCount - 1);
            OnPropertyChanged(nameof(InputError));
            return Task.CompletedTask;
        }

        _inputError = null;
        OnPropertyChanged(nameof(InputError));
        return GoToFrameAsync(frame);
    }

    /// <summary>Plays or pauses.</summary>
    public void TogglePlay()
    {
        if (!HasVideo)
        {
            return;
        }

        if (_player.IsPlaying)
        {
            _player.Pause();
        }
        else
        {
            _player.Play();
        }

        // After the T00 v1.1 merge this follows IVideoPlayer.PlaybackStateChanged; until then the state is read back here and on every paint.
        IsPlaying = _player.IsPlaying;
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _player.FrameShown -= OnFrameShown;
    }

    private void OnFrameShown(object? sender, FrameShownEventArgs e)
    {
        // Background thread: copy now (the buffer is only valid during this call), never wait for the UI thread.
        _mailbox.Post(e);
        if (Interlocked.Exchange(ref _paintQueued, 1) == 0)
        {
            _ui.Post(Paint);
        }
    }

    private void Paint()
    {
        Volatile.Write(ref _paintQueued, 0);
        var frame = _mailbox.TryTake();
        if (frame is null || _disposed)
        {
            return;
        }

        try
        {
            var sizeChanged = _bitmap is null || _bitmap.PixelWidth != frame.Width || _bitmap.PixelHeight != frame.Height;
            if (sizeChanged)
            {
                _bitmap = new WriteableBitmap(frame.Width, frame.Height, 96, 96, PixelFormats.Bgra32, null);
            }

            _bitmap!.WritePixels(new Int32Rect(0, 0, frame.Width, frame.Height), frame.Pixels, frame.Stride, 0);
            if (sizeChanged)
            {
                OnPropertyChanged(nameof(Frame));
                OnPropertyChanged(nameof(SourceWidth));
                OnPropertyChanged(nameof(SourceHeight));
            }

            PresentedFrame = frame.Index;
            IsPlaying = _player.IsPlaying;
        }
        finally
        {
            _mailbox.Return(frame);
        }
    }

    private void RaiseCommands()
    {
        foreach (var command in new[] { PlayPauseCommand, StepBackCommand, StepForwardCommand, StepBack10Command, StepForward10Command, GoToFrameCommand })
        {
            command.RaiseCanExecuteChanged();
        }
    }
}
