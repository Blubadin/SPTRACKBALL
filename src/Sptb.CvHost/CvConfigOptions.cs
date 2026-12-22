namespace Sptb.CvHost;

// Typed form of the cv-io-v1 §2 / §10 / §10.1 config. Every property that is null (or a whole section that is null) means "the user did not set it": the
// builder then writes the value the contract states, or, where the contract states none, leaves the key out or writes null. It never writes 0 for an unknown.
// The tracker values (not its name), like those of ball, are sent only when set: for a null one the CV chooses the default for the selected detector.

/// <summary>An RGB colour, 0..255 per channel (cv-io-v1 §2 <c>team.references</c>).</summary>
public readonly record struct CvRgb(byte R, byte G, byte B);

/// <summary>A point in image pixels (display size, origin top-left; cv-io-v1 §3).</summary>
public readonly record struct CvPoint(double X, double Y);

/// <summary>The kit colours of one team. A colour the user did not pick stays null (never black).</summary>
public sealed record CvTeamKit(CvRgb Kit, CvRgb? Goalkeeper = null);

/// <summary>The colours a person picked as team references (cv-io-v1 §2). The CV still does the grouping (<c>team_source="cv"</c>); which of <c>a</c>/<c>b</c> is which <c>TeamId</c> is the app's to remember (<see cref="CvTeamMapping"/>).</summary>
public sealed record CvTeamReferences
{
    /// <summary>Team <c>a</c>; null = no colours picked.</summary>
    public CvTeamKit? A { get; init; }

    /// <summary>Team <c>b</c>; null = no colours picked.</summary>
    public CvTeamKit? B { get; init; }

    /// <summary>Referee colours; null = none picked.</summary>
    public IReadOnlyList<CvRgb>? Referee { get; init; }
}

/// <summary><c>team</c> of the config.</summary>
public sealed record CvTeamOptions
{
    /// <summary><c>team.enabled</c>; the contract default is false. Setting <see cref="References"/> while this is not true is refused (<see cref="CvHostErrorCodes.BadConfig"/>): the CV would silently ignore the colours. <see cref="WithKits"/> sets both.</summary>
    public bool? Enabled { get; init; }

    /// <summary><c>team.references</c>; null = let the CV cluster the colours itself.</summary>
    public CvTeamReferences? References { get; init; }

    /// <summary>Team detection on, with the colours a person picked (sets <see cref="Enabled"/> and <see cref="References"/> together).</summary>
    public static CvTeamOptions WithKits(CvTeamKit? a, CvTeamKit? b, IReadOnlyList<CvRgb>? referee = null) => new()
    {
        Enabled = true,
        References = new CvTeamReferences { A = a, B = b, Referee = referee },
    };
}

/// <summary><c>frames</c> of the config: first frame and last frame, both inclusive and counted like the app's frame index (cv-io-v1 §3).</summary>
/// <param name="Start">First frame to process (≥ 0).</param>
/// <param name="End">Last frame to process (inclusive); null = to the last frame of the video.</param>
public sealed record CvFrameRange(int Start, int? End);

/// <summary><c>detector.strategy</c>.</summary>
public enum CvDetectorStrategy
{
    /// <summary><c>tiled</c>.</summary>
    Tiled,

    /// <summary><c>full_frame</c>.</summary>
    FullFrame,
}

/// <summary><c>detector.tiles</c>: <c>"auto"</c> or an explicit grid.</summary>
public sealed record CvTiles
{
    private CvTiles(int? rows, int? cols)
    {
        Rows = rows;
        Cols = cols;
    }

    /// <summary><c>"auto"</c>: the CV chooses the grid and records the choice in the manifest.</summary>
    public static CvTiles Auto { get; } = new(null, null);

    /// <summary>Rows of an explicit grid; null for <see cref="Auto"/>.</summary>
    public int? Rows { get; }

    /// <summary>Columns of an explicit grid; null for <see cref="Auto"/>.</summary>
    public int? Cols { get; }

    /// <summary>An explicit <paramref name="rows"/> × <paramref name="cols"/> grid.</summary>
    public static CvTiles Grid(int rows, int cols) => new(rows, cols);
}

/// <summary><c>detector.batch</c>: <c>"auto"</c>, true, false or a positive count.</summary>
public sealed record CvBatch
{
    private CvBatch(string? auto, bool? flag, int? count)
    {
        AutoText = auto;
        Flag = flag;
        Count = count;
    }

    /// <summary><c>"auto"</c>.</summary>
    public static CvBatch Auto { get; } = new("auto", null, null);

    /// <summary><c>true</c>: all tiles of a frame in one call.</summary>
    public static CvBatch On { get; } = new(null, true, null);

    /// <summary><c>false</c>: one call per tile.</summary>
    public static CvBatch Off { get; } = new(null, false, null);

    internal string? AutoText { get; }

    internal bool? Flag { get; }

    internal int? Count { get; }

    /// <summary>Up to <paramref name="count"/> tiles per call (a positive integer).</summary>
    public static CvBatch Of(int count) => new(null, null, count);
}

/// <summary><c>detector</c> of the config. Null property = contract default (<c>yolox-m</c>, <c>tiled</c>, <c>"auto"</c>, 0.1, <c>"auto"</c>, 1).</summary>
public sealed record CvDetectorOptions
{
    /// <summary><c>detector.model</c>: a name in <c>models/registry.json</c>.</summary>
    public string? Model { get; init; }

    /// <summary><c>detector.strategy</c>.</summary>
    public CvDetectorStrategy? Strategy { get; init; }

    /// <summary><c>detector.tiles</c>.</summary>
    public CvTiles? Tiles { get; init; }

    /// <summary><c>detector.min_score</c>.</summary>
    public double? MinScore { get; init; }

    /// <summary><c>detector.batch</c>.</summary>
    public CvBatch? Batch { get; init; }

    /// <summary><c>detector.detect_stride</c>: run the detector on every n-th frame (see cv-io-v1 §10: other frames are UNKNOWN).</summary>
    public int? DetectStride { get; init; }
}

/// <summary><c>tracker.name</c>.</summary>
public enum CvTrackerName
{
    /// <summary><c>bytetrack</c>.</summary>
    ByteTrack,

    /// <summary><c>botsort</c>.</summary>
    BotSort,
}

/// <summary>
/// <c>tracker</c> of the config. A null <see cref="Name"/> is written as <c>bytetrack</c>. Every other null property is not sent: the CV chooses the
/// default by detector (its tracker profile, else 0.75, 0.35, 60, 2; cv-io-v1 v1.3.1). A value that is set, 0 included, is sent and wins.
/// </summary>
public sealed record CvTrackerOptions
{
    /// <summary><c>tracker.name</c>.</summary>
    public CvTrackerName? Name { get; init; }

    /// <summary><c>tracker.op_threshold</c>.</summary>
    public double? OpThreshold { get; init; }

    /// <summary><c>tracker.low_conf_threshold</c>.</summary>
    public double? LowConfThreshold { get; init; }

    /// <summary><c>tracker.lost_buffer</c> (frames).</summary>
    public int? LostBuffer { get; init; }

    /// <summary><c>tracker.min_consec</c>.</summary>
    public int? MinConsec { get; init; }
}

/// <summary><c>camera.mode</c> (cv-io-v1 §10).</summary>
public enum CvCameraMode
{
    /// <summary><c>static</c> (default): the CV writes no pitch coordinates.</summary>
    Static,

    /// <summary><c>moving</c>: tactical cam or drone.</summary>
    Moving,
}

/// <summary><c>camera.far_goal</c> (cv-io-v1 §10.1).</summary>
public enum CvFarGoal
{
    /// <summary><c>G1</c>.</summary>
    G1,

    /// <summary><c>G2</c> (default).</summary>
    G2,
}

/// <summary><c>camera.tracking</c> (cv-io-v1 §10.1).</summary>
public enum CvCameraTracking
{
    /// <summary><c>pitch</c> (default).</summary>
    Pitch,

    /// <summary><c>botsort_cmc</c>.</summary>
    BotsortCmc,
}

/// <summary><c>camera.pitch.status</c> (cv-io-v1 §10).</summary>
public enum CvPitchStatus
{
    /// <summary><c>assumed</c> (default).</summary>
    Assumed,

    /// <summary><c>confirmed</c>.</summary>
    Confirmed,
}

/// <summary><c>camera</c> of the config (cv-io-v1 §10, §10.1). Null property = contract default where the contract states one (<c>static</c>, no anchors, <c>G2</c>, <c>pitch</c>, 105 × 68 m <c>assumed</c>); <see cref="OrientationPath"/>, <see cref="PitchBoxM"/> and <see cref="Params"/> have no stated default, so they are left out until set.</summary>
public sealed record CvCameraOptions
{
    /// <summary><c>camera.mode</c>.</summary>
    public CvCameraMode? Mode { get; init; }

    /// <summary><c>camera.anchors</c>: absolute path of the anchors JSON; null = none.</summary>
    public string? AnchorsPath { get; init; }

    /// <summary><c>camera.orientation</c>: absolute path of the per-match goal-side confirmation file.</summary>
    public string? OrientationPath { get; init; }

    /// <summary><c>camera.far_goal</c>.</summary>
    public CvFarGoal? FarGoal { get; init; }

    /// <summary><c>camera.tracking</c>.</summary>
    public CvCameraTracking? Tracking { get; init; }

    /// <summary><c>camera.pitch_box_m</c>.</summary>
    public double? PitchBoxM { get; init; }

    /// <summary><c>camera.pitch.length_m</c>.</summary>
    public double? PitchLengthM { get; init; }

    /// <summary><c>camera.pitch.width_m</c>.</summary>
    public double? PitchWidthM { get; init; }

    /// <summary><c>camera.pitch.status</c>.</summary>
    public CvPitchStatus? PitchStatus { get; init; }

    /// <summary><c>camera.params</c>: numeric overrides of the CV camera parameters (names are the CV's; it rejects unknown ones).</summary>
    public IReadOnlyDictionary<string, double>? Params { get; init; }
}

/// <summary>Everything the user can set for a CV run (cv-io-v1 §2). Whatever is null gets the contract default, except the tracker values, which are not sent (see <see cref="CvTrackerOptions"/>).</summary>
public sealed record CvConfigOptions
{
    /// <summary><c>detector</c>.</summary>
    public CvDetectorOptions? Detector { get; init; }

    /// <summary><c>tracker</c>.</summary>
    public CvTrackerOptions? Tracker { get; init; }

    /// <summary><c>pitch_polygon</c>; null = unknown (the CV then writes <c>in_pitch</c> as null everywhere).</summary>
    public IReadOnlyList<CvPoint>? PitchPolygon { get; init; }

    /// <summary><c>team</c> (kit colours go to <c>team.references</c>).</summary>
    public CvTeamOptions? Team { get; init; }

    /// <summary><c>frames</c>; null = the whole video.</summary>
    public CvFrameRange? Frames { get; init; }

    /// <summary><c>checkpoint_every</c> (frames); null = 500.</summary>
    public int? CheckpointEvery { get; init; }

    /// <summary><c>camera</c>.</summary>
    public CvCameraOptions? Camera { get; init; }

    /// <summary><c>ball</c> (cv-io-v1 v1.3); null = omitted from config JSON (CV defaults to disabled).</summary>
    public CvBallOptions? Ball { get; init; }
}

/// <summary><c>ball</c> of the config (cv-io-v1 v1.3). Null property = contract default.</summary>
public sealed record CvBallOptions
{
    /// <summary><c>ball.enabled</c>; contract default is false.</summary>
    public bool? Enabled { get; init; }

    /// <summary><c>ball.model</c>; contract default is <c>ball-rfdetr-n</c>.</summary>
    public string? Model { get; init; }

    /// <summary><c>ball.op_threshold</c>; contract default is 0.55.</summary>
    public double? OpThreshold { get; init; }

    /// <summary><c>ball.low_conf_threshold</c>; contract default is 0.35 (F-47).</summary>
    public double? LowConfThreshold { get; init; }

    /// <summary><c>ball.max_speed_px_s</c>; contract default is 2500.0.</summary>
    public double? MaxSpeedPxS { get; init; }

    /// <summary><c>ball.max_interp_gap</c>; contract default is 6.</summary>
    public int? MaxInterpGap { get; init; }

    /// <summary><c>ball.min_consec</c>; contract default is 2.</summary>
    public int? MinConsec { get; init; }

    /// <summary><c>ball.roi_lost_frames</c>; contract default is 3.</summary>
    public int? RoiLostFrames { get; init; }

    /// <summary><c>ball.blob_assist</c>; contract default is true.</summary>
    public bool? BlobAssist { get; init; }

    /// <summary><c>ball.batch</c>; contract default is <c>"auto"</c>.</summary>
    public CvBatch? Batch { get; init; }
}
