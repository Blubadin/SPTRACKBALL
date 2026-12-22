using Sptb.Domain;

namespace Sptb.Analytics.Tracking;

/// <summary>Turns track points into coverage segments (T39). Frames without a point inside the life are missing or unknown, never seen.</summary>
public static class TrackCoverageBuilder
{
    /// <summary>The coverage of one track.</summary>
    /// <param name="points">Points of that one track, in any order. Points outside the range are ignored.</param>
    /// <param name="rangeStart">First frame of the range.</param>
    /// <param name="rangeEnd">Last frame of the range.</param>
    /// <param name="life">First and last frame of the whole track when known; a point of the range outside it extends it.</param>
    /// <returns>The coverage.</returns>
    public static TrackCoverage Build(IEnumerable<TrackPoint> points, long rangeStart, long rangeEnd, FrameSpan? life)
    {
        ArgumentNullException.ThrowIfNull(points);
        CheckRange(rangeStart, rangeEnd);
        var accumulator = new Accumulator();
        foreach (var point in points.Where(p => p.Frame >= rangeStart && p.Frame <= rangeEnd).OrderBy(p => p.Frame))
        {
            accumulator.Add(point.Frame, StateOf(point.Source));
        }

        return accumulator.Finish(rangeStart, rangeEnd, life);
    }

    /// <summary>The coverage of many tracks in one pass. Memory grows with the number of segments, not with the number of points.</summary>
    /// <param name="points">Points of any number of tracks, in frame order.</param>
    /// <param name="rangeStart">First frame of the range.</param>
    /// <param name="rangeEnd">Last frame of the range.</param>
    /// <param name="lives">The life of each track by id.</param>
    /// <returns>One coverage for every track that has a life or a point in the range.</returns>
    /// <exception cref="ArgumentException">The points of a track go back in frames.</exception>
    public static IReadOnlyDictionary<Guid, TrackCoverage> BuildAll(IEnumerable<TrackPoint> points, long rangeStart, long rangeEnd, IReadOnlyDictionary<Guid, FrameSpan> lives)
    {
        ArgumentNullException.ThrowIfNull(points);
        ArgumentNullException.ThrowIfNull(lives);
        CheckRange(rangeStart, rangeEnd);
        var tracks = new Dictionary<Guid, Accumulator>(lives.Count);
        foreach (var point in points)
        {
            var frame = point.Frame;
            if (frame < rangeStart || frame > rangeEnd) continue;
            if (!tracks.TryGetValue(point.TrackId, out var accumulator)) tracks.Add(point.TrackId, accumulator = new Accumulator());
            accumulator.Add(frame, StateOf(point.Source));
        }

        foreach (var id in lives.Keys)
        {
            if (!tracks.ContainsKey(id)) tracks.Add(id, new Accumulator());
        }

        return tracks.ToDictionary(t => t.Key, t => t.Value.Finish(rangeStart, rangeEnd, lives.TryGetValue(t.Key, out var life) ? life : null));
    }

    private static void CheckRange(long rangeStart, long rangeEnd)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(rangeStart);
        ArgumentOutOfRangeException.ThrowIfLessThan(rangeEnd, rangeStart);
    }

    private static TrackCoverageState StateOf(Source source) => source switch
    {
        Source.Cv => TrackCoverageState.Seen,
        Source.Interpolated => TrackCoverageState.Filled,
        Source.Human => TrackCoverageState.Edited,
        _ => TrackCoverageState.Missing, // inferred, imported or a source this program does not know: UNKNOWN
    };

    /// <summary>Adds frames to the end of a list, joining them to the last segment when they touch it and share its state.</summary>
    private static void Append(List<TrackCoverageSegment> segments, long start, long end, TrackCoverageState state)
    {
        if (segments.Count > 0 && segments[^1] is var last && last.State == state && last.End + 1 == start)
        {
            segments[^1] = last with { End = end };
        }
        else
        {
            segments.Add(new TrackCoverageSegment(start, end, state));
        }
    }

    /// <summary>The points of one track as they arrive in frame order: kept as segments, never as one object per frame.</summary>
    private sealed class Accumulator
    {
        private readonly List<TrackCoverageSegment> _points = [];
        private long _frame = -1;
        private TrackCoverageState _state;

        internal void Add(long frame, TrackCoverageState state)
        {
            if (frame == _frame)
            {
                if (state != _state) _state = TrackCoverageState.Missing; // two rows of one frame disagree: never guess
                return;
            }

            if (frame < _frame) throw new ArgumentException("The points of a track must be in frame order.");
            Flush();
            _frame = frame;
            _state = state;
        }

        private void Flush()
        {
            if (_frame >= 0) Append(_points, _frame, _frame, _state);
        }

        internal TrackCoverage Finish(long rangeStart, long rangeEnd, FrameSpan? declared)
        {
            Flush();
            var life = declared;
            if (_points.Count > 0)
            {
                long first = _points[0].Start, last = _points[^1].End;
                life = declared is { } d ? new FrameSpan(Math.Min(d.Start, first), Math.Max(d.End, last)) : new FrameSpan(first, last);
            }

            var segments = new List<TrackCoverageSegment>(_points.Count + 3);
            if (life is { } span && span.Start <= rangeEnd && span.End >= rangeStart)
            {
                long from = Math.Max(span.Start, rangeStart), to = Math.Min(span.End, rangeEnd);
                if (from > rangeStart) Append(segments, rangeStart, from - 1, TrackCoverageState.Outside);
                var next = from;
                foreach (var run in _points)
                {
                    if (run.Start > next) Append(segments, next, run.Start - 1, TrackCoverageState.Missing);
                    Append(segments, run.Start, run.End, run.State);
                    next = run.End + 1;
                }

                if (next <= to) Append(segments, next, to, TrackCoverageState.Missing);
                if (to < rangeEnd) Append(segments, to + 1, rangeEnd, TrackCoverageState.Outside);
            }
            else
            {
                Append(segments, rangeStart, rangeEnd, TrackCoverageState.Outside);
            }

            return new TrackCoverage(rangeStart, rangeEnd, life, segments, Summarize(segments, rangeStart, rangeEnd, life));
        }

        private static TrackCoverageSummary Summarize(List<TrackCoverageSegment> segments, long rangeStart, long rangeEnd, FrameSpan? life)
        {
            long seen = 0, filled = 0, edited = 0, missing = 0, longest = 0;
            var gaps = 0;
            var cut = false;
            foreach (var s in segments)
            {
                switch (s.State)
                {
                    case TrackCoverageState.Seen: seen += s.Length; break;
                    case TrackCoverageState.Filled: filled += s.Length; break;
                    case TrackCoverageState.Edited: edited += s.Length; break;
                    case TrackCoverageState.Missing:
                        missing += s.Length;
                        gaps++;
                        longest = Math.Max(longest, s.Length);
                        cut |= (s.Start == rangeStart && life!.Value.Start < rangeStart) || (s.End == rangeEnd && life!.Value.End > rangeEnd);
                        break;
                }
            }

            return new TrackCoverageSummary(seen + filled + edited + missing, seen, filled, edited, missing, gaps, longest, cut);
        }
    }
}
