using System.Globalization;

namespace Sptb.Analytics.Possession;

/// <summary>
/// Every parameter of the possession calculator in one record so it can be exported with the results. All defaults are PROPOSED: they were not measured on a
/// real match, and changing any of them changes the result. Milliseconds are turned into frames with the video's frame rate, rounded up.
/// </summary>
public sealed record PossessionOptions
{
    /// <summary>The defaults.</summary>
    public static PossessionOptions Default { get; } = new();

    /// <summary>A person this close to the ball (inclusive) starts to count as being with it. PROPOSED, not measured on a real match.</summary>
    public double AcquireRadiusMetres { get; init; } = 2.0;

    /// <summary>A team that was just with the ball keeps counting up to this distance (inclusive; at least <see cref="AcquireRadiusMetres"/>). PROPOSED, not measured on a real match.</summary>
    public double KeepRadiusMetres { get; init; } = 3.0;

    /// <summary>The other team within this much of the nearest person (inclusive) makes the frame contested. PROPOSED, not measured on a real match.</summary>
    public double ContestMarginMetres { get; init; } = 0.5;

    /// <summary>A team must be with the ball for this long (frames of evidence) before it becomes the holder. PROPOSED, not measured on a real match.</summary>
    public int MinHoldMs { get; init; } = 500;

    /// <summary>A gap between two frames of evidence up to this long does not break a run. PROPOSED, not measured on a real match.</summary>
    public int MaxRunGapMs { get; init; } = 200;

    /// <summary>A gap up to this long without evidence for the holder (for example a pass) is still given to the holder. PROPOSED, not measured on a real match.</summary>
    public int MaxLooseCarryMs { get; init; } = 4000;

    /// <summary>An unknown stretch longer than this forgets the holder. PROPOSED, not measured on a real match.</summary>
    public int ResetAfterUnknownMs { get; init; } = 1000;

    /// <summary>Use ball points filled in across a gap (counted apart); false makes such a frame UNKNOWN. PROPOSED, not measured on a real match.</summary>
    public bool UseInterpolatedBall { get; init; } = true;

    /// <summary>Use player points filled in across a gap (counted apart); false makes such a frame UNKNOWN. PROPOSED, not measured on a real match.</summary>
    public bool UseInterpolatedPlayers { get; init; } = true;

    /// <summary>With a smaller known share of the in-play time than this, no percentage is given. PROPOSED, not measured on a real match.</summary>
    public double MinKnownFractionForShare { get; init; } = 0.5;

    /// <summary>Width of one time bin, in seconds. PROPOSED, not measured on a real match.</summary>
    public int BinSeconds { get; init; } = 300;

    /// <summary>Every parameter as ordered name/value text (invariant culture), for the export and the manifest.</summary>
    /// <returns>The pairs.</returns>
    public IReadOnlyList<KeyValuePair<string, string>> ToKeyValues()
    {
        static string D(double v) => v.ToString("R", CultureInfo.InvariantCulture);
        static string I(int v) => v.ToString(CultureInfo.InvariantCulture);
        return
        [
            new("acquire_radius_metres", D(AcquireRadiusMetres)),
            new("keep_radius_metres", D(KeepRadiusMetres)),
            new("contest_margin_metres", D(ContestMarginMetres)),
            new("min_hold_ms", I(MinHoldMs)),
            new("max_run_gap_ms", I(MaxRunGapMs)),
            new("max_loose_carry_ms", I(MaxLooseCarryMs)),
            new("reset_after_unknown_ms", I(ResetAfterUnknownMs)),
            new("use_interpolated_ball", UseInterpolatedBall ? "true" : "false"),
            new("use_interpolated_players", UseInterpolatedPlayers ? "true" : "false"),
            new("min_known_fraction_for_share", D(MinKnownFractionForShare)),
            new("bin_seconds", I(BinSeconds)),
        ];
    }

    /// <summary>Throws <see cref="ArgumentException"/> when a parameter makes no sense.</summary>
    public void Validate()
    {
        static void Check(bool ok, string message)
        {
            if (!ok) throw new ArgumentException(message);
        }

        Check(double.IsFinite(AcquireRadiusMetres) && AcquireRadiusMetres > 0, "AcquireRadiusMetres must be positive.");
        Check(double.IsFinite(KeepRadiusMetres) && KeepRadiusMetres >= AcquireRadiusMetres, "KeepRadiusMetres must be at least AcquireRadiusMetres.");
        Check(double.IsFinite(ContestMarginMetres) && ContestMarginMetres >= 0, "ContestMarginMetres must not be negative.");
        Check(MinHoldMs >= 1, "MinHoldMs must be at least 1.");
        Check(MaxRunGapMs >= 0, "MaxRunGapMs must not be negative.");
        Check(MaxLooseCarryMs >= 0, "MaxLooseCarryMs must not be negative.");
        Check(ResetAfterUnknownMs >= 0, "ResetAfterUnknownMs must not be negative.");
        Check(double.IsFinite(MinKnownFractionForShare) && MinKnownFractionForShare is >= 0 and <= 1, "MinKnownFractionForShare must be 0 to 1.");
        Check(BinSeconds >= 1, "BinSeconds must be at least 1.");
    }
}
