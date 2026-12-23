using System.Globalization;
using System.Text.Json;
using Sptb.Domain;
using Xunit;

namespace Sptb.CvHost.Tests;

/// <summary>T15-UIa: the typed config builder (cv-io-v1 §2, §3, §10, §10.1).</summary>
public sealed class ConfigBuilderTests : IDisposable
{
    private static readonly string VideoHex = new('c', 64);
    private static readonly string PtsHex = new('1', 64);
    private readonly TempDir _temp = new();

    public void Dispose() => _temp.Dispose();

    private static VerifiedVideo Video(long frames = 60, bool cfr = true) =>
        TestVerified.Create(VideoId.Parse(VideoHex), 1280, 384, frames, PtsHex, frames, cfr);

    private static JsonElement Parse(string json) => JsonDocument.Parse(json).RootElement;

    private static string[] Keys(JsonElement element) => [.. element.EnumerateObject().Select(p => p.Name)];

    // ---- defaults: exactly the values of cv-io-v1 §2, nothing invented -------------------------------------------------------------

    [Fact]
    public void With_no_options_every_written_field_holds_its_contract_default_and_the_tracker_has_only_its_name()
    {
        var root = Parse(CvConfigBuilder.Build(Video()));

        Assert.Equal(["contract", "detector", "tracker", "pitch_polygon", "team", "frames", "checkpoint_every", "camera"], Keys(root));
        Assert.Equal("cv-io-v1", root.GetProperty("contract").GetString());

        var detector = root.GetProperty("detector");
        Assert.Equal(["model", "strategy", "tiles", "min_score", "batch", "detect_stride"], Keys(detector));
        Assert.Equal("yolox-m", detector.GetProperty("model").GetString());
        Assert.Equal("tiled", detector.GetProperty("strategy").GetString());
        Assert.Equal("auto", detector.GetProperty("tiles").GetString());
        Assert.Equal(0.1, detector.GetProperty("min_score").GetDouble());
        Assert.Equal("auto", detector.GetProperty("batch").GetString());
        Assert.Equal(1, detector.GetProperty("detect_stride").GetInt32());

        // T42: the tracker values the user did not set are not sent, so the CV can apply the detector's own tracker profile
        var tracker = root.GetProperty("tracker");
        Assert.Equal(["name"], Keys(tracker));
        Assert.Equal("bytetrack", tracker.GetProperty("name").GetString());

        // unknown stays unknown: no polygon, no colours, no end frame (never 0, never a guessed value)
        Assert.Equal(JsonValueKind.Null, root.GetProperty("pitch_polygon").ValueKind);
        var team = root.GetProperty("team");
        Assert.Equal(["enabled", "references"], Keys(team));
        Assert.False(team.GetProperty("enabled").GetBoolean());
        Assert.Equal(JsonValueKind.Null, team.GetProperty("references").ValueKind);
        var frames = root.GetProperty("frames");
        Assert.Equal(0, frames.GetProperty("start").GetInt32());
        Assert.Equal(JsonValueKind.Null, frames.GetProperty("end").ValueKind);
        Assert.Equal(500, root.GetProperty("checkpoint_every").GetInt32());

        // section 10: static camera, only values the contract states
        var camera = root.GetProperty("camera");
        Assert.Equal(["mode", "anchors", "far_goal", "tracking", "pitch"], Keys(camera));
        Assert.Equal("static", camera.GetProperty("mode").GetString());
        Assert.Equal(JsonValueKind.Null, camera.GetProperty("anchors").ValueKind);
        Assert.Equal("G2", camera.GetProperty("far_goal").GetString());
        Assert.Equal("pitch", camera.GetProperty("tracking").GetString());
        var pitch = camera.GetProperty("pitch");
        Assert.Equal(105, pitch.GetProperty("length_m").GetDouble());
        Assert.Equal(68, pitch.GetProperty("width_m").GetDouble());
        Assert.Equal("assumed", pitch.GetProperty("status").GetString());
    }

    // ---- tracker: only what the user set is sent (T42) ------------------------------------------------------------------------------

    private static JsonElement Tracker(CvTrackerOptions? tracker, string? model = null) =>
        Parse(CvConfigBuilder.Build(Video(), new CvConfigOptions
        {
            Detector = model is null ? null : new CvDetectorOptions { Model = model },
            Tracker = tracker,
        })).GetProperty("tracker");

    [Fact]
    public void Each_tracker_value_set_alone_is_the_only_key_besides_the_name()
    {
        (CvTrackerOptions Options, string Key, double Value)[] cases =
        [
            (new() { OpThreshold = 0.8 }, "op_threshold", 0.8),
            (new() { LowConfThreshold = 0.2 }, "low_conf_threshold", 0.2),
            (new() { LostBuffer = 45 }, "lost_buffer", 45),
            (new() { MinConsec = 4 }, "min_consec", 4),
        ];
        foreach (var (options, key, value) in cases)
        {
            var tracker = Tracker(options);
            Assert.Equal(["name", key], Keys(tracker));
            Assert.Equal("bytetrack", tracker.GetProperty("name").GetString());
            Assert.Equal(value, tracker.GetProperty(key).GetDouble());
        }
    }

    [Fact]
    public void A_zero_the_user_set_is_sent_not_treated_as_unset()
    {
        var lost = Tracker(new CvTrackerOptions { LostBuffer = 0 });
        Assert.Equal(["name", "lost_buffer"], Keys(lost));
        Assert.Equal(0, lost.GetProperty("lost_buffer").GetInt32());

        var thresholds = Tracker(new CvTrackerOptions { OpThreshold = 0, LowConfThreshold = 0 });
        Assert.Equal(["name", "op_threshold", "low_conf_threshold"], Keys(thresholds));
        Assert.Equal(0, thresholds.GetProperty("op_threshold").GetDouble());
        Assert.Equal(0, thresholds.GetProperty("low_conf_threshold").GetDouble());
    }

    [Fact]
    public void The_t38_detector_without_tracker_settings_sends_none_of_the_four_tracker_values()
    {
        foreach (var options in new CvTrackerOptions?[] { null, new CvTrackerOptions() })
        {
            var tracker = Tracker(options, "person-rfdetr-s-t38");
            Assert.Equal(["name"], Keys(tracker));
            Assert.Equal("bytetrack", tracker.GetProperty("name").GetString());
        }
    }

    [Fact]
    public void The_same_options_always_give_the_same_text_whatever_the_culture()
    {
        var options = new CvConfigOptions { Detector = new CvDetectorOptions { MinScore = 0.35 }, Frames = new CvFrameRange(3, 20) };
        var before = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = new CultureInfo("de-DE");
            var german = CvConfigBuilder.Build(Video(), options);
            CultureInfo.CurrentCulture = new CultureInfo("th-TH");
            var thai = CvConfigBuilder.Build(Video(), options);
            Assert.Equal(german, thai);
            Assert.Contains("0.35", thai, StringComparison.Ordinal);
        }
        finally
        {
            CultureInfo.CurrentCulture = before;
        }
    }

    // ---- every field can be set -----------------------------------------------------------------------------------------------------

    [Fact]
    public void Every_option_is_written_to_its_contract_field()
    {
        var anchors = Path.Combine(_temp.Path, "anchors.json");
        var orientation = Path.Combine(_temp.Path, "orientation.json");
        var options = new CvConfigOptions
        {
            Detector = new CvDetectorOptions
            {
                Model = "yolox-s",
                Strategy = CvDetectorStrategy.FullFrame,
                Tiles = CvTiles.Grid(2, 5),
                MinScore = 0.2,
                Batch = CvBatch.Of(4),
                DetectStride = 3,
            },
            Tracker = new CvTrackerOptions
            {
                Name = CvTrackerName.BotSort,
                OpThreshold = 0.6,
                LowConfThreshold = 0.3,
                LostBuffer = 30,
                MinConsec = 3,
            },
            PitchPolygon = [new CvPoint(0, 120), new CvPoint(1280, 120.5), new CvPoint(1280, 384), new CvPoint(0, 384)],
            Team = new CvTeamOptions { Enabled = true },
            Frames = new CvFrameRange(5, 40),
            CheckpointEvery = 10,
            Camera = new CvCameraOptions
            {
                Mode = CvCameraMode.Moving,
                AnchorsPath = anchors,
                OrientationPath = orientation,
                FarGoal = CvFarGoal.G1,
                Tracking = CvCameraTracking.BotsortCmc,
                PitchBoxM = 3.5,
                PitchLengthM = 100,
                PitchWidthM = 64.5,
                PitchStatus = CvPitchStatus.Confirmed,
                Params = new Dictionary<string, double> { ["ok_residual_px"] = 5.5 },
            },
        };

        var root = Parse(CvConfigBuilder.Build(Video(), options));
        var detector = root.GetProperty("detector");
        Assert.Equal("yolox-s", detector.GetProperty("model").GetString());
        Assert.Equal("full_frame", detector.GetProperty("strategy").GetString());
        Assert.Equal(2, detector.GetProperty("tiles").GetProperty("rows").GetInt32());
        Assert.Equal(5, detector.GetProperty("tiles").GetProperty("cols").GetInt32());
        Assert.Equal(0.2, detector.GetProperty("min_score").GetDouble());
        Assert.Equal(4, detector.GetProperty("batch").GetInt32());
        Assert.Equal(3, detector.GetProperty("detect_stride").GetInt32());

        var tracker = root.GetProperty("tracker");
        Assert.Equal("botsort", tracker.GetProperty("name").GetString());
        Assert.Equal(0.6, tracker.GetProperty("op_threshold").GetDouble());
        Assert.Equal(0.3, tracker.GetProperty("low_conf_threshold").GetDouble());
        Assert.Equal(30, tracker.GetProperty("lost_buffer").GetInt32());
        Assert.Equal(3, tracker.GetProperty("min_consec").GetInt32());

        var polygon = root.GetProperty("pitch_polygon");
        Assert.Equal(4, polygon.GetArrayLength());
        Assert.Equal(120.5, polygon[1][1].GetDouble());
        Assert.Equal(1280, polygon[2][0].GetDouble());

        Assert.True(root.GetProperty("team").GetProperty("enabled").GetBoolean());
        Assert.Equal(5, root.GetProperty("frames").GetProperty("start").GetInt32());
        Assert.Equal(40, root.GetProperty("frames").GetProperty("end").GetInt32());
        Assert.Equal(10, root.GetProperty("checkpoint_every").GetInt32());

        var camera = root.GetProperty("camera");
        Assert.Equal("moving", camera.GetProperty("mode").GetString());
        Assert.Equal(anchors, camera.GetProperty("anchors").GetString());
        Assert.Equal(orientation, camera.GetProperty("orientation").GetString());
        Assert.Equal("G1", camera.GetProperty("far_goal").GetString());
        Assert.Equal("botsort_cmc", camera.GetProperty("tracking").GetString());
        Assert.Equal(3.5, camera.GetProperty("pitch_box_m").GetDouble());
        Assert.Equal(100, camera.GetProperty("pitch").GetProperty("length_m").GetDouble());
        Assert.Equal(64.5, camera.GetProperty("pitch").GetProperty("width_m").GetDouble());
        Assert.Equal("confirmed", camera.GetProperty("pitch").GetProperty("status").GetString());
        Assert.Equal(5.5, camera.GetProperty("params").GetProperty("ok_residual_px").GetDouble());
    }

    [Fact]
    public void Batch_and_tiles_have_their_contract_spellings()
    {
        static JsonElement Detector(CvDetectorOptions d) => Parse(CvConfigBuilder.Build(Video(), new CvConfigOptions { Detector = d })).GetProperty("detector");

        Assert.Equal(JsonValueKind.True, Detector(new CvDetectorOptions { Batch = CvBatch.On }).GetProperty("batch").ValueKind);
        Assert.Equal(JsonValueKind.False, Detector(new CvDetectorOptions { Batch = CvBatch.Off }).GetProperty("batch").ValueKind);
        Assert.Equal("auto", Detector(new CvDetectorOptions { Batch = CvBatch.Auto }).GetProperty("batch").GetString());
        Assert.Equal("auto", Detector(new CvDetectorOptions { Tiles = CvTiles.Auto }).GetProperty("tiles").GetString());
    }

    // ---- team colours (cv-io-v1 §2 team.references) --------------------------------------------------------------------------------

    [Fact]
    public void Kit_colours_go_to_team_references_and_nothing_else_is_filled_in()
    {
        var options = new CvConfigOptions
        {
            Team = new CvTeamOptions
            {
                Enabled = true,
                References = new CvTeamReferences
                {
                    A = new CvTeamKit(new CvRgb(200, 10, 20), new CvRgb(1, 2, 3)),
                    B = new CvTeamKit(new CvRgb(0, 0, 255), null),
                    Referee = [new CvRgb(255, 255, 0), new CvRgb(20, 20, 20)],
                },
            },
        };

        var team = Parse(CvConfigBuilder.Build(Video(), options)).GetProperty("team");
        Assert.True(team.GetProperty("enabled").GetBoolean());
        var references = team.GetProperty("references");
        Assert.Equal(["a", "b", "referee"], Keys(references));
        Assert.Equal([200, 10, 20], references.GetProperty("a").GetProperty("kit").EnumerateArray().Select(c => c.GetInt32()));
        Assert.Equal([1, 2, 3], references.GetProperty("a").GetProperty("goalkeeper").EnumerateArray().Select(c => c.GetInt32()));
        Assert.Equal([0, 0, 255], references.GetProperty("b").GetProperty("kit").EnumerateArray().Select(c => c.GetInt32()));
        Assert.Equal(JsonValueKind.Null, references.GetProperty("b").GetProperty("goalkeeper").ValueKind);   // unknown, not black
        Assert.Equal(2, references.GetProperty("referee").GetArrayLength());
        Assert.Equal([255, 255, 0], references.GetProperty("referee")[0].EnumerateArray().Select(c => c.GetInt32()));
    }

    [Fact]
    public void A_side_without_colours_and_no_referee_colours_stay_null()
    {
        var options = new CvConfigOptions { Team = new CvTeamOptions { Enabled = true, References = new CvTeamReferences { A = new CvTeamKit(new CvRgb(1, 2, 3), null) } } };
        var references = Parse(CvConfigBuilder.Build(Video(), options)).GetProperty("team").GetProperty("references");
        Assert.Equal(JsonValueKind.Null, references.GetProperty("b").ValueKind);
        Assert.Equal(JsonValueKind.Null, references.GetProperty("referee").ValueKind);
    }

    [Fact]
    public void Team_colours_without_team_detection_on_are_refused_and_WithKits_sets_both()
    {
        var references = new CvTeamReferences { A = new CvTeamKit(new CvRgb(1, 2, 3)) };
        foreach (var team in new[] { new CvTeamOptions { References = references }, new CvTeamOptions { Enabled = false, References = references } })
        {
            var error = Assert.Throws<CvHostException>(() => CvConfigBuilder.Build(Video(), new CvConfigOptions { Team = team }));
            Assert.Equal(CvHostErrorCodes.BadConfig, error.Code);
        }

        var built = Parse(CvConfigBuilder.Build(Video(), new CvConfigOptions
        {
            Team = CvTeamOptions.WithKits(new CvTeamKit(new CvRgb(1, 2, 3), new CvRgb(4, 5, 6)), null, [new CvRgb(7, 8, 9)]),
        })).GetProperty("team");
        Assert.True(built.GetProperty("enabled").GetBoolean());
        Assert.Equal([4, 5, 6], built.GetProperty("references").GetProperty("a").GetProperty("goalkeeper").EnumerateArray().Select(c => c.GetInt32()));
        Assert.Equal(JsonValueKind.Null, built.GetProperty("references").GetProperty("b").ValueKind);
        Assert.Equal([7, 8, 9], built.GetProperty("references").GetProperty("referee")[0].EnumerateArray().Select(c => c.GetInt32()));

        // enabled without colours stays legal (the CV clusters the colours itself)
        var onlyEnabled = Parse(CvConfigBuilder.Build(Video(), new CvConfigOptions { Team = new CvTeamOptions { Enabled = true } })).GetProperty("team");
        Assert.True(onlyEnabled.GetProperty("enabled").GetBoolean());
        Assert.Equal(JsonValueKind.Null, onlyEnabled.GetProperty("references").ValueKind);
    }

    [Fact]
    public void Values_below_their_minimum_are_refused_and_the_minimum_itself_is_accepted()
    {
        (CvConfigOptions Bad, CvConfigOptions Edge)[] cases =
        [
            (new() { Tracker = new CvTrackerOptions { LostBuffer = -1 } }, new() { Tracker = new CvTrackerOptions { LostBuffer = 0 } }),
            (new() { Tracker = new CvTrackerOptions { MinConsec = 0 } }, new() { Tracker = new CvTrackerOptions { MinConsec = 1 } }),
            (new() { Detector = new CvDetectorOptions { DetectStride = 0 } }, new() { Detector = new CvDetectorOptions { DetectStride = 1 } }),
            (new() { Detector = new CvDetectorOptions { Tiles = CvTiles.Grid(0, 3) } }, new() { Detector = new CvDetectorOptions { Tiles = CvTiles.Grid(1, 3) } }),
            (new() { Detector = new CvDetectorOptions { Tiles = CvTiles.Grid(2, 0) } }, new() { Detector = new CvDetectorOptions { Tiles = CvTiles.Grid(2, 1) } }),
            (new() { Detector = new CvDetectorOptions { Batch = CvBatch.Of(0) } }, new() { Detector = new CvDetectorOptions { Batch = CvBatch.Of(1) } }),
            (new() { CheckpointEvery = 0 }, new() { CheckpointEvery = 1 }),
        ];
        foreach (var (bad, edge) in cases)
        {
            var error = Assert.Throws<CvHostException>(() => CvConfigBuilder.Build(Video(), bad));
            Assert.Equal(CvHostErrorCodes.BadConfig, error.Code);
            Assert.NotEmpty(CvConfigBuilder.Build(Video(), edge));
        }
    }
    // ---- frame range -----------------------------------------------------------------------------------------------------------------

    [Fact]
    public void The_frame_range_is_inclusive_and_must_lie_inside_the_video()
    {
        var video = Video(frames: 60);
        var whole = Parse(CvConfigBuilder.Build(video, new CvConfigOptions { Frames = new CvFrameRange(0, 59) })).GetProperty("frames");
        Assert.Equal(59, whole.GetProperty("end").GetInt32());
        Assert.Equal(59, Parse(CvConfigBuilder.Build(video, new CvConfigOptions { Frames = new CvFrameRange(59, 59) })).GetProperty("frames").GetProperty("start").GetInt32());
        var openEnded = Parse(CvConfigBuilder.Build(video, new CvConfigOptions { Frames = new CvFrameRange(10, null) })).GetProperty("frames");
        Assert.Equal(10, openEnded.GetProperty("start").GetInt32());
        Assert.Equal(JsonValueKind.Null, openEnded.GetProperty("end").ValueKind);

        foreach (var bad in new[] { new CvFrameRange(-1, 5), new CvFrameRange(60, null), new CvFrameRange(0, 60), new CvFrameRange(10, 9) })
        {
            var error = Assert.Throws<CvHostException>(() => CvConfigBuilder.Build(video, new CvConfigOptions { Frames = bad }));
            Assert.Equal(CvHostErrorCodes.BadConfig, error.Code);
        }
    }

    // ---- invalid values are refused before anything is written ----------------------------------------------------------------

    [Fact]
    public void Values_that_cannot_be_written_are_refused_with_the_bad_config_code()
    {
        CvConfigOptions[] bad =
        [
            new() { Detector = new CvDetectorOptions { MinScore = double.NaN } },
            new() { Detector = new CvDetectorOptions { Model = " " } },
            new() { Tracker = new CvTrackerOptions { OpThreshold = double.PositiveInfinity } },
            new() { PitchPolygon = [new CvPoint(0, 0), new CvPoint(1, 1)] },
            new() { PitchPolygon = [new CvPoint(0, 0), new CvPoint(1, 1), new CvPoint(double.NaN, 3)] },
            new() { CheckpointEvery = 0 },
            new() { Camera = new CvCameraOptions { AnchorsPath = "relative\\anchors.json" } },
            new() { Camera = new CvCameraOptions { PitchLengthM = double.NaN } },
            new() { Camera = new CvCameraOptions { Params = new Dictionary<string, double> { ["x"] = double.NaN } } },
        ];
        foreach (var options in bad)
        {
            var error = Assert.Throws<CvHostException>(() => CvConfigBuilder.Build(Video(), options));
            Assert.Equal(CvHostErrorCodes.BadConfig, error.Code);
        }
    }

    // ---- VFR (cv-io-v1 §3) -----------------------------------------------------------------------------------------------------------

    [Fact]
    public void A_variable_frame_rate_video_is_refused_before_the_config_file_is_written()
    {
        var layout = CvRunLayout.For(Guid.NewGuid(), Guid.NewGuid(), _temp.Path);
        var vfr = Video(cfr: false);

        var error = Assert.Throws<CvHostException>(() => CvConfigBuilder.Build(vfr));
        Assert.Equal(CvHostErrorCodes.VfrNotSupported, error.Code);
        var again = Assert.Throws<CvHostException>(() => CvConfigBuilder.BuildRequest(vfr, Path.Combine(_temp.Path, "video.mp4"), layout));
        Assert.Equal(CvHostErrorCodes.VfrNotSupported, again.Code);
        Assert.False(File.Exists(layout.ConfigPath));
        Assert.False(Directory.Exists(layout.RunDir));

        // Thai and English text, and the English text names VFR
        Assert.False(string.IsNullOrWhiteSpace(CvHostErrorText.Thai(CvHostErrorCodes.VfrNotSupported)));
        Assert.Contains("VFR", CvHostErrorText.English(CvHostErrorCodes.VfrNotSupported), StringComparison.Ordinal);
        Assert.Contains("VFR", CvHostErrorText.Thai(CvHostErrorCodes.VfrNotSupported), StringComparison.Ordinal);
        Assert.False(string.IsNullOrWhiteSpace(CvHostErrorText.Thai(CvHostErrorCodes.BadConfig)));
        Assert.False(string.IsNullOrWhiteSpace(CvHostErrorText.English(CvHostErrorCodes.BadConfig)));
    }

    // ---- with the existing runner ----------------------------------------------------------------------------------------------------

    [PythonFact]
    public async Task The_built_request_runs_through_CvRunner_and_the_config_file_is_the_built_text()
    {
        var video = Path.Combine(_temp.Path, "video.mp4");
        File.WriteAllBytes(video, [1, 2, 3]);
        var layout = CvRunLayout.For(Guid.NewGuid(), Guid.NewGuid(), _temp.Path);
        var options = new CvConfigOptions
        {
            Team = new CvTeamOptions { Enabled = true, References = new CvTeamReferences { A = new CvTeamKit(new CvRgb(9, 8, 7), null) } },
            Frames = new CvFrameRange(2, 30),
        };
        var extra = new Dictionary<string, string> { ["PYTHONPATH"] = TestPython.FakeCvDir, ["SPTB_FAKE_SCENARIO"] = "ok" };

        var request = CvConfigBuilder.BuildRequest(Video(), video, layout, options, CvDevice.Cpu, resume: false, extra);
        Assert.Equal(CvConfigBuilder.Build(Video(), options), request.ConfigJson);
        Assert.Equal(video, request.VideoPath);
        Assert.Equal(CvDevice.Cpu, request.Device);
        Assert.False(request.Resume);

        var result = await CvRunner.RunAsync(request, new CvHostOptions { PythonPath = TestPython.Exe });
        Assert.Equal(CvRunOutcomeKind.Completed, result.Kind);
        Assert.Equal(request.ConfigJson, File.ReadAllText(layout.ConfigPath));
        var bytes = File.ReadAllBytes(layout.ConfigPath);
        Assert.False(bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF, "config.json must not start with a BOM");
    }
}
