using Sptb.Desktop.Present;
using Sptb.Domain;
using Xunit;

namespace Sptb.Desktop.Tests;

/// <summary>T11 acceptance 2 on the Desktop side: the clip of an event from its button (lead/lag), the video (exact rational rate) and the edges; never a change to the stored span.</summary>
public sealed class ClipPlanBuilderTests
{
    private static readonly VideoId VideoA = VideoId.Parse(new string('a', 64));
    private static readonly Guid Template = Guid.NewGuid();

    [Theory]
    [InlineData(25, 1, 25)]
    [InlineData(30000, 1001, 30)] // 29.97 fps: 1000 ms is 29.97 frames, rounded OUT to 30
    [InlineData(50, 1, 50)]
    [InlineData(60, 1, 60)]
    public void A_one_second_lead_and_lag_are_whole_frames_rounded_out_at_every_rate(int num, int den, long frames)
    {
        var ev = PresentTestKit.MakeEvent(VideoA, 500, template: Template);
        var plan = ClipPlanBuilder.Plan(ev, PresentTestKit.MakeButton(Template, "SHOT", 1000, 1000), PresentTestKit.MakeVideo(VideoA, 100_000, num, den));

        Assert.Equal(ClipPlanProblem.None, plan.Problem);
        Assert.Equal(new FrameSpan(500 - frames, 500 + frames), plan.Range!.Span);
        Assert.Equal(new FrameSpan(500, 500), ev.Span); // the stored span is untouched
        Assert.False(plan.UsedDefaultLeadLag);
        Assert.Equal((1000, 1000), (plan.LeadMs, plan.LagMs));
    }

    [Fact]
    public void A_clip_that_hits_the_start_or_the_end_of_the_video_is_cut_there()
    {
        var button = PresentTestKit.MakeButton(Template, "SHOT", 5000, 3000);
        var video = PresentTestKit.MakeVideo(VideoA, 1000, 25, 1);

        var atStart = ClipPlanBuilder.Plan(PresentTestKit.MakeEvent(VideoA, 10), button, video);
        var atEnd = ClipPlanBuilder.Plan(PresentTestKit.MakeEvent(VideoA, 990), button, video);

        Assert.Equal(new FrameSpan(0, 85), atStart.Range!.Span);
        Assert.True(atStart.Range.StartClamped);
        Assert.Equal(new FrameSpan(865, 999), atEnd.Range!.Span);
        Assert.True(atEnd.Range.EndClamped);
    }

    [Fact]
    public void An_event_with_a_span_is_widened_on_both_sides()
    {
        var plan = ClipPlanBuilder.Plan(PresentTestKit.MakeEvent(VideoA, 200, 300), PresentTestKit.MakeButton(Template, "RUN", 1000, 2000), PresentTestKit.MakeVideo(VideoA, 1000, 25, 1));

        Assert.Equal(new FrameSpan(175, 350), plan.Range!.Span);
    }

    [Fact]
    public void A_missing_button_uses_the_default_lead_and_lag_and_says_so()
    {
        var plan = ClipPlanBuilder.Plan(PresentTestKit.MakeEvent(VideoA, 500), null, PresentTestKit.MakeVideo(VideoA, 1000, 25, 1));

        Assert.True(plan.UsedDefaultLeadLag);
        Assert.Equal((5000, 3000), (plan.LeadMs, plan.LagMs));
        Assert.Equal(new FrameSpan(375, 575), plan.Range!.Span);
    }

    [Fact]
    public void Problems_are_named_and_never_guessed()
    {
        var button = PresentTestKit.MakeButton(Template, "SHOT", 1000, 1000);
        var video = PresentTestKit.MakeVideo(VideoA, 1000, 25, 1);

        Assert.Equal(ClipPlanProblem.EventMissing, ClipPlanBuilder.Plan(null, button, video).Problem);
        Assert.Equal(ClipPlanProblem.EventDeleted, ClipPlanBuilder.Plan(PresentTestKit.MakeEvent(VideoA, 10, deleted: true), button, video).Problem);
        Assert.Equal(ClipPlanProblem.VideoNotInProject, ClipPlanBuilder.Plan(PresentTestKit.MakeEvent(VideoA, 10), button, null).Problem);
        Assert.Equal(ClipPlanProblem.OutsideVideo, ClipPlanBuilder.Plan(PresentTestKit.MakeEvent(VideoA, 1000), button, video).Problem);
        Assert.All(
            new[] { ClipPlanBuilder.Plan(null, button, video), ClipPlanBuilder.Plan(PresentTestKit.MakeEvent(VideoA, 10), button, null) },
            p => Assert.Null(p.Range));
    }
}
