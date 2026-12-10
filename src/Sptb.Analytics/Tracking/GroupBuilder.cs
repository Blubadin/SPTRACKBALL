using Sptb.Domain;

namespace Sptb.Analytics.Tracking;

/// <summary>Turns the sums of a group into the public numbers. Anything that was not measured is UNKNOWN with the reason, never zero.</summary>
internal static class GroupBuilder
{
    /// <summary>Why a group that observed nothing has no numbers.</summary>
    internal static UnknownReason NoDataReason(GroupAccumulator a)
    {
        if (a.PointsGiven == 0) return UnknownReason.NotObserved;
        if (a.NoPitch == a.PointsGiven && a.NoPitchNoCalibration == a.NoPitch) return UnknownReason.NoCalibration;
        return UnknownReason.LowConfidence;
    }

    internal static GroupStats Build(StatsContext c, GroupAccumulator a, Known<int> period, bool isTotal, Known<long> windowFrames, long observedForWindow)
    {
        var noData = NoDataReason(a);
        Known<double> fractionOfWindow;
        if (!windowFrames.TryGetValue(out var wf)) fractionOfWindow = Known.Unknown<double>(windowFrames.Reason!.Value);
        else if (wf <= 0) fractionOfWindow = Known.Unknown<double>(UnknownReason.NotApplicable);
        else fractionOfWindow = Known.Of((double)observedForWindow / wf);

        var coverage = new CoverageStats
        {
            PointsGiven = a.PointsGiven,
            ObservedFrames = a.Observed,
            ObservedSeconds = a.ObservedSeconds,
            WindowFrames = windowFrames,
            FractionOfWindow = fractionOfWindow,
            SpannedFrames = a.Spanned,
            FractionOfSpan = a.Spanned > 0 ? Known.Of((double)a.Observed / a.Spanned) : Known.Unknown<double>(noData),
            Dropped = new DropCounts
            {
                NoPitch = a.NoPitch,
                NoPitchNoCalibration = a.NoPitchNoCalibration,
                NonFinite = a.NonFinite,
                ConflictingFrame = a.Conflict,
                Outlier = a.Outlier,
                Interpolated = a.Interpolated,
                ShortSegment = a.ShortSegment,
                ImpossibleSpeedSteps = a.ImpossibleSteps,
            },
            GapSplits = a.GapSplits,
            JumpSplits = a.JumpSplits,
            BridgedFrames = a.Bridged,
        };

        Known<Heatmap> heatmap;
        Known<PitchPoint> meanRaw, meanAttack;
        if (a.Observed == 0)
        {
            heatmap = Known.Unknown<Heatmap>(noData);
            meanRaw = Known.Unknown<PitchPoint>(noData);
            meanAttack = Known.Unknown<PitchPoint>(noData);
        }
        else
        {
            var grid = a.Grid ?? new double[c.Columns * c.Rows];
            double inGrid = 0;
            foreach (var v in grid) inGrid += v;
            heatmap = Known.Of(new Heatmap
            {
                CellMetres = c.Options.HeatmapCellMetres,
                Columns = c.Columns,
                Rows = c.Rows,
                PitchLength = c.L,
                PitchWidth = c.W,
                Orientation = c.Options.HeatmapOrientation,
                Seconds = grid,
                SecondsInGrid = inGrid,
                SecondsOutsideGrid = a.OutsideSeconds,
                SecondsNotNormalizable = a.NotNormSeconds,
            });
            meanRaw = Known.Of(new PitchPoint(a.SumX / a.Observed, a.SumY / a.Observed));
            meanAttack = a.NormCount > 0 && a.NotNormCount == 0
                ? Known.Of(new PitchPoint(a.NormSumX / a.NormCount, a.NormSumY / a.NormCount))
                : Known.Unknown<PitchPoint>(UnknownReason.NotTagged);
        }

        return new GroupStats
        {
            Period = period,
            IsTotal = isTotal,
            Coverage = coverage,
            Heatmap = heatmap,
            MeanPositionRaw = meanRaw,
            MeanPositionAttackLeftToRight = meanAttack,
            Physical = BuildPhysical(c, a, noData),
        };
    }

    private static PhysicalStats BuildPhysical(StatsContext c, GroupAccumulator a, UnknownReason noData)
    {
        var zones = c.Options.SpeedZones;
        var reason = a.Observed == 0 ? noData : (a.ImpossibleSteps > 0 ? UnknownReason.LowConfidence : UnknownReason.NotObserved);
        var measured = a.Steps > 0;
        var list = new List<ZoneDistance>(zones.Count);
        for (var i = 0; i < zones.Count; i++)
        {
            double? upper = i + 1 < zones.Count ? zones[i + 1].LowerKmh : null;
            list.Add(new ZoneDistance(zones[i].Name, zones[i].LowerKmh, upper, measured ? Known.Of(a.ZoneMetres[i]) : Known.Unknown<double>(reason)));
        }

        return new PhysicalStats
        {
            TotalMetres = measured ? Known.Of(a.Distance) : Known.Unknown<double>(reason),
            StepSeconds = a.StepSeconds,
            MeanSpeedKmh = measured && a.StepSeconds > 0 ? Known.Of(a.Distance / a.StepSeconds * 3.6) : Known.Unknown<double>(reason),
            DistanceBelowStationaryMetres = a.DeadbandMetres,
            HeldEdgeSeconds = a.HeldSeconds,
            NoSpeedSeconds = a.NoSpeedSeconds,
            MaxSpeedKmh = a.MaxSpeed >= 0 ? Known.Of(a.MaxSpeed * 3.6) : Known.Unknown<double>(reason),
            Zones = list,
            ZoneDeadbandKmh = c.Options.StationaryBelowKmh,
            Sprints = a.SprintSamples > 0 ? Known.Of(a.Sprints) : Known.Unknown<int>(reason),
            Steps = a.Steps,
        };
    }
}
