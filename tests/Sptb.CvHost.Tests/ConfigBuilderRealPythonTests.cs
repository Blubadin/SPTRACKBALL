using System.Diagnostics;
using System.Text;
using System.Text.Json;
using Sptb.Domain;
using Xunit;

namespace Sptb.CvHost.Tests;

/// <summary>A fact for the real <c>sptb_cv</c> config loader (no video, no CV run); Skipped with the reason unless <c>SPTB_CVHOST_REAL_TESTS=1</c>.</summary>
[AttributeUsage(AttributeTargets.Method, AllowMultiple = false)]
internal sealed class RealPythonConfigFactAttribute : FactAttribute
{
    public RealPythonConfigFactAttribute()
    {
        if (Environment.GetEnvironmentVariable(RealCvSettings.OptIn) != "1") Skip = $"opt-in: set {RealCvSettings.OptIn}=1 (loads the config with the real sptb_cv; no CV run)";
        else if (!File.Exists(RealCvSettings.Python)) Skip = $"python not found: {RealCvSettings.Python}";
        else if (!Directory.Exists(Path.Combine(RealCvSettings.PythonPath, "sptb_cv"))) Skip = $"sptb_cv not found under {RealCvSettings.PythonPath}";
    }
}

/// <summary>
/// T15-UIa acceptance 2 (real Python): the files the builder writes are read by <c>sptb_cv.cvio.config.parse_config</c> (what <c>sptb_cv run</c> uses),
/// and a config built without options means exactly what <c>{"contract": "cv-io-v1"}</c> means to the CV (its recorded defaults).
/// </summary>
public sealed class ConfigBuilderRealPythonTests : IDisposable
{
    private const string Script = """
        import json, sys
        from sptb_cv.cvio.config import parse_config
        from sptb_cv.cvio.errors import CvError
        out = {}
        for path in sys.argv[1:]:
            with open(path, "r", encoding="utf-8") as handle:
                raw = json.load(handle)
            try:
                out[path] = {"ok": True, "effective": parse_config(raw).as_dict()}
            except CvError as exc:
                out[path] = {"ok": False, "error": str(exc)}
        out["__defaults__"] = parse_config({"contract": "cv-io-v1"}).as_dict()
        sys.stdout.write(json.dumps(out))
        """;

    private readonly TempDir _temp = new();

    public void Dispose() => _temp.Dispose();

    private static VerifiedVideo Video() => TestVerified.Create(VideoId.Parse(new string('c', 64)), 1280, 384, 60, new string('1', 64), 60);

    private Dictionary<string, JsonElement> Load(params string[] configs)
    {
        var scriptPath = Path.Combine(_temp.Path, "load_config.py");
        File.WriteAllText(scriptPath, Script, new UTF8Encoding(false));
        var info = new ProcessStartInfo(RealCvSettings.Python)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8,
            WorkingDirectory = _temp.Path,
        };
        info.ArgumentList.Add(scriptPath);
        for (var i = 0; i < configs.Length; i++)
        {
            var file = Path.Combine(_temp.Path, $"config-{i}.json");
            File.WriteAllText(file, configs[i], new UTF8Encoding(false));
            info.ArgumentList.Add(file);
        }

        info.Environment["PYTHONPATH"] = RealCvSettings.PythonPath;
        info.Environment["PYTHONIOENCODING"] = "utf-8";
        using var process = Process.Start(info)!;
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        Assert.True(process.WaitForExit(120_000), "python did not finish");
        Assert.True(process.ExitCode == 0, $"python exit {process.ExitCode}: {stderr.Result}");
        using var document = JsonDocument.Parse(stdout.Result);
        return document.RootElement.EnumerateObject().ToDictionary(p => p.Name, p => p.Value.Clone());
    }

    [RealPythonConfigFact]
    public void The_real_cv_accepts_the_default_config_and_reads_it_as_its_own_defaults()
    {
        var result = Load(CvConfigBuilder.Build(Video()));
        var ours = result[Path.Combine(_temp.Path, "config-0.json")];
        Assert.True(ours.GetProperty("ok").GetBoolean(), ours.ToString());
        var effective = ours.GetProperty("effective");
        var defaults = result["__defaults__"];

        // Everything except camera.pitch_box_m / camera.params (the contract states no default for them; the builder leaves them out).
        foreach (var property in defaults.EnumerateObject().Where(p => p.Name != "camera"))
        {
            Assert.Equal(property.Value.GetRawText(), effective.GetProperty(property.Name).GetRawText());
        }

        var camera = effective.GetProperty("camera");
        var defaultCamera = defaults.GetProperty("camera");
        foreach (var property in defaultCamera.EnumerateObject().Where(p => p.Name is not ("pitch_box_m" or "params")))
        {
            Assert.Equal(property.Value.GetRawText(), camera.GetProperty(property.Name).GetRawText());
        }
    }

    [RealPythonConfigFact]
    public void The_real_cv_accepts_a_config_with_every_option_set_and_reads_the_same_values()
    {
        var anchors = Path.Combine(_temp.Path, "anchors.json");
        var orientation = Path.Combine(_temp.Path, "orientation.json");
        var options = new CvConfigOptions
        {
            Detector = new CvDetectorOptions { Model = "yolox-s", Strategy = CvDetectorStrategy.Tiled, Tiles = CvTiles.Grid(1, 2), MinScore = 0.2, Batch = CvBatch.Of(2), DetectStride = 2 },
            Tracker = new CvTrackerOptions { Name = CvTrackerName.BotSort, OpThreshold = 0.6, LowConfThreshold = 0.3, LostBuffer = 30, MinConsec = 3 },
            PitchPolygon = [new CvPoint(0, 120), new CvPoint(1280, 120), new CvPoint(1280, 384.5), new CvPoint(0, 384)],
            Team = CvTeamOptions.WithKits(new CvTeamKit(new CvRgb(200, 10, 20), new CvRgb(1, 2, 3)), new CvTeamKit(new CvRgb(0, 0, 255), null), [new CvRgb(255, 255, 0)]),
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
                Params = new Dictionary<string, double> { ["min_inliers"] = 30, ["ok_residual_px"] = 5.5 },
            },
        };

        var result = Load(CvConfigBuilder.Build(Video(), options));
        var ours = result[Path.Combine(_temp.Path, "config-0.json")];
        Assert.True(ours.GetProperty("ok").GetBoolean(), ours.ToString());
        var e = ours.GetProperty("effective");

        Assert.Equal("yolox-s", e.GetProperty("detector").GetProperty("model").GetString());
        Assert.Equal(2, e.GetProperty("detector").GetProperty("tiles").GetProperty("cols").GetInt32());
        Assert.Equal(2, e.GetProperty("detector").GetProperty("batch").GetInt32());
        Assert.Equal("botsort", e.GetProperty("tracker").GetProperty("name").GetString());
        Assert.Equal(4, e.GetProperty("pitch_polygon").GetArrayLength());
        Assert.Equal(384.5, e.GetProperty("pitch_polygon")[2][1].GetDouble());
        Assert.True(e.GetProperty("team").GetProperty("enabled").GetBoolean());
        var references = e.GetProperty("team").GetProperty("references");
        Assert.Equal([200, 10, 20], references.GetProperty("a").GetProperty("kit").EnumerateArray().Select(c => c.GetInt32()));
        Assert.Equal([1, 2, 3], references.GetProperty("a").GetProperty("goalkeeper").EnumerateArray().Select(c => c.GetInt32()));
        Assert.Equal(JsonValueKind.Null, references.GetProperty("b").GetProperty("goalkeeper").ValueKind);
        Assert.Equal([255, 255, 0], references.GetProperty("referee")[0].EnumerateArray().Select(c => c.GetInt32()));
        Assert.Equal(5, e.GetProperty("frames").GetProperty("start").GetInt32());
        Assert.Equal(40, e.GetProperty("frames").GetProperty("end").GetInt32());
        Assert.Equal(10, e.GetProperty("checkpoint_every").GetInt32());
        var camera = e.GetProperty("camera");
        Assert.Equal("moving", camera.GetProperty("mode").GetString());
        Assert.Equal(anchors, camera.GetProperty("anchors").GetString());
        Assert.Equal("G1", camera.GetProperty("far_goal").GetString());
        Assert.Equal("botsort_cmc", camera.GetProperty("tracking").GetString());
        Assert.Equal(3.5, camera.GetProperty("pitch_box_m").GetDouble());
        Assert.Equal("confirmed", camera.GetProperty("pitch").GetProperty("status").GetString());
        Assert.Equal(64.5, camera.GetProperty("pitch").GetProperty("width_m").GetDouble());
        Assert.Equal(orientation, camera.GetProperty("orientation").GetString());
        Assert.Equal(30, camera.GetProperty("params").GetProperty("min_inliers").GetDouble());
        Assert.Equal(5.5, camera.GetProperty("params").GetProperty("ok_residual_px").GetDouble());
    }

    [RealPythonConfigFact]
    public void The_real_cv_reads_null_references_and_both_batch_booleans()
    {
        var withNulls = CvConfigBuilder.Build(Video(), new CvConfigOptions
        {
            Detector = new CvDetectorOptions { Batch = CvBatch.On },
            Team = CvTeamOptions.WithKits(new CvTeamKit(new CvRgb(1, 2, 3)), null, null),
        });
        var batchOff = CvConfigBuilder.Build(Video(), new CvConfigOptions { Detector = new CvDetectorOptions { Batch = CvBatch.Off } });
        var result = Load(withNulls, batchOff);

        var first = result[Path.Combine(_temp.Path, "config-0.json")];
        Assert.True(first.GetProperty("ok").GetBoolean(), first.ToString());
        var references = first.GetProperty("effective").GetProperty("team").GetProperty("references");
        Assert.Equal([1, 2, 3], references.GetProperty("a").GetProperty("kit").EnumerateArray().Select(c => c.GetInt32()));
        Assert.Equal(JsonValueKind.Null, references.GetProperty("b").ValueKind);        // b = null stays null
        Assert.Equal(0, references.GetProperty("referee").GetArrayLength());            // referee = null: the CV reads it as an empty list
        Assert.Equal(JsonValueKind.True, first.GetProperty("effective").GetProperty("detector").GetProperty("batch").ValueKind);

        var second = result[Path.Combine(_temp.Path, "config-1.json")];
        Assert.True(second.GetProperty("ok").GetBoolean(), second.ToString());
        Assert.Equal(JsonValueKind.False, second.GetProperty("effective").GetProperty("detector").GetProperty("batch").ValueKind);
    }

    // ---- T42: tracker values the user did not set are left to the CV (per-detector tracker profiles) --------------------------------

    private static string Config(string model, CvTrackerOptions? tracker = null) =>
        CvConfigBuilder.Build(Video(), new CvConfigOptions { Detector = new CvDetectorOptions { Model = model }, Tracker = tracker });

    private void AssertEffective(Dictionary<string, JsonElement> result, int index, string model, string name, double op, double low, int lost, int consec)
    {
        var ours = result[Path.Combine(_temp.Path, $"config-{index}.json")];
        Assert.True(ours.GetProperty("ok").GetBoolean(), ours.ToString());
        var effective = ours.GetProperty("effective");
        Assert.Equal(model, effective.GetProperty("detector").GetProperty("model").GetString());
        var t = effective.GetProperty("tracker");
        Assert.Equal(
            (name, op, low, lost, consec),
            (t.GetProperty("name").GetString(), t.GetProperty("op_threshold").GetDouble(), t.GetProperty("low_conf_threshold").GetDouble(),
                t.GetProperty("lost_buffer").GetInt32(), t.GetProperty("min_consec").GetInt32()));
    }

    [RealPythonConfigFact]
    public void The_real_cv_gives_the_older_detectors_the_same_tracker_values_as_before()
    {
        string[] models = ["yolox-s", "yolox-m", "rf-detr-n", "rf-detr-s", "rf-detr-m"];
        var result = Load(
        [
            .. models.Select(m => Config(m)),
            .. models.Select(m => Config(m, new CvTrackerOptions { Name = CvTrackerName.BotSort })),
        ]);

        for (var i = 0; i < models.Length; i++)
        {
            AssertEffective(result, i, models[i], "bytetrack", 0.75, 0.35, 60, 2);
            AssertEffective(result, models.Length + i, models[i], "botsort", 0.75, 0.35, 60, 2);
        }
    }

    [RealPythonConfigFact]
    public void The_real_cv_gives_the_t38_detector_its_tuned_values_and_the_users_values_win()
    {
        const string t38 = "person-rfdetr-s-t38";
        var result = Load(
            Config(t38),
            Config(t38, new CvTrackerOptions { OpThreshold = 0.80 }),
            Config(t38, new CvTrackerOptions { OpThreshold = 0.75, LowConfThreshold = 0.35 }),
            Config(t38, new CvTrackerOptions { LowConfThreshold = 0, LostBuffer = 0 }),
            Config(t38, new CvTrackerOptions { Name = CvTrackerName.BotSort }));

        AssertEffective(result, 0, t38, "bytetrack", 0.90, 0.10, 60, 2);
        AssertEffective(result, 1, t38, "bytetrack", 0.80, 0.10, 60, 2);
        AssertEffective(result, 2, t38, "bytetrack", 0.75, 0.35, 60, 2);
        AssertEffective(result, 3, t38, "bytetrack", 0.90, 0, 0, 2);
        AssertEffective(result, 4, t38, "botsort", 0.75, 0.35, 60, 2); // the profile has no botsort entry
    }
}
