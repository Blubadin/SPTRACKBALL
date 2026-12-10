using Sptb.Analytics.Tagging;
using Sptb.Domain;

namespace Sptb.Analytics.Tracking;

internal readonly record struct VideoClock(double Fps, double FrameSeconds);

internal readonly record struct PeriodSpan(int Index, long Start, long End);

/// <summary>Everything the calculator looks up while it works, built once from the input. Read-only afterwards, so threads may share it.</summary>
internal sealed class StatsContext
{
    internal const int UnknownPeriodKey = -1;
    internal const double EdgeToleranceMetres = 1e-9;
    private const long MaxGridCells = 4_000_000;

    private readonly Dictionary<(int Period, Guid Team), Known<PlayDirection>> _directions = [];

    internal StatsContext(TrackStatsInput input, TrackStatsOptions options)
    {
        Input = input;
        Options = options;
        Filter = input.Filter ?? TrackStatsFilter.All;
        Length = input.Match.PitchLength;
        Width = input.Match.PitchWidth;
        PitchKnown = Length.TryGetValue(out var l) & Width.TryGetValue(out var w) && l > 0 && w > 0;
        L = PitchKnown ? l : 0;
        W = PitchKnown ? w : 0;
        if (PitchKnown)
        {
            Columns = Math.Max(1, (int)Math.Ceiling(L / options.HeatmapCellMetres - 1e-9));
            Rows = Math.Max(1, (int)Math.Ceiling(W / options.HeatmapCellMetres - 1e-9));
            if ((long)Columns * Rows > MaxGridCells) throw new ArgumentException("HeatmapCellMetres makes a grid of more than 4 million cells.");
        }

        AllowedRoles = Filter.Roles is null ? [TrackRole.Player, TrackRole.Goalkeeper] : [.. Filter.Roles];
        foreach (var v in input.Videos)
        {
            if (Clocks.ContainsKey(v.Id) || Problems.ContainsKey(v.Id)) continue;
            if (!v.IsConstantFrameRate) Problems[v.Id] = UnknownReason.NotApplicable;
            else if (v.FrameRateNum <= 0 || v.FrameRateDen <= 0) Problems[v.Id] = UnknownReason.MissingData;
            else Clocks[v.Id] = new VideoClock((double)v.FrameRateNum / v.FrameRateDen, (double)v.FrameRateDen / v.FrameRateNum);
        }

        var byVideo = new Dictionary<VideoId, List<PeriodSpan>>();
        var indexes = new SortedSet<int>();
        foreach (var p in input.Periods.OrderBy(p => p.Index).ThenBy(p => p.VideoId.Hex, StringComparer.Ordinal))
        {
            if (p.MatchId != input.Match.Id) continue;
            if (!p.Span.Start.TryGetValue(out var s) || !p.Span.End.TryGetValue(out var e) || s < 0 || e < s)
            {
                PeriodsIgnored++;
                continue;
            }

            if (!byVideo.TryGetValue(p.VideoId, out var list)) byVideo[p.VideoId] = list = [];
            list.Add(new PeriodSpan(p.Index, s, e));
            indexes.Add(p.Index);
        }

        foreach (var (video, list) in byVideo)
        {
            list.Sort((a, b) => a.Start != b.Start ? a.Start.CompareTo(b.Start) : a.Index.CompareTo(b.Index));
            PeriodsByVideo[video] = [.. list];
        }

        PeriodIndexes = [.. indexes];
        GroupKeys = [.. indexes.Where(i => Filter.Period.Matches(i))];

        foreach (var d in input.AttackingDirections)
        {
            if (d.MatchId == input.Match.Id) _directions.TryAdd((d.PeriodIndex, d.TeamId), d.Direction);
        }

        var order = new List<Guid> { input.Match.HomeTeamId };
        if (input.Match.AwayTeamId != input.Match.HomeTeamId) order.Add(input.Match.AwayTeamId);
        foreach (var id in input.Teams.Select(t => t.Id).Distinct().Order())
        {
            if (!order.Contains(id)) order.Add(id);
        }

        TeamOrder = order;
        foreach (var t in input.Teams) Teams.TryAdd(t.Id, t);
        foreach (var p in input.Players) Players.TryAdd(p.Id, p);
    }

    internal TrackStatsInput Input { get; }

    internal TrackStatsOptions Options { get; }

    internal TrackStatsFilter Filter { get; }

    internal Known<double> Length { get; }

    internal Known<double> Width { get; }

    internal bool PitchKnown { get; }

    internal double L { get; }

    internal double W { get; }

    internal int Columns { get; }

    internal int Rows { get; }

    internal HashSet<TrackRole> AllowedRoles { get; }

    internal Dictionary<VideoId, VideoClock> Clocks { get; } = [];

    internal Dictionary<VideoId, UnknownReason> Problems { get; } = [];

    internal Dictionary<VideoId, PeriodSpan[]> PeriodsByVideo { get; } = [];

    internal IReadOnlyList<int> PeriodIndexes { get; }

    internal IReadOnlyList<int> GroupKeys { get; }

    internal int PeriodsIgnored { get; }

    /// <summary>Home, away, then the other teams of the list by id (never the order the caller happened to give).</summary>
    internal IReadOnlyList<Guid> TeamOrder { get; }

    internal Dictionary<Guid, Team> Teams { get; } = [];

    internal Dictionary<Guid, Player> Players { get; } = [];

    internal static int PeriodKeyAt(PeriodSpan[] spans, long frame)
    {
        foreach (var s in spans)
        {
            if (frame >= s.Start && frame <= s.End) return s.Index;
        }

        return UnknownPeriodKey;
    }

    internal int PeriodKeyAt(VideoId video, long frame) => PeriodsByVideo.TryGetValue(video, out var spans) ? PeriodKeyAt(spans, frame) : UnknownPeriodKey;

    /// <summary>Does this frame belong to what the filter asks for (time window and half)?</summary>
    internal bool InScope(VideoId video, long frame, int periodKey)
    {
        if (Filter.Window is { } w && (w.VideoId != video || !w.Span.Contains(frame))) return false;
        return Filter.Period.Matches(periodKey == UnknownPeriodKey ? null : periodKey);
    }

    internal Known<PlayDirection> DirectionOf(Known<Guid> team, int periodKey)
    {
        if (periodKey == UnknownPeriodKey || !team.TryGetValue(out var t)) return Known.Unknown<PlayDirection>(UnknownReason.NotTagged);
        return _directions.TryGetValue((periodKey, t), out var d) ? d : Known.Unknown<PlayDirection>(UnknownReason.NotTagged);
    }

    /// <summary>Frames of a half that the time window leaves (all of them without a window).</summary>
    internal long WindowFramesOf(int periodIndex)
    {
        long total = 0;
        foreach (var (video, spans) in PeriodsByVideo)
        {
            foreach (var s in spans)
            {
                if (s.Index != periodIndex) continue;
                if (Filter.Window is { } w)
                {
                    if (w.VideoId != video) continue;
                    var lo = Math.Max(s.Start, w.Span.Start);
                    var hi = Math.Min(s.End, w.Span.End);
                    if (hi >= lo) total += hi - lo + 1;
                }
                else
                {
                    total += s.End - s.Start + 1;
                }
            }
        }

        return total;
    }
}
