using Sptb.CvHost;
using Sptb.Domain;
using Sptb.Storage;

namespace Sptb.Desktop.Review;

/// <summary>Handle to one active CV process run (wrappable for tests).</summary>
public interface ICvRunHandle : IAsyncDisposable
{
    /// <summary>Gets the folder layout of this run.</summary>
    CvRunLayout Layout { get; }

    /// <summary>Gets the OS process id of the started process.</summary>
    int ProcessId { get; }

    /// <summary>Gets the completion task of the run.</summary>
    Task<CvRunResult> Completion { get; }

    /// <summary>Requests graceful cancellation (<c>cancel</c> on stdin).</summary>
    void Cancel();
}

/// <summary>Starts CV runs and imports completed or cancelled results into <see cref="ProjectStore"/>.</summary>
public interface ICvRunService
{
    /// <summary>Starts a CV process and returns its handle immediately.</summary>
    ICvRunHandle Start(CvRunRequest request, IProgress<CvEvent>? progress = null);

    /// <summary>Imports a finished (completed or cancelled) CV run into <paramref name="store"/> off the calling thread.</summary>
    Task<CvImportOutcome> ImportAsync(ProjectStore store, VerifiedVideo video, CvRunResult run, CvTeamMapping mapping, string actor, CancellationToken cancellationToken = default);
}

/// <summary>Real <see cref="ICvRunService"/> backed by <see cref="CvRunner"/> and <see cref="CvImporter"/>.</summary>
public sealed class CvHostRunService : ICvRunService
{
    /// <summary>Optional environment variable providing a developer <c>PYTHONPATH</c> (e.g. <c>C:\SPTRACKBALL\cv\src</c>) for <c>sptb_cv</c>.</summary>
    public const string PythonPathEnvironmentVariable = "SPTB_CV_PYTHONPATH";

    private readonly CvHostOptions? _options;
    private readonly IReadOnlyDictionary<string, string>? _defaultExtraEnvironment;

    /// <summary>Creates the service.</summary>
    public CvHostRunService(CvHostOptions? options = null, IReadOnlyDictionary<string, string>? defaultExtraEnvironment = null)
    {
        _options = options;
        _defaultExtraEnvironment = defaultExtraEnvironment;
    }

    /// <inheritdoc/>
    public ICvRunHandle Start(CvRunRequest request, IProgress<CvEvent>? progress = null)
    {
        ArgumentNullException.ThrowIfNull(request);
        var effective = WithExtraEnvironment(request);
        return new CvRunHandle(CvRunner.Start(effective, _options, progress));
    }

    /// <inheritdoc/>
    public Task<CvImportOutcome> ImportAsync(ProjectStore store, VerifiedVideo video, CvRunResult run, CvTeamMapping mapping, string actor, CancellationToken cancellationToken = default) =>
        CvImporter.ImportAsync(store, video, run, mapping, actor, cancellationToken);

    private CvRunRequest WithExtraEnvironment(CvRunRequest request)
    {
        Dictionary<string, string>? merged = null;
        if (_defaultExtraEnvironment is { Count: > 0 })
        {
            merged = new Dictionary<string, string>(_defaultExtraEnvironment, StringComparer.Ordinal);
        }

        if (request.ExtraEnvironment is { Count: > 0 })
        {
            merged ??= new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var (key, value) in request.ExtraEnvironment)
            {
                merged[key] = value;
            }
        }

        if ((merged is null || !merged.ContainsKey("PYTHONPATH"))
            && Environment.GetEnvironmentVariable(PythonPathEnvironmentVariable) is { Length: > 0 } devPythonPath)
        {
            merged ??= new Dictionary<string, string>(StringComparer.Ordinal);
            merged["PYTHONPATH"] = devPythonPath;
        }

        return merged is null ? request : request with { ExtraEnvironment = merged };
    }

    private sealed class CvRunHandle(Sptb.CvHost.CvRun inner) : ICvRunHandle
    {
        public CvRunLayout Layout => inner.Layout;

        public int ProcessId => inner.ProcessId;

        public Task<CvRunResult> Completion => inner.Completion;

        public void Cancel() => inner.Cancel();

        public ValueTask DisposeAsync() => inner.DisposeAsync();
    }
}
