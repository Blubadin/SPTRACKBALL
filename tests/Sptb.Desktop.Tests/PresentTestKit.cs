using Sptb.Domain;
using Sptb.Storage;

namespace Sptb.Desktop.Tests;

/// <summary>Builders for the T11 tests: events, buttons and videos with only the values a test cares about.</summary>
internal static class PresentTestKit
{
    public static Event MakeEvent(VideoId video, long start, long? end = null, string code = "SHOT", Guid? template = null, Guid? match = null, Guid? team = null, string? outcome = null, bool deleted = false) => new()
    {
        Id = Guid.NewGuid(),
        CommandId = Guid.NewGuid(),
        MatchId = match ?? Guid.NewGuid(),
        VideoId = video,
        TemplateId = template ?? Guid.NewGuid(),
        TemplateVersion = 1,
        Code = code,
        Span = new FrameSpan(start, end ?? start),
        TeamId = team is { } t ? Known.Of(t) : Known.Unknown<Guid>(UnknownReason.NotTagged),
        PlayerId = Known.Unknown<Guid>(UnknownReason.NotTagged),
        Location = Known.Unknown<PitchPoint>(UnknownReason.NotTagged),
        EndLocation = Known.Unknown<PitchPoint>(UnknownReason.NotApplicable),
        Outcome = outcome is null ? Known.Unknown<string>(UnknownReason.NotTagged) : Known.Of(outcome),
        Descriptors = new Dictionary<string, string>(),
        TimeQuality = Known.Of(TimeQuality.VideoTagged),
        LocationSource = Known.Unknown<Source>(UnknownReason.NotTagged),
        LocationTrackId = Known.Unknown<Guid>(UnknownReason.NotApplicable),
        LocationFrame = Known.Unknown<long>(UnknownReason.NotApplicable),
        LocationConfidence = Known.Unknown<double>(UnknownReason.NotApplicable),
        Source = Source.Human,
        Confidence = Known.Unknown<double>(UnknownReason.NotApplicable),
        CreatedBy = "test",
        CreatedAt = new DateTimeOffset(2026, 12, 9, 10, 0, 0, TimeSpan.Zero),
        IsDeleted = deleted,
    };

    public static CodeButton MakeButton(Guid template, string code, int leadMs, int lagMs) => new()
    {
        TemplateId = template,
        Code = code,
        LabelTh = "ป้าย " + code,
        LabelEn = "Label " + code,
        Kind = ButtonKind.Instant,
        LeadMs = leadMs,
        LagMs = lagMs,
        RequiresLocation = false,
        AllowsEndLocation = false,
        Outcomes = ["goal", "saved"],
        Descriptors = [],
        SpadlType = Known.Unknown<string>(UnknownReason.NotTagged),
        Hotkey = null,
        PadBinding = null,
    };

    public static Domain.Video MakeVideo(VideoId id, long frameCount, int rateNum, int rateDen) => new()
    {
        Id = id,
        OriginalPath = @"C:\video\match.mp4",
        Width = 1920,
        Height = 1080,
        FrameCount = frameCount,
        FrameRateNum = rateNum,
        FrameRateDen = rateDen,
        IsConstantFrameRate = true,
        DurationTicks = 0,
        TimeBaseNum = rateDen,
        TimeBaseDen = rateNum,
        PtsSha256 = new string('b', 64),
    };
}
