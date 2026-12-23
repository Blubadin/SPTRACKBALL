using Sptb.Analytics.Tracking;
using Sptb.Domain;

namespace Sptb.Analytics.Possession;

/// <summary>One person (confirmed player, else one track) in one video. <see cref="Side"/>: 0 home, 1 away, -1 unidentified.</summary>
internal sealed record PossessionPerson(VideoId Video, int Side, IReadOnlyList<TrackWithPoints> Tracks);

/// <summary>Who is nearest to the ball in every frame of one part.</summary>
internal sealed class PossessionNearest
{
    internal const byte InterpolatedNotUsed = 1;
    internal const byte PositionUnusable = 2;
    internal const byte DuplicatePoint = 3;

    internal PossessionNearest(int length)
    {
        for (var s = 0; s < 3; s++)
        {
            Distance[s] = new double[length];
            Array.Fill(Distance[s], double.PositiveInfinity);
        }

        for (var s = 0; s < 2; s++)
        {
            Track[s] = new Guid[length];
            IsInterpolated[s] = new bool[length];
        }

        Problem = new byte[length];
        Stamp = new int[length];
    }

    /// <summary>[0] home, [1] away, [2] unidentified.</summary>
    internal double[][] Distance { get; } = new double[3][];

    internal Guid[][] Track { get; } = new Guid[2][];

    internal bool[][] IsInterpolated { get; } = new bool[2][];

    internal byte[] Problem { get; }

    /// <summary>Number of the last person that had a point in the frame.</summary>
    internal int[] Stamp { get; }
}

internal static class PossessionPeople
{
    /// <summary>Groups the tracks into people and counts what was left out.</summary>
    internal static List<PossessionPerson> Build(
        PossessionInput input, Dictionary<VideoId, PossessionPart[]> partsByVideo, ref PossessionDiagnostics diagnostics)
    {
        var home = input.Match.HomeTeamId;
        var away = input.Match.AwayTeamId;
        var roster = new Dictionary<Guid, Guid?>();
        foreach (var p in input.Players)
        {
            if (!roster.TryGetValue(p.Id, out var team)) roster[p.Id] = p.TeamId;
            else if (team != p.TeamId) roster[p.Id] = null; // two different teams for one player: do not pick one
        }

        int given = 0, deleted = 0, excluded = 0, unidentified = 0, used = 0, otherPoints = 0, notInRoster = 0, mismatch = 0, noHalf = 0, outside = 0;
        var groups = new Dictionary<(bool IsPlayer, Guid Id, VideoId Video), List<TrackWithPoints>>();
        foreach (var tw in input.Tracks)
        {
            given++;
            var t = tw.Track;
            if (t.IsDeleted)
            {
                deleted++;
                continue;
            }

            if (t.Role.TryGetValue(out var role) && role is not (TrackRole.Player or TrackRole.Goalkeeper))
            {
                excluded++;
                continue;
            }

            var hasHalf = partsByVideo.TryGetValue(t.VideoId, out var videoParts);
            foreach (var point in tw.Points)
            {
                if (point.TrackId != t.Id) otherPoints++;
                else if (!hasHalf || Find(videoParts!, point.Frame) is null) outside++;
            }

            if (!hasHalf)
            {
                noHalf++;
                continue;
            }

            used++;

            var isPlayer = t.PlayerId.TryGetValue(out var playerId);
            if (isPlayer)
            {
                if (!roster.TryGetValue(playerId, out var rosterTeam)) notInRoster++;
                else if (rosterTeam is { } rt && t.TeamId.TryGetValue(out var trackTeam) && trackTeam != rt) mismatch++;
            }

            var key = (isPlayer, isPlayer ? playerId : t.Id, t.VideoId);
            if (!groups.TryGetValue(key, out var list)) groups[key] = list = [];
            list.Add(tw);
        }

        var people = new List<PossessionPerson>(groups.Count);
        foreach (var ((isPlayer, id, video), list) in groups)
        {
            Guid? team;
            if (isPlayer && roster.TryGetValue(id, out var rosterTeam))
            {
                team = rosterTeam;
            }
            else
            {
                var teams = list.Where(w => w.Track.TeamId.IsKnown).Select(w => w.Track.TeamId.Value).Distinct().ToList();
                team = teams.Count == 1 ? teams[0] : null;
            }

            var roleKnown = list.Any(w => w.Track.Role.IsKnown);
            var side = !roleKnown || home == away || team is null ? -1 : team == home ? 0 : team == away ? 1 : -1;
            if (side < 0) unidentified += list.Count;
            people.Add(new PossessionPerson(video, side, list));
        }

        diagnostics = diagnostics with
        {
            TracksGiven = given,
            TracksDeleted = deleted,
            TracksExcludedRole = excluded,
            TracksUnidentified = unidentified,
            TracksUsed = used,
            PointsOfOtherTrack = otherPoints,
            PlayerNotInRoster = notInRoster,
            PlayerTeamMismatch = mismatch,
            TracksOnVideoWithoutHalf = noHalf,
            PointsOutsideHalves = outside,
        };
        return people;
    }

    /// <summary>Fills one <see cref="PossessionNearest"/> per part. Distances are only taken where the ball has a position.</summary>
    internal static PossessionNearest[] Measure(
        IReadOnlyList<PossessionPerson> people,
        IReadOnlyList<PossessionPart> parts,
        Dictionary<VideoId, PossessionPart[]> partsByVideo,
        IReadOnlyList<PitchPoint[]> ball,
        PossessionOptions options)
    {
        var nearest = new PossessionNearest[parts.Count];
        var index = new Dictionary<PossessionPart, int>(parts.Count);
        for (var i = 0; i < parts.Count; i++)
        {
            nearest[i] = new PossessionNearest(parts[i].Length);
            index[parts[i]] = i;
        }

        for (var p = 0; p < people.Count; p++)
        {
            var person = people[p];
            var stamp = p + 1;
            if (!partsByVideo.TryGetValue(person.Video, out var videoParts)) continue;
            foreach (var tw in person.Tracks)
            {
                var id = tw.Track.Id;
                foreach (var point in tw.Points)
                {
                    if (point.TrackId != id) continue;
                    var part = Find(videoParts, point.Frame);
                    if (part is null) continue;
                    var k = index[part];
                    var n = nearest[k];
                    var f = (int)(point.Frame - part.Start);
                    if (n.Stamp[f] == stamp)
                    {
                        n.Problem[f] = PossessionNearest.DuplicatePoint;
                        continue;
                    }

                    n.Stamp[f] = stamp;
                    var interpolated = point.Source == Source.Interpolated;
                    if (!point.Pitch.TryGetValue(out var at) || !double.IsFinite(at.X) || !double.IsFinite(at.Y))
                    {
                        n.Problem[f] = Math.Max(n.Problem[f], PossessionNearest.PositionUnusable);
                        continue;
                    }

                    if (interpolated && !options.UseInterpolatedPlayers)
                    {
                        n.Problem[f] = Math.Max(n.Problem[f], PossessionNearest.InterpolatedNotUsed);
                        continue;
                    }

                    var b = ball[k][f];
                    if (double.IsNaN(b.X)) continue;
                    var dx = at.X - b.X;
                    var dy = at.Y - b.Y;
                    var d = Math.Sqrt((dx * dx) + (dy * dy));
                    var side = person.Side < 0 ? 2 : person.Side;
                    var best = n.Distance[side][f];
                    if (side == 2)
                    {
                        if (d < best) n.Distance[side][f] = d;
                    }
                    else if (d < best || (d == best && id.CompareTo(n.Track[side][f]) < 0))
                    {
                        n.Distance[side][f] = d;
                        n.Track[side][f] = id;
                        n.IsInterpolated[side][f] = interpolated;
                    }
                }
            }
        }

        return nearest;
    }

    internal static PossessionPart? Find(PossessionPart[] sorted, long frame)
    {
        int lo = 0, hi = sorted.Length - 1;
        while (lo <= hi)
        {
            var mid = (lo + hi) / 2;
            var part = sorted[mid];
            if (frame < part.Start) hi = mid - 1;
            else if (frame > part.End) lo = mid + 1;
            else return part;
        }

        return null;
    }
}
