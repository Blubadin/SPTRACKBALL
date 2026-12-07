using Xunit;

namespace Sptb.CvHost.Tests;

public sealed class ParserTests
{
    [Fact]
    public void Every_message_type_of_cv_io_v1_section_4_is_read()
    {
        Assert.Equal(CvLineKind.Message, CvMessageParser.Parse("""{"type":"progress","stage":"hash","done":10,"total":100}""", out var hash, out _));
        var h = Assert.IsType<CvProgress>(hash);
        Assert.Equal(("hash", 10L, 100L, null), (h.Stage, h.Done, h.Total, h.Frame));
        Assert.Equal(0.1, h.Fraction);

        CvMessageParser.Parse("""{"type":"progress","stage":"index","done":5,"total":null}""", out var index, out _);
        Assert.Null(Assert.IsType<CvProgress>(index).Total);
        Assert.Null(((CvProgress)index!).Fraction);

        CvMessageParser.Parse("""{"type":"progress","stage":"detect","frame":30,"total":60,"fps":12.5,"eta_s":null}""", out var detect, out _);
        var d = Assert.IsType<CvProgress>(detect);
        Assert.Equal((30L, 60L, 12.5, (double?)null), (d.Frame, d.Total, d.Fps, d.EtaSeconds));
        Assert.Equal(0.5, d.Fraction);

        CvMessageParser.Parse(
            """{"type":"started","contract":"cv-io-v1","video_id":"abc","total_frames":60,"device":"cpu","providers":["CPUExecutionProvider"],"resume_from":0,"extra":"ignored"}""",
            out var started, out _);
        Assert.Equal(new[] { "CPUExecutionProvider" }, Assert.IsType<CvStarted>(started).Providers);
        Assert.Equal(60, ((CvStarted)started!).TotalFrames);

        CvMessageParser.Parse("""{"type":"warning","code":"provider_fallback","message":"m"}""", out var warning, out _);
        Assert.Equal(("provider_fallback", "m"), (Assert.IsType<CvWarning>(warning).Code, ((CvWarning)warning!).Message));

        CvMessageParser.Parse("""{"type":"completed","out_dir":"C:\\x","frames_done":60,"elapsed_s":5.5}""", out var completed, out _);
        Assert.Equal((@"C:\x", 60L, 5.5), (Assert.IsType<CvCompleted>(completed).OutDir, ((CvCompleted)completed!).FramesDone, ((CvCompleted)completed).ElapsedSeconds));

        CvMessageParser.Parse("""{"type":"cancelled","frames_done":7,"resumable":true}""", out var cancelled, out _);
        Assert.Equal((7L, true), (Assert.IsType<CvCancelled>(cancelled).FramesDone, ((CvCancelled)cancelled!).Resumable));

        CvMessageParser.Parse("""{"type":"failed","code":"decode_error","message":"frame 42","resumable":true}""", out var failed, out _);
        Assert.Equal(("decode_error", "frame 42", true), (Assert.IsType<CvFailed>(failed).Code, ((CvFailed)failed!).Message, ((CvFailed)failed).Resumable));
    }

    [Theory]
    [InlineData("this is not json")]
    [InlineData("""{"type":"progress","stage":"hash","done":""")]
    [InlineData("[1,2,3]")]
    [InlineData("42")]
    [InlineData("""{"stage":"hash"}""")]
    [InlineData("""{"type":7}""")]
    [InlineData("""{"type":"progress"}""")]
    [InlineData("""{"type":"progress","stage":"detect","frame":"twelve","total":60}""")]
    [InlineData("""{"type":"progress","stage":"detect","frame":1.5,"total":60}""")]
    [InlineData("""{"type":"started","contract":"cv-io-v1"}""")]
    [InlineData("""{"type":"started","contract":"cv-io-v1","video_id":"a","total_frames":1,"providers":"cpu"}""")]
    [InlineData("""{"type":"cancelled","frames_done":3,"resumable":"yes"}""")]
    [InlineData("""{"type":"completed","frames_done":3}""")]
    public void A_bad_line_is_invalid_with_a_reason_and_never_throws(string line)
    {
        Assert.Equal(CvLineKind.Invalid, CvMessageParser.Parse(line, out var @event, out var reason));
        Assert.Null(@event);
        Assert.False(string.IsNullOrEmpty(reason));
    }

    [Fact]
    public void Empty_lines_and_unknown_types_are_not_errors()
    {
        Assert.Equal(CvLineKind.Empty, CvMessageParser.Parse("", out _, out _));
        Assert.Equal(CvLineKind.Empty, CvMessageParser.Parse("   ", out _, out _));
        Assert.Equal(CvLineKind.Empty, CvMessageParser.Parse(null, out _, out _));
        Assert.Equal(CvLineKind.UnknownType, CvMessageParser.Parse("""{"type":"future_thing","x":1}""", out var @event, out var reason));
        Assert.Null(@event);
        Assert.Null(reason);
    }

    [Fact]
    public void A_whole_number_written_as_a_float_is_accepted_but_a_fraction_is_not()
    {
        CvMessageParser.Parse("""{"type":"progress","stage":"detect","frame":12.0,"total":60.0}""", out var ok, out _);
        Assert.Equal(12L, ((CvProgress)ok!).Frame);
    }

    [Fact]
    public void A_long_line_is_cut_for_the_report()
    {
        Assert.Equal(203, CvMessageParser.Shorten(new string('x', 5000)).Length);
        Assert.Equal("short", CvMessageParser.Shorten("short"));
    }
}

public sealed class LocatorAndLayoutTests
{
    private const string Dev = @"C:\dev\.venv\Scripts\python.exe";

    [Fact]
    public void The_environment_variable_wins_over_the_app_folder_and_the_dev_venv()
    {
        var found = CvPythonLocator.Resolve(@"C:\custom\python.exe", @"C:\app", Dev, _ => true);
        Assert.Equal(@"C:\custom\python.exe", found);
    }

    [Fact]
    public void A_set_but_missing_environment_variable_is_an_error_not_a_silent_fallback()
    {
        var error = Assert.Throws<CvHostException>(() => CvPythonLocator.Resolve(@"C:\custom\python.exe", @"C:\app", Dev, path => path == Dev));
        Assert.Equal(CvHostErrorCodes.PythonNotFound, error.Code);
        Assert.Contains("SPTB_CV_PYTHON", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void A_relative_environment_value_is_refused()
    {
        var error = Assert.Throws<CvHostException>(() => CvPythonLocator.Resolve(@"python.exe", @"C:\app", Dev, _ => true));
        Assert.Equal(CvHostErrorCodes.PythonNotFound, error.Code);
    }

    [Fact]
    public void Without_the_variable_the_bundled_python_comes_before_the_dev_venv()
    {
        Assert.Equal(@"C:\app\cv\python.exe", CvPythonLocator.Resolve(null, @"C:\app", Dev, _ => true));
        Assert.Equal(Dev, CvPythonLocator.Resolve("  ", @"C:\app", Dev, path => path == Dev));
    }

    [Fact]
    public void When_nothing_exists_the_error_names_every_place_that_was_tried()
    {
        var error = Assert.Throws<CvHostException>(() => CvPythonLocator.Resolve(null, @"C:\app", Dev, _ => false));
        Assert.Equal(CvHostErrorCodes.PythonNotFound, error.Code);
        Assert.Contains(@"C:\app\cv\python.exe", error.Message, StringComparison.Ordinal);
        Assert.Contains(Dev, error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void The_layout_is_project_then_run_under_the_root_and_the_log_is_outside_the_result_folder()
    {
        var project = Guid.Parse("11111111-1111-1111-1111-111111111111");
        var run = Guid.Parse("22222222-2222-2222-2222-222222222222");
        var layout = CvRunLayout.For(project, run, @"C:\root");
        Assert.Equal(@"C:\root\11111111-1111-1111-1111-111111111111\22222222-2222-2222-2222-222222222222", layout.RunDir);
        Assert.Equal(Path.Combine(layout.RunDir, "out"), layout.OutDir);
        Assert.False(layout.StderrLogPath.StartsWith(layout.OutDir + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase));
        Assert.Equal(layout.RunDir, Path.GetDirectoryName(layout.StderrLogPath));
        Assert.Equal(layout.RunDir, Path.GetDirectoryName(layout.ConfigPath));
    }

    [Fact]
    public void The_default_root_is_under_local_app_data_cv_runs()
    {
        var layout = CvRunLayout.For(Guid.NewGuid(), Guid.NewGuid());
        var expected = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SPTRACKBALL", "cv-runs");
        Assert.StartsWith(expected + Path.DirectorySeparatorChar, layout.RunDir, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Empty_ids_and_relative_roots_are_refused()
    {
        Assert.Throws<ArgumentException>(() => CvRunLayout.For(Guid.Empty, Guid.NewGuid()));
        Assert.Throws<ArgumentException>(() => CvRunLayout.For(Guid.NewGuid(), Guid.Empty));
        Assert.Throws<ArgumentException>(() => CvRunLayout.For(Guid.NewGuid(), Guid.NewGuid(), @"relative\root"));
    }

    [Fact]
    public void Every_cv_failed_code_of_the_contract_has_thai_and_english_text()
    {
        foreach (var code in new[]
                 {
                     "usage", "model_hash_mismatch", "decode_error", "frame_count_mismatch", "vfr_not_supported", "rotated_video_not_supported", "resume_mismatch", "internal",
                     CvHostErrorCodes.PythonNotFound, CvHostErrorCodes.BadRequest, CvHostErrorCodes.StartFailed, CvHostErrorCodes.Io, CvHostErrorCodes.BadConfig, CvHostErrorCodes.VfrNotSupported,
                 })
        {
            Assert.False(string.IsNullOrWhiteSpace(CvHostErrorText.Thai(code)), code);
            Assert.False(string.IsNullOrWhiteSpace(CvHostErrorText.English(code)), code);
        }

        Assert.Null(CvHostErrorText.Thai("nope"));
    }
}
