namespace Sptb.CvHost;

/// <summary>Starts CV runs: <c>python -m sptb_cv run ...</c> in its own Job Object, with JSON Lines progress, stdin cancel and a stall watchdog.</summary>
public static class CvRunner
{
    /// <summary>
    /// Starts the process and returns at once; events go to <paramref name="progress"/> in order, from a background thread (pass a <c>Progress&lt;T&gt;</c>
    /// created on the UI thread to receive them there). Before anything is started the request is checked and the config file is written.
    /// </summary>
    /// <exception cref="CvHostException">The request is wrong, there is no Python, or the process could not be started and put in its job.</exception>
    public static CvRun Start(CvRunRequest request, CvHostOptions? options = null, IProgress<CvEvent>? progress = null) =>
        CvRun.Launch(request, options ?? new CvHostOptions(), progress);

    /// <summary>
    /// Runs to the end. Cancelling <paramref name="cancellationToken"/> asks the CV to stop (it never throws for that): the result is then
    /// <see cref="CvRunOutcomeKind.Cancelled"/> (or <see cref="CvRunOutcomeKind.CancelTimedOut"/> when the process did not obey).
    /// </summary>
    public static async Task<CvRunResult> RunAsync(CvRunRequest request, CvHostOptions? options = null, IProgress<CvEvent>? progress = null, CancellationToken cancellationToken = default)
    {
        var run = Start(request, options, progress);
        await using (run.ConfigureAwait(false))
        {
            using var registration = cancellationToken.Register(run.Cancel);
            return await run.Completion.ConfigureAwait(false);
        }
    }
}
