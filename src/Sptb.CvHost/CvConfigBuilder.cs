using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Sptb.Domain;

namespace Sptb.CvHost;

/// <summary>
/// Builds the <c>config.json</c> text of cv-io-v1 §2 (with the camera section of §10/§10.1) from a <see cref="VerifiedVideo"/> and typed options (T15-UIa).
/// What the user did not set gets the value the contract states; nothing is invented, and an unknown stays null (polygon, colours, end frame), never 0.
/// <c>tracker</c> (like <c>ball</c>) sends only what was set: <c>name</c> is always written, a null tracker value is left out and the CV picks its default for the detector.
/// The text is the same for the same input in every culture. Only the contract's own limits are checked here (finite numbers, ranges that must hold for the
/// value to mean anything, frames inside the video, absolute paths); the other value limits are the CV's, which answers <c>usage</c> (exit 64) for them.
/// </summary>
public static class CvConfigBuilder
{
    private static readonly JsonWriterOptions WriterOptions = new() { Indented = true };

    /// <summary>The config text for <paramref name="video"/>. <paramref name="options"/> null = all contract defaults, whole video.</summary>
    /// <exception cref="CvHostException"><see cref="CvHostErrorCodes.VfrNotSupported"/> when the video is VFR (cv-io-v1 §3); <see cref="CvHostErrorCodes.BadConfig"/> when a value cannot be written.</exception>
    public static string Build(VerifiedVideo video, CvConfigOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(video);
        if (!video.IsConstantFrameRate)
        {
            throw new CvHostException(
                CvHostErrorCodes.VfrNotSupported,
                "The video has a variable frame rate (VFR); the CV analyser only accepts constant frame rate (cv-io-v1 §3).");
        }

        options ??= new CvConfigOptions();
        var root = new JsonObject
        {
            ["contract"] = "cv-io-v1",
            ["detector"] = Detector(options.Detector ?? new CvDetectorOptions()),
            ["tracker"] = Tracker(options.Tracker ?? new CvTrackerOptions()),
            ["pitch_polygon"] = Polygon(options.PitchPolygon),
            ["team"] = Team(options.Team ?? new CvTeamOptions()),
            ["frames"] = Frames(options.Frames, video.IndexFrameCount),
            ["checkpoint_every"] = AtLeast(options.CheckpointEvery ?? 500, 1, "checkpoint_every"),
            ["camera"] = Camera(options.Camera ?? new CvCameraOptions()),
        };
        if (options.Ball is { } ball)
        {
            root["ball"] = Ball(ball);
        }

        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream, WriterOptions))
        {
            root.WriteTo(writer);
        }

        return new UTF8Encoding(false).GetString(stream.ToArray()).ReplaceLineEndings("\n") + "\n";
    }

    /// <summary>
    /// A <see cref="CvRunRequest"/> whose <see cref="CvRunRequest.ConfigJson"/> is <see cref="Build"/>'s text; <see cref="CvRunner"/> writes it to
    /// <see cref="CvRunLayout.ConfigPath"/>. Nothing is written here, so a refused video leaves no file behind.
    /// </summary>
    /// <remarks>To resume (<paramref name="resume"/>), pass the same options and device as the first run: the CV refuses a changed config or device (<c>resume_mismatch</c>).</remarks>
    public static CvRunRequest BuildRequest(
        VerifiedVideo video,
        string videoPath,
        CvRunLayout layout,
        CvConfigOptions? options = null,
        CvDevice device = CvDevice.Auto,
        bool resume = false,
        IReadOnlyDictionary<string, string>? extraEnvironment = null) =>
        new()
        {
            VideoPath = videoPath,
            ConfigJson = Build(video, options),
            Layout = layout,
            Device = device,
            Resume = resume,
            ExtraEnvironment = extraEnvironment,
        };

    private static JsonObject Detector(CvDetectorOptions d)
    {
        if (d.Model is { } model && string.IsNullOrWhiteSpace(model)) throw Bad("detector.model must not be empty.");
        return new JsonObject
        {
            ["model"] = d.Model ?? "yolox-m",
            ["strategy"] = (d.Strategy ?? CvDetectorStrategy.Tiled) switch
            {
                CvDetectorStrategy.Tiled => "tiled",
                CvDetectorStrategy.FullFrame => "full_frame",
                _ => throw Bad("detector.strategy is not a known value."),
            },
            ["tiles"] = Tiles(d.Tiles ?? CvTiles.Auto),
            ["min_score"] = Finite(d.MinScore ?? 0.1, "detector.min_score"),
            ["batch"] = Batch(d.Batch ?? CvBatch.Auto),
            ["detect_stride"] = AtLeast(d.DetectStride ?? 1, 1, "detector.detect_stride"),
        };
    }

    private static JsonNode Tiles(CvTiles tiles)
    {
        if (tiles.Rows is not { } rows || tiles.Cols is not { } cols) return "auto";
        return new JsonObject
        {
            ["rows"] = AtLeast(rows, 1, "detector.tiles.rows"),
            ["cols"] = AtLeast(cols, 1, "detector.tiles.cols"),
        };
    }

    private static JsonNode Batch(CvBatch batch)
    {
        if (batch.Count is { } count) return AtLeast(count, 1, "detector.batch");
        if (batch.Flag is { } flag) return flag;
        return batch.AutoText ?? "auto";
    }

    private static JsonObject Tracker(CvTrackerOptions t)
    {
        var obj = new JsonObject
        {
            ["name"] = (t.Name ?? CvTrackerName.ByteTrack) switch
            {
                CvTrackerName.ByteTrack => "bytetrack",
                CvTrackerName.BotSort => "botsort",
                _ => throw Bad("tracker.name is not a known value."),
            },
        };
        // Only what the user set: a key that is sent overrides the detector's own tracker profile on the CV side (cv-io-v1 v1.3.1).
        if (t.OpThreshold is { } op) obj["op_threshold"] = Finite(op, "tracker.op_threshold");
        if (t.LowConfThreshold is { } low) obj["low_conf_threshold"] = Finite(low, "tracker.low_conf_threshold");
        if (t.LostBuffer is { } lost) obj["lost_buffer"] = AtLeast(lost, 0, "tracker.lost_buffer");
        if (t.MinConsec is { } consec) obj["min_consec"] = AtLeast(consec, 1, "tracker.min_consec");
        return obj;
    }

    private static JsonArray? Polygon(IReadOnlyList<CvPoint>? points)
    {
        if (points is null) return null;
        if (points.Count < 3) throw Bad("pitch_polygon needs at least 3 points (or null when unknown).");
        var array = new JsonArray();
        foreach (var point in points)
        {
            array.Add(new JsonArray(Finite(point.X, "pitch_polygon.x"), Finite(point.Y, "pitch_polygon.y")));
        }

        return array;
    }

    private static JsonObject Team(CvTeamOptions team)
    {
        if (team.References is not null && team.Enabled != true)
        {
            throw Bad("team.references is set but team.enabled is not true; the CV would ignore the colours (use CvTeamOptions.WithKits).");
        }

        return new JsonObject
        {
            ["enabled"] = team.Enabled ?? false,
            ["references"] = team.References is { } references ? References(references) : null,
        };
    }

    private static JsonObject References(CvTeamReferences references) => new()
    {
        ["a"] = Kit(references.A),
        ["b"] = Kit(references.B),
        ["referee"] = references.Referee is { } referee ? new JsonArray([.. referee.Select(Rgb)]) : null,
    };

    private static JsonObject? Kit(CvTeamKit? kit) => kit is null
        ? null
        : new JsonObject
        {
            ["kit"] = Rgb(kit.Kit),
            ["goalkeeper"] = kit.Goalkeeper is { } goalkeeper ? Rgb(goalkeeper) : null,
        };

    private static JsonArray Rgb(CvRgb colour) => new JsonArray((int)colour.R, (int)colour.G, (int)colour.B);

    private static JsonObject Frames(CvFrameRange? range, long frameCount)
    {
        var start = range?.Start ?? 0;
        var end = range?.End;
        var last = frameCount - 1;
        if (start < 0 || start > last) throw Bad($"frames.start {start} is outside the video (frames 0..{last}).");
        if (end is { } e && (e < start || e > last)) throw Bad($"frames.end {e} must be between frames.start {start} and the last frame {last}.");
        return new JsonObject { ["start"] = start, ["end"] = end };
    }

    private static JsonObject Camera(CvCameraOptions c)
    {
        var camera = new JsonObject
        {
            ["mode"] = (c.Mode ?? CvCameraMode.Static) switch
            {
                CvCameraMode.Static => "static",
                CvCameraMode.Moving => "moving",
                _ => throw Bad("camera.mode is not a known value."),
            },
            ["anchors"] = AbsolutePath(c.AnchorsPath, "camera.anchors"),
        };
        if (c.OrientationPath is not null) camera["orientation"] = AbsolutePath(c.OrientationPath, "camera.orientation");
        camera["far_goal"] = (c.FarGoal ?? CvFarGoal.G2) switch
        {
            CvFarGoal.G1 => "G1",
            CvFarGoal.G2 => "G2",
            _ => throw Bad("camera.far_goal is not a known value."),
        };
        camera["tracking"] = (c.Tracking ?? CvCameraTracking.Pitch) switch
        {
            CvCameraTracking.Pitch => "pitch",
            CvCameraTracking.BotsortCmc => "botsort_cmc",
            _ => throw Bad("camera.tracking is not a known value."),
        };
        if (c.PitchBoxM is { } box) camera["pitch_box_m"] = Finite(box, "camera.pitch_box_m");
        camera["pitch"] = new JsonObject
        {
            ["length_m"] = Finite(c.PitchLengthM ?? 105, "camera.pitch.length_m"),
            ["width_m"] = Finite(c.PitchWidthM ?? 68, "camera.pitch.width_m"),
            ["status"] = (c.PitchStatus ?? CvPitchStatus.Assumed) switch
            {
                CvPitchStatus.Assumed => "assumed",
                CvPitchStatus.Confirmed => "confirmed",
                _ => throw Bad("camera.pitch.status is not a known value."),
            },
        };
        if (c.Params is { } parameters)
        {
            var values = new JsonObject();
            foreach (var (name, value) in parameters) values[name] = Finite(value, "camera.params." + name);
            camera["params"] = values;
        }

        return camera;
    }

    private static JsonObject Ball(CvBallOptions b)
    {
        if (b.Model is { } model && string.IsNullOrWhiteSpace(model)) throw Bad("ball.model must not be empty.");
        var obj = new JsonObject
        {
            ["enabled"] = b.Enabled ?? false,
        };
        if (b.Model is not null) obj["model"] = b.Model;
        if (b.OpThreshold is { } op) obj["op_threshold"] = Finite(op, "ball.op_threshold");
        if (b.LowConfThreshold is { } low) obj["low_conf_threshold"] = Finite(low, "ball.low_conf_threshold");
        if (b.MaxSpeedPxS is { } spd) obj["max_speed_px_s"] = Finite(spd, "ball.max_speed_px_s");
        if (b.MaxInterpGap is { } gap) obj["max_interp_gap"] = AtLeast(gap, 0, "ball.max_interp_gap");
        if (b.MinConsec is { } minC) obj["min_consec"] = AtLeast(minC, 1, "ball.min_consec");
        if (b.RoiLostFrames is { } roiL) obj["roi_lost_frames"] = AtLeast(roiL, 0, "ball.roi_lost_frames");
        if (b.BlobAssist is { } blob) obj["blob_assist"] = blob;
        if (b.Batch is { } batch) obj["batch"] = Batch(batch);
        return obj;
    }

    private static string? AbsolutePath(string? path, string field)
    {
        if (path is null) return null;
        if (!Path.IsPathFullyQualified(path)) throw Bad($"{field} must be an absolute path.");
        return path;
    }

    private static double Finite(double value, string field) =>
        double.IsFinite(value) ? value : throw Bad($"{field} must be a finite number.");

    private static int AtLeast(int value, int minimum, string field) =>
        value >= minimum ? value : throw Bad($"{field} must be at least {minimum}, got {value}.");

    private static CvHostException Bad(string message) => new(CvHostErrorCodes.BadConfig, message);
}
