using Sptb.Domain;

namespace Sptb.Storage.Export;

/// <summary>Number of speed zones the statistics tables have a column for. The names and the lower bounds of the zones are in the manifest (<c>track_stats_options.speed_zones_kmh</c>), because a person may change them.</summary>
public static class TrackStatsExportConstants
{
    /// <summary>Speed zones per row (<c>zone1_m</c> to <c>zone5_m</c>).</summary>
    public const int ZoneCount = 5;

    /// <summary>The <c>scope</c> value of a row about one half.</summary>
    public const string ScopeHalf = "half";

    /// <summary>The <c>scope</c> value of a row about the frames that lie in no known half.</summary>
    public const string ScopeOutsideHalves = "outside_halves";

    /// <summary>The <c>scope</c> value of the row about the whole match.</summary>
    public const string ScopeTotal = "total";
}

/// <summary>The numbers of one group (a person, one unnamed track or a team, in one half or in total) in the form the export tables need. A value that could not be measured is UNKNOWN with its reason; nothing is zero-filled.</summary>
public sealed record TrackStatsMetricsRow
{
    /// <summary>Observed time in seconds (the time that has a usable position).</summary>
    public required double ObservedSeconds { get; init; }

    /// <summary>Frames that have a usable position.</summary>
    public required long ObservedFrames { get; init; }

    /// <summary>Points given for the group (inside the filter).</summary>
    public required long PointsGiven { get; init; }

    /// <summary>Points thrown away (counted by reason in the statistics library).</summary>
    public required long PointsDropped { get; init; }

    /// <summary>Frames of the half inside the filter (UNKNOWN for totals without known halves, for the group outside the halves and for teams).</summary>
    public required Known<long> WindowFrames { get; init; }

    /// <summary>Observed frames divided by <see cref="WindowFrames"/>.</summary>
    public required Known<double> FractionOfWindow { get; init; }

    /// <summary>Frames from the first to the last observed frame.</summary>
    public required long SpannedFrames { get; init; }

    /// <summary>Observed frames divided by <see cref="SpannedFrames"/>.</summary>
    public required Known<double> FractionOfSpan { get; init; }

    /// <summary>Total distance in metres.</summary>
    public required Known<double> TotalDistanceMetres { get; init; }

    /// <summary>Distance per speed zone, exactly <see cref="TrackStatsExportConstants.ZoneCount"/> values.</summary>
    public required IReadOnlyList<Known<double>> ZoneMetres { get; init; }

    /// <summary>Largest speed in km/h.</summary>
    public required Known<double> MaxSpeedKmh { get; init; }

    /// <summary>Mean speed in km/h.</summary>
    public required Known<double> MeanSpeedKmh { get; init; }

    /// <summary>Number of sprints.</summary>
    public required Known<long> Sprints { get; init; }

    /// <summary>Time covered by the steps in seconds.</summary>
    public required double StepSeconds { get; init; }

    /// <summary>Observed seconds that have no usable speed.</summary>
    public required double NoSpeedSeconds { get; init; }

    /// <summary>Seconds whose speed was held from the nearest full window at a segment edge.</summary>
    public required double HeldEdgeSeconds { get; init; }

    /// <summary>Distance of steps below the stationary speed, which is not in the total.</summary>
    public required double DistanceBelowStationaryMetres { get; init; }

    /// <summary>The stationary speed (km/h) below which a step adds no distance.</summary>
    public required double ZoneDeadbandKmh { get; init; }
}

/// <summary>One row of <c>track_stats_subjects</c>.</summary>
public sealed record TrackStatsSubjectRow
{
    /// <summary><see cref="TrackStatsExportConstants.ScopeHalf"/>, <see cref="TrackStatsExportConstants.ScopeOutsideHalves"/> or <see cref="TrackStatsExportConstants.ScopeTotal"/>.</summary>
    public required string Scope { get; init; }

    /// <summary>Half (UNKNOWN for the group outside the halves and for the total).</summary>
    public required Known<long> HalfIndex { get; init; }

    /// <summary>Team of the subject.</summary>
    public required Known<Guid> TeamId { get; init; }

    /// <summary>Player the tracks were confirmed to be (UNKNOWN when nobody confirmed it).</summary>
    public required Known<Guid> PlayerId { get; init; }

    /// <summary>The tracks used, in id order.</summary>
    public required IReadOnlyList<Guid> TrackIds { get; init; }

    /// <summary>Role (UNKNOWN when the tracks disagree).</summary>
    public required Known<string> Role { get; init; }

    /// <summary>The numbers.</summary>
    public required TrackStatsMetricsRow Metrics { get; init; }
}

/// <summary>One row of <c>track_stats_teams</c>.</summary>
public sealed record TrackStatsTeamRow
{
    /// <summary>Scope, as in <see cref="TrackStatsSubjectRow.Scope"/>.</summary>
    public required string Scope { get; init; }

    /// <summary>Half.</summary>
    public required Known<long> HalfIndex { get; init; }

    /// <summary>Team (UNKNOWN for the group of subjects with no known team).</summary>
    public required Known<Guid> TeamId { get; init; }

    /// <summary>Number of subjects added together.</summary>
    public required long SubjectCount { get; init; }

    /// <summary>The numbers.</summary>
    public required TrackStatsMetricsRow Metrics { get; init; }
}

/// <summary>One row of <c>team_shape</c>: the shape of a team at one instant.</summary>
public sealed record TeamShapeRow
{
    /// <summary>Team.</summary>
    public required Guid TeamId { get; init; }

    /// <summary>Video.</summary>
    public required VideoId VideoId { get; init; }

    /// <summary>Frame of the instant.</summary>
    public required long Frame { get; init; }

    /// <summary>Seconds from the start of the video.</summary>
    public required double Seconds { get; init; }

    /// <summary>Half of the instant.</summary>
    public required Known<long> HalfIndex { get; init; }

    /// <summary>Players seen at the instant and used for the shape.</summary>
    public required long PlayersUsed { get; init; }

    /// <summary>Extent along Y in metres.</summary>
    public required Known<double> WidthMetres { get; init; }

    /// <summary>Extent along X in metres.</summary>
    public required Known<double> LengthMetres { get; init; }

    /// <summary>Area of the convex hull in square metres.</summary>
    public required Known<double> HullAreaSquareMetres { get; init; }

    /// <summary>Distance from the own goal line to the rearmost player who is not a goalkeeper.</summary>
    public required Known<double> DefensiveLineHeightMetres { get; init; }

    /// <summary>Mean X of each line as a JSON array of numbers (invariant culture).</summary>
    public required Known<string> LineMeansXJson { get; init; }

    /// <summary>Distances between neighbouring lines as a JSON array of numbers.</summary>
    public required Known<string> LineSpacingsJson { get; init; }
}

/// <summary>What the statistics library made of a <see cref="TrackStatsSource"/>, flattened so that Storage never needs to know the library. The caller of the export builds it.</summary>
public sealed record TrackStatsExportData
{
    /// <summary>Name of the engine that calculated the numbers.</summary>
    public required string EngineName { get; init; }

    /// <summary>Version of the engine.</summary>
    public required string EngineVersion { get; init; }

    /// <summary>Every parameter of the calculation as ordered name/value text (the options the numbers were made with, including the speed zones).</summary>
    public required IReadOnlyList<KeyValuePair<string, string>> Options { get; init; }

    /// <summary>Rows of <c>track_stats_subjects</c>, in the final order.</summary>
    public required IReadOnlyList<TrackStatsSubjectRow> Subjects { get; init; }

    /// <summary>Rows of <c>track_stats_teams</c>, in the final order.</summary>
    public required IReadOnlyList<TrackStatsTeamRow> Teams { get; init; }

    /// <summary>Rows of <c>team_shape</c>, in the final order.</summary>
    public required IReadOnlyList<TeamShapeRow> Shapes { get; init; }
}

/// <summary>Asks the export to add the three track statistics tables (export-v1.1). Leave <see cref="ExportRequest.TrackStats"/> null for an export that is exactly the v1.0 files.</summary>
public sealed record ExportTrackStatsRequest
{
    /// <summary>
    /// Calculates the statistics from what Storage read in the export's own transaction (so the statistics and the tables show the same moment of the data). Runs on the exporting thread; the caller passes the
    /// function of the statistics library (the filter is the whole match). The result must have the zones the tables have columns for.
    /// </summary>
    public required Func<TrackStatsSource, TrackStatsExportData> Compute { get; init; }
}
