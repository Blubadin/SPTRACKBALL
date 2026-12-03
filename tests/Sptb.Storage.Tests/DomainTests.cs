using Sptb.Domain;
using Xunit;

namespace Sptb.Storage.Tests;

public sealed class DomainTests
{
    [Fact]
    public void Default_known_is_unknown_missing_data_never_a_silent_default()
    {
        Known<double> value = default;
        Assert.False(value.IsKnown);
        Assert.Equal(UnknownReason.MissingData, value.Reason);
        Assert.Throws<InvalidOperationException>(() => value.Value);
    }

    [Fact]
    public void Known_of_null_is_refused_and_equality_compares_value_or_reason()
    {
        Assert.Throws<ArgumentNullException>(() => Known.Of<string>(null!));
        Assert.Equal(Known.Of(3), Known.Of(3));
        Assert.NotEqual(Known.Of(3), Known.Unknown<int>(UnknownReason.NotTagged));
        Assert.Equal(Known.Unknown<int>(UnknownReason.NotTagged), Known.Unknown<int>(UnknownReason.NotTagged));
        Assert.NotEqual(Known.Unknown<int>(UnknownReason.NotTagged), Known.Unknown<int>(UnknownReason.Ambiguous));
    }

    [Theory]
    [InlineData("ABABABABABABABABABABABABABABABABABABABABABABABABABABABABABABABAB")]
    [InlineData("abab")]
    [InlineData("zzababababababababababababababababababababababababababababababab")]
    public void VideoId_accepts_only_64_lower_case_hex(string text)
    {
        Assert.False(VideoId.TryParse(text, out _));
        Assert.Throws<FormatException>(() => VideoId.Parse(text));
    }

    [Fact]
    public void FrameSpan_refuses_negative_and_reversed_spans()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new FrameSpan(-1, 3));
        Assert.Throws<ArgumentOutOfRangeException>(() => new FrameSpan(5, 4));
        Assert.True(FrameSpan.Instant(7).Contains(7));
    }

    [Fact]
    public void IoU_of_identical_boxes_is_one_and_of_disjoint_boxes_zero()
    {
        var a = new ImageBox(0, 0, 10, 10);
        Assert.Equal(1.0, a.IoU(a), 6);
        Assert.Equal(0.0, a.IoU(new ImageBox(20, 20, 30, 30)));
        Assert.Equal(25.0 / 175.0, a.IoU(new ImageBox(5, 5, 15, 15)), 6);
    }
}
