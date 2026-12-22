namespace Sptb.Analytics.Tracking;

/// <summary>Pixel columns <paramref name="Start"/>..<paramref name="End"/> (both included) that show one state.</summary>
/// <param name="Start">First column.</param>
/// <param name="End">Last column.</param>
/// <param name="State">The state drawn.</param>
public readonly record struct TrackCoverageColumnRun(int Start, int End, TrackCoverageState State);

/// <summary>Turns a coverage into runs of pixel columns (T39). A column shows the least trustworthy state in it, so a short gap is never painted as seen.</summary>
public static class TrackCoverageColumns
{
    /// <summary>Merged runs that cover the columns 0..<paramref name="columnCount"/>-1.</summary>
    /// <param name="coverage">The coverage.</param>
    /// <param name="columnCount">Number of pixel columns.</param>
    /// <returns>The runs; empty without columns.</returns>
    public static IReadOnlyList<TrackCoverageColumnRun> Build(TrackCoverage coverage, int columnCount) => throw new NotImplementedException();
}
