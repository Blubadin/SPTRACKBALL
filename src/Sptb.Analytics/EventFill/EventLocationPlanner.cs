using Sptb.Domain;

namespace Sptb.Analytics.EventFill;

/// <summary>
/// Plans event locations from the ball position (capsule T19a). Pure: reads no database and writes nothing, and the same input in any list order gives the same plan.
/// A player is never chosen for an event: players near the ball are returned as suggestions that a person confirms (F-11). What is not clear is UNKNOWN with a reason.
/// </summary>
public static class EventLocationPlanner
{
    /// <summary>Slack for distances in metres, so that exactly 2.0 m or exactly 0.5 m count as inside.</summary>
    private const double Epsilon = 1e-9;

    /// <summary>Slack for the ball confidence: it is stored in single precision, so 0.35 reads back as 0.34999999.</summary>
    private const double ConfidenceTolerance = 1e-6;

    /// <summary>The frames searched for an event pressed at <paramref name="press"/> (both included), so that a caller can load only those; null when none can be searched.</summary>
    public static (long Start, long End)? SearchedFrames(Video video, EventFillOptions options, long press)
    {
        ArgumentNullException.ThrowIfNull(video);
        ArgumentNullException.ThrowIfNull(options);
        var window = Window.Of(video, options, press);
        return window.Problem is null ? (window.Start, window.End) : null;
    }

    /// <summary>True when planning <paramref name="e"/> looks at the frames around it: it can still get a location, or it has no player and suggestions are searched.</summary>
    public static bool Searches(Video video, IReadOnlyDictionary<EventButtonKey, CodeButton> buttons, bool recompute, IReadOnlySet<Guid> requested, Event e)
    {
        ArgumentNullException.ThrowIfNull(video);
        ArgumentNullException.ThrowIfNull(buttons);
        ArgumentNullException.ThrowIfNull(requested);
        ArgumentNullException.ThrowIfNull(e);
        return Suggests(video, e) || SkipReason(video, buttons, recompute, requested, e) is null;
    }

    /// <summary>
    /// Joins the plans of consecutive groups of events, each planned with the complete windows of its own events: the result equals one plan of all of them,
    /// without holding every group's points at once.
    /// </summary>
    public static EventFillPlan Combine(IEnumerable<EventFillPlan> plans)
    {
        ArgumentNullException.ThrowIfNull(plans);
        var results = plans.SelectMany(p => p.Events).ToList();
        return new EventFillPlan(results, Summarise(results));
    }

    /// <summary>Plans every event of the input.</summary>
    public static EventFillPlan Plan(EventFillInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        Validate(input.Options);
        var scene = new Scene(input);
        var results = input.Events.OrderBy(e => e.Span.Start).ThenBy(e => e.Id).Select(e => PlanEvent(input, scene, e)).ToList();
        return new EventFillPlan(results, Summarise(results));
    }

    private static void Validate(EventFillOptions o)
    {
        ArgumentNullException.ThrowIfNull(o);
        static bool Positive(double v) => double.IsFinite(v) && v > 0;
        if (o.BeforeMs <= 0 || o.AfterMs <= 0 || o.MinFrames <= 0 || o.MaxSuggestions <= 0
            || !Positive(o.MinBallConfidence) || !Positive(o.OwnRadiusMetres) || !Positive(o.MarginMetres) || !Positive(o.SuggestRadiusMetres) || !Positive(o.FallbackSpreadMetres))
        {
            throw new ArgumentException("Every option of the event fill must be a positive, finite number.", nameof(o));
        }
    }

    // ------------------------------------------------------------------ one event

    private static EventFillResult PlanEvent(EventFillInput input, Scene scene, Event e)
    {
        var skip = SkipReason(input.Video, input.Buttons, input.Recompute, input.PersonRequested, e);

        // Suggestions are for every live event of the video without a player, also when its location is left alone.
        var suggest = Suggests(input.Video, e);
        if (skip is not null && !suggest) return new EventFillResult { Event = e, Outcome = EventFillOutcome.Skipped, Skip = skip };

        var window = Window.Of(input.Video, input.Options, e.Span.Start);
        var frames = window.Problem is null ? scene.Frames(window) : [];
        var (suggestions, unnamed) = suggest ? Suggest(input.Options, scene, e, frames) : ([], []);

        var result = skip is not null
            ? new EventFillResult { Event = e, Outcome = EventFillOutcome.Skipped, Skip = skip }
            : window.Problem is { } problem
                ? Unknown(e, problem.Reason, problem.Diagnostic)
                : Locate(input.Options, scene, e, window, frames);
        var previous = e.LocationSource is { IsKnown: true, Value: Source.Inferred } && e.LocationTrackId.TryGetValue(out var id)
            ? input.Tracks.FirstOrDefault(t => t.Id == id && t.VideoId == e.VideoId)
            : null;
        return result with { Suggestions = suggestions, TracksNeedingIdentity = unnamed, PreviousTrack = previous };
    }

    private static bool Suggests(Video video, Event e) => e.VideoId == video.Id && !e.IsDeleted && !e.PlayerId.IsKnown;

    private static EventSkipReason? SkipReason(Video video, IReadOnlyDictionary<EventButtonKey, CodeButton> buttons, bool recompute, IReadOnlySet<Guid> requested, Event e)
    {
        if (e.VideoId != video.Id) return EventSkipReason.OtherVideo;
        if (e.IsDeleted) return EventSkipReason.Deleted;
        var human = e.LocationSource is { IsKnown: true, Value: Source.Human };
        if (human) return EventSkipReason.HumanLocation;
        var inferred = e.LocationSource is { IsKnown: true, Value: Source.Inferred };
        if (e.Location.IsKnown && !inferred) return EventSkipReason.LocationOfUnknownSource;
        if (inferred && !recompute) return EventSkipReason.AlreadyInferred;
        if (!buttons.TryGetValue(new EventButtonKey(e.TemplateId, e.TemplateVersion, e.Code), out var button)) return EventSkipReason.ButtonNotFound;
        return button.RequiresLocation && !requested.Contains(e.Id) ? EventSkipReason.RequiresLocation : null;
    }

    private static EventFillResult Unknown(Event e, UnknownReason reason, EventFillDiagnostic diagnostic) =>
        new() { Event = e, Outcome = EventFillOutcome.Unknown, Reason = reason, Diagnostic = diagnostic };

    private static EventFillResult Locate(EventFillOptions options, Scene scene, Event e, Window window, List<BallFrame> frames)
    {
        var runs = Runs(frames, options.MinFrames);
        if (runs.Count == 0)
        {
            var (reason, diagnostic) = WhyNoRun(frames);
            if (options.AllowPlayerFallback && !frames.Any(f => f.Usable) && Fallback(options, scene, e, window) is { } fallback) return fallback;
            return Unknown(e, reason, diagnostic);
        }

        if (e.TeamId.TryGetValue(out var team))
        {
            runs = runs.Where(r => !scene.IsCertainlyOtherTeam(r.Person, team)).ToList();
            if (runs.Count == 0) return Unknown(e, UnknownReason.Ambiguous, EventFillDiagnostic.OnlyOtherTeam);
        }

        // The player a person named wins over everybody else who had the ball too (F-60).
        if (e.PlayerId.TryGetValue(out var named) && runs.Any(r => r.Person == new Person(true, named)))
            runs = runs.Where(r => r.Person == new Person(true, named)).ToList();

        var person = runs[0].Person;
        if (runs.Any(r => r.Person != person)) return Unknown(e, UnknownReason.Ambiguous, EventFillDiagnostic.SeveralPlayers);
        if (!person.IsPlayer) return Unknown(e, UnknownReason.NotTagged, EventFillDiagnostic.PlayerNotConfirmed);
        if (e.PlayerId.TryGetValue(out var tagged) && tagged != person.Id) return Unknown(e, UnknownReason.Ambiguous, EventFillDiagnostic.NotTheTaggedPlayer);

        var press = e.Span.Start;
        var chosen = runs.SelectMany(r => r.Frames).OrderBy(f => Math.Abs(f.Frame - press)).ThenBy(f => f.Frame).First();
        var owner = chosen.Owner!;

        // A contest between the chosen frame (not included) and the press (included) means the ball may have changed hands (F-61).
        if (frames.Any(f => f.Contested && f.Frame != chosen.Frame && f.Frame >= Math.Min(chosen.Frame, press) && f.Frame <= Math.Max(chosen.Frame, press)))
            return Unknown(e, UnknownReason.Ambiguous, EventFillDiagnostic.Contested);
        if (ConfidenceOf(owner.Point.Source, owner.Point.Confidence) is not { } pointConfidence) return Unknown(e, UnknownReason.MissingData, EventFillDiagnostic.NoTrackConfidence);

        return new EventFillResult
        {
            Event = e,
            Outcome = EventFillOutcome.Filled,
            Method = EventFillMethod.Ball,
            Location = chosen.Ball!.Pitch.Value,
            Track = owner.Track,
            TrackPosition = owner.Point.Pitch.Value,
            Frame = chosen.Frame,
            Confidence = Math.Min(chosen.BallConfidence, pointConfidence),
            BallSource = chosen.Ball.Source,
        };
    }

    /// <summary>Consecutive frames with the same owner, at least <paramref name="minFrames"/> long. A missing, unusable or contested frame ends a run.</summary>
    private static List<Run> Runs(List<BallFrame> frames, int minFrames)
    {
        var runs = new List<Run>();
        var current = new List<BallFrame>();
        void Close()
        {
            if (current.Count >= minFrames) runs.Add(new Run(current[0].Owner!.Person, current));
            current = [];
        }

        foreach (var frame in frames)
        {
            if (current.Count > 0 && (frame.Owner is null || frame.Owner.Person != current[0].Owner!.Person || frame.Frame != current[^1].Frame + 1)) Close();
            if (frame.Owner is not null) current.Add(frame);
        }

        Close();
        return runs;
    }

    private static (UnknownReason Reason, EventFillDiagnostic Diagnostic) WhyNoRun(List<BallFrame> frames)
    {
        var usable = frames.Where(f => f.Usable).ToList();
        if (usable.Count == 0)
        {
            if (frames.Any(f => f.State == BallFrameState.LowConfidence)) return (UnknownReason.LowConfidence, EventFillDiagnostic.LowBallConfidence);
            if (frames.Any(f => f.State == BallFrameState.NoConfidence)) return (UnknownReason.MissingData, EventFillDiagnostic.NoBallConfidence);
            if (frames.Any(f => f.State == BallFrameState.Conflict)) return (UnknownReason.Ambiguous, EventFillDiagnostic.ConflictingBallRows);
            return frames.Any(f => f.State == BallFrameState.NoPitch)
                ? (UnknownReason.NoCalibration, EventFillDiagnostic.NoPitchPosition)
                : (UnknownReason.NotObserved, EventFillDiagnostic.BallNotSeen);
        }

        if (!usable.Any(f => f.HasTrackPoint)) return (UnknownReason.MissingData, EventFillDiagnostic.NoTrackData);
        if (!usable.Any(f => f.People.Count > 0 || f.TrackConflict)) return (UnknownReason.NoCalibration, EventFillDiagnostic.NoPitchPosition);

        // A frame that lost its owner (or had nobody near) only because somebody has no position: it cannot be judged (F-55).
        if (!usable.Any(f => f.TrackConflict) && usable.Any(f => f.Unpositioned && !f.Contested)) return (UnknownReason.NoCalibration, EventFillDiagnostic.NoPitchPosition);
        var why = usable.Any(f => f.TrackConflict) ? EventFillDiagnostic.ConflictingTrackRows
            : usable.Any(f => f.Owner is not null) ? EventFillDiagnostic.PossessionTooShort
            : usable.Any(f => f.Contested) ? EventFillDiagnostic.Contested
            : EventFillDiagnostic.NobodyNearBall;
        return (UnknownReason.Ambiguous, why);
    }

    /// <summary>The foot position of the player a person put on the event; null keeps the reason of the ball.</summary>
    private static EventFillResult? Fallback(EventFillOptions options, Scene scene, Event e, Window window)
    {
        if (e.Source != Source.Human || !e.PlayerId.TryGetValue(out var player)) return null;
        var points = scene.PointsOfPlayer(player, window);
        if (points.Count == 0) return null;
        if (points.GroupBy(p => (p.Point.TrackId, p.Point.Frame)).Any(g => g.Count() > 1)) return Unknown(e, UnknownReason.Ambiguous, EventFillDiagnostic.ConflictingTrackRows);
        if (points.Any(p => Position(p.Point) is null)) return Unknown(e, UnknownReason.NoCalibration, EventFillDiagnostic.NoPitchPosition);

        var press = e.Span.Start;
        var (track, point) = points.OrderBy(p => Math.Abs(p.Point.Frame - press)).ThenBy(p => p.Point.Frame).ThenBy(p => p.Track.Id).First();
        var chosen = Position(point)!.Value;
        if (points.Any(p => Distance(Position(p.Point)!.Value, chosen) > options.FallbackSpreadMetres + Epsilon))
            return Unknown(e, UnknownReason.Ambiguous, EventFillDiagnostic.FallbackSpread);
        if (e.TeamId.TryGetValue(out var team) && scene.IsCertainlyOtherTeam(new Person(true, player), team))
            return Unknown(e, UnknownReason.Ambiguous, EventFillDiagnostic.FallbackOtherTeam);
        if (ConfidenceOf(point.Source, point.Confidence) is not { } confidence) return Unknown(e, UnknownReason.MissingData, EventFillDiagnostic.NoTrackConfidence);

        return new EventFillResult
        {
            Event = e,
            Outcome = EventFillOutcome.Filled,
            Method = EventFillMethod.Player,
            Location = chosen,
            Track = track,
            TrackPosition = chosen,
            Frame = point.Frame,
            Confidence = confidence,
        };
    }

    // ------------------------------------------------------------------ suggestions

    private static (IReadOnlyList<PlayerSuggestion> Players, IReadOnlyList<TrackNeedingIdentity> Tracks) Suggest(EventFillOptions options, Scene scene, Event e, List<BallFrame> frames)
    {
        var nearest = new Dictionary<Person, (Contender At, BallFrame Frame)>();
        var owned = new Dictionary<Person, int>();
        foreach (var frame in frames.Where(f => f.Usable))
        {
            if (frame.Owner is { } owner) owned[owner.Person] = owned.GetValueOrDefault(owner.Person) + 1;
            foreach (var contender in frame.People)
            {
                if (contender.Distance > options.SuggestRadiusMetres + Epsilon) continue;

                // Frames are in order, so a strictly smaller distance keeps the earlier frame of a tie.
                if (!nearest.TryGetValue(contender.Person, out var best) || contender.Distance < best.At.Distance) nearest[contender.Person] = (contender, frame);
            }
        }

        var team = e.TeamId.IsKnown ? e.TeamId.Value : (Guid?)null;
        var near = nearest
            .Where(p => team is null || !scene.IsCertainlyOtherTeam(p.Key, team.Value))
            .Select(p => (p.Key, p.Value.At, p.Value.Frame, WithBall: owned.GetValueOrDefault(p.Key)))
            .OrderByDescending(p => p.WithBall).ThenBy(p => p.At.Distance).ThenBy(p => p.Key.Id)
            .ToList();

        static Known<double> Confidence(BallFrame frame, Contender at) =>
            ConfidenceOf(at.Point.Source, at.Point.Confidence) is { } c ? Known.Of(Math.Min(c, frame.BallConfidence)) : Known.Unknown<double>(UnknownReason.MissingData);

        return (
            near.Where(p => p.Key.IsPlayer).Take(options.MaxSuggestions)
                .Select(p => new PlayerSuggestion(p.Key.Id, scene.TeamOfPlayer(p.Key.Id), p.At.Track.Id, p.Frame.Frame, p.At.Distance, p.WithBall, Confidence(p.Frame, p.At)))
                .ToList(),
            near.Where(p => !p.Key.IsPlayer)
                .Select(p => new TrackNeedingIdentity(p.At.Track.Id, p.At.Track.TeamId, p.Frame.Frame, p.At.Distance, p.WithBall, Confidence(p.Frame, p.At)))
                .ToList());
    }

    private static EventFillSummary Summarise(List<EventFillResult> results)
    {
        static Dictionary<TKey, int> Count<TKey>(IEnumerable<TKey?> keys)
            where TKey : struct => keys.Where(k => k is not null).GroupBy(k => k!.Value).ToDictionary(g => g.Key, g => g.Count());

        return new EventFillSummary(
            Count(results.Select(r => r.Method)),
            Count(results.Select(r => r.Reason)),
            Count(results.Select(r => r.Diagnostic)),
            Count(results.Select(r => r.Skip)));
    }

    // ------------------------------------------------------------------ values

    /// <summary>A row set by a person counts as 1.0; null when the confidence of another row is not known.</summary>
    private static double? ConfidenceOf(Source source, Known<double> confidence) =>
        source == Source.Human ? 1.0 : confidence.TryGetValue(out var c) && double.IsFinite(c) ? c : null;

    private static PitchPoint? Position(TrackPoint point) => Finite(point.Pitch);

    private static PitchPoint? Finite(Known<PitchPoint> pitch) =>
        pitch.TryGetValue(out var p) && double.IsFinite(p.X) && double.IsFinite(p.Y) ? p : null;

    private static double Distance(PitchPoint a, PitchPoint b) => Math.Sqrt(((a.X - b.X) * (a.X - b.X)) + ((a.Y - b.Y) * (a.Y - b.Y)));

    // ------------------------------------------------------------------ window

    /// <summary>The frames searched for one event, or why they cannot be worked out.</summary>
    private readonly record struct Window(long Start, long End, (UnknownReason Reason, EventFillDiagnostic Diagnostic)? Problem)
    {
        public static Window Of(Video video, EventFillOptions options, long press)
        {
            static Window Fail(UnknownReason reason, EventFillDiagnostic diagnostic) => new(0, -1, (reason, diagnostic));
            if (!video.IsConstantFrameRate) return Fail(UnknownReason.NotApplicable, EventFillDiagnostic.NotConstantFrameRate);
            if (video.FrameRateNum <= 0 || video.FrameRateDen <= 0) return Fail(UnknownReason.MissingData, EventFillDiagnostic.NoFrameRate);
            if (press >= video.FrameCount) return Fail(UnknownReason.MissingData, EventFillDiagnostic.PressOutsideVideo);

            // Integer arithmetic (floor). int * int fits a long, and the end is compared before it is added so that nothing overflows.
            var before = (long)options.BeforeMs * video.FrameRateNum / (1000L * video.FrameRateDen);
            var after = (long)options.AfterMs * video.FrameRateNum / (1000L * video.FrameRateDen);
            var last = video.FrameCount - 1;
            return new Window(Math.Max(0, press - before), after >= last - press ? last : press + after, null);
        }
    }

    // ------------------------------------------------------------------ scene

    /// <summary>One person: a confirmed player (all of that player's tracks), or else a single track.</summary>
    private readonly record struct Person(bool IsPlayer, Guid Id);

    private sealed record Contender(Person Person, Track Track, TrackPoint Point, double Distance);

    private sealed record Run(Person Person, List<BallFrame> Frames);

    private enum BallFrameState
    {
        NotVisible,
        Usable,
        LowConfidence,
        NoConfidence,
        Conflict,
        NoPitch,
    }

    /// <summary>One frame with ball rows and, when the ball is usable, who is around it.</summary>
    private sealed class BallFrame
    {
        public required long Frame { get; init; }

        public required BallFrameState State { get; init; }

        public BallPoint? Ball { get; init; }

        public double BallConfidence { get; init; }

        public bool Usable => State == BallFrameState.Usable;

        /// <summary>One entry per person with a position: the person's nearest track, nearest person first.</summary>
        public List<Contender> People { get; init; } = [];

        public Contender? Owner { get; init; }

        public bool Contested { get; init; }

        public bool HasTrackPoint { get; init; }

        public bool TrackConflict { get; init; }

        /// <summary>A contending track has a point here without a pitch position: nobody owns the frame.</summary>
        public bool Unpositioned { get; init; }
    }

    /// <summary>The input indexed by frame. A ball frame is worked out once and shared by all events that look at it.</summary>
    private sealed class Scene
    {
        private readonly EventFillOptions _options;
        private readonly long[] _ballFrames;
        private readonly Dictionary<long, List<BallPoint>> _balls = [];
        private readonly Dictionary<long, BallFrame> _cache = [];
        private readonly Dictionary<Guid, Track> _tracks = [];
        private readonly Dictionary<long, List<(Track Track, TrackPoint Point)>> _points = [];
        private readonly Dictionary<Guid, List<(Track Track, TrackPoint Point)>> _playerPoints = [];
        private readonly Dictionary<Guid, Guid> _roster = [];
        private readonly HashSet<Guid> _teamDisputed = [];

        public Scene(EventFillInput input)
        {
            _options = input.Options;
            foreach (var player in input.Players) _roster[player.Id] = player.TeamId;

            // Referees and other persons never contend; an unknown role still does.
            foreach (var track in input.Tracks)
            {
                if (track.VideoId != input.Video.Id || track.IsDeleted || track.Role is { IsKnown: true, Value: TrackRole.Referee or TrackRole.Other }) continue;
                _tracks[track.Id] = track;
                var person = PersonOf(track);
                if (person.IsPlayer && track.TeamId.TryGetValue(out var team) && _roster.TryGetValue(person.Id, out var roster) && team != roster) _teamDisputed.Add(person.Id);
            }

            // Repeats (overlapping windows) stay here and are judged only where a frame is read: hashing every row of a whole match first would cost more than the plan itself.
            foreach (var point in input.TrackPoints)
            {
                if (!_tracks.TryGetValue(point.TrackId, out var track)) continue;
                if (!_points.TryGetValue(point.Frame, out var here)) _points[point.Frame] = here = new(Math.Min(_tracks.Count, 32)); // a frame holds the players in view, not every track of the match
                here.Add((track, point));
                var person = PersonOf(track);
                if (person.IsPlayer && input.Options.AllowPlayerFallback) Add(_playerPoints, person.Id, (track, point));
            }

            foreach (var ball in input.Ball.Distinct())
            {
                if (ball.VideoId == input.Video.Id) Add(_balls, ball.Frame, ball);
            }

            _ballFrames = [.. _balls.Keys.Order()];
        }

        public List<BallFrame> Frames(Window window)
        {
            var index = Array.BinarySearch(_ballFrames, window.Start);
            if (index < 0) index = ~index;
            var frames = new List<BallFrame>();
            for (; index < _ballFrames.Length && _ballFrames[index] <= window.End; index++) frames.Add(FrameAt(_ballFrames[index]));
            return frames;
        }

        /// <summary>The player's rows in the window, identical repeats dropped.</summary>
        public List<(Track Track, TrackPoint Point)> PointsOfPlayer(Guid player, Window window) =>
            _playerPoints.TryGetValue(player, out var all) ? all.Where(p => p.Point.Frame >= window.Start && p.Point.Frame <= window.End).Distinct().ToList() : [];

        /// <summary>Team of a confirmed player: the roster's, unless a person gave one of the player's tracks another team.</summary>
        public Known<Guid> TeamOfPlayer(Guid player) =>
            _teamDisputed.Contains(player) ? Known.Unknown<Guid>(UnknownReason.Ambiguous)
            : _roster.TryGetValue(player, out var team) ? Known.Of(team)
            : Known.Unknown<Guid>(UnknownReason.MissingData);

        /// <summary>True only when it is certain: the roster team of a confirmed player, or a team a person set on a track. A CV colour team is never certain.</summary>
        public bool IsCertainlyOtherTeam(Person person, Guid team)
        {
            if (person.IsPlayer) return TeamOfPlayer(person.Id) is { IsKnown: true } own && own.Value != team;
            var track = _tracks[person.Id];
            return track.IdentitySource == Source.Human && track.TeamId.TryGetValue(out var set) && set != team;
        }

        private static Person PersonOf(Track track) =>
            track.IdentitySource == Source.Human && track.PlayerId.TryGetValue(out var player) ? new Person(true, player) : new Person(false, track.Id);

        private static void Add<TKey, TValue>(Dictionary<TKey, List<TValue>> map, TKey key, TValue value)
            where TKey : notnull
        {
            if (!map.TryGetValue(key, out var list)) map[key] = list = [];
            list.Add(value);
        }

        private BallFrame FrameAt(long frame)
        {
            if (!_cache.TryGetValue(frame, out var result)) _cache[frame] = result = Build(frame, _balls[frame]);
            return result;
        }

        private BallFrame Build(long frame, List<BallPoint> rows)
        {
            if (rows.Count > 1) return new BallFrame { Frame = frame, State = BallFrameState.Conflict };
            var ball = rows[0];
            var confidence = ConfidenceOf(ball.Source, ball.Confidence);
            var state = ball.State is not { IsKnown: true, Value: BallState.Visible } ? BallFrameState.NotVisible
                : Finite(ball.Pitch) is null ? BallFrameState.NoPitch
                : confidence is null ? BallFrameState.NoConfidence
                : confidence < _options.MinBallConfidence - ConfidenceTolerance ? BallFrameState.LowConfidence
                : BallFrameState.Usable;
            if (state != BallFrameState.Usable) return new BallFrame { Frame = frame, State = state };

            var spot = ball.Pitch.Value;
            var people = new Dictionary<Person, Contender>();
            var hasPoint = false;
            var conflict = false;
            var unpositioned = false;
            if (_points.TryGetValue(frame, out var here))
            {
                // The first row of each track, and whether another row of it says something else.
                var tracks = new Dictionary<Guid, (Track Track, TrackPoint Point, bool Differs)>(here.Count);
                foreach (var (track, point) in here)
                {
                    if (!tracks.TryGetValue(point.TrackId, out var first)) tracks[point.TrackId] = (track, point, false);
                    else if (!first.Differs && point != first.Point) tracks[point.TrackId] = (first.Track, first.Point, true);
                }

                people.EnsureCapacity(tracks.Count);
                foreach (var (track, point, differs) in tracks.Values)
                {
                    hasPoint = true;
                    if (differs)
                    {
                        conflict = true;
                        continue;
                    }

                    if (Position(point) is not { } position)
                    {
                        unpositioned = true;
                        continue;
                    }

                    var contender = new Contender(PersonOf(track), track, point, Distance(position, spot));
                    if (!people.TryGetValue(contender.Person, out var other) || contender.Distance < other.Distance
                        || (contender.Distance == other.Distance && contender.Track.Id.CompareTo(other.Track.Id) < 0))
                    {
                        people[contender.Person] = contender;
                    }
                }
            }

            var sorted = new List<Contender>(people.Values);
            sorted.Sort(static (a, b) => a.Distance.CompareTo(b.Distance) is var near && near != 0 ? near : a.Track.Id.CompareTo(b.Track.Id));
            var within = sorted.Count > 0 && sorted[0].Distance <= _options.OwnRadiusMetres + Epsilon;
            var clear = sorted.Count < 2 || sorted[1].Distance - sorted[0].Distance >= _options.MarginMetres - Epsilon;
            return new BallFrame
            {
                Frame = frame,
                State = state,
                Ball = ball,
                BallConfidence = confidence!.Value,
                People = sorted,
                Owner = within && clear && !conflict && !unpositioned ? sorted[0] : null,
                Unpositioned = unpositioned,
                Contested = within && !clear,
                HasTrackPoint = hasPoint,
                TrackConflict = conflict,
            };
        }
    }
}
