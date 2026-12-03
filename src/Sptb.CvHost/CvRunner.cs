namespace Sptb.CvHost;

/// <summary>Starts CV runs: <c>python -m sptb_cv run ...</c> in its own Job Object, with JSON Lines progress, stdin cancel and a stall watchdog.</summary>
public static class CvRunner
{
    /// <summary>
    /// Starts the process and returns at once; events go to <paramref name="progress"/> in order, from a background thread (pass a <c>Progress&lt;T&gt;</c>
    /// created on the UI thread to receive them there). Before anything is started the request is checked and the config file is written.
    /// </summary>
    /// <remarks>
    /// <paramref name="progress"/>.<c>Report</c> is called directly on the thread that reads the CV's stdout, one message at a time, so it must return
    /// quickly and must not block (no <c>Dispatcher.Invoke</c>, no waiting on the UI thread, no locks the UI holds): while it runs, no further
    /// message is read and the stall watchdog's clock is not refreshed. Hand the event to the UI asynchronously (<c>Progress&lt;T&gt;</c>, or
    /// <c>Dispatcher.BeginInvoke</c>) and return. An exception it throws is swallowed.
    /// </remarks>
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
