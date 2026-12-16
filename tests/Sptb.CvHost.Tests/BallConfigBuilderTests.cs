using System.Text.Json;
using Sptb.Domain;
using Xunit;

namespace Sptb.CvHost.Tests;

/// <summary>T17b: optional <c>ball</c> config section in <see cref="CvConfigBuilder"/>.</summary>
public sealed class BallConfigBuilderTests
{
    private static VerifiedVideo Video() =>
        TestVerified.Create(VideoId.Parse(new string('c', 64)), 1280, 384, 60, new string('1', 64), 60, true);

    [Fact]
    public void Null_ball_options_omits_ball_key_for_backward_compatibility()
    {
        var json = CvConfigBuilder.Build(Video(), new CvConfigOptions());
        using var doc = JsonDocument.Parse(json);
        Assert.False(doc.RootElement.TryGetProperty("ball", out _));
    }

    [Fact]
    public void Ball_options_writes_enabled_and_configured_fields()
    {
        var json = CvConfigBuilder.Build(Video(), new CvConfigOptions
        {
            Ball = new CvBallOptions
            {
                Enabled = true,
                Model = "ball-rfdetr-n",
                OpThreshold = 0.55,
                LowConfThreshold = 0.25,
                MaxSpeedPxS = 2500.0,
                MaxInterpGap = 6,
                MinConsec = 2,
                RoiLostFrames = 3,
                BlobAssist = true,
                Batch = CvBatch.Of(8),
            },
        });

        using var doc = JsonDocument.Parse(json);
        Assert.True(doc.RootElement.TryGetProperty("ball", out var ball));
        Assert.True(ball.GetProperty("enabled").GetBoolean());
        Assert.Equal("ball-rfdetr-n", ball.GetProperty("model").GetString());
        Assert.Equal(0.55, ball.GetProperty("op_threshold").GetDouble(), 4);
        Assert.Equal(0.25, ball.GetProperty("low_conf_threshold").GetDouble(), 4);
        Assert.Equal(2500.0, ball.GetProperty("max_speed_px_s").GetDouble(), 4);
        Assert.Equal(6, ball.GetProperty("max_interp_gap").GetInt32());
        Assert.Equal(2, ball.GetProperty("min_consec").GetInt32());
        Assert.Equal(3, ball.GetProperty("roi_lost_frames").GetInt32());
        Assert.True(ball.GetProperty("blob_assist").GetBoolean());
        Assert.Equal(8, ball.GetProperty("batch").GetInt32());
    }
}
