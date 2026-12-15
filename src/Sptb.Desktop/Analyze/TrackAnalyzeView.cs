using Sptb.Analytics.Tagging;
using Sptb.Domain;

namespace Sptb.Desktop.Analyze;

/// <summary>The columns of the physical table, in the order of <see cref="TrackAnalyzeViewBuilder.ColumnKeys"/>; the sort command takes the name.</summary>
public enum TrackSortKey
{
    /// <summary>The order of the statistics library (team, then players, then tracks without a player).</summary>
    Default = 0,

    /// <summary>Player or track name.</summary>
    Name,

    /// <summary>Team name.</summary>
    Team,

    /// <summary>Observed time.</summary>
    Observed,

    /// <summary>Coverage of the half.</summary>
    Coverage,

    /// <summary>Total distance.</summary>
    Distance,

    /// <summary>Distance in speed zone 1.</summary>
    Zone1,

    /// <summary>Distance in speed zone 2.</summary>
    Zone2,

    /// <summary>Distance in speed zone 3.</summary>
    Zone3,

    /// <summary>Distance in speed zone 4.</summary>
    Zone4,

    /// <summary>Distance in speed zone 5.</summary>
    Zone5,

    /// <summary>Largest speed.</summary>
    MaxSpeed,

    /// <summary>Number of sprints.</summary>
    Sprints,
}

/// <summary>The metric of the team shape chart.</summary>
public enum ShapeMetric
{
    /// <summary>Extent along Y.</summary>
    Width = 0,

    /// <summary>Extent along X.</summary>
    Length,

    /// <summary>Area of the convex hull.</summary>
    Area,

    /// <summary>Height of the defensive line.</summary>
    DefensiveLine,
}

/// <summary>One cell of the physical table: the text, the explanation shown as a tool tip (why it is a dash, what it rests on), and whether it is UNKNOWN.</summary>
/// <param name="Text">The text.</param>
/// <param name="Tip">The tool tip, or null.</param>
/// <param name="IsUnknown">True when the value is UNKNOWN (the text is a dash).</param>
public sealed record TrackCell(string Text, string? Tip, bool IsUnknown);

/// <summary>A column heading.</summary>
/// <param name="Key">The <see cref="TrackSortKey"/> name.</param>
/// <param name="Text">The translated heading.</param>
public sealed record TrackColumnHeader(string Key, string Text);

/// <summary>One row of the physical table: a player, a track without a player, or the total of a team.</summary>
/// <param name="Key">Stable key (player or first track, or the team).</param>
/// <param name="RowId">AutomationId of the row (<c>Analyze.Track.Row&lt;index&gt;</c>).</param>
/// <param name="IsTeamTotal">True for the total row of a team.</param>
/// <param name="IsLowCoverage">True when the coverage of the half is known and below the threshold.</param>
/// <param name="Cells">The cells in the order of <see cref="TrackAnalyzeViewBuilder.ColumnKeys"/>.</param>
/// <param name="SortValues">The number behind each cell (null: UNKNOWN, sorted last).</param>
public sealed record TrackTableRow(string Key, string RowId, bool IsTeamTotal, bool IsLowCoverage, IReadOnlyList<TrackCell> Cells, IReadOnlyList<double?> SortValues);

/// <summary>The coverage and limitations of what is shown, with the numbers of the statistics library (sums over the people shown).</summary>
public sealed record TrackCoverageView
{
    /// <summary>Observed seconds that have no usable speed (so no distance).</summary>
    public double NoSpeedSeconds { get; init; }

    /// <summary>Seconds of steps whose speed was held from the nearest full window.</summary>
    public double HeldEdgeSeconds { get; init; }

    /// <summary>Distance of steps below the stationary speed (not in the total).</summary>
    public double DistanceBelowStationaryMetres { get; init; }

    /// <summary>The stationary speed in km/h.</summary>
    public double ZoneDeadbandKmh { get; init; }

    /// <summary>Points given to the calculation.</summary>
    public long PointsGiven { get; init; }

    /// <summary>Points thrown away.</summary>
    public long PointsDropped { get; init; }

    /// <summary>Points without a pitch position, all causes.</summary>
    public long NoPitch { get; init; }

    /// <summary>Points without a pitch position because there was no calibration.</summary>
    public long NoPitchNoCalibration { get; init; }

    /// <summary>Tracks used.</summary>
    public int TracksUsed { get; init; }

    /// <summary>Tracks left out by role (for example referees).</summary>
    public int TracksExcludedRole { get; init; }

    /// <summary>Tracks on a video the statistics could not use.</summary>
    public int TracksOnUnusableVideo { get; init; }

    /// <summary>The short line shown always: the four numbers of the capsule.</summary>
    public string SummaryText { get; init; } = string.Empty;

    /// <summary>The line about points and tracks.</summary>
    public string PointsText { get; init; } = string.Empty;

    /// <summary>The limitations of the method (shown when the person asks for more).</summary>
    public string LimitationsText { get; init; } = string.Empty;
}

/// <summary>A choice of the heatmap or the chart.</summary>
/// <param name="Key">Stable key.</param>
/// <param name="Label">The translated label.</param>
public sealed record ChoiceItem(string Key, string Label)
{
    /// <summary>Gets the text a combo box shows.</summary>
    public string DisplayName => Label;

    /// <inheritdoc/>
    public override string ToString() => Label;
}

/// <summary>A heatmap: seconds in every cell of a grid over the pitch (G1 on the left; turned to attack left to right when the orientation says so).</summary>
public sealed record HeatmapData(int Columns, int Rows, IReadOnlyList<double> Seconds, double MaxSeconds, double PitchLength, double PitchWidth, double CellMetres, double SecondsInGrid);

/// <summary>What the heatmap area shows.</summary>
/// <param name="Title">The line over the pitch (who, how many seconds).</param>
/// <param name="Data">The grid, or null when it is UNKNOWN.</param>
/// <param name="StatusText">The scale text and the seconds counted aside.</param>
/// <param name="UnknownText">Why there is no grid, or null.</param>
public sealed record HeatmapView(string Title, HeatmapData? Data, string StatusText, string? UnknownText);

/// <summary>A mean position on the map.</summary>
/// <param name="X">Metres along the pitch (attack left to right).</param>
/// <param name="Y">Metres across.</param>
/// <param name="Label">The shirt number, or a short name; a faded dot has a star after it.</param>
/// <param name="TeamIndex">0 and 1: the first and second team of the match; 2: another or unknown team.</param>
/// <param name="Faded">True when the coverage is below the threshold.</param>
/// <param name="Tip">The tool tip.</param>
public sealed record MeanDot(double X, double Y, string Label, int TeamIndex, bool Faded, string Tip);

/// <summary>What the mean position area shows.</summary>
/// <param name="PitchLength">Pitch length (0 when unknown).</param>
/// <param name="PitchWidth">Pitch width (0 when unknown).</param>
/// <param name="Dots">The points.</param>
/// <param name="StatusText">How many are drawn and why others are not.</param>
/// <param name="UnknownText">Why nothing can be drawn, or null.</param>
public sealed record MeanMapView(double PitchLength, double PitchWidth, IReadOnlyList<MeanDot> Dots, string StatusText, string? UnknownText);

/// <summary>A point of the team shape chart; <paramref name="Y"/> null is a gap (UNKNOWN).</summary>
/// <param name="X">Seconds on the chart's time axis (the videos one after the other).</param>
/// <param name="Y">The value, or null.</param>
/// <param name="VideoId">The video of the instant.</param>
/// <param name="Frame">The frame of the instant (what the jump opens).</param>
/// <param name="Tip">The tool tip.</param>
public sealed record ShapePoint(double X, double? Y, VideoId VideoId, long Frame, string Tip);

/// <summary>One team's line.</summary>
/// <param name="TeamIndex">0, 1 or 2 (see <see cref="MeanDot"/>).</param>
/// <param name="Name">The team name.</param>
/// <param name="Points">The points in time order.</param>
public sealed record ShapeSeriesData(int TeamIndex, string Name, IReadOnlyList<ShapePoint> Points);

/// <summary>The chart: lines per team. A line is never drawn across a gap: two points further apart than <see cref="GapSeconds"/> or with a missing value between are not joined.</summary>
public sealed record ShapeChartData(string Unit, IReadOnlyList<ShapeSeriesData> Series, double XMax, double YMax, double GapSeconds, IReadOnlyList<double> VideoStarts);

/// <summary>Splits a line of the team shape chart where it must not be drawn across: an UNKNOWN value ends a run, and so does a distance in time larger than the gap size.</summary>
public static class ShapeRuns
{
    /// <summary>Makes the runs of one team's points (in time order).</summary>
    /// <param name="points">The points.</param>
    /// <param name="gapSeconds">The largest distance in seconds between two points that are still joined.</param>
    /// <returns>The runs of known values; a run of one point is drawn as a dot.</returns>
    public static IReadOnlyList<IReadOnlyList<ShapePoint>> Of(IReadOnlyList<ShapePoint> points, double gapSeconds)
    {
        ArgumentNullException.ThrowIfNull(points);
        var runs = new List<IReadOnlyList<ShapePoint>>();
        var run = new List<ShapePoint>();
        foreach (var p in points)
        {
            if (p.Y is null)
            {
                Close();
                continue;
            }

            if (run.Count > 0 && p.X - run[^1].X > gapSeconds)
            {
                Close();
            }

            run.Add(p);
        }

        Close();
        return runs;

        void Close()
        {
            if (run.Count > 0)
            {
                runs.Add(run);
                run = [];
            }
        }
    }
}

/// <summary>What the team shape area shows.</summary>
/// <param name="Data">The chart, or null when there is nothing to draw.</param>
/// <param name="StatusText">What is drawn, per team the mean and how many instants are known.</param>
/// <param name="UnknownText">Why there is nothing to draw, or null.</param>
public sealed record ShapeView(ShapeChartData? Data, string StatusText, string? UnknownText);

/// <summary>Everything the track statistics tab shows (replaced as a whole after each run).</summary>
public sealed record TrackAnalyzeView
{
    /// <summary>The view of a project with no match.</summary>
    public static TrackAnalyzeView Empty { get; } = new();

    /// <summary>True when there is a match.</summary>
    public bool HasMatch { get; init; }

    /// <summary>"Home vs Away", the pitch size, and what was calculated.</summary>
    public string StatusText { get; init; } = string.Empty;

    /// <summary>The headings of the physical table.</summary>
    public IReadOnlyList<TrackColumnHeader> Headers { get; init; } = [];

    /// <summary>The rows of the physical table.</summary>
    public IReadOnlyList<TrackTableRow> Rows { get; init; } = [];

    /// <summary>The coverage and limitations.</summary>
    public TrackCoverageView Coverage { get; init; } = new();

    /// <summary>The people and teams the heatmap can show.</summary>
    public IReadOnlyList<ChoiceItem> HeatmapChoices { get; init; } = [];

    /// <summary>The key of the choice shown.</summary>
    public string HeatmapKey { get; init; } = string.Empty;

    /// <summary>The heatmap.</summary>
    public HeatmapView Heatmap { get; init; } = new(string.Empty, null, string.Empty, null);

    /// <summary>The mean positions.</summary>
    public MeanMapView MeanPositions { get; init; } = new(0, 0, [], string.Empty, null);

    /// <summary>The team shape chart.</summary>
    public ShapeView Shape { get; init; } = new(null, string.Empty, null);

    /// <summary>The half choices (built from the input, not from the result, so a filter never hides the others).</summary>
    public IReadOnlyList<FilterOption<int>> PeriodOptions { get; init; } = [];

    /// <summary>The team choices.</summary>
    public IReadOnlyList<FilterOption<Guid>> TeamOptions { get; init; } = [];

    /// <summary>The player choices.</summary>
    public IReadOnlyList<FilterOption<Guid>> PlayerOptions { get; init; } = [];
}
