namespace Sptb.CvHost;

/// <summary><c>--device</c> of <c>sptb_cv run</c> (cv-io-v1 §1).</summary>
public enum CvDevice
{
    /// <summary>DirectML first, then CPU (F-20).</summary>
    Auto,

    /// <summary>DirectML.</summary>
    Dml,

    /// <summary>CUDA (measurement machines only).</summary>
    Cuda,

    /// <summary>CPU.</summary>
    Cpu,
}

/// <summary>One CV run to start.</summary>
public sealed record CvRunRequest
{
    /// <summary>Absolute path of the video (<c>--video</c>); it must exist.</summary>
    public required string VideoPath { get; init; }

    /// <summary>The whole text of <c>config.json</c> (cv-io-v1 §2). The host writes it to <see cref="CvRunLayout.ConfigPath"/> as UTF-8 without BOM and checks only that it is a JSON object; the CV checks every value.</summary>
    public required string ConfigJson { get; init; }

    /// <summary>Where the run keeps its files. Use <see cref="CvRunLayout.For"/>; to resume, pass the layout of the earlier run.</summary>
    public required CvRunLayout Layout { get; init; }

    /// <summary><c>--device</c>.</summary>
    public CvDevice Device { get; init; } = CvDevice.Auto;

    /// <summary><c>--resume</c>: continue from the checkpoint in <see cref="CvRunLayout.OutDir"/> (the config and device must be the same as before).</summary>
    public bool Resume { get; init; }

    /// <summary>Extra environment variables for the CV process (for example <c>PYTHONPATH</c> for a developer checkout). The rest is inherited, including <c>SPTB_DATA_DIR</c> and <c>SPTB_MODELS_DIR</c>.</summary>
    public IReadOnlyDictionary<string, string>? ExtraEnvironment { get; init; }
}

/// <summary>Settings of the host itself.</summary>
public sealed record CvHostOptions
{
    /// <summary>Interpreter to use; null = <see cref="CvPythonLocator.Resolve()"/>.</summary>
    public string? PythonPath { get; init; }

    /// <summary>No valid message for this long means the process is stuck (cv-io-v1 §4: 30 s).</summary>
    public TimeSpan StallTimeout { get; init; } = TimeSpan.FromSeconds(30);

    /// <summary>After <c>cancel</c> was sent, the process has this long to stop before the whole tree is killed (cv-io-v1 §5: 10 s).</summary>
    public TimeSpan CancelGrace { get; init; } = TimeSpan.FromSeconds(10);
}
