using Sptb.Domain;

namespace Sptb.Analytics.Possession;

/// <summary>Adds up frames of parts into one summary.</summary>
internal sealed class PossessionSums
{
    private const int States = 6;
    private readonly long[] _frames = new long[States];
    private readonly double[] _seconds = new double[States];
    private readonly long[] _direct = new long[2];
    private readonly long[] _carried = new long[2];
    private readonly long[] _interpolated = new long[2];
    private readonly long[] _held = new long[2];
    private readonly double[] _heldSeconds = new double[2];
    private readonly SortedDictionary<UnknownReason, long> _reasons = [];
    private readonly SortedDictionary<PossessionUnknownCause, long> _causes = [];
    private readonly HashSet<(int Num, int Den)> _rates = [];
    private UnknownReason? _noClock;
    private long _ballUsable;
    private long _ballInterpolated;
    private int _changes;
    private int _changesUnknown;
    private bool _anyHalf;
    private bool _allInPlayKnown = true;

    /// <summary>Set when a half that should be in the total is missing altogether.</summary>
    internal bool HalfMissing { get; set; }

    /// <summary>Set on a half of which one part is left out (unusable span): the known parts stay, but no percentage is given.</summary>
    internal bool PartMissing { get; set; }

    internal void Add(PossessionPart part, int from, int to, bool inPlayKnown, (int Num, int Den)? rate, UnknownReason? problem)
    {
        _anyHalf = true;
        _allInPlayKnown &= inPlayKnown;
        if (rate is { } r) _rates.Add(r);
        else _noClock ??= problem;

        Span<long> count = stackalloc long[States];
        Span<long> held = stackalloc long[2];
        for (var i = from; i <= to; i++)
        {
            var state = part.State[i];
            var flags = part.Flags[i];
            count[(int)state]++;
            if (state != PossessionState.OutOfPlay && (flags & PossessionPart.BallUsable) != 0)
            {
                _ballUsable++;
                if ((flags & PossessionPart.BallInterpolated) != 0) _ballInterpolated++;
            }

            if (state == PossessionState.Held)
            {
                var team = part.Team[i];
                held[team]++;
                if ((flags & PossessionPart.Direct) != 0) _direct[team]++;
                if ((flags & PossessionPart.Carried) != 0) _carried[team]++;
                if ((flags & PossessionPart.Interpolated) != 0) _interpolated[team]++;
            }
            else if (state == PossessionState.Unknown)
            {
                _reasons[part.Reason[i]] = _reasons.GetValueOrDefault(part.Reason[i]) + 1;
                _causes[part.Cause[i]] = _causes.GetValueOrDefault(part.Cause[i]) + 1;
            }
        }

        for (var s = 0; s < States; s++)
        {
            _frames[s] += count[s];
            if (rate is { } rr) _seconds[s] += (double)count[s] * rr.Den / rr.Num;
        }

        for (var team = 0; team < 2; team++)
        {
            _held[team] += held[team];
            if (rate is { } rr) _heldSeconds[team] += (double)held[team] * rr.Den / rr.Num;
        }
    }

    internal void AddChange(PossessionChange change)
    {
        _changes++;
        if (!change.ChangeFrame.IsKnown) _changesUnknown++;
    }

    internal PossessionSummary Build(Guid[] teams, double minKnownFraction)
    {
        var total = _frames.Sum();
        var inPlay = total - _frames[(int)PossessionState.OutOfPlay];
        var unknown = _frames[(int)PossessionState.Unknown];
        var known = _anyHalf && _allInPlayKnown && !HalfMissing;
        var fraction = !_allInPlayKnown || HalfMissing ? Known.Unknown<double>(UnknownReason.NotTagged)
            : inPlay == 0 ? Known.Unknown<double>(UnknownReason.NotApplicable)
            : Known.Of((double)(inPlay - unknown) / inPlay);
        var held = _held[0] + _held[1];
        UnknownReason? noShare = !_allInPlayKnown || HalfMissing || PartMissing ? UnknownReason.NotTagged
            : _noClock is { } unusable ? unusable // frames on an unusable video: the share would silently leave them out
            : held == 0 ? UnknownReason.NotObserved
            : fraction.TryGetValue(out var f) && f < minKnownFraction ? UnknownReason.LowConfidence
            : null;

        Known<double> Time(double seconds) => _noClock is { } why ? Known.Unknown<double>(why) : Known.Of(seconds);

        // one frame rate: the ratio of frames; several: the ratio of time
        Known<double> Share(int team) => noShare is { } why ? Known.Unknown<double>(why)
            : Known.Of(_rates.Count == 1 ? (double)_held[team] / held : _heldSeconds[team] / (_heldSeconds[0] + _heldSeconds[1]));

        var list = new List<PossessionTeamSummary>(teams.Length);
        for (var team = 0; team < teams.Length; team++)
        {
            list.Add(new PossessionTeamSummary
            {
                TeamId = teams[team],
                HeldFrames = _held[team],
                DirectFrames = _direct[team],
                CarriedFrames = _carried[team],
                InterpolatedFrames = _interpolated[team],
                Seconds = Time(_heldSeconds[team]),
                Share = Share(team),
            });
        }

        return new PossessionSummary
        {
            TotalFrames = total,
            InPlayFrames = inPlay,
            OutOfPlayFrames = _frames[(int)PossessionState.OutOfPlay],
            LooseFrames = _frames[(int)PossessionState.Loose],
            ContestedFrames = _frames[(int)PossessionState.Contested],
            UnknownFrames = unknown,
            TotalSeconds = Time(_seconds.Sum()),
            InPlaySeconds = Time(_seconds.Sum() - _seconds[(int)PossessionState.OutOfPlay]),
            OutOfPlaySeconds = Time(_seconds[(int)PossessionState.OutOfPlay]),
            LooseSeconds = Time(_seconds[(int)PossessionState.Loose]),
            ContestedSeconds = Time(_seconds[(int)PossessionState.Contested]),
            UnknownSeconds = Time(_seconds[(int)PossessionState.Unknown]),
            Teams = list,
            Changes = _changes,
            ChangesWithUnknownTime = _changesUnknown,
            BallInPlayKnown = known,
            Coverage = new PossessionCoverage
            {
                BallUsableFrames = _ballUsable,
                BallInterpolatedFrames = _ballInterpolated,
                UnknownByReason = [.. _reasons.Select(p => new PossessionReasonCount(p.Key, p.Value))],
                UnknownByCause = [.. _causes.Select(p => new PossessionCauseCount(p.Key, p.Value))],
                KnownFraction = fraction,
            },
        };
    }
}
