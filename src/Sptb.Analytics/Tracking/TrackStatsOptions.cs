using System.Globalization;

namespace Sptb.Analytics.Tracking;

/// <summary>One speed zone. A zone covers speeds from <see cref="LowerKmh"/> (inclusive) up to the lower bound of the next zone (exclusive); the last zone has no upper bound.</summary>
/// <param name="Name">The name shown to people (for example "walk").</param>
/// <param name="LowerKmh">Lower bound in km/h.</param>
public sealed record SpeedZone(string Name, double LowerKmh);

/// <summary>How the heatmap and the "attack" mean position are oriented.</summary>
public enum HeatmapOrientation
{
    /// <summary>Pitch coordinates as stored (G1 at X = 0).</summary>
    Raw = 0,

    /// <summary>Turned with <see cref="Tagging.AttackNormalizer"/> so the team attacks left to right. Time of a team/period with an unknown direction is counted apart, never placed in a cell.</summary>
    AttackLeftToRight = 1,
}

/// <summary>How positions are smoothed before distances and speeds are taken.</summary>
public enum SmoothingMode
{
    /// <summary>Local least-squares polynomial of <see cref="TrackStatsOptions.PolynomialOrder"/> over <see cref="TrackStatsOptions.SmoothingWindowSeconds"/> (Savitzky-Golay; also works on samples with small gaps).</summary>
    SavitzkyGolay = 0,

    /// <summary>No smoothing (used to show how much noise inflates the raw path length).</summary>
    None = 1,
}

/// <summary>
/// Every parameter of the track statistics in one record so it can be exported with the results (F-14). The defaults are conventions, not facts about a
/// particular match: change them and the result changes. The speed zones are a commonly used convention (see <see cref="DefaultSpeedZones"/>).
/// </summary>
public sealed record TrackStatsOptions
{
    /// <summary>The commonly used football speed zones in km/h (walk below 7, jog 7-14.4, run 14.4-19.8, high-speed 19.8-25.2, sprint above 25.2). The source could not be verified here: see the handoff.</summary>
    public static IReadOnlyList<SpeedZone> DefaultSpeedZones { get; } =
    [
        new SpeedZone("walk", 0),
        new SpeedZone("jog", 7.0),
        new SpeedZone("run", 14.4),
        new SpeedZone("high_speed", 19.8),
        new SpeedZone("sprint", 25.2),
    ];

    /// <summary>The defaults.</summary>
    public static TrackStatsOptions Default { get; } = new();

    /// <summary>Smoothing mode.</summary>
    public SmoothingMode Smoothing { get; init; } = SmoothingMode.SavitzkyGolay;

    /// <summary>Length of the smoothing window in seconds (turned into an odd number of frames, at least <c>PolynomialOrder + 2</c>).</summary>
    public double SmoothingWindowSeconds { get; init; } = 1.0;

    /// <summary>Order of the local polynomial (1 to 4).</summary>
    public int PolynomialOrder { get; init; } = 2;

    /// <summary>Length in seconds of the window of the spike test (odd number of frames, at least 3).</summary>
    public double OutlierWindowSeconds { get; init; } = 0.36;

    /// <summary>A point farther than this (metres) from the per-axis median of its window is a spike and is removed (counted).</summary>
    public double OutlierThresholdMetres { get; init; } = 2.0;

    /// <summary>Largest speed (metres per second) a person can have. A smoothed step faster than this is made UNKNOWN (counted).</summary>
    public double MaxSpeedMetresPerSecond { get; init; } = 12.0;

    /// <summary>A raw step longer than <c>MaxSpeedMetresPerSecond * dt + JumpAllowanceMetres</c> cuts the track into a new segment (it is a jump, for example an id swap). The allowance makes room for position noise.</summary>
    public double JumpAllowanceMetres { get; init; } = 2.0;

    /// <summary>A gap in time longer than this cuts the track into a new segment. Shorter gaps are bridged for distance only, by the speed of the fitted curve (never filled with positions).</summary>
    public double MaxGapSeconds { get; init; } = 0.5;

    /// <summary>A segment with fewer samples than this is dropped (counted).</summary>
    public int MinSegmentSamples { get; init; } = 5;

    /// <summary>The speed zones, ascending by lower bound, the first one at 0.</summary>
    public IReadOnlyList<SpeedZone> SpeedZones { get; init; } = DefaultSpeedZones;

    /// <summary>Speed (km/h) below which a step counts as standing still: its distance is not added (it is kept apart as <c>PhysicalStats.DistanceBelowStationaryMetres</c>). Position noise makes a standing player look as if he moves; without this, a player who stands still adds about 30 m per 2 minutes at 0.3 m noise. 0 turns it off. Real movement slower than this is lost too.</summary>
    public double StationaryBelowKmh { get; init; } = 2.0;

    /// <summary>
    /// Speed at the first and last half window of a segment (and next to short gaps) cannot be taken from a full symmetric window. When true, the distance and the zones use the
    /// speed of the nearest sample that has a full window (at most half a window away; counted in <c>PhysicalStats.HeldEdgeSeconds</c>). The maximum speed and the sprints never use such samples.
    /// When false, those steps get no speed at all.
    /// </summary>
    public bool HoldEdgeSpeed { get; init; } = true;

    /// <summary>A sprint is an unbroken run of samples at or above this speed (km/h), measured on the speed of the short window <see cref="SprintWindowSeconds"/>.</summary>
    public double SprintThresholdKmh { get; init; } = 25.2;

    /// <summary>A sprint must last at least this long (seconds). The duration of a run is its number of frames times the frame time (a run of 25 frames at 25 fps lasts 1.0 s).</summary>
    public double MinSprintSeconds { get; init; } = 1.0;

    /// <summary>Smoothing window (seconds) of the speed used for sprints only. Shorter than <see cref="SmoothingWindowSeconds"/> so that a short effort is not smoothed away; noisier, so it is never used for the maximum speed or the zones.</summary>
    public double SprintWindowSeconds { get; init; } = 0.5;

    /// <summary>
    /// Smoothing blurs both ends of an effort, so the time above the threshold is shorter than the effort. When true, the duration of a run is lengthened by
    /// <c>window * clamp(2 * threshold / peak - 1, 0, 1)</c> (exact for a rectangular effort, an upper bound when speed rises gradually: a smooth ramp with 0.88 s above the threshold is still counted as a sprint, an overcount of at most window/2).
    /// </summary>
    public bool SprintBlurCompensation { get; init; } = true;

    /// <summary>
    /// The blur compensation is applied only to a run whose mean speed is at least this far above <see cref="SprintThresholdKmh"/> (km/h). A steady run just under the threshold
    /// crosses it now and then because of noise; without this margin the compensation would turn those crossings into sprints. 0 = no margin.
    /// </summary>
    public double SprintCompensationMarginKmh { get; init; } = 2.5;

    /// <summary>The blur compensation is applied only to a run that is itself at least this long (seconds, frames of the run times the frame time). 0 = no minimum.</summary>
    public double SprintCompensationMinRunSeconds { get; init; } = 0.4;

    /// <summary>Count points that CV filled in across a gap (<c>Source = Interpolated</c>) as observed. False (default): they are left out of observed time, heatmap, distance and team shape, and counted in <c>DropCounts.Interpolated</c>.</summary>
    public bool UseInterpolatedPoints { get; init; }

    /// <summary>Heatmap cell size in metres.</summary>
    public double HeatmapCellMetres { get; init; } = 1.0;

    /// <summary>Heatmap and "attack" mean-position orientation.</summary>
    public HeatmapOrientation HeatmapOrientation { get; init; } = HeatmapOrientation.AttackLeftToRight;

    /// <summary>Time between two team-shape instants in seconds (rounded to whole frames, at least 1).</summary>
    public double ShapeIntervalSeconds { get; init; } = 1.0;

    /// <summary>A team shape needs at least this many players seen at the instant, otherwise it is UNKNOWN.</summary>
    public int MinPlayersForShape { get; init; } = 8;

    /// <summary>
    /// Whether a subject whose role is known to be Goalkeeper counts in the team shape: in <see cref="MinPlayersForShape"/>, the width, length, hull and the lines. It never counts in the
    /// defensive line height. A subject with an unknown role is not a goalkeeper here and always counts.
    /// </summary>
    public bool ShapeIncludesGoalkeeper { get; init; }

    /// <summary>Number of lines (defence, midfield, attack...) the outfield players are split into at each instant (optimal 1-D split, no roles used).</summary>
    public int LineCount { get; init; } = 3;

    /// <summary>1 = compute on the calling thread; more = subjects are processed in parallel. The result does not depend on it. The default is half the logical cores, at most 4, at least 1.</summary>
    public int MaxDegreeOfParallelism { get; init; } = Math.Clamp(Environment.ProcessorCount / 2, 1, 4);

    /// <summary>Every parameter as ordered name/value text (invariant culture), for the export and the manifest.</summary>
    /// <returns>The pairs.</returns>
    public IReadOnlyList<KeyValuePair<string, string>> ToKeyValues()
    {
        static string D(double v) => v.ToString("R", CultureInfo.InvariantCulture);
        return
        [
            new("smoothing", Smoothing.ToString()),
            new("smoothing_window_seconds", D(SmoothingWindowSeconds)),
            new("polynomial_order", PolynomialOrder.ToString(CultureInfo.InvariantCulture)),
            new("outlier_window_seconds", D(OutlierWindowSeconds)),
            new("outlier_threshold_metres", D(OutlierThresholdMetres)),
            new("max_speed_metres_per_second", D(MaxSpeedMetresPerSecond)),
            new("jump_allowance_metres", D(JumpAllowanceMetres)),
            new("max_gap_seconds", D(MaxGapSeconds)),
            new("min_segment_samples", MinSegmentSamples.ToString(CultureInfo.InvariantCulture)),
            new("speed_zones_kmh", string.Join(";", SpeedZones.Select(z => z.Name + "=" + D(z.LowerKmh)))),
            new("stationary_below_kmh", D(StationaryBelowKmh)),
            new("hold_edge_speed", HoldEdgeSpeed ? "true" : "false"),
            new("sprint_threshold_kmh", D(SprintThresholdKmh)),
            new("min_sprint_seconds", D(MinSprintSeconds)),
            new("sprint_window_seconds", D(SprintWindowSeconds)),
            new("sprint_blur_compensation", SprintBlurCompensation ? "true" : "false"),
            new("sprint_compensation_margin_kmh", D(SprintCompensationMarginKmh)),
            new("sprint_compensation_min_run_seconds", D(SprintCompensationMinRunSeconds)),
            new("use_interpolated_points", UseInterpolatedPoints ? "true" : "false"),
            new("heatmap_cell_metres", D(HeatmapCellMetres)),
            new("heatmap_orientation", HeatmapOrientation.ToString()),
            new("shape_interval_seconds", D(ShapeIntervalSeconds)),
            new("min_players_for_shape", MinPlayersForShape.ToString(CultureInfo.InvariantCulture)),
            new("shape_includes_goalkeeper", ShapeIncludesGoalkeeper ? "true" : "false"),
            new("line_count", LineCount.ToString(CultureInfo.InvariantCulture)),
        ];
    }

    /// <summary>Throws <see cref="ArgumentException"/> when a parameter makes no sense.</summary>
    public void Validate()
    {
        static void Check(bool ok, string message)
        {
            if (!ok) throw new ArgumentException(message);
        }

        Check(double.IsFinite(SmoothingWindowSeconds) && SmoothingWindowSeconds > 0, "SmoothingWindowSeconds must be positive.");
        Check(PolynomialOrder is >= 1 and <= 4, "PolynomialOrder must be 1 to 4.");
        Check(double.IsFinite(OutlierWindowSeconds) && OutlierWindowSeconds > 0, "OutlierWindowSeconds must be positive.");
        Check(double.IsFinite(OutlierThresholdMetres) && OutlierThresholdMetres > 0, "OutlierThresholdMetres must be positive.");
        Check(double.IsFinite(MaxSpeedMetresPerSecond) && MaxSpeedMetresPerSecond > 0, "MaxSpeedMetresPerSecond must be positive.");
        Check(double.IsFinite(JumpAllowanceMetres) && JumpAllowanceMetres >= 0, "JumpAllowanceMetres must not be negative.");
        Check(double.IsFinite(MaxGapSeconds) && MaxGapSeconds >= 0, "MaxGapSeconds must not be negative.");
        Check(MinSegmentSamples >= PolynomialOrder + 1, "MinSegmentSamples must be at least PolynomialOrder + 1.");
        Check(SpeedZones is { Count: > 0 } && SpeedZones[0].LowerKmh == 0, "SpeedZones must start at 0 km/h.");
        for (var i = 1; i < SpeedZones.Count; i++) Check(SpeedZones[i].LowerKmh > SpeedZones[i - 1].LowerKmh, "SpeedZones must ascend.");
        Check(double.IsFinite(SprintThresholdKmh) && SprintThresholdKmh > 0, "SprintThresholdKmh must be positive.");
        Check(double.IsFinite(MinSprintSeconds) && MinSprintSeconds >= 0, "MinSprintSeconds must not be negative.");
        Check(double.IsFinite(StationaryBelowKmh) && StationaryBelowKmh >= 0, "StationaryBelowKmh must not be negative.");
        Check(double.IsFinite(SprintCompensationMarginKmh) && SprintCompensationMarginKmh >= 0, "SprintCompensationMarginKmh must not be negative.");
        Check(double.IsFinite(SprintCompensationMinRunSeconds) && SprintCompensationMinRunSeconds >= 0, "SprintCompensationMinRunSeconds must not be negative.");
        Check(double.IsFinite(SprintWindowSeconds) && SprintWindowSeconds > 0, "SprintWindowSeconds must be positive.");
        Check(double.IsFinite(HeatmapCellMetres) && HeatmapCellMetres > 0, "HeatmapCellMetres must be positive.");
        Check(double.IsFinite(ShapeIntervalSeconds) && ShapeIntervalSeconds > 0, "ShapeIntervalSeconds must be positive.");
        Check(MinPlayersForShape >= 1, "MinPlayersForShape must be at least 1.");
        Check(LineCount >= 1, "LineCount must be at least 1.");
        Check(MaxDegreeOfParallelism >= 1, "MaxDegreeOfParallelism must be at least 1.");
    }
}
