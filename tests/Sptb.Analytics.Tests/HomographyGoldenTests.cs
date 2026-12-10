using System.Globalization;
using Sptb.Analytics.Calibration;
using Sptb.Domain;
using Xunit;

namespace Sptb.Analytics.Tests;

/// <summary>T16p acceptance 4: a calibration made with the homography model gives exactly the same numbers as before the cylinder model existed (values captured from main before the change).</summary>
public sealed class HomographyGoldenTests
{
    private const string GoldenValues =
        "0.00044615609888119155,0.001415563409630796,-0.8242287450576089,2.4710125809012187E-05,0.0029130595134190533,-0.5662464242637998,1.4850144784019778E-07,2.7967660857054137E-05,0.001128115977173539";

    [Fact]
    public void Homography_evaluation_is_bit_identical_to_the_one_before_T16p()
    {
        var result = CalibrationEvaluator.Evaluate(PanoramaClipData.Input());
        Assert.Equal(GoldenValues, string.Join(",", result.HomographyValues.Select(v => v.ToString("R", CultureInfo.InvariantCulture))));
        Assert.Equal(166.0983850251772, result.ReprojectionErrorPx.Value);
        Assert.Equal(7.06845986555381, result.CheckErrorM.Value);
        Assert.Equal([CalibrationIssue.ReprojectionTooLarge, CalibrationIssue.CheckErrorTooLarge], result.Issues);
    }

    [Fact]
    public void Homography_is_the_default_model_kind()
    {
        var input = PanoramaClipData.Input();
        Assert.Equal(CalibrationModelKind.Homography, input.ModelKind);
        var result = CalibrationEvaluator.Evaluate(input);
        Assert.Equal(CalibrationModelKind.Homography, result.ModelKind);
        Assert.Empty(result.ModelParameters);
    }
}
