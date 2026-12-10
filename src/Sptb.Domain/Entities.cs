namespace Sptb.Domain;

/// <summary>The project file itself (domain-v1 §4).</summary>
public sealed record ProjectInfo
{
    /// <summary>Project id.</summary>
    public required Guid Id { get; init; }

    /// <summary>Schema version of the file (<c>PRAGMA user_version</c>).</summary>
    public required int SchemaVersion { get; init; }

    /// <summary>When the project was created (UTC).</summary>
    public required DateTimeOffset CreatedAt { get; init; }

    /// <summary>Version of the app that created it.</summary>
    public required string AppVersion { get; init; }
}

/// <summary>A video bound to the project (domain-v1 §4). Values come from the app's frame index (IVideoPlayer, T05m).</summary>
public sealed record Video
{
    /// <summary>Full-file SHA-256.</summary>
    public required VideoId Id { get; init; }

    /// <summary>Path when it was bound (informational; the id is what matters).</summary>
    public required string OriginalPath { get; init; }

    /// <summary>Display width in pixels.</summary>
    public required int Width { get; init; }

    /// <summary>Display height in pixels.</summary>
    public required int Height { get; init; }

    /// <summary>Frames in the frame index.</summary>
    public required long FrameCount { get; init; }

    /// <summary>Frame rate numerator.</summary>
    public required int FrameRateNum { get; init; }

    /// <summary>Frame rate denominator.</summary>
    public required int FrameRateDen { get; init; }

    /// <summary>CFR flag (cv-io-v1 §3 rule).</summary>
    public required bool IsConstantFrameRate { get; init; }

    /// <summary>Duration of the primary video stream in 100 ns ticks (= <see cref="TimeSpan.Ticks"/> of <c>VideoInfo.Duration</c>). Display only; time is frames.</summary>
    public required long DurationTicks { get; init; }

    /// <summary>Stream time base numerator (v1.x addition).</summary>
    public required int TimeBaseNum { get; init; }

    /// <summary>Stream time base denominator (v1.x addition).</summary>
    public required int TimeBaseDen { get; init; }

    /// <summary>SHA-256 of the index PTS list (cv-io-v1 §3).</summary>
    public required string PtsSha256 { get; init; }
}

/// <summary>A match (domain-v1 §4).</summary>
public sealed record Match
{
    /// <summary>Id.</summary>
    public required Guid Id { get; init; }

    /// <summary>Title.</summary>
    public required string Title { get; init; }

    /// <summary>Date.</summary>
    public required Known<DateOnly> Date { get; init; }

    /// <summary>Competition.</summary>
    public required Known<string> Competition { get; init; }

    /// <summary>Venue.</summary>
    public required Known<string> Venue { get; init; }

    /// <summary>Pitch length in metres; UNKNOWN until a person confirms it.</summary>
    public required Known<double> PitchLength { get; init; }

    /// <summary>Pitch width in metres; UNKNOWN until a person confirms it.</summary>
    public required Known<double> PitchWidth { get; init; }

    /// <summary>Home team.</summary>
    public required Guid HomeTeamId { get; init; }

    /// <summary>Away team.</summary>
    public required Guid AwayTeamId { get; init; }
}

/// <summary>A period of a match on one video (domain-v1 §4).</summary>
public sealed record Period
{
    /// <summary>Match.</summary>
    public required Guid MatchId { get; init; }

    /// <summary>1, 2, extra time...</summary>
    public required int Index { get; init; }

    /// <summary>Video of this period.</summary>
    public required VideoId VideoId { get; init; }

    /// <summary>Frames of the period; each end may be unknown.</summary>
    public required KnownFrameSpan Span { get; init; }
}

/// <summary>A team (domain-v1 §4).</summary>
public sealed record Team
{
    /// <summary>Id.</summary>
    public required Guid Id { get; init; }

    /// <summary>Name.</summary>
    public required string Name { get; init; }

    /// <summary>Short name.</summary>
    public required string ShortName { get; init; }

    /// <summary>Main kit colour; UNKNOWN (<see cref="UnknownReason.NotTagged"/>) when the user did not pick one (domain-v1.4, F-33).</summary>
    public required Known<Rgb> KitPrimary { get; init; }

    /// <summary>Second kit colour.</summary>
    public required Known<Rgb> KitSecondary { get; init; }

    /// <summary>Goalkeeper kit colour.</summary>
    public required Known<Rgb> GoalkeeperKit { get; init; }

    /// <summary>Remembered for the next match.</summary>
    public required bool IsSavedForReuse { get; init; }
}

/// <summary>A player (domain-v1 §4).</summary>
public sealed record Player
{
    /// <summary>Id.</summary>
    public required Guid Id { get; init; }

    /// <summary>Team.</summary>
    public required Guid TeamId { get; init; }

    /// <summary>Display name.</summary>
    public required string DisplayName { get; init; }

    /// <summary>Shirt number.</summary>
    public required Known<int> ShirtNumber { get; init; }

    /// <summary>Position.</summary>
    public required Known<string> Position { get; init; }
}

/// <summary>Direction of play (domain-v1 §3).</summary>
public enum PlayDirection
{
    /// <summary>Attacking the G2 goal.</summary>
    TowardG2 = 1,

    /// <summary>Attacking the G1 goal.</summary>
    TowardG1 = 2,
}

/// <summary>Direction of one team in one period (domain-v1 §4).</summary>
public sealed record AttackingDirection
{
    /// <summary>Match.</summary>
    public required Guid MatchId { get; init; }

    /// <summary>Period index.</summary>
    public required int PeriodIndex { get; init; }

    /// <summary>Team.</summary>
    public required Guid TeamId { get; init; }

    /// <summary>Direction.</summary>
    public required Known<PlayDirection> Direction { get; init; }
}

/// <summary>Template level (domain-v1 §4).</summary>
public enum TemplateLevel
{
    /// <summary>About 8 buttons.</summary>
    Basic = 1,

    /// <summary>About 20 buttons.</summary>
    Standard = 2,

    /// <summary>SPADL-style research set.</summary>
    Research = 3,

    /// <summary>User-made.</summary>
    Custom = 4,
}

/// <summary>A code template (domain-v1 §4).</summary>
public sealed record CodeTemplate
{
    /// <summary>Id.</summary>
    public required Guid Id { get; init; }

    /// <summary>Name.</summary>
    public required string Name { get; init; }

    /// <summary>Level.</summary>
    public required TemplateLevel Level { get; init; }

    /// <summary>Version.</summary>
    public required int Version { get; init; }
}

/// <summary>Button kind (domain-v1 §4).</summary>
public enum ButtonKind
{
    /// <summary>Start = End = pressed frame.</summary>
    Instant = 1,

    /// <summary>Start and stop presses.</summary>
    Duration = 2,
}

/// <summary>A button of a template (domain-v1 §4).</summary>
public sealed record CodeButton
{
    /// <summary>Template.</summary>
    public required Guid TemplateId { get; init; }

    /// <summary>ASCII code without spaces.</summary>
    public required string Code { get; init; }

    /// <summary>Thai label.</summary>
    public required string LabelTh { get; init; }

    /// <summary>English label.</summary>
    public required string LabelEn { get; init; }

    /// <summary>Kind.</summary>
    public required ButtonKind Kind { get; init; }

    /// <summary>Lead in ms (clips only).</summary>
    public required int LeadMs { get; init; }

    /// <summary>Lag in ms (clips only).</summary>
    public required int LagMs { get; init; }

    /// <summary>Needs a location tapped by a person (F-08).</summary>
    public required bool RequiresLocation { get; init; }

    /// <summary>Allows an end location.</summary>
    public required bool AllowsEndLocation { get; init; }

    /// <summary>Outcome codes.</summary>
    public required IReadOnlyList<string> Outcomes { get; init; }

    /// <summary>Descriptor names.</summary>
    public required IReadOnlyList<string> Descriptors { get; init; }

    /// <summary>SPADL type.</summary>
    public required Known<string> SpadlType { get; init; }

    /// <summary>Keyboard hotkey, if any.</summary>
    public required string? Hotkey { get; init; }

    /// <summary>Pad binding, if any.</summary>
    public required string? PadBinding { get; init; }
}

/// <summary>How well the time of an event is known (domain-v1 §4).</summary>
public enum TimeQuality
{
    /// <summary>Tagged from video, frame not yet confirmed.</summary>
    VideoTagged = 1,

    /// <summary>A person confirmed the frame.</summary>
    FrameVerified = 2,
}

/// <summary>A tagged event (domain-v1 §4-§5).</summary>
[System.Diagnostics.CodeAnalysis.SuppressMessage("Naming", "CA1716:Identifiers should not match keywords", Justification = "domain-v1 §4 names this entity Event; every consumer is C#.")]
public sealed record Event
{
    /// <summary>Id.</summary>
    public required Guid Id { get; init; }

    /// <summary>The command that created it.</summary>
    public required Guid CommandId { get; init; }

    /// <summary>Match.</summary>
    public required Guid MatchId { get; init; }

    /// <summary>Video the span refers to.</summary>
    public required VideoId VideoId { get; init; }

    /// <summary>Template.</summary>
    public required Guid TemplateId { get; init; }

    /// <summary>Template version.</summary>
    public required int TemplateVersion { get; init; }

    /// <summary>Button code.</summary>
    public required string Code { get; init; }

    /// <summary>Frames; never shifted by lead/lag.</summary>
    public required FrameSpan Span { get; init; }

    /// <summary>Team.</summary>
    public required Known<Guid> TeamId { get; init; }

    /// <summary>Player (optional, F-11).</summary>
    public required Known<Guid> PlayerId { get; init; }

    /// <summary>Location.</summary>
    public required Known<PitchPoint> Location { get; init; }

    /// <summary>End location.</summary>
    public required Known<PitchPoint> EndLocation { get; init; }

    /// <summary>Outcome.</summary>
    public required Known<string> Outcome { get; init; }

    /// <summary>Descriptors.</summary>
    public required IReadOnlyDictionary<string, string> Descriptors { get; init; }

    /// <summary>Time quality.</summary>
    public required Known<TimeQuality> TimeQuality { get; init; }

    /// <summary>Source of <see cref="Location"/>: Human or Inferred only.</summary>
    public required Known<Source> LocationSource { get; init; }

    /// <summary>Track the inferred location came from.</summary>
    public required Known<Guid> LocationTrackId { get; init; }

    /// <summary>Frame the inferred location came from.</summary>
    public required Known<long> LocationFrame { get; init; }

    /// <summary>Confidence of the location (separate from the event's).</summary>
    public required Known<double> LocationConfidence { get; init; }

    /// <summary>Source of the event itself.</summary>
    public required Source Source { get; init; }

    /// <summary>Confidence of the event itself.</summary>
    public required Known<double> Confidence { get; init; }

    /// <summary>Who created it.</summary>
    public required string CreatedBy { get; init; }

    /// <summary>When (UTC).</summary>
    public required DateTimeOffset CreatedAt { get; init; }

    /// <summary>Soft-deleted (domain-v1 §5).</summary>
    public bool IsDeleted { get; init; }
}

/// <summary>Status of an imported CV run.</summary>
public enum CvRunStatus
{
    /// <summary>The run finished.</summary>
    Completed = 1,

    /// <summary>The run was cancelled; only <c>frames_done</c> was imported.</summary>
    Cancelled = 2,
}

/// <summary>One import of CV results (domain-v1 §4).</summary>
public sealed record CvRun
{
    /// <summary>Id.</summary>
    public required Guid Id { get; init; }

    /// <summary>Video.</summary>
    public required VideoId VideoId { get; init; }

    /// <summary>The whole manifest.json text.</summary>
    public required string ManifestJson { get; init; }

    /// <summary>Contract, e.g. <c>cv-io-v1</c>.</summary>
    public required string ContractVersion { get; init; }

    /// <summary>When imported (UTC).</summary>
    public required DateTimeOffset ImportedAt { get; init; }

    /// <summary>Status.</summary>
    public required CvRunStatus Status { get; init; }

    /// <summary>Frames the run processed (<c>frames_done</c>); results outside are UNKNOWN.</summary>
    public required FrameSpan FramesDone { get; init; }

    /// <summary>Team the CV label <c>a</c> stands for.</summary>
    public required Known<Guid> TeamA { get; init; }

    /// <summary>Team the CV label <c>b</c> stands for.</summary>
    public required Known<Guid> TeamB { get; init; }
}

/// <summary>Role of a tracked person.</summary>
public enum TrackRole
{
    /// <summary>Outfield player.</summary>
    Player = 1,

    /// <summary>Goalkeeper.</summary>
    Goalkeeper = 2,

    /// <summary>Referee.</summary>
    Referee = 3,

    /// <summary>Anyone else.</summary>
    Other = 4,
}

/// <summary>The colour group the CV gave a track (cv-io-v1 <c>team</c>: a / b / none / unknown). Which team a group is stands in <see cref="CvRun.TeamA"/> / <see cref="CvRun.TeamB"/> (domain-v1.7).</summary>
public enum CvTeamLabel
{
    /// <summary>Colour group a.</summary>
    A = 1,

    /// <summary>Colour group b.</summary>
    B = 2,

    /// <summary>The CV says the person belongs to neither team (referee, staff).</summary>
    None = 3,

    /// <summary>The CV could not tell the group (cv-io-v1 <c>unknown</c>); this is a CV answer, not a missing value.</summary>
    Unclear = 4,
}

/// <summary>A track (domain-v1 §4). <c>TrackId ≠ PlayerId</c>.</summary>
public sealed record Track
{
    /// <summary>Id.</summary>
    public required Guid Id { get; init; }

    /// <summary>Video.</summary>
    public required VideoId VideoId { get; init; }

    /// <summary>CV run that produced it; null when a person created it.</summary>
    public required Guid? CvRunId { get; init; }

    /// <summary><c>track_id</c> inside that run; null when a person created it.</summary>
    public required long? CvTrackId { get; init; }

    /// <summary>Touched by a person: survives every re-import (domain-v1 §6).</summary>
    public required bool IsPinned { get; init; }

    /// <summary>"Needs review" flag for T18 (identity transfer was not clear).</summary>
    public required bool NeedsReview { get; init; }

    /// <summary>Role.</summary>
    public required Known<TrackRole> Role { get; init; }

    /// <summary>Team.</summary>
    public required Known<Guid> TeamId { get; init; }

    /// <summary>Team confidence.</summary>
    public required Known<double> TeamConfidence { get; init; }

    /// <summary>Kit colour.</summary>
    public required Known<LabColour> KitColourLab { get; init; }

    /// <summary>Player; must be confirmed by a person before per-player statistics.</summary>
    public required Known<Guid> PlayerId { get; init; }

    /// <summary>Source of Role/Team/Player (Human once a person set them).</summary>
    public required Source IdentitySource { get; init; }

    /// <summary>Source of the track.</summary>
    public required Source Source { get; init; }

    /// <summary>Confidence of the track.</summary>
    public required Known<double> Confidence { get; init; }

    /// <summary>
    /// Colour group the CV gave the track (domain-v1.7). A track imported before this field existed, or made by a person, has <c>Unknown(MissingData)</c>: the group is never guessed
    /// from <see cref="TeamId"/>. Defaults to <c>Unknown(MissingData)</c> so that code that builds a track without it does not break.
    /// </summary>
    public Known<CvTeamLabel> CvTeamLabel { get; init; }

    /// <summary>A person deleted the track (soft delete, domain-v1.7): it is not drawn, not on the mini map and not in statistics, and a CV import never brings it back silently.</summary>
    public bool IsDeleted { get; init; }
}

/// <summary>One frame of a track (domain-v1 §4).</summary>
public sealed record TrackPoint
{
    /// <summary>Track.</summary>
    public required Guid TrackId { get; init; }

    /// <summary>Frame.</summary>
    public required long Frame { get; init; }

    /// <summary>Box.</summary>
    public required ImageBox BBox { get; init; }

    /// <summary>Foot point.</summary>
    public required ImagePoint Foot { get; init; }

    /// <summary>Pitch position (app computes it from a valid calibration).</summary>
    public required Known<PitchPoint> Pitch { get; init; }

    /// <summary>Inside the pitch polygon.</summary>
    public required Known<bool> InPitch { get; init; }

    /// <summary>Source.</summary>
    public required Source Source { get; init; }

    /// <summary>Confidence.</summary>
    public required Known<double> Confidence { get; init; }
}

/// <summary>Ball state.</summary>
public enum BallState
{
    /// <summary>Found.</summary>
    Visible = 1,

    /// <summary>Confidently not visible.</summary>
    NotVisible = 2,
}

/// <summary>Ball in one frame (domain-v1 §4). "Detector found nothing" is <c>State = Unknown</c>, never NotVisible.</summary>
public sealed record BallPoint
{
    /// <summary>Video.</summary>
    public required VideoId VideoId { get; init; }

    /// <summary>Frame.</summary>
    public required long Frame { get; init; }

    /// <summary>State.</summary>
    public required Known<BallState> State { get; init; }

    /// <summary>Image position.</summary>
    public required Known<ImagePoint> Image { get; init; }

    /// <summary>Pitch position.</summary>
    public required Known<PitchPoint> Pitch { get; init; }

    /// <summary>Source.</summary>
    public required Source Source { get; init; }

    /// <summary>Confidence.</summary>
    public required Known<double> Confidence { get; init; }
}

/// <summary>A span where the ball is in play (domain-v1 §4).</summary>
public sealed record BallInPlay
{
    /// <summary>Id.</summary>
    public required Guid Id { get; init; }

    /// <summary>Match.</summary>
    public required Guid MatchId { get; init; }

    /// <summary>Video.</summary>
    public required VideoId VideoId { get; init; }

    /// <summary>Frames.</summary>
    public required FrameSpan Span { get; init; }

    /// <summary>Source.</summary>
    public required Source Source { get; init; }

    /// <summary>Confidence.</summary>
    public required Known<double> Confidence { get; init; }
}

/// <summary>Which side of the picture holds the G1 goal.</summary>
public enum ImageSide
{
    /// <summary>Left of the picture.</summary>
    Left = 1,

    /// <summary>Right of the picture.</summary>
    Right = 2,
}

/// <summary>One image ↔ pitch correspondence.</summary>
/// <param name="Image">Image point.</param>
/// <param name="Pitch">Pitch point.</param>
/// <param name="IsCheck">True for a check point: it is not used to compute the homography; it only measures how good the homography is (domain-v1 §4, v1.5).</param>
public readonly record struct CalibrationPair(ImagePoint Image, PitchPoint Pitch, bool IsCheck = false);

/// <summary>Which model a calibration uses to turn picture points into pitch points (proposed domain-v1.8, T16p).</summary>
public enum CalibrationModelKind
{
    /// <summary>One homography (T16). The default, and the kind of every calibration stored before v1.8.</summary>
    Homography = 1,

    /// <summary>A curved (cylindrical) panorama: the picture is first straightened by a cylinder model, then one homography maps it to the pitch.</summary>
    Cylinder = 2,
}

/// <summary>A calibration (domain-v1 §4). Validity rules are T16's; Storage keeps what it is given.</summary>
public sealed record Calibration
{
    /// <summary>Id.</summary>
    public required Guid Id { get; init; }

    /// <summary>Video.</summary>
    public required VideoId VideoId { get; init; }

    /// <summary>Frames it is valid for.</summary>
    public required FrameSpan ValidSpan { get; init; }

    /// <summary>Side of G1.</summary>
    public required Known<ImageSide> G1Side { get; init; }

    /// <summary>Clicked pairs.</summary>
    public required IReadOnlyList<CalibrationPair> Pairs { get; init; }

    /// <summary>
    /// Image-to-pitch homography, row-major 3×3 (9 values). For <see cref="CalibrationModelKind.Cylinder"/> it is the homography from the straightened picture
    /// (see <see cref="ModelParams"/>) to the pitch.
    /// </summary>
    public required IReadOnlyList<double> Homography { get; init; }

    /// <summary>Model kind (proposed domain-v1.8). Old rows and rows made by T16 are <see cref="CalibrationModelKind.Homography"/>.</summary>
    public CalibrationModelKind ModelKind { get; init; } = CalibrationModelKind.Homography;

    /// <summary>Model parameters (proposed domain-v1.8): empty for a homography; for a cylinder [focal length in pixels, picture row that the straightened picture's y = 0 lands on, in pixels; the axis column is half the picture width].</summary>
    public IReadOnlyList<double> ModelParams { get; init; } = [];

    /// <summary>Reprojection error.</summary>
    public required Known<double> ReprojectionErrorPx { get; init; }

    /// <summary>Mean error of check points.</summary>
    public required Known<double> CheckErrorM { get; init; }

    /// <summary>Valid flag (T16 rules).</summary>
    public required bool IsValid { get; init; }

    /// <summary>Who confirmed it.</summary>
    public required Known<string> ConfirmedBy { get; init; }
}

/// <summary>One audit row (domain-v1 §4).</summary>
public sealed record AuditEntry
{
    /// <summary>Sequence.</summary>
    public required long Seq { get; init; }

    /// <summary>When (UTC).</summary>
    public required DateTimeOffset At { get; init; }

    /// <summary>Who.</summary>
    public required string Actor { get; init; }

    /// <summary>Command name.</summary>
    public required string Command { get; init; }

    /// <summary>Command id.</summary>
    public required Guid CommandId { get; init; }

    /// <summary>Undo group, if the command is undoable.</summary>
    public required Guid? UndoGroupId { get; init; }

    /// <summary>Entity the row is about.</summary>
    public required string EntityId { get; init; }

    /// <summary>State before (JSON), null when the entity did not exist.</summary>
    public required string? Before { get; init; }

    /// <summary>State after (JSON), null when not applicable.</summary>
    public required string? After { get; init; }
}
