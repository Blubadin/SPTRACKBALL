using Sptb.Domain;

namespace Sptb.Analytics.Tracking;

/// <summary>Running sums of one subject (or team) in one half. Adding two accumulators gives the accumulator of both together.</summary>
internal sealed class GroupAccumulator(int zoneCount, Known<PlayDirection> direction)
{
    internal Known<PlayDirection> Direction { get; } = direction;

    internal long PointsGiven { get; set; }

    internal long NoPitch { get; set; }

    internal long NoPitchNoCalibration { get; set; }

    internal long NonFinite { get; set; }

    internal long Conflict { get; set; }

    internal long Outlier { get; set; }

    internal long Interpolated { get; set; }

    internal long ShortSegment { get; set; }

    internal long ImpossibleSteps { get; set; }

    internal long GapSplits { get; set; }

    internal long JumpSplits { get; set; }

    internal long Bridged { get; set; }

    internal long Observed { get; set; }

    internal long Spanned { get; set; }

    internal double ObservedSeconds { get; set; }

    internal double SumX { get; set; }

    internal double SumY { get; set; }

    internal double NormSumX { get; set; }

    internal double NormSumY { get; set; }

    internal long NormCount { get; set; }

    internal long NotNormCount { get; set; }

    internal double OutsideSeconds { get; set; }

    internal double NotNormSeconds { get; set; }

    internal double[]? Grid { get; set; }

    internal double Distance { get; set; }

    internal double StepSeconds { get; set; }

    internal long Steps { get; set; }

    internal double MaxSpeed { get; set; } = -1;

    internal int Sprints { get; set; }

    internal long SprintSamples { get; set; }

    internal double DeadbandMetres { get; set; }

    internal double HeldSeconds { get; set; }

    internal double NoSpeedSeconds { get; set; }

    internal double[] ZoneMetres { get; } = new double[zoneCount];

    internal void Add(GroupAccumulator o)
    {
        PointsGiven += o.PointsGiven;
        NoPitch += o.NoPitch;
        NoPitchNoCalibration += o.NoPitchNoCalibration;
        NonFinite += o.NonFinite;
        Conflict += o.Conflict;
        Outlier += o.Outlier;
        Interpolated += o.Interpolated;
        ShortSegment += o.ShortSegment;
        ImpossibleSteps += o.ImpossibleSteps;
        GapSplits += o.GapSplits;
        JumpSplits += o.JumpSplits;
        Bridged += o.Bridged;
        Observed += o.Observed;
        Spanned += o.Spanned;
        ObservedSeconds += o.ObservedSeconds;
        SumX += o.SumX;
        SumY += o.SumY;
        NormSumX += o.NormSumX;
        NormSumY += o.NormSumY;
        NormCount += o.NormCount;
        NotNormCount += o.NotNormCount;
        OutsideSeconds += o.OutsideSeconds;
        NotNormSeconds += o.NotNormSeconds;
        Distance += o.Distance;
        StepSeconds += o.StepSeconds;
        Steps += o.Steps;
        if (o.MaxSpeed > MaxSpeed) MaxSpeed = o.MaxSpeed;
        Sprints += o.Sprints;
        SprintSamples += o.SprintSamples;
        DeadbandMetres += o.DeadbandMetres;
        HeldSeconds += o.HeldSeconds;
        NoSpeedSeconds += o.NoSpeedSeconds;
        for (var i = 0; i < ZoneMetres.Length; i++) ZoneMetres[i] += o.ZoneMetres[i];
        if (o.Grid is not null)
        {
            Grid ??= new double[o.Grid.Length];
            for (var i = 0; i < Grid.Length; i++) Grid[i] += o.Grid[i];
        }
    }
}
