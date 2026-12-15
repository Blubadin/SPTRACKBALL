using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Sptb.Desktop.Localization;
using Sptb.Desktop.MatchSetup;
using Sptb.Desktop.Mvvm;
using Sptb.Desktop.Resources;
using Sptb.Domain;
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
/// Every player failure is caught here and shown (<see cref="ErrorText"/> + <see cref="ErrorDetail"/>); nothing is lost in a discarded task.
/// </summary>
public sealed class VideoViewModel : LocalizedObject, IDisposable
{
    /// <summary>Glyph of the play icon (Segoe Fluent Icons / MDL2 Play).</summary>
    public const string PlayGlyph = "";

    /// <summary>Glyph of the pause icon (Segoe Fluent Icons / MDL2 Pause).</summary>
    public const string PauseGlyph = "";

    private static readonly double[] SpeedValues = [0.25, 0.5, 1.0, 1.5, 2.0];
    private readonly IVideoPlayer _player;
    private readonly IPlayerDiagnostics? _diagnostics;
    private readonly IUiDispatcher _ui;
    private readonly Func<VideoInfo, IReadOnlyList<OverlayBox>>? _overlays;
    private readonly List<OverlayBox> _baseOverlays = [];
    private readonly List<OverlayBox> _trackOverlays = [];
    private BallOverlay _ballOverlay = BallOverlay.Empty;
    private readonly FrameMailbox _mailbox = new();
    private int _paintQueued;
    private WriteableBitmap? _bitmap;
    private long _presentedFrame = -1;
    private long? _pendingTarget;
    private VideoInfo? _info;
    private bool _isPlaying;
    private bool _reachedEnd;
    private string _frameInput = string.Empty;
    private (string Key, long Max)? _inputError;
    private string? _errorDetail;
    private SpeedOption _selectedSpeed;
    private bool _isEyedropperActive;
    private bool _disposed;

    /// <summary>Creates the view model and starts listening to <paramref name="player"/>.</summary>
    /// <param name="player">The player (the real <see cref="FfmpegVideoPlayer"/> in the app, the test player in tests).</param>
    /// <param name="ui">Queues the paints and the playback-state changes on the UI thread.</param>
    /// <param name="overlays">Overlay boxes to show for an opened video (the test player's marker boxes; T18 brings real tracks).</param>
    public VideoViewModel(IVideoPlayer player, IUiDispatcher ui, Func<VideoInfo, IReadOnlyList<OverlayBox>>? overlays = null)
    {
        _player = player ?? throw new ArgumentNullException(nameof(player));
        _diagnostics = PlayerDiagnostics.For(player);
        _ui = ui ?? throw new ArgumentNullException(nameof(ui));
        _overlays = overlays;
        Speeds = [.. SpeedValues.Select(v => new SpeedOption(v, string.Create(CultureInfo.InvariantCulture, $"{v:0.##}×")))];
        _selectedSpeed = Speeds[2];

        // The step/go tasks are discarded here on purpose: StepAsync and GoToFrameAsync catch every failure themselves and show it.
        PlayPauseCommand = new RelayCommand(_ => TogglePlay(), _ => HasVideo);
        StepBackCommand = new RelayCommand(_ => _ = StepAsync(-1), _ => HasVideo);
        StepForwardCommand = new RelayCommand(_ => _ = StepAsync(1), _ => HasVideo);
        StepBack10Command = new RelayCommand(_ => _ = StepAsync(-10), _ => HasVideo);
        StepForward10Command = new RelayCommand(_ => _ = StepAsync(10), _ => HasVideo);
        GoToFrameCommand = new RelayCommand(_ => _ = GoToTypedFrameAsync(), _ => HasVideo);
        _player.FrameShown += OnFrameShown;
        _player.PlaybackStateChanged += OnPlaybackStateChanged;
    }

    /// <summary>Gets the picture last painted (null before the first frame).</summary>
    public ImageSource? Frame => _bitmap;

    /// <summary>
    /// Gets the frame index of the picture that was last painted; -1 before the first paint (UNKNOWN). It is set on the UI thread right after
    /// <see cref="WriteableBitmap.WritePixels(Int32Rect, Array, int, int)"/>, i.e. about one vsync before WPF composes that picture on the monitor.
    /// </summary>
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

    /// <summary>
    /// Gets a value indicating whether the player is playing. It follows <see cref="IVideoPlayer.PlaybackStateChanged"/> (queued to the UI thread), never a read of
    /// <see cref="IVideoPlayer.IsPlaying"/>, so the button always shows the state the player last announced.
    /// </summary>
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

    /// <summary>Gets a value indicating whether playback last stopped because the last frame was shown (cleared by the next play or frame request).</summary>
    public bool ReachedEnd
    {
        get => _reachedEnd;
        private set => SetProperty(ref _reachedEnd, value);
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

    /// <summary>Gets the translated message of the last player failure, or null.</summary>
    public string? ErrorText => _errorDetail is null ? null : Text[Strings.VideoError];

    /// <summary>Gets the technical detail of the last player failure (the exception message, not translated), or null.</summary>
    public string? ErrorDetail => _errorDetail;

    /// <summary>Gets the speed choices.</summary>
    public IReadOnlyList<SpeedOption> Speeds { get; }

    /// <summary>Gets or sets the playback speed. Chosen before a video is open, it is applied when one opens (the player refuses it before).</summary>
    public SpeedOption SelectedSpeed
    {
        get => _selectedSpeed;
        set
        {
            if (value is not null && SetProperty(ref _selectedSpeed, value) && HasVideo)
            {
                Guard(() => _player.Speed = value.Value);
            }
        }
    }

    /// <summary>Gets the boxes drawn over the video, in source pixels.</summary>
    /// <summary>Gets the current frame's ball overlay (marker + broken trail); <see cref="BallOverlay.Empty"/> when UNKNOWN.</summary>
    public BallOverlay BallOverlay => _ballOverlay;

    /// <summary>Gets the overlay boxes drawn over the video.</summary>
    public ObservableCollection<OverlayBox> Overlays { get; } = [];

    /// <summary>Gets the UI dispatcher used to marshal background updates.</summary>
    internal IUiDispatcher UiDispatcher => _ui;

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

    /// <summary>Takes a newly opened video, applies the chosen speed and shows its first frame.</summary>
    public async Task OnOpenedAsync(VideoInfo info)
    {
        ArgumentNullException.ThrowIfNull(info);
        _info = info;
        _inputError = null;
        _errorDetail = null;
        _pendingTarget = null;
        _reachedEnd = false;
        _baseOverlays.Clear();
        _baseOverlays.AddRange(_overlays?.Invoke(info) ?? []);
        _trackOverlays.Clear();
        RebuildOverlays();

        OnPropertyChanged(string.Empty);
        RaiseCommands();
        Guard(() => _player.Speed = _selectedSpeed.Value);
        await GoToFrameAsync(0).ConfigureAwait(true);
    }

    /// <summary>Forgets the video (after a failed open, so an old picture never stands for a file that did not open).</summary>
    public void Clear()
    {
        _info = null;
        _bitmap = null;
        _pendingTarget = null;
        _inputError = null;
        _baseOverlays.Clear();
        _trackOverlays.Clear();
        _ballOverlay = BallOverlay.Empty;
        Overlays.Clear();
        PresentedFrame = -1;
        IsPlaying = false;
        ReachedEnd = false;
        OnPropertyChanged(string.Empty);
        RaiseCommands();
    }

    /// <summary>Replaces the dynamic track overlays drawn over the presented frame (used by Review Tracks).</summary>
    public void SetTrackOverlays(IReadOnlyList<OverlayBox> boxes)
    {
        ArgumentNullException.ThrowIfNull(boxes);
        _trackOverlays.Clear();
        _trackOverlays.AddRange(boxes);
        RebuildOverlays();
    }

    /// <summary>Sets the ball overlay for the presented frame.</summary>
    public void SetBallOverlay(BallOverlay overlay)
    {
        ArgumentNullException.ThrowIfNull(overlay);
        if (Equals(_ballOverlay, overlay))
        {
            return;
        }

        _ballOverlay = overlay;
        OnPropertyChanged(nameof(BallOverlay));
    }

    /// <summary>Clears the ball overlay.</summary>
    public void ClearBallOverlay() => SetBallOverlay(BallOverlay.Empty);

    /// <summary>Clears dynamic track overlays, leaving only any base overlays (e.g. simulated player markers).</summary>
    public void ClearTrackOverlays()
    {
        _ballOverlay = BallOverlay.Empty;
        OnPropertyChanged(nameof(BallOverlay));
        if (_trackOverlays.Count == 0)
        {
            return;
        }

        _trackOverlays.Clear();
        RebuildOverlays();
    }

    private void RebuildOverlays()
    {
        Overlays.Clear();
        foreach (var box in _baseOverlays)
        {
            Overlays.Add(box);
        }

        foreach (var box in _trackOverlays)
        {
            Overlays.Add(box);
        }
    }

    /// <summary>
    /// Moves by <paramref name="delta"/> frames, stopping at the first and last frame. Steps from the frame still on its way (a step requested but not painted yet),
    /// else from the presented frame, so quick repeated clicks add up. The player pauses first (IVideoPlayer v1.1). When nothing is on its way and the player is on
    /// the presented frame, the step goes through <see cref="IVideoPlayer.StepAsync"/>, so the real player keeps the frames before a backward step in its cache.
    /// </summary>
    public Task StepAsync(int delta)
    {
        if (_info is not { } info)
        {
            return Task.CompletedTask;
        }

        var from = _pendingTarget ?? (PresentedFrame >= 0 ? PresentedFrame : Math.Max(0, _player.CurrentFrame));
        var target = Math.Clamp(from + delta, 0, info.FrameCount - 1);
        if (_pendingTarget is null && target != from && _player.CurrentFrame == from)
        {
            var step = (int)(target - from);
            return ShowAsync(target, () => _player.StepAsync(step, CancellationToken.None));
        }

        return GoToFrameAsync(target);
    }

    /// <summary>Shows exactly <paramref name="frame"/> (ignored when outside the video). Never throws: a failure is shown in <see cref="ErrorText"/>.</summary>
    public Task GoToFrameAsync(long frame)
    {
        if (_info is not { } info || frame < 0 || frame >= info.FrameCount)
        {
            return Task.CompletedTask;
        }

        return ShowAsync(frame, () => _player.SeekAsync(frame, CancellationToken.None));
    }

    private async Task ShowAsync(long frame, Func<Task> request)
    {
        _pendingTarget = frame;
        ReachedEnd = false;
        try
        {
            // Seek/Step while playing pause the player first; the pause arrives through PlaybackStateChanged.
            await request().ConfigureAwait(true);
            SetError(null);
        }
        catch (OperationCanceledException)
        {
            // superseded by a newer seek (IVideoPlayer v1.1 rule): the newer one shows its frame
            ClearPending(frame);
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            // UI boundary: any player failure is shown, never lost.
            ClearPending(frame);
            SetError(error);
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

        _pendingTarget = null;

        // The player decides (it knows whether it is playing right now); the button follows its PlaybackStateChanged event, not a read-back here.
        Guard(() =>
        {
            if (_player.IsPlaying)
            {
                _player.Pause();
            }
            else
            {
                _player.Play();
            }
        });
    }

    /// <summary>Pauses playback if currently playing (used when Mini-pitch opens on a ✔ button).</summary>
    public void Pause()
    {
        if (!HasVideo)
        {
            return;
        }

        _pendingTarget = null;
        Guard(() =>
        {
            if (_player.IsPlaying)
            {
                _player.Pause();
            }
        });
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
        _player.PlaybackStateChanged -= OnPlaybackStateChanged;
    }

    private void OnPlaybackStateChanged(object? sender, PlaybackStateChangedEventArgs e)
    {
        // Raised on the caller thread (Play/Pause) or the playback thread (end, failure): queue it, never wait for the UI thread.
        var isPlaying = e.IsPlaying;
        var reachedEnd = e.ReachedEnd;
        _ui.Post(() => ApplyPlaybackState(isPlaying, reachedEnd));
    }

    private void ApplyPlaybackState(bool isPlaying, bool reachedEnd)
    {
        if (_disposed || _info is null)
        {
            return; // a late change of a video that is no longer open
        }

        IsPlaying = isPlaying;
        ReachedEnd = !isPlaying && reachedEnd;
        if (!isPlaying && _diagnostics?.LastPlaybackError is { } error)
        {
            SetError(error); // decode failure or a throwing frame handler stopped playback
        }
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
        if (frame is null)
        {
            return;
        }

        try
        {
            if (_disposed || _info is null)
            {
                return; // a late frame of a video that is no longer open
            }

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
            ClearPending(frame.Index);
        }
        finally
        {
            _mailbox.Return(frame);
        }
    }

    private void ClearPending(long frame)
    {
        if (_pendingTarget == frame)
        {
            _pendingTarget = null;
        }
    }

    /// <summary>Gets or sets a value indicating whether clicking the video frame samples a 5×5 average RGB colour.</summary>
    public bool IsEyedropperActive
    {
        get => _isEyedropperActive;
        set => SetProperty(ref _isEyedropperActive, value);
    }

    /// <summary>Raised when a click on the presented frame samples a colour while <see cref="IsEyedropperActive"/> is true.</summary>
    public event Action<Rgb>? ColorSampled;

    /// <summary>Samples the 5×5 average RGB from the currently presented frame at source pixel (<paramref name="sourceX"/>, <paramref name="sourceY"/>), or null when unavailable/outside.</summary>
    public Rgb? TrySamplePresentedColor(double sourceX, double sourceY)
    {
        if (_bitmap is null || !double.IsFinite(sourceX) || !double.IsFinite(sourceY) || sourceX < 0 || sourceY < 0)
        {
            return null;
        }

        var cx = (int)Math.Floor(sourceX);
        var cy = (int)Math.Floor(sourceY);
        var width = _bitmap.PixelWidth;
        var height = _bitmap.PixelHeight;
        if (cx < 0 || cx >= width || cy < 0 || cy >= height)
        {
            return null;
        }

        const int radius = 2;
        var minX = Math.Max(0, cx - radius);
        var maxX = Math.Min(width - 1, cx + radius);
        var minY = Math.Max(0, cy - radius);
        var maxY = Math.Min(height - 1, cy + radius);
        var rectW = maxX - minX + 1;
        var rectH = maxY - minY + 1;
        var stride = rectW * 4;
        var buffer = new byte[stride * rectH];
        _bitmap.CopyPixels(new Int32Rect(minX, minY, rectW, rectH), buffer, stride, 0);
        return FrameEyedropper.SampleAverage5x5(buffer, rectW, rectH, stride, cx - minX, cy - minY);
    }

    /// <summary>Handles a frame click at source pixel (<paramref name="sourceX"/>, <paramref name="sourceY"/>) when the eyedropper is active.</summary>
    public bool HandleFrameClick(double sourceX, double sourceY)
    {
        if (!IsEyedropperActive)
        {
            return false;
        }

        var sampled = TrySamplePresentedColor(sourceX, sourceY);
        if (sampled is not { } rgb)
        {
            return false;
        }

        ColorSampled?.Invoke(rgb);
        IsEyedropperActive = false;
        return true;
    }

    private void Guard(Action action)
    {
        try
        {
            action();
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            // UI boundary: any player failure is shown, never lost.
            SetError(error);
        }
    }

    private void SetError(Exception? error)
    {
        var detail = error?.Message;
        if (detail == _errorDetail)
        {
            return;
        }

        _errorDetail = detail;
        OnPropertyChanged(nameof(ErrorText));
        OnPropertyChanged(nameof(ErrorDetail));
    }

    private void RaiseCommands()
    {
        foreach (var command in new[] { PlayPauseCommand, StepBackCommand, StepForwardCommand, StepBack10Command, StepForward10Command, GoToFrameCommand })
        {
            command.RaiseCanExecuteChanged();
        }
    }
}
