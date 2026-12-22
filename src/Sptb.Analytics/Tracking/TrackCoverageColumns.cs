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
    public static IReadOnlyList<TrackCoverageColumnRun> Build(TrackCoverage coverage, int columnCount)
    {
        ArgumentNullException.ThrowIfNull(coverage);
        if (columnCount <= 0) return [];
        var frames = coverage.RangeEnd - coverage.RangeStart + 1;
        var columns = new TrackCoverageState[columnCount]; // all Outside, the lowest
        foreach (var s in coverage.Segments)
        {
            if (s.State == TrackCoverageState.Outside) continue;
            long a = s.Start - coverage.RangeStart, b = s.End - coverage.RangeStart;
            long first, last;
            if (frames >= columnCount)
            {
                // several frames per column: every frame belongs to one column, so every segment gets at least one
                first = a * columnCount / frames;
                last = b * columnCount / frames;
            }
            else
            {
                // several columns per frame: a column shows the frame under its middle, the one a click on it goes to
                first = CeilingDivide((2 * a * columnCount) - frames, 2 * frames);
                last = CeilingDivide((2 * (b + 1) * columnCount) - frames, 2 * frames) - 1;
            }

            for (var c = first; c <= last; c++)
            {
                if (Rank(s.State) > Rank(columns[c])) columns[c] = s.State;
            }
        }

        var runs = new List<TrackCoverageColumnRun>();
        var start = 0;
        for (var c = 1; c <= columnCount; c++)
        {
            if (c < columnCount && columns[c] == columns[start]) continue;
            runs.Add(new TrackCoverageColumnRun(start, c - 1, columns[start]));
            start = c;
        }

        return runs;
    }

    private static long CeilingDivide(long value, long divisor) => (value + divisor - 1) / divisor; // value is never below -divisor / 2

    /// <summary>Which state wins a shared column: missing, then filled, then edited, then seen, then outside.</summary>
    private static int Rank(TrackCoverageState state) => state switch
    {
        TrackCoverageState.Missing => 4,
        TrackCoverageState.Filled => 3,
        TrackCoverageState.Edited => 2,
        TrackCoverageState.Seen => 1,
        _ => 0,
    };
}
