using System.Globalization;
using Sptb.Analytics.Tracking;
using Sptb.Desktop.Analyze;
using Sptb.Domain;
using Sptb.Storage;
using Sptb.Storage.Export;

namespace Sptb.Desktop.Export;

/// <summary>
/// Turns the output of <see cref="TrackStatsCalculator"/> into the three tables of export-v1.1 (T21b): <c>track_stats_subjects</c>, <c>track_stats_teams</c> and <c>team_shape</c>. It copies numbers and never calculates one
/// (a count that is a sum of two is the library's own sum), so a number in a file is the number the screen shows for the whole-match filter. The filter of an export is the library's default for the whole match: every half,
/// every team and player, no referees, no time window. UNKNOWN stays UNKNOWN with its reason.
/// </summary>
public static class TrackStatsExportMapper
{
    /// <summary>The engine named in the manifest.</summary>
    public const string EngineName = "Sptb.Analytics.Tracking.TrackStatsCalculator";

    /// <summary>The version of the engine named in the manifest: the capsule that last changed its output (the library has no version number of its own).</summary>
    public const string EngineVersion = "T21a";

    /// <summary>Name of the extra entry in <c>track_stats_options</c> of the manifest that lists the stored settings that could not be read, so the defaults were used (absent when all were readable).</summary>
    public const string UnreadableSettingsOption = "stored_settings_unreadable_default_used";

    /// <summary>Makes the request that adds the three tables to an export: the statistics are calculated inside the export's own read transaction, with these options.</summary>
    /// <param name="settings">The settings of the project (the speed zones).</param>
    /// <returns>The request.</returns>
    public static ExportTrackStatsRequest Request(TrackAnalyzeSettingsValues settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        var options = settings.ToOptions();
        return new ExportTrackStatsRequest
        {
            Compute = source =>
            {
                var data = Compute(source, options);
                // A stored setting that could not be read was replaced by the default: the manifest says so (it is never done silently).
                return settings.UnreadableKeys.Count == 0
                    ? data
                    : data with { Options = [.. data.Options, new KeyValuePair<string, string>(UnreadableSettingsOption, string.Join(",", settings.UnreadableKeys))] };
            },
        };
    }

    /// <summary>Calculates the statistics of what Storage read and maps them.</summary>
    /// <param name="source">What Storage read.</param>
    /// <param name="options">The options.</param>
    /// <returns>The data of the three tables.</returns>
    public static TrackStatsExportData Compute(TrackStatsSource source, TrackStatsOptions options)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(options);
        return Map(TrackStatsCalculator.Compute(TrackAnalyzeDataSource.ToInput(source), options));
    }

    /// <summary>Maps a result.</summary>
    /// <param name="result">The result of the whole-match filter.</param>
    /// <returns>The data of the three tables.</returns>
    public static TrackStatsExportData Map(TrackStatsResult result)
    {
        ArgumentNullException.ThrowIfNull(result);
        var subjects = new List<TrackStatsSubjectRow>();
        foreach (var s in result.Subjects)
        {
            var player = s.PlayerId is { } id ? Known.Of(id) : Known.Unknown<Guid>(UnknownReason.NotTagged);
            var role = s.Role.TryGetValue(out var r) ? Known.Of(r.ToString()) : Known.Unknown<string>(s.Role.Reason!.Value);
            foreach (var group in s.Periods.Append(s.Total))
            {
                subjects.Add(new TrackStatsSubjectRow
                {
                    Scope = ScopeOf(group),
                    HalfIndex = HalfOf(group),
                    TeamId = s.Team,
                    PlayerId = player,
                    TrackIds = s.TrackIds,
                    Role = role,
                    Metrics = Metrics(group),
                });
            }
        }

        var teams = new List<TrackStatsTeamRow>();
        foreach (var t in result.Teams)
        {
            foreach (var group in t.Periods.Append(t.Total))
            {
                teams.Add(new TrackStatsTeamRow { Scope = ScopeOf(group), HalfIndex = HalfOf(group), TeamId = t.TeamId, SubjectCount = t.SubjectCount, Metrics = Metrics(group) });
            }
        }

        var shapes = new List<TeamShapeRow>();
        foreach (var series in result.TeamShapes)
        {
            foreach (var p in series.Samples)
            {
                shapes.Add(new TeamShapeRow
                {
                    TeamId = series.TeamId,
                    VideoId = p.VideoId,
                    Frame = p.Frame,
                    Seconds = p.Seconds,
                    HalfIndex = p.Period.TryGetValue(out var half) ? Known.Of((long)half) : Known.Unknown<long>(p.Period.Reason!.Value),
                    PlayersUsed = p.PlayersUsed,
                    WidthMetres = p.Width,
                    LengthMetres = p.Length,
                    HullAreaSquareMetres = p.HullAreaSquareMetres,
                    DefensiveLineHeightMetres = p.DefensiveLineHeight,
                    LineMeansXJson = Json(p.LineMeansX),
                    LineSpacingsJson = Json(p.LineSpacings),
                });
            }
        }

        return new TrackStatsExportData
        {
            EngineName = EngineName,
            EngineVersion = EngineVersion,
            Options = result.Options.ToKeyValues(),
            Subjects = subjects,
            Teams = teams,
            Shapes = shapes,
        };
    }

    private static string ScopeOf(GroupStats group) => group.IsTotal ? TrackStatsExportConstants.ScopeTotal : group.Period.IsKnown ? TrackStatsExportConstants.ScopeHalf : TrackStatsExportConstants.ScopeOutsideHalves;

    private static Known<long> HalfOf(GroupStats group) => group.Period.TryGetValue(out var half) ? Known.Of((long)half) : Known.Unknown<long>(group.Period.Reason!.Value);

    private static TrackStatsMetricsRow Metrics(GroupStats group)
    {
        var c = group.Coverage;
        var p = group.Physical;
        if (p.Zones.Count != TrackStatsExportConstants.ZoneCount)
        {
            throw new InvalidOperationException(string.Create(CultureInfo.InvariantCulture, $"The export tables have {TrackStatsExportConstants.ZoneCount} speed zones; the statistics have {p.Zones.Count}."));
        }

        return new TrackStatsMetricsRow
        {
            ObservedSeconds = c.ObservedSeconds,
            ObservedFrames = c.ObservedFrames,
            PointsGiven = c.PointsGiven,
            PointsDropped = c.Dropped.PointsDropped,
            WindowFrames = c.WindowFrames,
            FractionOfWindow = c.FractionOfWindow,
            SpannedFrames = c.SpannedFrames,
            FractionOfSpan = c.FractionOfSpan,
            TotalDistanceMetres = p.TotalMetres,
            ZoneMetres = [.. p.Zones.Select(z => z.Metres)],
            MaxSpeedKmh = p.MaxSpeedKmh,
            MeanSpeedKmh = p.MeanSpeedKmh,
            Sprints = p.Sprints.TryGetValue(out var sprints) ? Known.Of((long)sprints) : Known.Unknown<long>(p.Sprints.Reason!.Value),
            StepSeconds = p.StepSeconds,
            NoSpeedSeconds = p.NoSpeedSeconds,
            HeldEdgeSeconds = p.HeldEdgeSeconds,
            DistanceBelowStationaryMetres = p.DistanceBelowStationaryMetres,
            ZoneDeadbandKmh = p.ZoneDeadbandKmh,
        };
    }

    /// <summary>A list of numbers as a JSON array ("R" format, invariant culture, no spaces); UNKNOWN keeps its reason.</summary>
    private static Known<string> Json(Known<IReadOnlyList<double>> values) =>
        values.TryGetValue(out var list)
            ? Known.Of("[" + string.Join(',', list.Select(v => v.ToString("R", CultureInfo.InvariantCulture))) + "]")
            : Known.Unknown<string>(values.Reason!.Value);
}
