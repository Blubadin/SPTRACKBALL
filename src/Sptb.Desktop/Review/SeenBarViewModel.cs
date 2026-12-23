using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using Sptb.Analytics.Tracking;
using Sptb.Desktop.Localization;
using Sptb.Desktop.Mvvm;
using Sptb.Desktop.Pages;
using Sptb.Desktop.Resources;
using Sptb.Desktop.Video;
using Sptb.Domain;
using Sptb.Media.Playback;
using Sptb.Storage;

namespace Sptb.Desktop.Review;

/// <summary>
/// The "seen" bars of the Review Tracks page (T39): for the page of video that holds the frame on screen, where each track was seen, filled in, missing or unknown, or edited by a person, with the numbers of the
/// selected track and jumping to its gaps. Points are read one page at a time with <see cref="ISeenBarSource.ListTrackPointsInRange"/> on a worker thread; only the result is set on the UI thread. One read runs
/// at a time and only the newest waiting page is kept. A result that no longer belongs to what is shown (other video or project, the tracks changed, the page was left) is never shown.
/// Everything here is called on the UI thread.
/// </summary>
public sealed class SeenBarViewModel : LocalizedObject, IDisposable
{
    private const int FramesPerPageWithoutRate = 1500;
    private const int SecondsPerPage = 60;
    private const int MaxCachedPages = 8;

    private readonly VideoViewModel _video;
    private readonly MiniMapViewModel _map;
    private readonly Func<ProjectStore?> _store;
    private readonly LinkedList<Page> _cache = new();

    private object? _sourceKey;
    private ISeenBarSource? _source;
    private string? _videoKey;
    private VideoId _videoId;
    private int _generation;
    private TrackData? _data;
    private Page? _shown;
    private long _currentPage = -1;
    private long _currentEnd = -1;
    private long? _pendingJump;
    private long _searchReached;
    private long _failedPage = -1;
    private Request? _wanted;
    private Request? _reading;
    private bool _pumping;
    private Task _read = Task.CompletedTask;
    private Task _searchRead = Task.CompletedTask;
    private CancellationTokenSource? _search;
    private string? _searchMessage;

    private Guid? _selected;
    private TrackCoverage? _selectedCoverage;
    private List<SeenBarRow> _rows = [];
    private long _playhead = -1;
    private bool _active = true;
    private bool _shuttingDown;
    private bool _disposed;

    internal SeenBarViewModel(VideoViewModel video, MiniMapViewModel map, Func<ProjectStore?> store)
    {
        _video = video ?? throw new ArgumentNullException(nameof(video));
        _map = map ?? throw new ArgumentNullException(nameof(map));
        _store = store ?? throw new ArgumentNullException(nameof(store));
        _selected = map.SelectedTrackId;
        SelectedSeekCommand = new RelayCommand(p =>
        {
            if (p is long frame)
            {
                _ = JumpToFrameAsync(frame);
            }
        });
        NextGapCommand = new RelayCommand(_ => _ = FindGapAsync(forward: true), _ => CanSearch);
        PreviousGapCommand = new RelayCommand(_ => _ = FindGapAsync(forward: false), _ => CanSearch);
        _video.PropertyChanged += OnVideoChanged;
        _map.PropertyChanged += OnMapChanged;
    }

    /// <summary>Tests only: reads from this source instead of the project store.</summary>
    internal ISeenBarSource? SourceOverride { get; set; }

    /// <summary>Gets the frame on screen (-1 when none): the playhead of every bar.</summary>
    public long PlayheadFrame => _playhead;

    // ---------------------------------------------------------------- the selected track

    /// <summary>Gets whether a track is selected: its block stays on screen while the bar is read, so nothing below it moves.</summary>
    public bool HasSelectedBar => _selected is not null;

    /// <summary>Gets the coverage of the selected track in the shown range, or null.</summary>
    public TrackCoverage? SelectedCoverage => _selectedCoverage;

    /// <summary>Gets whether there is a note on the selected track: its life does not reach into the shown range, or there is no data of it at all.</summary>
    public bool IsOutside => HasNoData || _selectedCoverage is { Summary.LifeFrames: 0 };

    /// <summary>Gets the note: the selected track is not in the shown range, or has no data (deleted, or without points).</summary>
    public string OutsideText => Text[HasNoData ? Strings.SeenBarNoData : Strings.SeenBarOutside];

    /// <summary>Gets the frames of the range shown or being read, and that the numbers are for it only.</summary>
    public string RangeText => _currentPage >= 0 ? Text.Format(Strings.SeenBarRange, Number(_currentPage), Number(_currentEnd)) : string.Empty;

    /// <summary>Gets the share of the selected track's frames that were seen.</summary>
    public string SeenText => Share(Strings.SeenBarSeenShare, s => s.SeenFrames);

    /// <summary>Gets the share filled in.</summary>
    public string FilledText => Share(Strings.SeenBarFilledShare, s => s.FilledFrames);

    /// <summary>Gets the share a person entered or confirmed.</summary>
    public string EditedText => Share(Strings.SeenBarEditedShare, s => s.EditedFrames);

    /// <summary>Gets the share missing or unknown.</summary>
    public string MissingText => Share(Strings.SeenBarMissingShare, s => s.MissingFrames);

    /// <summary>Gets the number of gaps.</summary>
    public string GapsText => _selected is null
        ? string.Empty
        : Text.Format(Strings.SeenBarGaps, _selectedCoverage is { Summary: { LifeFrames: > 0 } s } ? Number(s.GapCount) : NoNumber);

    /// <summary>Gets the longest gap in seconds; "at least" when the gap may go on beyond the range.</summary>
    public string LongestText
    {
        get
        {
            if (_selected is null)
            {
                return string.Empty;
            }

            if (_selectedCoverage is not { Summary: { LifeFrames: > 0 } s } || _video.Info is not { } info)
            {
                return Text[Strings.SeenBarLongestUnknown];
            }

            if (s.GapCount == 0)
            {
                return Text[Strings.SeenBarLongestNone];
            }

            if (!s.LongestGapSeconds(info.IsConstantFrameRate, info.FrameRateNumerator, info.FrameRateDenominator).TryGetValue(out var seconds))
            {
                return Text[Strings.SeenBarLongestUnknown];
            }

            // Rounded down, so "at least" never says more than is known.
            var shown = (Math.Floor((seconds * 100) + 1e-6) / 100).ToString("0.00", CultureInfo.InvariantCulture);
            return Text.Format(s.LongestGapMayBeLonger ? Strings.SeenBarLongestAtLeast : Strings.SeenBarLongest, shown);
        }
    }

    /// <summary>Gets the command of a click on the selected track's bar (parameter: the frame).</summary>
    public RelayCommand SelectedSeekCommand { get; }

    /// <summary>Gets the command that shows the first frame of the next gap of the selected track.</summary>
    public RelayCommand NextGapCommand { get; }

    /// <summary>Gets the command that shows the first frame of the previous gap of the selected track.</summary>
    public RelayCommand PreviousGapCommand { get; }

    /// <summary>Gets the status of the selected track's card: reading, searching (and how far), no gap, or could not read.</summary>
    public string StatusText => _failedPage >= 0
        ? Text[Strings.SeenBarFailed]
        : _searchMessage is { } key
            ? key == Strings.SeenBarSearching ? Text.Format(key, Number(_searchReached)) : Text[key]
            : IsLoading ? Text[Strings.SeenBarLoading] : string.Empty;

    /// <summary>Gets the status line as laid out: a blank that keeps its height when there is nothing to say.</summary>
    public string StatusLine => StatusText is { Length: > 0 } text ? text : "\u00A0";

    // ---------------------------------------------------------------- the list

    /// <summary>Gets the tracks that have frames of their life in the shown range.</summary>
    public IReadOnlyList<SeenBarRow> Rows => _rows;

    /// <summary>Gets whether the list has rows.</summary>
    public bool HasRows => _rows.Count > 0;

    /// <summary>Gets or sets the row of the selected track; choosing a row selects its track.</summary>
    public SeenBarRow? SelectedRow
    {
        get => _selected is { } id ? _rows.FirstOrDefault(r => r.TrackId == id) : null;
        set
        {
            if (value is not null)
            {
                _map.SelectTrack(value.TrackId);
            }
        }
    }

    /// <summary>Gets the text shown instead of, or with, the list: no video, reading, could not read, or no track in the range.</summary>
    public string ListStatusText => _failedPage >= 0
        ? Text[Strings.SeenBarFailed]
        : IsLoading
            ? Text[Strings.SeenBarLoading]
            : _shown is null ? Text[Strings.SeenBarNoVideo] : _rows.Count == 0 ? Text[Strings.SeenBarEmpty] : string.Empty;

    /// <summary>Gets whether there is a list status text.</summary>
    public bool HasListStatus => ListStatusText.Length > 0;

    private bool IsLoading => _shown is null && _currentPage >= 0 && _failedPage < 0;

    private bool HasNoData => _selected is { } id && _shown is not null && _data is { } data && (!data.Spans.ContainsKey(id) || !data.Tracks.Any(t => t.Id == id));

    private string NoNumber => Text[IsLoading ? Strings.SeenBarReading : Strings.SeenBarUnknown];

    private bool CanSearch => _active && !_disposed && !_shuttingDown && _video.PresentedFrame >= 0
        && _selected is not null && _selectedCoverage is not null && !HasNoData;

    // ---------------------------------------------------------------- life cycle

    /// <summary>The page was entered (everything is read again) or left (nothing more is read or shown).</summary>
    public void SetActive(bool active)
    {
        _active = active;
        if (active)
        {
            Invalidate();
        }
        else
        {
            _wanted = null;
            CancelSearch();
            RaiseStatus();
        }
    }

    /// <summary>The tracks or their points may have changed: what was read is forgotten and the shown page is read again.</summary>
    public void Invalidate()
    {
        Reset();
        Refresh();
    }

    /// <summary>Makes the bars match the frame on screen, the video and the project.</summary>
    public void Refresh()
    {
        if (_disposed || _shuttingDown)
        {
            return;
        }

        var frame = _video.PresentedFrame;
        if (frame != _playhead)
        {
            _playhead = frame;
            OnPropertyChanged(nameof(PlayheadFrame));
            FollowFrameChange(frame);
        }

        if (!_active)
        {
            return;
        }

        object? key = SourceOverride;
        var store = key is null ? _store() : null;
        key ??= store;
        var videoKey = _video.Info?.VideoId;
        if (!ReferenceEquals(key, _sourceKey) || !string.Equals(videoKey, _videoKey, StringComparison.Ordinal))
        {
            Reset();
            _sourceKey = key;
            _source = SourceOverride ?? (store is null ? null : new ProjectStoreSeenBarSource(store));
            _videoKey = videoKey;
        }

        if (_source is null || _video.Info is not { } info || !VideoId.TryParse(info.VideoId, out _videoId) || frame < 0 || frame >= info.FrameCount)
        {
            if (_currentPage >= 0 || _shown is not null)
            {
                _currentPage = -1;
                _failedPage = -1;
                _wanted = null;
                Show(null);
            }

            return;
        }

        var (start, end) = PageOf(info, frame);
        if (start == _currentPage && (_shown is not null || _failedPage == start || _wanted is not null || _reading is { } r && r.Generation == _generation && r.Start == start))
        {
            return; // playing inside one page moves the playhead and nothing else
        }

        _currentPage = start;
        _currentEnd = end;
        _failedPage = -1;
        var cached = _cache.FirstOrDefault(p => p.Start == start);
        if (cached is not null)
        {
            _cache.Remove(cached);
            _cache.AddFirst(cached);
            _wanted = null;
            Show(cached);
            return;
        }

        _wanted = _reading is { } reading && reading.Generation == _generation && reading.Start == start ? null : new Request(_generation, _source, _videoId, start, end);
        Show(null);
        if (!_pumping)
        {
            _ = PumpAsync();
        }
    }

    /// <summary>Shows exactly <paramref name="frame"/> because the user asked for it: a search still running is given up, so it cannot take the picture away again.</summary>
    public Task JumpToFrameAsync(long frame)
    {
        CancelSearch();
        _pendingJump = null;
        _searchMessage = null;
        RaiseStatus();
        return _video.GoToFrameAsync(frame);
    }

    /// <summary>The program is closing: nothing new is read, and a read that already started is waited for (at most 2 s) before the project closes.</summary>
    public async Task PrepareForShutdownAsync()
    {
        _shuttingDown = true;
        _wanted = null;
        CancelSearch();
        await Task.WhenAny(Task.WhenAll(_read, _searchRead), Task.Delay(TimeSpan.FromSeconds(2))).ConfigureAwait(true);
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
        _map.PropertyChanged -= OnMapChanged;
        _wanted = null;
        CancelSearch();
        try
        {
            Task.WaitAll([_read, _searchRead], TimeSpan.FromSeconds(2)); // the reads never need the UI thread, so this cannot deadlock
        }
        catch (AggregateException error)
        {
            Debug.WriteLine("SeenBarViewModel read at dispose: " + error.Message);
        }
    }

    /// <inheritdoc/>
    protected override void OnLanguageChanged()
    {
        base.OnLanguageChanged();
        if (_disposed)
        {
            return;
        }

        foreach (var row in _rows)
        {
            row.RaiseText();
        }
    }

    // ---------------------------------------------------------------- events

    private void OnVideoChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(VideoViewModel.PresentedFrame) or nameof(VideoViewModel.Info) or "" or null)
        {
            Refresh();
            RaiseCommands();
        }
    }

    private void OnMapChanged(object? sender, PropertyChangedEventArgs e)
    {
        // The map raises "everything changed" for every frame it shows: only a real change of the selection matters here.
        if (_map.SelectedTrackId == _selected)
        {
            return;
        }

        _selected = _map.SelectedTrackId;
        CancelSearch();
        _searchMessage = null;
        UpdateSelected();
    }

    /// <summary>
    /// The frame on screen changed. Unless it is the frame a gap button asked for, what was said or looked for was about another place. While the video plays the frame changes by itself, and a search goes on.
    /// </summary>
    private void FollowFrameChange(long frame)
    {
        var asked = frame == _pendingJump;
        _pendingJump = null;
        if (asked || (_search is not null && _video.IsPlaying))
        {
            return;
        }

        if (_search is not null || _searchMessage is not null)
        {
            CancelSearch();
            _searchMessage = null;
            RaiseStatus();
        }
    }

    // ---------------------------------------------------------------- reading

    private static (long Start, long End) PageOf(VideoInfo info, long frame)
    {
        var length = PageLength(info);
        var start = frame / length * length;
        return (start, Math.Min(start + length - 1, info.FrameCount - 1));
    }

    private static long PageLength(VideoInfo info) =>
        info.IsConstantFrameRate && info.FrameRateNumerator > 0 && info.FrameRateDenominator > 0
            ? Math.Max(1, (long)Math.Round((double)SecondsPerPage * info.FrameRateNumerator / info.FrameRateDenominator))
            : FramesPerPageWithoutRate;

    private void Reset()
    {
        _generation++;
        _data = null;
        _cache.Clear();
        _wanted = null;
        _currentPage = -1;
        _failedPage = -1;
        _pendingJump = null;
        CancelSearch();
        _searchMessage = null;
        Show(null);
    }

    private async Task PumpAsync()
    {
        _pumping = true;
        try
        {
            while (_wanted is { } request && _active && !_disposed && !_shuttingDown)
            {
                _wanted = null;
                _reading = request;
                try
                {
                    var data = _data;
                    var work = Task.Run(() => Load(request, data));
                    _read = work;
                    var (read, page) = await work.ConfigureAwait(true);
                    if (!IsCurrent(request.Generation))
                    {
                        continue;
                    }

                    _data = read;
                    _cache.AddFirst(page);
                    if (_cache.Count > MaxCachedPages)
                    {
                        _cache.RemoveLast();
                    }

                    if (page.Start == _currentPage)
                    {
                        Show(page);
                    }
                }
                catch (Exception error) when (error is not OutOfMemoryException)
                {
                    Debug.WriteLine("SeenBarViewModel page failed: " + error);
                    Fail(request);
                }
            }
        }
        finally
        {
            _reading = null;
            _pumping = false;
        }
    }

    /// <summary>The page could not be read or shown: say so instead of reading for ever.</summary>
    private void Fail(Request request)
    {
        if (!IsCurrent(request.Generation) || request.Start != _currentPage)
        {
            return;
        }

        _failedPage = request.Start;
        try
        {
            Show(null);
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            Debug.WriteLine("SeenBarViewModel could not show the failure: " + error);
        }
    }

    private bool IsCurrent(int generation) => generation == _generation && _active && !_disposed && !_shuttingDown;

    /// <summary>Worker thread: the track list (once per generation) and the bars of one page.</summary>
    private static (TrackData Data, Page Page) Load(Request request, TrackData? data)
    {
        data ??= new TrackData(request.Source.ListTracks(request.VideoId), request.Source.ListTrackSpans(request.VideoId));
        var lives = new Dictionary<Guid, FrameSpan>();
        foreach (var track in data.Tracks)
        {
            if (data.Spans.TryGetValue(track.Id, out var span) && span.Start <= request.End && span.End >= request.Start)
            {
                lives[track.Id] = new FrameSpan(span.Start, span.End);
            }
        }

        var points = request.Source.ListTrackPointsInRange(request.VideoId, request.Start, request.End);
        return (data, new Page(request.Start, request.End, TrackCoverageBuilder.BuildAll(points, request.Start, request.End, lives)));
    }

    // ---------------------------------------------------------------- showing

    private void Show(Page? page)
    {
        _shown = page;
        var rows = new List<SeenBarRow>();
        if (page is not null && _data is { } data)
        {
            foreach (var track in data.Tracks)
            {
                if (page.Tracks.TryGetValue(track.Id, out var coverage))
                {
                    rows.Add(Row(rows.Count, track, coverage));
                }
            }
        }

        _rows = rows;
        OnPropertyChanged(nameof(Rows));
        OnPropertyChanged(nameof(HasRows));
        OnPropertyChanged(nameof(RangeText));
        UpdateSelected();
        RaiseStatus();
    }

    private SeenBarRow Row(int index, Track track, TrackCoverage coverage)
    {
        var id = track.Id;
        var label = TrackEditViewModel.LabelOf(track, id);
        var seek = new RelayCommand(p =>
        {
            _map.SelectTrack(id);
            if (p is long frame)
            {
                _ = JumpToFrameAsync(frame);
            }
        });
        return new SeenBarRow(
            index,
            id,
            label,
            coverage,
            () => Text.Format(Strings.SeenBarRowSeen, Percent(coverage.Summary.SeenFrames, coverage.Summary.LifeFrames)),
            () => Text.Format(Strings.SeenBarRowName, label),
            seek);
    }

    private void UpdateSelected()
    {
        TrackCoverage? coverage = null;
        if (_selected is { } id && _shown is { } page && _data is { } data && !HasNoData
            && !page.Tracks.TryGetValue(id, out coverage))
        {
            // Its life does not reach into the range: a bar that is all "outside".
            var span = data.Spans[id];
            coverage = TrackCoverageBuilder.Build([], page.Start, page.End, new FrameSpan(span.Start, span.End));
        }

        _selectedCoverage = coverage;
        OnPropertyChanged(nameof(HasSelectedBar));
        OnPropertyChanged(nameof(SelectedCoverage));
        OnPropertyChanged(nameof(IsOutside));
        OnPropertyChanged(nameof(OutsideText));
        OnPropertyChanged(nameof(SeenText));
        OnPropertyChanged(nameof(FilledText));
        OnPropertyChanged(nameof(EditedText));
        OnPropertyChanged(nameof(MissingText));
        OnPropertyChanged(nameof(GapsText));
        OnPropertyChanged(nameof(LongestText));
        OnPropertyChanged(nameof(SelectedRow));
        RaiseStatus();
        RaiseCommands();
    }

    private void RaiseStatus()
    {
        OnPropertyChanged(nameof(StatusText));
        OnPropertyChanged(nameof(StatusLine));
        OnPropertyChanged(nameof(ListStatusText));
        OnPropertyChanged(nameof(HasListStatus));
    }

    private void RaiseCommands()
    {
        NextGapCommand.RaiseCanExecuteChanged();
        PreviousGapCommand.RaiseCanExecuteChanged();
    }

    private static string Number(long value) => value.ToString(CultureInfo.InvariantCulture);

    /// <summary>One decimal, rounded down: 100.0% is never shown while a frame is left out. No frames = UNKNOWN, never 0%.</summary>
    private string Percent(long frames, long life)
    {
        if (life <= 0)
        {
            return Text[Strings.SeenBarUnknown];
        }

        var tenths = frames * 1000 / life;
        return tenths == 0 && frames > 0 ? Text[Strings.SeenBarLessThanTenth] : (tenths / 10.0).ToString("0.0", CultureInfo.InvariantCulture) + "%";
    }

    private string Share(string key, Func<TrackCoverageSummary, long> frames) =>
        _selected is null
            ? string.Empty
            : Text.Format(key, _selectedCoverage is { Summary: { LifeFrames: > 0 } s } ? Percent(frames(s), s.LifeFrames) : NoNumber);

    // ---------------------------------------------------------------- next and previous gap

    private void CancelSearch()
    {
        if (_search is { } search)
        {
            _search = null;
            search.Cancel();
            _searchMessage = null;
        }
    }

    /// <summary>Looks for the next or previous gap of the selected track. Whatever goes wrong ends in the failed status, never in an unobserved task.</summary>
    private async Task FindGapAsync(bool forward)
    {
        CancelSearch();
        if (!CanSearch)
        {
            return;
        }

        var search = new CancellationTokenSource();
        _search = search;
        try
        {
            await SearchGapAsync(forward, search.Token).ConfigureAwait(true);
        }
        catch (OperationCanceledException)
        {
            // whoever cancelled owns the state now
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            Debug.WriteLine("SeenBarViewModel gap search failed: " + error);
            if (!search.IsCancellationRequested && !_disposed)
            {
                _search = null;
                _searchMessage = Strings.SeenBarFailed;
                try
                {
                    RaiseStatus();
                }
                catch (Exception again) when (again is not OutOfMemoryException)
                {
                    Debug.WriteLine("SeenBarViewModel could not show the failure: " + again);
                }
            }
        }
    }

    /// <summary>The page of the frame, then one page at a time towards the end or the start of the track's life.</summary>
    private async Task SearchGapAsync(bool forward, CancellationToken token)
    {
        if (_data is not { } data || _source is not { } source || _video.Info is not { } info || _selected is not { } id)
        {
            return;
        }

        var span = data.Spans[id];
        var life = new FrameSpan(span.Start, span.End);
        var generation = _generation;
        var video = _videoId;
        var frame = _pendingJump ?? _video.PresentedFrame; // a second press before the jump is on screen goes on from where it is going
        var length = PageLength(info);
        var lastFrame = info.FrameCount - 1;
        var start = Math.Min(Math.Max(frame, span.Start), Math.Min(span.End, lastFrame)) / length * length; // the page of the frame, moved into the track's life
        _searchReached = frame;
        _searchMessage = Strings.SeenBarSearching;
        RaiseStatus();
        string? message = null;
        long? found = null;
        while (true)
        {
            var end = Math.Min(start + length - 1, lastFrame);
            TrackCoverage? coverage = null;
            if (start == frame / length * length)
            {
                _cache.FirstOrDefault(p => p.Start == start)?.Tracks.TryGetValue(id, out coverage);
            }

            if (coverage is null)
            {
                // One frame of overlap: with it, a gap that begins on the edge of a page is told apart from one that goes on across it.
                var from = forward && start > 0 ? start - 1 : start;
                var to = forward ? end : Math.Min(end + 1, lastFrame);
                _searchReached = forward ? end : start;
                RaiseStatus();

                // One read at a time: a read of a search that was given up cannot be stopped, only waited for.
                try
                {
                    await _searchRead.ConfigureAwait(true);
                }
                catch (Exception error) when (error is not OutOfMemoryException)
                {
                    Debug.WriteLine("SeenBarViewModel earlier search read: " + error.Message);
                }

                token.ThrowIfCancellationRequested();
                var read = Task.Run(() => TrackCoverageBuilder.Build(source.ListTrackPointsInRange(video, from, to).Where(p => p.TrackId == id), from, to, life), token);
                _searchRead = read;
                coverage = await read.ConfigureAwait(true);
                token.ThrowIfCancellationRequested();
                if (!IsCurrent(generation))
                {
                    return;
                }
            }

            found = forward
                ? TrackCoverageGaps.NextGapStart(coverage, start > 0 ? Math.Max(frame, start - 1) : frame)
                : TrackCoverageGaps.PreviousGapStart(coverage, frame);
            if (found is not null)
            {
                break;
            }

            if (forward ? end >= Math.Min(span.End, lastFrame) : start <= span.Start)
            {
                message = forward ? Strings.SeenBarNoGapAfter : Strings.SeenBarNoGapBefore;
                break;
            }

            start += forward ? length : -length;
        }

        _search = null;
        _searchMessage = message;
        RaiseStatus();
        if (found is { } target)
        {
            _pendingJump = target;
            await _video.GoToFrameAsync(target).ConfigureAwait(true);
        }
    }

    private sealed record Request(int Generation, ISeenBarSource Source, VideoId VideoId, long Start, long End);

    private sealed record TrackData(IReadOnlyList<Track> Tracks, IReadOnlyDictionary<Guid, TrackSpanInfo> Spans);

    private sealed record Page(long Start, long End, IReadOnlyDictionary<Guid, TrackCoverage> Tracks);
}
