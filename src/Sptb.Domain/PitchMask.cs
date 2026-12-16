namespace Sptb.Domain;

/// <summary>
/// Per-video pitch boundary polygon in display image pixels (domain-v1.9, T28).
/// Forwarded to the CV worker as <c>pitch_polygon</c> in <c>config.json</c> (cv-io-v1 §2).
/// </summary>
/// <param name="VideoId">The bound video this polygon applies to.</param>
/// <param name="Vertices">Ordered polygon vertices in display image pixels (at least 3 finite points).</param>
/// <param name="Source">Origin of the polygon (<see cref="Source.Human"/> or <see cref="Source.Cv"/>).</param>
/// <param name="UpdatedBy">Actor who last saved the polygon.</param>
/// <param name="UpdatedAt">UTC timestamp when the polygon was last saved.</param>
public sealed record PitchMask(
    VideoId VideoId,
    IReadOnlyList<ImagePoint> Vertices,
    Source Source,
    string UpdatedBy,
    DateTimeOffset UpdatedAt);
