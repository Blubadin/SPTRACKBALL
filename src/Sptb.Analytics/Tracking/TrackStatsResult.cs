using Sptb.Domain;

namespace Sptb.Analytics.Tracking;

/// <summary>
/// How many points were thrown away and why (nothing is thrown away silently). One point is counted once, under the first reason that applies.
/// </summary>
public sealed record DropCounts
{
    /// <summary>Points whose pitch position is UNKNOWN (no valid calibration, or the pitch size is unknown).</summary>
    public long NoPitch { get; init; }

    /// <summary>Of <see cref="NoPitch"/>: the reason was <see cref="UnknownReason.NoCalibration"/> or the pitch size is unknown.</summary>
    public long NoPitchNoCalibration { get; init; }

    /// <summary>Points whose position is not a finite number.</summary>
    public long NonFinite { get; init; }

    /// <summary>Points that share a frame with another point of the same player or track: nobody can say which is right, so both go.</summary>
    public long ConflictingFrame { get; init; }

    /// <summary>Spikes: points far from the median of their neighbours.</summary>
    public long Outlier { get; init; }

    /// <summary>Points in a segment shorter than the minimum, or whose smoothing window had too few samples.</summary>
    public long ShortSegment { get; init; }

    /// <summary>Points CV filled in across a gap (<c>Source = Interpolated</c>), left out unless <c>UseInterpolatedPoints</c>. They are not observations.</summary>
    public long Interpolated { get; init; }

    /// <summary>Steps (not points) whose smoothed speed was above the maximum a person can run; the step is UNKNOWN, its end points are kept.</summary>
    public long ImpossibleSpeedSteps { get; init; }

    /// <summary>Total number of points removed (does not include steps).</summary>
    public long PointsDropped => NoPitch + NonFinite + ConflictingFrame + Outlier + ShortSegment + Interpolated;
}

/// <summary>How much of the time the numbers rest on.</summary>
public sealed record CoverageStats
{
    /// <summary>Points given for this group (inside the filter).</summary>
    public long PointsGiven { get; init; }

    /// <summary>Frames that have a usable position after cleaning.</summary>
    public long ObservedFrames { get; init; }

    /// <summary>Observed time in seconds.</summary>
    public double ObservedSeconds { get; init; }

    /// <summary>
    /// Frames of the period inside the filter (UNKNOWN for totals without known periods, for the unknown-period group and for teams). Frames are counted per video: a half that is
    /// recorded by two videos counts its frames in each of them, and a subject seen on both videos counts its observed frames in each, so the fraction stays comparable.
    /// </summary>
    public Known<long> WindowFrames { get; init; }

    /// <summary>Observed frames divided by <see cref="WindowFrames"/> (UNKNOWN when the window is unknown or empty).</summary>
    public Known<double> FractionOfWindow { get; init; }

    /// <summary>Frames from the first to the last observed frame, summed over videos (the track's own life; the group outside the known halves is cut where a known half lies between two observed frames).</summary>
    public long SpannedFrames { get; init; }

    /// <summary>Observed frames divided by <see cref="SpannedFrames"/> (UNKNOWN when nothing was observed).</summary>
    public Known<double> FractionOfSpan { get; init; }

    /// <summary>What was thrown away.</summary>
    public required DropCounts Dropped { get; init; }

    /// <summary>Times a track was cut because of a gap in time.</summary>
    public long GapSplits { get; init; }

    /// <summary>Times a track was cut because of a jump in position.</summary>
    public long JumpSplits { get; init; }

    /// <summary>Frames inside a short gap that the distance covers (no position was invented for them).</summary>
    public long BridgedFrames { get; init; }
}

/// <summary>Seconds spent per grid cell. Cells run along X first (column index) then Y (row index).</summary>
public sealed record Heatmap
{
    /// <summary>Cell size in metres.</summary>
    public required double CellMetres { get; init; }

    /// <summary>Number of columns (along X, from 0 to L).</summary>
    public required int Columns { get; init; }

    /// <summary>Number of rows (along Y, from 0 to W).</summary>
    public required int Rows { get; init; }

    /// <summary>Pitch length L in metres.</summary>
    public required double PitchLength { get; init; }

    /// <summary>Pitch width W in metres.</summary>
    public required double PitchWidth { get; init; }

    /// <summary>Orientation of the grid.</summary>
    public required HeatmapOrientation Orientation { get; init; }

    /// <summary>Seconds per cell, row-major (<c>Rows * Columns</c> values).</summary>
    public required IReadOnlyList<double> Seconds { get; init; }

    /// <summary>Seconds in the grid cells (the sum of <see cref="Seconds"/>).</summary>
    public required double SecondsInGrid { get; init; }

    /// <summary>Observed seconds at positions outside the pitch (real data, kept apart).</summary>
    public required double SecondsOutsideGrid { get; init; }

    /// <summary>Observed seconds that could not be oriented because the attacking direction is unknown (only when oriented).</summary>
    public required double SecondsNotNormalizable { get; init; }

    /// <summary>All observed seconds: the three values above add up to this.</summary>
    public double TotalObservedSeconds => SecondsInGrid + SecondsOutsideGrid + SecondsNotNormalizable;

    /// <summary>Seconds in one cell.</summary>
    /// <param name="column">Column (0-based).</param>
    /// <param name="row">Row (0-based).</param>
    /// <returns>The seconds.</returns>
    public double SecondsAt(int column, int row) => Seconds[row * Columns + column];
}

/// <summary>Distance in one speed zone.</summary>
/// <param name="Name">Zone name.</param>
/// <param name="LowerKmh">Lower bound (inclusive).</param>
/// <param name="UpperKmh">Upper bound (exclusive); null for the last zone.</param>
/// <param name="Metres">Distance in the zone (UNKNOWN when no step was measured).</param>
public sealed record ZoneDistance(string Name, double LowerKmh, double? UpperKmh, Known<double> Metres);

/// <summary>Distance and speed from the smoothed steps. Everything is UNKNOWN when no step could be measured.</summary>
public sealed record PhysicalStats
{
    /// <summary>Total distance in metres (sum of the steps).</summary>
    public Known<double> TotalMetres { get; init; }

    /// <summary>
    /// Time covered by the steps in seconds (the basis of the distance). It is not the observed time: it is smaller (samples with no usable speed, see <see cref="NoSpeedSeconds"/>)
    /// or larger (short gaps are bridged for distance only, see <c>CoverageStats.BridgedFrames</c>).
    /// </summary>
    public double StepSeconds { get; init; }

    /// <summary>Distance of steps slower than <c>StationaryBelowKmh</c>, which is not part of <see cref="TotalMetres"/> (mostly position noise; add it back if you disagree).</summary>
    public double DistanceBelowStationaryMetres { get; init; }

    /// <summary>Seconds of <see cref="StepSeconds"/> whose speed was held from the nearest full window at a segment edge (see <c>HoldEdgeSpeed</c>); these steps are not used for the maximum speed or the sprints.</summary>
    public double HeldEdgeSeconds { get; init; }

    /// <summary>Observed seconds that have no usable speed at all (segment shorter than the window, or too few samples near them), so they add no distance.</summary>
    public double NoSpeedSeconds { get; init; }

    /// <summary>Mean speed = distance / step time, in km/h.</summary>
    public Known<double> MeanSpeedKmh { get; init; }

    /// <summary>Largest step speed (the speed of the fitted curve averaged over the step), km/h, from samples with a full symmetric smoothing window only (UNKNOWN when there is none). The 1 s window averages the speed, so it under-reads efforts shorter than about a second (reported by the R1 review: a 0.6 s burst at 28.8 km/h reads about 22.7, 0.8 s about 27.1); the sprint count uses a shorter window for this reason.</summary>
    public Known<double> MaxSpeedKmh { get; init; }

    /// <summary>Steps slower than this (km/h, the option <c>StationaryBelowKmh</c>) are not counted, so the first (walk) zone effectively starts here and not at its nominal lower bound. 0 when the deadband is off.</summary>
    public double ZoneDeadbandKmh { get; init; }

    /// <summary>Distance per speed zone, in the order of the options (adds up to <see cref="TotalMetres"/>).</summary>
    public required IReadOnlyList<ZoneDistance> Zones { get; init; }

    /// <summary>Number of sprints (runs of samples at or above the sprint speed, measured on the short sprint window, that last long enough). UNKNOWN when no sample had a full sprint window.</summary>
    public Known<int> Sprints { get; init; }

    /// <summary>Steps measured.</summary>
    public long Steps { get; init; }
}

/// <summary>The numbers of one subject (or team) in one half, or in total. Always an estimate from the camera.</summary>
public sealed record GroupStats
{
    /// <summary>The half; UNKNOWN (<see cref="UnknownReason.NotTagged"/>) for the group outside every known half; also UNKNOWN (<see cref="UnknownReason.NotApplicable"/>) for the total.</summary>
    public Known<int> Period { get; init; }

    /// <summary>True for the total over all halves.</summary>
    public bool IsTotal { get; init; }

    /// <summary>How much data this rests on.</summary>
    public required CoverageStats Coverage { get; init; }

    /// <summary>Seconds per cell.</summary>
    public Known<Heatmap> Heatmap { get; init; }

    /// <summary>Mean position in pitch coordinates as stored.</summary>
    public Known<PitchPoint> MeanPositionRaw { get; init; }

    /// <summary>Mean position turned to attack left to right (UNKNOWN unless every observed frame had a known direction).</summary>
    public Known<PitchPoint> MeanPositionAttackLeftToRight { get; init; }

    /// <summary>Mean position while the team has the ball: not done yet (<see cref="UnknownReason.NotApplicable"/>).</summary>
    public Known<PitchPoint> MeanPositionInPossession { get; init; } = Known.Unknown<PitchPoint>(UnknownReason.NotApplicable);

    /// <summary>Distance and speed.</summary>
    public required PhysicalStats Physical { get; init; }
}

/// <summary>One person (a confirmed player with all their tracks) or one unnamed track.</summary>
public sealed record SubjectStats
{
    /// <summary>The player, or null for a track with no confirmed player.</summary>
    public Guid? PlayerId { get; init; }

    /// <summary>The tracks used, in id order.</summary>
    public required IReadOnlyList<Guid> TrackIds { get; init; }

    /// <summary>Team (a confirmed player takes the roster team).</summary>
    public Known<Guid> Team { get; init; }

    /// <summary>Role (UNKNOWN when the tracks disagree).</summary>
    public Known<TrackRole> Role { get; init; }

    /// <summary>One group per half of the match (those passing the filter), then the group outside known halves if it has data.</summary>
    public required IReadOnlyList<GroupStats> Periods { get; init; }

    /// <summary>Over all groups.</summary>
    public required GroupStats Total { get; init; }
}

/// <summary>The subjects of one team added together (distances and times add; heatmaps add; the maximum speed is the largest).</summary>
public sealed record TeamStats
{
    /// <summary>The team; UNKNOWN for the group of subjects with no known team.</summary>
    public Known<Guid> TeamId { get; init; }

    /// <summary>Number of subjects.</summary>
    public int SubjectCount { get; init; }

    /// <summary>One group per half.</summary>
    public required IReadOnlyList<GroupStats> Periods { get; init; }

    /// <summary>Over all groups.</summary>
    public required GroupStats Total { get; init; }
}

/// <summary>The shape of a team at one instant. Any value is UNKNOWN when too few players were seen.</summary>
public sealed record TeamShapeSample
{
    /// <summary>Video.</summary>
    public required VideoId VideoId { get; init; }

    /// <summary>Frame of the instant.</summary>
    public required long Frame { get; init; }

    /// <summary>Time from the start of the video in seconds.</summary>
    public required double Seconds { get; init; }

    /// <summary>Half of the instant.</summary>
    public Known<int> Period { get; init; }

    /// <summary>Players seen at the instant and used for the shape.</summary>
    public int PlayersUsed { get; init; }

    /// <summary>Extent along Y in metres.</summary>
    public Known<double> Width { get; init; }

    /// <summary>Extent along X in metres.</summary>
    public Known<double> Length { get; init; }

    /// <summary>Area of the convex hull in square metres.</summary>
    public Known<double> HullAreaSquareMetres { get; init; }

    /// <summary>Distance from the own goal line to the rearmost player who is not a goalkeeper (needs the attacking direction).</summary>
    public Known<double> DefensiveLineHeight { get; init; }

    /// <summary>Mean X of each line, from the own goal toward the attacked goal (turned to attack left to right).</summary>
    public Known<IReadOnlyList<double>> LineMeansX { get; init; }

    /// <summary>Distances between neighbouring lines.</summary>
    public Known<IReadOnlyList<double>> LineSpacings { get; init; }
}

/// <summary>Mean shape of a team over the instants that could be measured.</summary>
public sealed record TeamShapeSummary
{
    /// <summary>Instants listed: only where at least one member of the team has a position series, so a half that was seen for 10 minutes lists 10 minutes of instants. Compare with <see cref="InstantsExpected"/>.</summary>
    public int Instants { get; init; }

    /// <summary>Instants on the grid inside the known halves that pass the filter (and the time window) on the videos used by the team: what a complete record would have. UNKNOWN when no half is known.</summary>
    public Known<int> InstantsExpected { get; init; }

    /// <summary>Instants inside a known half with a known shape.</summary>
    public int InstantsKnownInHalves { get; init; }

    /// <summary><see cref="InstantsKnownInHalves"/> divided by <see cref="InstantsExpected"/> (UNKNOWN when that is unknown or zero).</summary>
    public Known<double> InstantsKnownFraction { get; init; }

    /// <summary>Instants with a known width/length/hull.</summary>
    public int InstantsKnown { get; init; }

    /// <summary>Mean width.</summary>
    public Known<double> MeanWidth { get; init; }

    /// <summary>Mean length.</summary>
    public Known<double> MeanLength { get; init; }

    /// <summary>Mean hull area.</summary>
    public Known<double> MeanHullAreaSquareMetres { get; init; }

    /// <summary>Mean defensive line height over the instants where it is known.</summary>
    public Known<double> MeanDefensiveLineHeight { get; init; }
}

/// <summary>The team shape over time for one team.</summary>
public sealed record TeamShapeSeries
{
    /// <summary>The team.</summary>
    public required Guid TeamId { get; init; }

    /// <summary>The instants, by video then frame.</summary>
    public required IReadOnlyList<TeamShapeSample> Samples { get; init; }

    /// <summary>The averages.</summary>
    public required TeamShapeSummary Summary { get; init; }
}

/// <summary>A video the tracks of which could not be used, and why.</summary>
/// <param name="VideoId">The video (not in the video list, not constant frame rate, or a bad frame rate).</param>
/// <param name="Reason">Why.</param>
public sealed record UnusableVideo(VideoId VideoId, UnknownReason Reason);

/// <summary>What the calculator noticed about the input.</summary>
public sealed record TrackStatsDiagnostics
{
    /// <summary>Tracks given.</summary>
    public int TracksGiven { get; init; }

    /// <summary>Tracks left out because a person deleted them.</summary>
    public int TracksDeleted { get; init; }

    /// <summary>Tracks left out because of their role (referee, other, or unknown role without the option).</summary>
    public int TracksExcludedRole { get; init; }

    /// <summary>Tracks on a video that cannot be used (see <see cref="UnusableVideos"/>).</summary>
    public int TracksOnUnusableVideo { get; init; }

    /// <summary>Tracks used.</summary>
    public int TracksUsed { get; init; }

    /// <summary>Points that name another track than the one they were given with.</summary>
    public long PointsOfOtherTrack { get; init; }

    /// <summary>Tracks whose confirmed player is not in the roster (the track team is used).</summary>
    public int PlayerNotInRoster { get; init; }

    /// <summary>Tracks whose own team differs from the team of their confirmed player (the player's team wins).</summary>
    public int PlayerTeamMismatch { get; init; }

    /// <summary>Steps left out because they run from one half into another.</summary>
    public long StepsCrossingPeriods { get; init; }

    /// <summary>Periods ignored because an end is unknown or the end is before the start.</summary>
    public int PeriodsIgnored { get; init; }

    /// <summary>The videos that could not be used.</summary>
    public required IReadOnlyList<UnusableVideo> UnusableVideos { get; init; }
}

/// <summary>The result of <see cref="TrackStatsCalculator.Compute"/>. Same input and options give the same result.</summary>
public sealed class TrackStatsResult
{
    /// <summary>Every position comes from one camera and a calibration: all numbers are estimates and must be shown as "estimated from camera" (MASTER section 3).</summary>
    public bool IsEstimate { get; } = true;

    /// <summary>The parameters used.</summary>
    public required TrackStatsOptions Options { get; init; }

    /// <summary>Pitch length used (UNKNOWN until a person confirms it).</summary>
    public Known<double> PitchLength { get; init; }

    /// <summary>Pitch width used.</summary>
    public Known<double> PitchWidth { get; init; }

    /// <summary>One entry per person or unnamed track passing the filter, by team, then players before unnamed tracks, then id.</summary>
    public required IReadOnlyList<SubjectStats> Subjects { get; init; }

    /// <summary>One entry per team (in the order of the match teams), then teams not in the list, then the group with no known team if it has subjects.</summary>
    public required IReadOnlyList<TeamStats> Teams { get; init; }

    /// <summary>The team shape over time, one series per known team.</summary>
    public required IReadOnlyList<TeamShapeSeries> TeamShapes { get; init; }

    /// <summary>What was noticed.</summary>
    public required TrackStatsDiagnostics Diagnostics { get; init; }
}
