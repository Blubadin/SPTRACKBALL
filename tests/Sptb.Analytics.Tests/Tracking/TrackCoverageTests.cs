using Sptb.Analytics.Tracking;
using Sptb.Domain;
using Xunit;
using static Sptb.Analytics.Tracking.TrackCoverageState;

namespace Sptb.Analytics.Tests.Tracking;

/// <summary>T39 acceptance 1 and 2: where a track was seen, filled in, missing/unknown or edited by a person.</summary>
public sealed class TrackCoverageTests
{
    internal static readonly Guid TrackA = Guid.Parse("00000000-0000-0000-0000-00000000000a");
    internal static readonly Guid TrackB = Guid.Parse("00000000-0000-0000-0000-00000000000b");

    internal static TrackPoint Pt(long frame, Source source = Source.Cv, Guid? track = null) => new()
    {
        TrackId = track ?? TrackA,
        Frame = frame,
        BBox = new ImageBox(0, 0, 10, 20),
        Foot = new ImagePoint(5, 20),
        Pitch = Known.Unknown<PitchPoint>(UnknownReason.NoCalibration),
        InPitch = Known.Unknown<bool>(UnknownReason.NoCalibration),
        Source = source,
        Confidence = Known.Unknown<double>(UnknownReason.MissingData),
    };

    private static IEnumerable<TrackPoint> Run(long from, long to, Source source = Source.Cv, Guid? track = null)
    {
        for (var f = from; f <= to; f++) yield return Pt(f, source, track);
    }

    private static TrackCoverage Build(IEnumerable<TrackPoint> points, long start, long end, (long, long)? life) =>
        TrackCoverageBuilder.Build(points, start, end, life is { } l ? new FrameSpan(l.Item1, l.Item2) : null);

    private static (long, long, TrackCoverageState)[] Segments(TrackCoverage c) => [.. c.Segments.Select(s => (s.Start, s.End, s.State))];

    private static void Check(TrackCoverage c)
    {
        Assert.Equal(c.RangeStart, c.Segments[0].Start);
        Assert.Equal(c.RangeEnd, c.Segments[^1].End);
        for (var i = 1; i < c.Segments.Count; i++)
        {
            Assert.Equal(c.Segments[i - 1].End + 1, c.Segments[i].Start);
            Assert.NotEqual(c.Segments[i - 1].State, c.Segments[i].State);
        }

        var s = c.Summary;
        Assert.Equal(s.LifeFrames, s.SeenFrames + s.FilledFrames + s.EditedFrames + s.MissingFrames);
        Assert.Equal(s.LifeFrames, c.Segments.Where(x => x.State != Outside).Sum(x => x.Length));
    }

    [Fact]
    public void A_track_without_a_gap_is_one_seen_segment()
    {
        var c = Build(Run(0, 9), 0, 9, (0, 9));
        Check(c);
        Assert.Equal([(0L, 9L, Seen)], Segments(c));
        Assert.Equal(1.0, c.Summary.SeenFraction);
        Assert.Equal(0, c.Summary.GapCount);
        Assert.Equal(0, c.Summary.LongestGapFrames);
        Assert.False(c.Summary.LongestGapMayBeLonger);
    }

    [Fact]
    public void A_gap_in_the_middle_is_missing_and_never_seen()
    {
        var c = Build(Run(0, 2).Concat(Run(6, 9)), 0, 9, (0, 9));
        Check(c);
        Assert.Equal([(0L, 2L, Seen), (3L, 5L, Missing), (6L, 9L, Seen)], Segments(c));
        Assert.Equal(3, c.Summary.MissingFrames);
        Assert.Equal(1, c.Summary.GapCount);
        Assert.Equal(3, c.Summary.LongestGapFrames);
        Assert.Equal(0.3, c.Summary.MissingFraction);
        Assert.False(c.Summary.LongestGapMayBeLonger);
    }

    [Fact]
    public void Frames_before_and_after_the_life_are_outside_and_not_a_gap()
    {
        var c = Build(Run(3, 6), 0, 9, (3, 6));
        Check(c);
        Assert.Equal([(0L, 2L, Outside), (3L, 6L, Seen), (7L, 9L, Outside)], Segments(c));
        Assert.Equal(4, c.Summary.LifeFrames);
        Assert.Equal(1.0, c.Summary.SeenFraction);
        Assert.Equal(0, c.Summary.GapCount);
    }

    [Theory]
    [InlineData(0, 120, true)] // the life goes on before the range
    [InlineData(100, 300, false)]
    public void A_gap_that_touches_the_head_of_the_range_may_be_longer_when_the_life_began_earlier(long lifeStart, long lifeEnd, bool mayBeLonger)
    {
        var c = Build(Run(103, Math.Min(lifeEnd, 109)), 100, 109, (lifeStart, lifeEnd));
        Check(c);
        Assert.Equal((100L, 102L, Missing), Segments(c)[0]);
        Assert.Equal(mayBeLonger, c.Summary.LongestGapMayBeLonger);
    }

    [Theory]
    [InlineData(200, true)]
    [InlineData(109, false)]
    public void A_gap_that_touches_the_tail_of_the_range_may_be_longer_when_the_life_goes_on(long lifeEnd, bool mayBeLonger)
    {
        var c = Build(Run(100, 105), 100, 109, (100, lifeEnd));
        Check(c);
        Assert.Equal((106L, 109L, Missing), Segments(c)[^1]);
        Assert.Equal(mayBeLonger, c.Summary.LongestGapMayBeLonger);
    }

    [Fact]
    public void Filled_points_are_filled_and_never_counted_as_seen()
    {
        var points = new[] { Pt(0), Pt(1, Source.Interpolated), Pt(2), Pt(3, Source.Interpolated), Pt(4, Source.Interpolated), Pt(5) };
        var c = Build(points, 0, 5, (0, 5));
        Check(c);
        Assert.Equal([(0L, 0L, Seen), (1L, 1L, Filled), (2L, 2L, Seen), (3L, 4L, Filled), (5L, 5L, Seen)], Segments(c));
        Assert.Equal(3, c.Summary.SeenFrames);
        Assert.Equal(3, c.Summary.FilledFrames);
        Assert.Equal(0.5, c.Summary.SeenFraction);
        Assert.Equal(0, c.Summary.GapCount);
    }

    [Fact]
    public void A_single_point_track_is_one_seen_frame()
    {
        var c = Build([Pt(4)], 0, 9, (4, 4));
        Check(c);
        Assert.Equal([(0L, 3L, Outside), (4L, 4L, Seen), (5L, 9L, Outside)], Segments(c));
        Assert.Equal(1, c.Summary.LifeFrames);
    }

    [Fact]
    public void A_track_with_no_points_and_no_life_is_outside_and_its_shares_are_unknown()
    {
        var c = Build([], 0, 9, null);
        Check(c);
        Assert.Null(c.Life);
        Assert.Equal([(0L, 9L, Outside)], Segments(c));
        Assert.Equal(0, c.Summary.LifeFrames);
        Assert.Null(c.Summary.SeenFraction);
        Assert.Null(c.Summary.FilledFraction);
        Assert.Null(c.Summary.EditedFraction);
        Assert.Null(c.Summary.MissingFraction);
    }

    [Fact]
    public void A_life_without_points_in_the_range_is_missing()
    {
        var c = Build([], 0, 9, (0, 50));
        Check(c);
        Assert.Equal([(0L, 9L, Missing)], Segments(c));
        Assert.True(c.Summary.LongestGapMayBeLonger);
    }

    [Fact]
    public void Human_points_are_edited_and_inferred_or_imported_points_are_unknown()
    {
        var points = new[] { Pt(0, Source.Human), Pt(1, Source.Inferred), Pt(2, Source.Imported), Pt(3, (Source)99), Pt(4) };
        var c = Build(points, 0, 4, (0, 4));
        Check(c);
        Assert.Equal([(0L, 0L, Edited), (1L, 3L, Missing), (4L, 4L, Seen)], Segments(c));
        Assert.Equal(1, c.Summary.EditedFrames);
        Assert.Equal(1, c.Summary.GapCount);
    }

    [Fact]
    public void Two_rows_of_one_frame_that_disagree_are_unknown_and_the_same_state_twice_is_that_state()
    {
        var points = new[] { Pt(0), Pt(0), Pt(1), Pt(1, Source.Interpolated), Pt(2, Source.Interpolated), Pt(2), Pt(2), Pt(3, Source.Inferred), Pt(3, Source.Imported) };
        var c = Build(points, 0, 3, (0, 3));
        Check(c);
        Assert.Equal([(0L, 0L, Seen), (1L, 3L, Missing)], Segments(c));
    }

    [Fact]
    public void The_order_of_the_points_does_not_matter_and_points_outside_the_range_are_ignored()
    {
        var points = new[] { Pt(7), Pt(2), Pt(50), Pt(1, Source.Human), Pt(3), Pt(0), Pt(8) };
        var c = Build(points, 2, 8, (0, 60));
        Check(c);
        Assert.Equal([(2L, 3L, Seen), (4L, 6L, Missing), (7L, 8L, Seen)], Segments(c));
    }

    [Fact]
    public void A_point_of_the_range_outside_the_declared_life_extends_the_life()
    {
        var c = Build([Pt(2), Pt(3), Pt(8)], 0, 9, (3, 5));
        Check(c);
        Assert.Equal(new FrameSpan(2, 8), c.Life);
        Assert.Equal([(0L, 1L, Outside), (2L, 3L, Seen), (4L, 7L, Missing), (8L, 8L, Seen), (9L, 9L, Outside)], Segments(c));
    }

    [Fact]
    public void A_reversed_or_negative_range_is_refused()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => Build([], 5, 4, null));
        Assert.Throws<ArgumentOutOfRangeException>(() => Build([], -1, 4, null));
        Assert.Throws<ArgumentOutOfRangeException>(() => TrackCoverageBuilder.BuildAll([], 5, 4, new Dictionary<Guid, FrameSpan>()));
    }

    [Fact]
    public void Many_tracks_in_one_pass_give_the_same_as_one_at_a_time()
    {
        var a = Run(0, 3).Concat(Run(7, 9)).ToList();
        var b = Run(2, 4, Source.Human, TrackB).Append(Pt(8, Source.Interpolated, TrackB)).ToList();
        var lives = new Dictionary<Guid, FrameSpan> { [TrackA] = new(0, 9), [TrackB] = new(2, 20) };
        var lifeOnly = Guid.NewGuid();
        lives[lifeOnly] = new FrameSpan(5, 30);
        var all = TrackCoverageBuilder.BuildAll(a.Concat(b).OrderBy(p => p.Frame).ThenBy(p => p.TrackId), 0, 9, lives);
        Assert.Equal(3, all.Count);
        Assert.Equal(Segments(Build(a, 0, 9, (0, 9))), Segments(all[TrackA]));
        Assert.Equal(Segments(Build(b, 0, 9, (2, 20))), Segments(all[TrackB]));
        Assert.Equal(Build(b, 0, 9, (2, 20)).Summary, all[TrackB].Summary);
        Assert.Equal([(0L, 4L, Outside), (5L, 9L, Missing)], Segments(all[lifeOnly]));
    }

    [Fact]
    public void Many_tracks_refuse_points_that_go_back_in_frames()
    {
        Assert.Throws<ArgumentException>(() => TrackCoverageBuilder.BuildAll([Pt(5), Pt(4)], 0, 9, new Dictionary<Guid, FrameSpan>()));
    }

    // ---------------------------------------------------------------- seconds

    [Fact]
    public void The_longest_gap_in_seconds_needs_a_constant_and_valid_frame_rate()
    {
        var s = Build(Run(0, 0).Concat(Run(51, 60)), 0, 60, (0, 60)).Summary;
        Assert.Equal(2.0, s.LongestGapSeconds(true, 25, 1).Value);
        Assert.Equal(50 * 1001 / 30000.0, s.LongestGapSeconds(true, 30000, 1001).Value, 9);
        Assert.Equal(UnknownReason.NotApplicable, s.LongestGapSeconds(false, 25, 1).Reason);
        Assert.Equal(UnknownReason.MissingData, s.LongestGapSeconds(true, 0, 1).Reason);
        Assert.Equal(UnknownReason.MissingData, s.LongestGapSeconds(true, 25, 0).Reason);
    }

    // ---------------------------------------------------------------- next and previous gap

    [Fact]
    public void Next_and_previous_gap_go_to_the_first_frame_of_a_gap()
    {
        var c = Build(Run(0, 2).Concat(Run(5, 6)).Concat(Run(9, 9)), 0, 9, (0, 9)); // gaps 3..4 and 7..8
        Assert.Equal(3, TrackCoverageGaps.NextGapStart(c, 0));
        Assert.Equal(7, TrackCoverageGaps.NextGapStart(c, 3));
        Assert.Null(TrackCoverageGaps.NextGapStart(c, 7));
        Assert.Equal(7, TrackCoverageGaps.PreviousGapStart(c, 9));
        Assert.Equal(7, TrackCoverageGaps.PreviousGapStart(c, 8)); // from inside a gap: its own first frame
        Assert.Equal(3, TrackCoverageGaps.PreviousGapStart(c, 7));
        Assert.Null(TrackCoverageGaps.PreviousGapStart(c, 3));
    }

    [Fact]
    public void A_gap_that_starts_at_the_head_of_a_later_range_has_no_known_start()
    {
        var earlierLife = Build(Run(103, 109), 100, 109, (0, 200));
        Assert.Null(TrackCoverageGaps.PreviousGapStart(earlierLife, 109));
        var startsHere = Build(Run(103, 109), 100, 109, (100, 200));
        Assert.Equal(100, TrackCoverageGaps.PreviousGapStart(startsHere, 109));
        var atZero = Build(Run(3, 9), 0, 9, (0, 9));
        Assert.Equal(0, TrackCoverageGaps.PreviousGapStart(atZero, 9));
    }

    [Fact]
    public void Reading_the_page_before_with_one_frame_of_overlap_finds_the_true_start_across_pages()
    {
        // pages 0..9 and 10..19; the gap is 9..12, so it starts on the last frame of the first page
        var points = Run(0, 8).Concat(Run(13, 19)).ToList();
        var second = Build(points, 10, 19, (0, 19));
        Assert.Null(TrackCoverageGaps.PreviousGapStart(second, 19));
        var first = Build(points, 0, 10, (0, 19)); // one frame of overlap
        Assert.Equal(9, TrackCoverageGaps.PreviousGapStart(first, 19));

        // the same forwards: read 9..19, search after the overlap frame
        var next = Build(points, 9, 19, (0, 19));
        Assert.Null(TrackCoverageGaps.NextGapStart(next, 9));

        // a gap that begins on the first frame of the next page is found through the overlap
        var other = Run(0, 9).Concat(Run(13, 19)).ToList();
        Assert.Equal(10, TrackCoverageGaps.NextGapStart(Build(other, 9, 19, (0, 19)), 9));
    }

    // ---------------------------------------------------------------- pixel columns

    private static TrackCoverageState[] Columns(TrackCoverage c, int count)
    {
        var columns = new TrackCoverageState[count];
        var next = 0;
        foreach (var run in TrackCoverageColumns.Build(c, count))
        {
            Assert.Equal(next, run.Start);
            Assert.True(run.End >= run.Start && run.End < count);
            for (var i = run.Start; i <= run.End; i++) columns[i] = run.State;
            next = run.End + 1;
        }

        Assert.Equal(count, next);
        return columns;
    }

    [Theory]
    [InlineData(1)]
    [InlineData(7)]
    [InlineData(300)]
    [InlineData(1499)]
    public void A_one_frame_gap_is_always_at_least_one_column_and_never_painted_seen(int columnCount)
    {
        foreach (var gap in new long[] { 0, 1, 749, 1498, 1499 })
        {
            var c = Build(Run(0, 1499).Where(p => p.Frame != gap), 0, 1499, (0, 1499));
            var columns = Columns(c, columnCount);
            Assert.Contains(Missing, columns);
            Assert.Equal(Missing, columns[(int)(gap * columnCount / 1500)]);
        }
    }

    [Fact]
    public void A_column_shows_the_least_trustworthy_state_in_it()
    {
        TrackCoverage One(params Source[] sources) => Build(sources.Select((s, i) => Pt(i, s)), 0, sources.Length - 1, (0, sources.Length - 1));
        Assert.Equal(Missing, Columns(One(Source.Cv, Source.Human, Source.Interpolated, Source.Inferred), 1)[0]);
        Assert.Equal(Filled, Columns(One(Source.Cv, Source.Human, Source.Interpolated), 1)[0]);
        Assert.Equal(Edited, Columns(One(Source.Cv, Source.Human), 1)[0]);
        Assert.Equal(Seen, Columns(Build([Pt(1)], 0, 3, (1, 1)), 1)[0]);
        Assert.Equal(Outside, Columns(Build([], 0, 3, null), 1)[0]);
    }

    [Fact]
    public void Fewer_frames_than_columns_gives_every_frame_its_columns()
    {
        var c = Build([Pt(0), Pt(2)], 0, 2, (0, 2));
        var columns = Columns(c, 10);
        for (var x = 0; x < 10; x++)
        {
            var frame = TrackCoverageMap.FrameAt(0, 2, x + 0.5, 10); // the column a person clicks shows the frame the click goes to
            Assert.Equal(frame == 1 ? Missing : Seen, columns[x]);
        }

        Assert.Empty(TrackCoverageColumns.Build(c, 0));
    }

    // ---------------------------------------------------------------- places and frames

    [Theory]
    [InlineData(0, 1499, 1500)]
    [InlineData(1500, 2999, 1800)]
    [InlineData(100, 102, 317)]
    [InlineData(0, 0, 50)]
    public void A_frame_comes_back_from_its_place_when_the_bar_is_at_least_one_pixel_per_frame(long start, long end, double width)
    {
        for (var frame = start; frame <= end; frame++)
        {
            Assert.Equal(frame, TrackCoverageMap.FrameAt(start, end, TrackCoverageMap.XOf(start, end, frame, width), width));
        }
    }

    [Fact]
    public void Places_are_clamped_and_a_useless_width_does_not_crash()
    {
        Assert.Equal(100, TrackCoverageMap.FrameAt(100, 199, -5, 300));
        Assert.Equal(199, TrackCoverageMap.FrameAt(100, 199, 300, 300));
        Assert.Equal(199, TrackCoverageMap.FrameAt(100, 199, double.PositiveInfinity, 300));
        Assert.Equal(100, TrackCoverageMap.FrameAt(100, 199, double.NaN, 300));
        foreach (var width in new[] { 0, -1, double.NaN, double.PositiveInfinity })
        {
            Assert.Equal(100, TrackCoverageMap.FrameAt(100, 199, 10, width));
            Assert.Equal(0, TrackCoverageMap.XOf(100, 199, 150, width));
        }

        Assert.Equal(TrackCoverageMap.XOf(100, 199, 100, 300), TrackCoverageMap.XOf(100, 199, 3, 300));
    }
}
