using Sptb.Analytics.Tracking;
using Sptb.Domain;

namespace Sptb.Analytics.RingOverlay;

/// <summary>The speed of every track per frame, for the label beside a ring (T40a). Read-only; made by <see cref="FrameSpeedCalculator.Compute"/>.</summary>
public sealed class FrameSpeeds
{
    private readonly Dictionary<Guid, TrackSpeeds> _tracks;

    internal FrameSpeeds(Dictionary<Guid, TrackSpeeds> tracks) => _tracks = tracks;

    /// <summary>
    /// The speed of a track in a frame in km/h, or the reason it is UNKNOWN: <see cref="UnknownReason.MissingData"/> (the track is not in the input or is deleted, or the video has no
    /// frame rate), <see cref="UnknownReason.NotObserved"/> (no point, or a point that was not seen), <see cref="UnknownReason.Ambiguous"/> (two points of the track, or a position that
    /// is not a number), <see cref="UnknownReason.NoCalibration"/> (no pitch size, or the point's own reason), <see cref="UnknownReason.NotApplicable"/> (variable frame rate, or no
    /// smoothing) or <see cref="UnknownReason.LowConfidence"/> (no direct speed could be computed, also where two tracks of one player have a point in the same frame, or it is above
    /// the limit). Never 0 in place of unknown.
    /// </summary>
    /// <param name="trackId">The track.</param>
    /// <param name="frame">The frame.</param>
    /// <returns>The speed.</returns>
    public Known<double> KmhAt(Guid trackId, long frame)
    {
        if (!_tracks.TryGetValue(trackId, out var track)) return Known.Unknown<double>(UnknownReason.MissingData);
        var i = Array.BinarySearch(track.Frames, frame);
        if (i < 0) return Known.Unknown<double>(UnknownReason.NotObserved);
        return double.IsNaN(track.Kmh[i]) ? Known.Unknown<double>(track.Reasons[i]) : Known.Of(track.Kmh[i]);
    }

    /// <summary>One track, compactly: the frames that have a point (sorted, each once), the speed (NaN = unknown) and the reason where it is unknown.</summary>
    internal readonly record struct TrackSpeeds(long[] Frames, double[] Kmh, UnknownReason[] Reasons);
}

/// <summary>
/// The speed to show per frame (T40a). It is the speed T21a computes itself, before any edge value is held: nothing is borrowed from a neighbouring frame and no formula differs from
/// <see cref="TrackStatsCalculator"/>. Pure: no I/O, the input is never changed, and the order of tracks and points does not matter.
/// </summary>
/// <remarks>
/// <list type="bullet">
/// <item>Only points that were seen (<see cref="Source.Cv"/> or <see cref="Source.Human"/>) are used: filled-in, inferred and imported positions cannot influence a label, whatever
/// <see cref="TrackStatsOptions.UseInterpolatedPoints"/> says. <see cref="TrackStatsOptions.HoldEdgeSpeed"/> has no effect either.</item>
/// <item><see cref="TrackStatsInput.Filter"/> is not applied: every track that is not deleted gets a speed, a referee too.</item>
/// <item>The first and last half smoothing window of a segment have no speed. A caller that passes only a slice of the frames can therefore get another answer near the ends of the
/// slice, and should pass half a smoothing window plus <see cref="TrackStatsOptions.MaxGapSeconds"/> plus half the outlier window more on both sides (about 1.2 s with the
/// defaults), and all tracks of the same player.</item>
/// </list>
/// </remarks>
public static class FrameSpeedCalculator
{
    /// <summary>Computes the speeds of all tracks of the input.</summary>
    /// <param name="input">The data.</param>
    /// <param name="options">The parameters; <see cref="TrackStatsOptions.Default"/> when null.</param>
    /// <returns>The speeds.</returns>
    /// <exception cref="ArgumentException">The options cannot be used.</exception>
    /// <exception cref="InvalidOperationException">The frames of one player or track span more than 50 million frames.</exception>
    public static FrameSpeeds Compute(TrackStatsInput input, TrackStatsOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(input);
        var opt = options ?? TrackStatsOptions.Default;
        opt.Validate();
        var c = new StatsContext(input, opt with { UseInterpolatedPoints = false });

        // one person (a confirmed player) is one series, as in the statistics; every other track stands alone
        var subjects = new Dictionary<(bool IsPlayer, Guid Id), List<TrackWithPoints>>();
        foreach (var tw in input.Tracks)
        {
            var t = tw.Track;
            if (t.IsDeleted) continue;
            var key = t.PlayerId.TryGetValue(out var player) ? (true, player) : (false, t.Id);
            if (!subjects.TryGetValue(key, out var list)) subjects[key] = list = [];
            list.Add(tw);
        }

        var result = new Dictionary<Guid, FrameSpeeds.TrackSpeeds>();
        foreach (var ((isPlayer, id), list) in subjects)
        {
            list.Sort((a, b) => a.Track.Id.CompareTo(b.Track.Id));
            var usable = list.Where(tw => c.Clocks.ContainsKey(tw.Track.VideoId))
                // the list is copied only when something has to go: a track can have 81,000 points
                .Select(tw => tw.Points.All(IsSeen) ? tw : tw with { Points = [.. tw.Points.Where(IsSeen)] })
                .ToList();
            var speeds = new List<FrameSpeedSeries>();
            if (usable.Count > 0)
            {
                // Reported = false: no statistics are summed, so team, role and group factory are never asked for
                var work = new SubjectWork(isPlayer ? id : null, usable, usable[0].Track.TeamId, usable[0].Track.Role,
                    (team, key) => new GroupAccumulator(opt.SpeedZones.Count, c.DirectionOf(team, key)))
                {
                    Reported = false,
                    NeedsShape = false,
                    FrameSpeeds = speeds,
                };
                SeriesProcessor.ProcessSubject(c, work);
            }

            foreach (var sameTrack in list.GroupBy(tw => tw.Track.Id))
            {
                var video = sameTrack.First().Track.VideoId;
                result[sameTrack.Key] = Label(c, video, sameTrack, speeds.Find(s => s.Video == video));
            }
        }

        return new FrameSpeeds(result);
    }

    private static bool IsSeen(TrackPoint point) => point.Source is Source.Cv or Source.Human;

    private static FrameSpeeds.TrackSpeeds Label(StatsContext c, VideoId video, IEnumerable<TrackWithPoints> track, FrameSpeedSeries? series)
    {
        var points = track.SelectMany(tw => tw.Points.Where(p => p.TrackId == tw.Track.Id)).OrderBy(p => p.Frame).ToArray();
        var frames = new List<long>(points.Length);
        var kmh = new List<double>(points.Length);
        var reasons = new List<UnknownReason>(points.Length);
        for (var i = 0; i < points.Length;)
        {
            var frame = points[i].Frame;
            var j = i + 1;
            while (j < points.Length && points[j].Frame == frame) j++;
            var speed = j - i == 1 ? SpeedOf(c, video, points[i], series) : Known.Unknown<double>(UnknownReason.Ambiguous);
            frames.Add(frame);
            kmh.Add(speed.TryGetValue(out var v) ? v : double.NaN);
            reasons.Add(speed.Reason ?? default);
            i = j;
        }

        return new FrameSpeeds.TrackSpeeds([.. frames], [.. kmh], [.. reasons]);
    }

    private static Known<double> SpeedOf(StatsContext c, VideoId video, TrackPoint point, FrameSpeedSeries? series)
    {
        static Known<double> No(UnknownReason reason) => Known.Unknown<double>(reason);

        if (!IsSeen(point)) return No(UnknownReason.NotObserved);
        if (!c.Clocks.ContainsKey(video)) return No(c.Problems.TryGetValue(video, out var why) ? why : UnknownReason.MissingData);
        if (!c.PitchKnown) return No(UnknownReason.NoCalibration);
        if (!point.Pitch.TryGetValue(out var pitch)) return No(point.Pitch.Reason ?? UnknownReason.MissingData);
        if (!double.IsFinite(pitch.X) || !double.IsFinite(pitch.Y)) return No(UnknownReason.Ambiguous);
        if (c.Options.Smoothing == SmoothingMode.None) return No(UnknownReason.NotApplicable);
        if (series is null) return No(UnknownReason.LowConfidence);
        var offset = point.Frame - series.FirstFrame;
        if (offset < 0 || offset >= series.MetresPerSecond.Length) return No(UnknownReason.LowConfidence);
        var speed = series.MetresPerSecond[offset];
        return double.IsNaN(speed) || speed > c.Options.MaxSpeedMetresPerSecond ? No(UnknownReason.LowConfidence) : Known.Of(speed * 3.6);
    }
}
