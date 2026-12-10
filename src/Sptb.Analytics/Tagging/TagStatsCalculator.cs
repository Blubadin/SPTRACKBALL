using System.Globalization;
using Sptb.Domain;

namespace Sptb.Analytics.Tagging;

/// <summary>
/// Turns the tagged events of a match into counts, tables and map data (T20a). Pure: no I/O, no clock, no random, and the input is never changed.
/// Events are classified by the SPADL type of their button, never by their Code. Unknown values stay in explicit UNKNOWN groups.
/// </summary>
public static class TagStatsCalculator
{
    private static readonly string[] BodyPartKeys = ["foot", "head", "other"];

    /// <summary>Computes everything for the Analyze page and the exports.</summary>
    /// <param name="input">The match data.</param>
    /// <param name="xgModel">The expected-goals model, <see cref="NoXgModel"/> when null.</param>
    /// <returns>The result.</returns>
    public static TagStatsResult Compute(TagStatsInput input, IXgModel? xgModel = null)
    {
        ArgumentNullException.ThrowIfNull(input);
        var xg = xgModel ?? NoXgModel.Instance;
        var ctx = new Context(input);

        var cells = new Dictionary<(int Period, Guid? Team, Guid? Player), StatsAccumulator>();
        var rows = new List<(EventRow Row, ShotMapEntry? Shot, PassMapEntry? Pass)>();
        int deleted = 0, otherMatch = 0, notInRoster = 0, teamMismatch = 0;

        foreach (var e in input.Events)
        {
            if (e.IsDeleted)
            {
                deleted++;
                continue;
            }

            if (e.MatchId != input.Match.Id)
            {
                otherMatch++;
                continue;
            }

            var period = ctx.ResolvePeriod(e);
            var button = ctx.FindButton(e);
            var (classification, info, spadl) = Classify(button);

            Guid? team = e.TeamId.TryGetValue(out var tid) ? tid : null;
            Guid? player = e.PlayerId.TryGetValue(out var pid) ? pid : null;
            var key = (period.TryGetValue(out var pi) ? pi : TagStatsResult.UnknownPeriod, team, player);
            if (!cells.TryGetValue(key, out var acc)) cells[key] = acc = new StatsAccumulator();
            switch (classification)
            {
                case EventClassification.Mapped: acc.AddMapped(info!, e.Outcome); break;
                case EventClassification.General: acc.AddGeneral(e.Code); break;
                case EventClassification.UnmappedSpadl: acc.AddUnmapped(spadl!); break;
                default: acc.AddButtonMissing(e.Code); break;
            }

            if (player is not null)
            {
                if (!ctx.Players.TryGetValue(player.Value, out var pl)) notInRoster++;
                else if (team is not null && pl.TeamId != team.Value) teamMismatch++;
            }

            rows.Add(BuildEntry(ctx, e, period, button, classification, info, spadl, xg));
        }

        var sorted = rows.OrderBy(r => ctx.VideoRank(r.Row.VideoId)).ThenBy(r => r.Row.VideoId.ToString(), StringComparer.Ordinal).ThenBy(r => r.Row.Frame).ThenBy(r => r.Row.EndFrame).ThenBy(r => r.Row.EventId).ToList();
        var passes = sorted.Where(r => r.Pass is not null).Select(r => r.Pass!).ToList();
        var counted = sorted.Count;
        return new TagStatsResult(
            cells,
            ctx.PeriodIndexes,
            ctx.TeamOrder,
            ctx.Teams,
            ctx.Players,
            sorted.Select(r => r.Row).ToList(),
            sorted.Where(r => r.Shot is not null).Select(r => r.Shot!).ToList(),
            passes,
            new PassNetwork(passes.Count, Known.Unknown<IReadOnlyList<PassEdge>>(UnknownReason.NotTagged)),
            new TagStatsDiagnostics
            {
                EventsGiven = input.Events.Count,
                ExcludedDeleted = deleted,
                ExcludedOtherMatch = otherMatch,
                EventsCounted = counted,
                PlayerNotInRoster = notInRoster,
                PlayerTeamMismatch = teamMismatch,
            });
    }

    private static (EventClassification Classification, SpadlTypeInfo? Info, string? Spadl) Classify(CodeButton? button)
    {
        if (button is null) return (EventClassification.ButtonMissing, null, null);
        if (!button.SpadlType.TryGetValue(out var spadl))
        {
            // Only a button that says "ambiguous" (the built-in CORNER and FREE_KICK) is picked by Code; "not applicable" and others stay general events.
            return button.SpadlType.Reason == UnknownReason.Ambiguous && SpadlTypeMap.TryGetUnspecifiedSetPiece(button.Code, out var set)
                ? (EventClassification.Mapped, set, null)
                : (EventClassification.General, null, null);
        }

        return SpadlTypeMap.TryGet(spadl, out var info) ? (EventClassification.Mapped, info, spadl) : (EventClassification.UnmappedSpadl, null, spadl);
    }

    private static (EventRow Row, ShotMapEntry? Shot, PassMapEntry? Pass) BuildEntry(
        Context ctx, Event e, Known<int> period, CodeButton? button, EventClassification classification, SpadlTypeInfo? info, string? spadl, IXgModel xg)
    {
        var direction = ctx.DirectionOf(e, period);
        var loc = AttackNormalizer.Pair(e.Location, direction, ctx.Length, ctx.Width);
        var end = AttackNormalizer.Pair(e.EndLocation, direction, ctx.Length, ctx.Width);
        var seconds = ctx.VideoSeconds(e);
        var row = new EventRow
        {
            EventId = e.Id,
            VideoId = e.VideoId,
            Frame = e.Span.Start,
            EndFrame = e.Span.End,
            VideoSeconds = seconds,
            PeriodIndex = period,
            PeriodClock = ctx.PeriodClock(e, period),
            TeamId = e.TeamId,
            TeamName = e.TeamId.TryGetValue(out var tid)
                ? (ctx.Teams.TryGetValue(tid, out var team) ? Known.Of(team.Name) : Known.Unknown<string>(UnknownReason.MissingData))
                : Known.Unknown<string>(UnknownReason.NotTagged),
            PlayerId = e.PlayerId,
            PlayerName = e.PlayerId.TryGetValue(out var pid)
                ? (ctx.Players.TryGetValue(pid, out var pl) ? Known.Of(pl.DisplayName) : Known.Unknown<string>(UnknownReason.MissingData))
                : Known.Unknown<string>(UnknownReason.NotTagged),
            Code = e.Code,
            LabelTh = button is null ? Known.Unknown<string>(UnknownReason.MissingData) : Known.Of(button.LabelTh),
            LabelEn = button is null ? Known.Unknown<string>(UnknownReason.MissingData) : Known.Of(button.LabelEn),
            SpadlType = button is null ? Known.Unknown<string>(UnknownReason.MissingData) : button.SpadlType,
            Classification = classification,
            Category = info?.Category,
            ActionKind = info is not null ? Known.Of(info.Type) : Known.Unknown<string>(button is null ? UnknownReason.MissingData : UnknownReason.NotApplicable),
            Outcome = e.Outcome,
            Location = loc,
            EndLocation = end,
            Source = e.Source,
            TimeQuality = e.TimeQuality,
        };

        ShotMapEntry? shot = null;
        PassMapEntry? pass = null;
        if (info is { IsShot: true })
        {
            var (distance, angle) = ShotGeometry.Measure(loc.AttackLeftToRight, ctx.Length, ctx.Width);
            var body = BodyPart(e);
            shot = new ShotMapEntry
            {
                EventId = e.Id,
                VideoId = e.VideoId,
                Frame = e.Span.Start,
                VideoSeconds = seconds,
                PeriodIndex = period,
                TeamId = e.TeamId,
                PlayerId = e.PlayerId,
                SpadlType = info.Type,
                Outcome = e.Outcome,
                OutcomeClass = OutcomeText.ClassifyShot(e.Outcome),
                Location = loc,
                DistanceMetres = distance,
                AngleRadians = angle,
                BodyPart = body,
                Xg = GuardXg(xg.Estimate(new XgFeatures(distance, angle, body, info.Type == "shot_penalty", info.Type == "shot_freekick"))),
            };
        }

        if (info is { IsPass: true })
        {
            pass = new PassMapEntry
            {
                EventId = e.Id,
                VideoId = e.VideoId,
                Frame = e.Span.Start,
                PeriodIndex = period,
                TeamId = e.TeamId,
                PasserId = e.PlayerId,
                SpadlType = info.Type,
                Start = loc,
                End = end,
                Success = OutcomeText.ClassifyPass(e.Outcome) switch
                {
                    PassOutcomeClass.Success => Known.Of(true),
                    PassOutcomeClass.Failed => Known.Of(false),
                    PassOutcomeClass.Other => Known.Unknown<bool>(UnknownReason.Ambiguous),
                    _ => Known.Unknown<bool>(e.Outcome.Reason!.Value),
                },
            };
        }

        return (row, shot, pass);
    }

    /// <summary>A model may only return a probability: a number outside [0, 1], NaN or infinity becomes <c>Unknown(Ambiguous)</c>; an unknown value keeps its own reason.</summary>
    private static Known<double> GuardXg(Known<double> value) =>
        value.TryGetValue(out var v) && (double.IsNaN(v) || v < 0 || v > 1) ? Known.Unknown<double>(UnknownReason.Ambiguous) : value;

    /// <summary>
    /// The body part is read only from the descriptor names foot, head and other (spec section 2; the Research buttons list them in <c>CodeButton.Descriptors</c>).
    /// No code path writes them into <c>Event.Descriptors</c> yet (the tag page stores an empty map), so this key format is an assumption: absent = UNKNOWN(NotTagged),
    /// two of them together = UNKNOWN(Ambiguous). It must be fixed in the domain contract.
    /// </summary>
    private static Known<string> BodyPart(Event e)
    {
        var present = BodyPartKeys.Where(e.Descriptors.ContainsKey).ToList();
        return present.Count switch
        {
            0 => Known.Unknown<string>(UnknownReason.NotTagged),
            1 => Known.Of(present[0]),
            _ => Known.Unknown<string>(UnknownReason.Ambiguous),
        };
    }

    private sealed class Context
    {
        private readonly Dictionary<VideoId, Video> _videos = [];
        private readonly Dictionary<VideoId, List<Period>> _periodsByVideo = [];
        private readonly Dictionary<VideoId, int> _videoRank = [];
        private readonly Dictionary<(int Period, Guid Team), Known<PlayDirection>> _directions = [];
        private readonly Dictionary<(Guid, int, string), CodeButton> _buttons = [];
        private readonly IReadOnlyDictionary<(Guid TemplateId, int TemplateVersion), IReadOnlyList<CodeButton>> _buttonLists;

        public Context(TagStatsInput input)
        {
            Length = input.Match.PitchLength;
            Width = input.Match.PitchWidth;
            _buttonLists = input.CodeButtons;
            foreach (var v in input.Videos) _videos.TryAdd(v.Id, v);
            foreach (var t in input.Teams) Teams.TryAdd(t.Id, t);
            foreach (var p in input.Players) Players.TryAdd(p.Id, p);

            var periods = input.Periods.Where(p => p.MatchId == input.Match.Id).ToList();
            PeriodIndexes = periods.Select(p => p.Index).Distinct().Order().ToList();
            foreach (var p in periods)
            {
                if (!_periodsByVideo.TryGetValue(p.VideoId, out var list)) _periodsByVideo[p.VideoId] = list = [];
                list.Add(p);
                _videoRank[p.VideoId] = Math.Min(_videoRank.GetValueOrDefault(p.VideoId, int.MaxValue), p.Index);
            }

            foreach (var d in input.AttackingDirections.Where(d => d.MatchId == input.Match.Id))
            {
                var k = (d.PeriodIndex, d.TeamId);
                _directions[k] = _directions.TryGetValue(k, out var old) && old != d.Direction ? Known.Unknown<PlayDirection>(UnknownReason.Ambiguous) : d.Direction;
            }

            var order = new List<Team>();
            foreach (var id in new[] { input.Match.HomeTeamId, input.Match.AwayTeamId })
            {
                if (Teams.TryGetValue(id, out var t) && order.All(o => o.Id != id)) order.Add(t);
            }

            order.AddRange(Teams.Values.Where(t => order.All(o => o.Id != t.Id)).OrderBy(t => t.Id));
            TeamOrder = order;
        }

        public Known<double> Length { get; }

        public Known<double> Width { get; }

        public Dictionary<Guid, Team> Teams { get; } = [];

        public Dictionary<Guid, Player> Players { get; } = [];

        public IReadOnlyList<int> PeriodIndexes { get; }

        public IReadOnlyList<Team> TeamOrder { get; }

        public int VideoRank(VideoId id) => _videoRank.GetValueOrDefault(id, int.MaxValue);

        public CodeButton? FindButton(Event e)
        {
            var key = (e.TemplateId, e.TemplateVersion, e.Code);
            if (_buttons.TryGetValue(key, out var cached)) return cached;
            if (!_buttonLists.TryGetValue((e.TemplateId, e.TemplateVersion), out var list)) return null;
            var found = list.FirstOrDefault(b => string.Equals(b.Code, e.Code, StringComparison.Ordinal));
            if (found is not null) _buttons[key] = found;
            return found;
        }

        /// <summary>The half of an event: the one period of its video whose known span holds the first frame; UNKNOWN when none, several, or a period of that video has an unknown edge that could hold it.</summary>
        public Known<int> ResolvePeriod(Event e)
        {
            if (!_periodsByVideo.TryGetValue(e.VideoId, out var list)) return Known.Unknown<int>(UnknownReason.NotApplicable);
            var frame = e.Span.Start;
            int definite = 0, possible = 0, index = 0;
            foreach (var p in list)
            {
                var hasStart = p.Span.Start.TryGetValue(out var s);
                var hasEnd = p.Span.End.TryGetValue(out var en);
                if (hasStart && hasEnd)
                {
                    if (frame >= s && frame <= en)
                    {
                        definite++;
                        index = p.Index;
                    }
                }
                else if ((!hasStart || frame >= s) && (!hasEnd || frame <= en))
                {
                    possible++;
                }
            }

            if (definite == 1 && possible == 0) return Known.Of(index);
            return Known.Unknown<int>(definite + possible == 0 ? UnknownReason.NotApplicable : UnknownReason.Ambiguous);
        }

        public Known<PlayDirection> DirectionOf(Event e, Known<int> period)
        {
            if (!period.TryGetValue(out var pi) || !e.TeamId.TryGetValue(out var team)) return Known.Unknown<PlayDirection>(UnknownReason.NotTagged);
            return _directions.TryGetValue((pi, team), out var d) ? d : Known.Unknown<PlayDirection>(UnknownReason.NotTagged);
        }

        public Known<double> VideoSeconds(Event e)
        {
            if (!_videos.TryGetValue(e.VideoId, out var v) || v.FrameRateNum <= 0 || v.FrameRateDen <= 0) return Known.Unknown<double>(UnknownReason.MissingData);
            return Known.Of(e.Span.Start * (double)v.FrameRateDen / v.FrameRateNum);
        }

        public Known<string> PeriodClock(Event e, Known<int> period)
        {
            if (!period.TryGetValue(out var pi) || !_videos.TryGetValue(e.VideoId, out var v) || v.FrameRateNum <= 0 || v.FrameRateDen <= 0) return Known.Unknown<string>(UnknownReason.MissingData);
            var p = _periodsByVideo[e.VideoId].First(x => x.Index == pi && x.Span.Start.IsKnown && x.Span.End.IsKnown);
            var seconds = (e.Span.Start - p.Span.Start.Value) * v.FrameRateDen / v.FrameRateNum;
            return Known.Of(string.Create(CultureInfo.InvariantCulture, $"{seconds / 60:D2}:{seconds % 60:D2}"));
        }
    }
}
