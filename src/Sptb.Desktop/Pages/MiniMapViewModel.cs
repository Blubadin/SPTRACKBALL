using System.Globalization;
using Sptb.Analytics.Calibration;
using Sptb.Desktop.Localization;
using Sptb.Desktop.Projection;
using Sptb.Desktop.Resources;
using Sptb.Desktop.Review;
using Sptb.Domain;

namespace Sptb.Desktop.Pages;

/// <summary>What the mini map of the Review Tracks page is showing (T16m).</summary>
public enum MiniMapState
{
    /// <summary>No video is open or no frame is shown.</summary>
    NoVideo,

    /// <summary>The person turned the track display off.</summary>
    Hidden,

    /// <summary>The frame's window is being read.</summary>
    Loading,

    /// <summary>The frame's window could not be read (UNKNOWN: this is not "nobody is on the pitch").</summary>
    Failed,

    /// <summary>The match has no confirmed pitch size, so no position can be drawn.</summary>
    NoPitchSize,

    /// <summary>The dots of the frame are shown (some may have UNKNOWN positions and are counted, not drawn).</summary>
    Ready,
}

/// <summary>The shape of a dot: the role is told by the shape, never by the colour alone.</summary>
public enum MiniMapShape
{
    /// <summary>A player or a goalkeeper (or a track whose role is UNKNOWN).</summary>
    Circle,

    /// <summary>A referee.</summary>
    Diamond,

    /// <summary>Anyone else.</summary>
    Square,
}

/// <summary>One dot of the mini map: a track at a known pitch position.</summary>
/// <param name="TrackId">The track.</param>
/// <param name="Position">Pitch metres (a position outside the pitch is kept as it is).</param>
/// <param name="Kit">Main kit colour of the track's team, or UNKNOWN (drawn neutral grey).</param>
/// <param name="Shape">Circle for players, diamond for a referee, square for anyone else.</param>
/// <param name="InPitch">The position lies inside the pitch lines (a dot outside is drawn hollow).</param>
public sealed record MiniMapMark(Guid TrackId, PitchPoint Position, Known<Rgb> Kit, MiniMapShape Shape, bool InPitch)
{
    /// <summary>Gets a value indicating whether the dot is a referee.</summary>
    public bool IsReferee => Shape == MiniMapShape.Diamond;
}

/// <summary>
/// The 2D mini map of the Review Tracks page (T16m): the pitch drawn with G1 always on the left (<see cref="PitchDiagramMapper"/>) and a dot for every track whose pitch position is known in the shown frame.
/// It is fed only from the frame-window cache of the page (<see cref="FrameOverlay"/>), never from Storage per frame, so scrubbing and playback cost the same as the boxes over the video.
/// A track with an UNKNOWN position is not drawn at a guessed place: it is counted in the status line.
/// </summary>
public sealed class MiniMapViewModel : LocalizedObject
{
    /// <summary>G1 is drawn on the left of the mini map whatever the camera sees (the minimap is a map of the pitch, not of the picture).</summary>
    public const ImageSide DiagramSide = ImageSide.Left;

    /// <summary>The grey of a dot whose team colour is not known (the same grey as the neutral rows of the timeline).</summary>
    public static readonly Rgb NeutralGrey = Sptb.Desktop.Timeline.TimelineViewModel.NeutralRowGrey;

    /// <summary>Empty margin round the pitch in the drawing (the view and the click test use the same one).</summary>
    public const double DiagramMargin = 8;

    /// <summary>How close to a dot (in drawing units) a click must be to select it.</summary>
    public const double HitRadius = 10;

    private MiniMapState _state = MiniMapState.NoVideo;
    private IReadOnlyList<MiniMapMark> _marks = [];
    private int _unknownCount;
    private int _trackCount;
    private PitchModel? _model;
    private Dictionary<Guid, MiniMapDot> _dots = [];
    private Guid? _selected;
    private Guid? _second;
    private PitchProjectionPhase _projectionPhase = PitchProjectionPhase.Idle;
    private int? _projectionPercent;
    private UnknownReason? _mainUnknownReason;
    private Video.BallOverlay _ball = Video.BallOverlay.Empty;

    /// <summary>Gets the state.</summary>
    public MiniMapState State => _state;

    /// <summary>Gets the ball marker and trail in pitch metres; <see cref="Video.BallOverlay.Empty"/> when UNKNOWN.</summary>
    public Video.BallOverlay Ball => _ball;

    /// <summary>Gets the dots that have a known pitch position.</summary>
    public IReadOnlyList<MiniMapMark> Marks => _marks;

    /// <summary>Gets how many tracks of the frame have an UNKNOWN pitch position.</summary>
    public int UnknownCount => _unknownCount;

    /// <summary>Gets the pitch lines to draw, or null when the pitch size is not confirmed.</summary>
    public PitchModel? Model => _model;

    /// <summary>Gets a value indicating whether the pitch is drawn.</summary>
    public bool HasModel => _model is not null;

    /// <summary>Gets the track the person selected on the map, or null. It stays selected while the frame changes.</summary>
    public Guid? SelectedTrackId => _selected;

    /// <summary>Gets the second track the person marked (Ctrl+click) as the partner of a merge (T18b), or null.</summary>
    public Guid? SecondTrackId => _second;

    /// <summary>Gets a value indicating whether a track is selected.</summary>
    public bool HasSelection => _selected is not null;

    /// <summary>Gets the line about the selected track (its position, or why it has none) in the current language; empty when none is selected.</summary>
    public string SelectedText
    {
        get
        {
            if (_selected is not { } id)
            {
                return string.Empty;
            }

            if (!_dots.TryGetValue(id, out var dot))
            {
                return Text.Format(Strings.MiniMapSelectedAbsent, LabelOf(null));
            }

            return dot.Pitch.TryGetValue(out var position) && _model is not null
                ? Text.Format(Strings.MiniMapSelectedPosition, LabelOf(dot), position.X.ToString("0.0", Text.Culture), position.Y.ToString("0.0", Text.Culture))
                : Text.Format(Strings.MiniMapSelectedUnknown, LabelOf(dot));
        }
    }

    /// <summary>Gets the status line in the current language.</summary>
    public string StatusText => _state switch
    {
        MiniMapState.NoVideo => Text[Strings.MiniMapStatusNoVideo],
        MiniMapState.Hidden => Text[Strings.MiniMapStatusHidden],
        MiniMapState.Loading => Text[Strings.MiniMapStatusLoading],
        MiniMapState.Failed => Text[Strings.MiniMapStatusFailed],
        MiniMapState.NoPitchSize => Text[Strings.MiniMapStatusNoSize],
        _ when _trackCount == 0 => Text[Strings.MiniMapStatusNoTracks],
        _ when _unknownCount > 0 && _projectionPhase == PitchProjectionPhase.Computing => Text.Format(Strings.MiniMapStatusUnknownComputing, _unknownCount.ToString(CultureInfo.InvariantCulture), (_projectionPercent ?? 0).ToString(CultureInfo.InvariantCulture)),
        _ when _unknownCount > 0 && _projectionPhase == PitchProjectionPhase.Cancelled => Text.Format(Strings.MiniMapStatusUnknownCancelled, _unknownCount.ToString(CultureInfo.InvariantCulture)),
        _ when _unknownCount > 0 && _projectionPhase == PitchProjectionPhase.Failed => Text.Format(Strings.MiniMapStatusUnknownFailed, _unknownCount.ToString(CultureInfo.InvariantCulture)),
        _ when _marks.Count == 0 && _mainUnknownReason == UnknownReason.Ambiguous => Text.Format(Strings.MiniMapStatusAllAmbiguous, _unknownCount.ToString(CultureInfo.InvariantCulture)),
        _ when _marks.Count == 0 && _mainUnknownReason == UnknownReason.NoCalibration => Text.Format(Strings.MiniMapStatusAllUnknown, _unknownCount.ToString(CultureInfo.InvariantCulture)),
        _ when _marks.Count == 0 => Text.Format(Strings.MiniMapStatusAllOther, _unknownCount.ToString(CultureInfo.InvariantCulture)),
        _ => Text.Format(Strings.MiniMapStatusCount, _marks.Count.ToString(CultureInfo.InvariantCulture), _unknownCount.ToString(CultureInfo.InvariantCulture)),
    };

    /// <summary>Shows the dots of a frame.</summary>
    /// <param name="overlay">The frame as the cache has it.</param>
    public void ShowFrame(FrameOverlay overlay)
    {
        ArgumentNullException.ThrowIfNull(overlay);
        var length = overlay.Context.PitchLength;
        var width = overlay.Context.PitchWidth;
        var model = length.TryGetValue(out var l) && width.TryGetValue(out var w) ? PitchModel.Create(l, w) : null;
        if (model is null)
        {
            Set(MiniMapState.NoPitchSize, [], 0, overlay.Dots.Count, null);
            return;
        }

        var marks = new List<MiniMapMark>(overlay.Dots.Count);
        var unknown = 0;
        var reasons = new Dictionary<UnknownReason, int>();
        foreach (var dot in overlay.Dots)
        {
            if (!dot.Pitch.TryGetValue(out var position) || !double.IsFinite(position.X) || !double.IsFinite(position.Y))
            {
                unknown++;
                var reason = dot.Pitch.Reason ?? UnknownReason.Ambiguous; // a known position that is not a finite number is as ambiguous as a point behind the camera
                reasons[reason] = reasons.GetValueOrDefault(reason) + 1;
                continue;
            }

            var inside = !dot.InPitch.TryGetValue(out var storedInside) || storedInside; // the stored answer; a position without one is not drawn hollow
            var shape = dot.Role.TryGetValue(out var role)
                ? role switch
                {
                    TrackRole.Referee => MiniMapShape.Diamond,
                    TrackRole.Other => MiniMapShape.Square,
                    _ => MiniMapShape.Circle,
                }
                : MiniMapShape.Circle;
            marks.Add(new MiniMapMark(dot.TrackId, position, dot.Kit, shape, inside));
        }

        _dots = overlay.Dots.GroupBy(d => d.TrackId).ToDictionary(g => g.Key, g => g.First());
        _mainUnknownReason = reasons.Count == 0 ? null : reasons.OrderByDescending(kv => kv.Value).ThenBy(kv => kv.Key == UnknownReason.NoCalibration ? 0 : 1).First().Key;
        _ball = overlay.EffectiveBallPitch;
        Set(MiniMapState.Ready, marks, unknown, overlay.Dots.Count, model);
    }

    /// <summary>Tells the map what the background calculation of pitch positions is doing, so the status line can say why tracks have no position yet (running, stopped, failed) instead of blaming the calibration.</summary>
    /// <param name="phase">The phase of the calculation.</param>
    /// <param name="percent">Whole percent 0 to 100 while it runs, otherwise null.</param>
    public void SetProjection(PitchProjectionPhase phase, int? percent)
    {
        if (_projectionPhase == phase && _projectionPercent == percent)
        {
            return;
        }

        _projectionPhase = phase;
        _projectionPercent = percent;
        OnPropertyChanged(nameof(StatusText));
    }

    /// <summary>The track whose dot is nearest to a point of the drawing within <see cref="HitRadius"/>, or null.</summary>
    /// <param name="x">Horizontal place in the drawing.</param>
    /// <param name="y">Vertical place in the drawing.</param>
    /// <param name="width">Width of the drawing area.</param>
    /// <param name="height">Height of the drawing area.</param>
    /// <returns>The track, or null when no dot is that close.</returns>
    public Guid? TrackAt(double x, double y, double width, double height)
    {
        if (_model is null)
        {
            return null;
        }

        var mapper = new PitchDiagramMapper(_model.Length, _model.Width, DiagramSide, width, height, DiagramMargin);
        if (!mapper.IsUsable)
        {
            return null;
        }

        Guid? best = null;
        var bestDistance = HitRadius;
        foreach (var mark in _marks)
        {
            var d = mapper.ToDiagram(mark.Position);
            var distance = double.Hypot(d.X - x, d.Y - y);
            if (distance <= bestDistance)
            {
                best = mark.TrackId;
                bestDistance = distance;
            }
        }

        return best;
    }

    /// <summary>A click on the map: the track under the point is selected; a click on empty ground selects nothing.</summary>
    /// <param name="x">Horizontal place in the drawing.</param>
    /// <param name="y">Vertical place in the drawing.</param>
    /// <param name="width">Width of the drawing area.</param>
    /// <param name="height">Height of the drawing area.</param>
    public void SelectAt(double x, double y, double width, double height) => SelectTrack(TrackAt(x, y, width, height));

    /// <summary>A Ctrl+click on the map (T18b): the track under the point becomes the second track of a merge; a click on empty ground clears it.</summary>
    /// <param name="x">Horizontal place in the drawing.</param>
    /// <param name="y">Vertical place in the drawing.</param>
    /// <param name="width">Width of the drawing area.</param>
    /// <param name="height">Height of the drawing area.</param>
    public void SelectSecondAt(double x, double y, double width, double height) => SelectSecond(TrackAt(x, y, width, height));

    /// <summary>Marks a track (or none) as the second track of a merge (T18b). Like the selection it is kept while the frame changes.</summary>
    /// <param name="trackId">The track, or null.</param>
    public void SelectSecond(Guid? trackId)
    {
        if (_second == trackId)
        {
            return;
        }

        _second = trackId;
        OnPropertyChanged(string.Empty);
    }

    /// <summary>Selects a track (or none). The selection is kept when the frame changes and when the map is cleared, so it follows the track through the match.</summary>
    /// <param name="trackId">The track, or null.</param>
    public void SelectTrack(Guid? trackId)
    {
        if (_selected == trackId)
        {
            return;
        }

        _selected = trackId;
        OnPropertyChanged(string.Empty);
    }

    private static string LabelOf(MiniMapDot? dot) => dot?.Label ?? "-";

    /// <summary>Shows that the frame's window is being read.</summary>
    public void ShowLoading() => Set(MiniMapState.Loading, [], 0, 0, null);

    /// <summary>Shows that the frame's window could not be read.</summary>
    public void ShowFailed() => Set(MiniMapState.Failed, [], 0, 0, null);

    /// <summary>Shows that the track display is turned off.</summary>
    public void ShowHidden() => Set(MiniMapState.Hidden, [], 0, 0, null);

    /// <summary>Shows that there is nothing to map (no video or no frame).</summary>
    public void ShowNoVideo() => Set(MiniMapState.NoVideo, [], 0, 0, null);

    private void Set(MiniMapState state, IReadOnlyList<MiniMapMark> marks, int unknown, int trackCount, PitchModel? model)
    {
        _state = state;
        _marks = marks;
        if (state != MiniMapState.Ready)
        {
            _dots = [];
            _ball = Video.BallOverlay.Empty;
        }

        _unknownCount = unknown;
        _trackCount = trackCount;
        _model = model;
        OnPropertyChanged(string.Empty);
    }
}
