namespace Sptb.CvHost;

/// <summary>
/// Where one CV run keeps its files: <c>%LOCALAPPDATA%\SPTRACKBALL\cv-runs\&lt;projectId&gt;\&lt;runId&gt;\</c> (T15 item 6). The folder is private to the app because
/// the CV checkpoint is a pickle (T13 note), so it must not live in a shared or synced folder. The result folder (<see cref="OutDir"/>, what
/// <c>--out</c> gets) is a sub-folder; the stderr log is outside it (T15 item 2) so it is never part of the imported result.
/// </summary>
public sealed record CvRunLayout
{
    private CvRunLayout(string runDir)
    {
        RunDir = runDir;
    }

    /// <summary>The run folder.</summary>
    public string RunDir { get; }

    /// <summary>The <c>--out</c> folder (cv-io-v1 §1).</summary>
    public string OutDir => Path.Combine(RunDir, "out");

    /// <summary>The <c>--config</c> file (cv-io-v1 §2); written by the host from the request.</summary>
    public string ConfigPath => Path.Combine(RunDir, "config.json");

    /// <summary>The file that receives everything the CV process writes to stderr.</summary>
    public string StderrLogPath => Path.Combine(RunDir, "stderr.log");

    /// <summary>The default root: <c>%LOCALAPPDATA%\SPTRACKBALL\cv-runs</c>.</summary>
    public static string DefaultRoot => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.DoNotVerify),
        "SPTRACKBALL",
        "cv-runs");

    /// <summary>The layout of run <paramref name="runId"/> of project <paramref name="projectId"/> under <paramref name="root"/> (default <see cref="DefaultRoot"/>). Nothing is created.</summary>
    public static CvRunLayout For(Guid projectId, Guid runId, string? root = null)
    {
        if (projectId == Guid.Empty) throw new ArgumentException("The project id must not be empty.", nameof(projectId));
        if (runId == Guid.Empty) throw new ArgumentException("The run id must not be empty.", nameof(runId));
        var resolvedRoot = root ?? DefaultRoot;
        if (!Path.IsPathFullyQualified(resolvedRoot)) throw new ArgumentException("The cv-runs root must be an absolute path.", nameof(root));
        return new CvRunLayout(Path.Combine(resolvedRoot, projectId.ToString("D"), runId.ToString("D")));
    }
}
