// Adapted from SportScout v2 tests/SportScout.Design.Tests/Sta.cs (read-only reference, C:\dev\SportScout); namespace changed, async entry added.
using System.Windows;
using System.Windows.Threading;

namespace Sptb.Desktop.Tests;

/// <summary>
/// One long-lived STA thread with a WPF <see cref="Application"/> and a dispatcher; every WPF test runs on it (xunit runs tests on thread-pool MTA threads, and WPF allows one
/// <see cref="Application"/> per AppDomain). Calls are serialized, which also keeps the tests independent of each other.
/// </summary>
internal static class Sta
{
    private static readonly Lazy<Dispatcher> Pump = new(Start);

    public static Dispatcher Dispatcher => Pump.Value;

    public static T Run<T>(Func<T> work) => Pump.Value.Invoke(work);

    public static void Run(Action work) => Pump.Value.Invoke(work);

    /// <summary>Runs async work on the STA thread; awaits inside it resume on the dispatcher.</summary>
    public static Task RunAsync(Func<Task> work) => Pump.Value.InvokeAsync(work).Task.Unwrap();

    public static Task<T> RunAsync<T>(Func<Task<T>> work) => Pump.Value.InvokeAsync(work).Task.Unwrap();

    /// <summary>Lets every queued dispatcher operation of normal priority run (call it on the STA thread inside <see cref="RunAsync(Func{Task})"/>).</summary>
    public static async Task DrainAsync()
    {
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
    }

    private static Dispatcher Start()
    {
        Dispatcher? dispatcher = null;
        using var ready = new ManualResetEventSlim();
        var thread = new Thread(() =>
        {
            _ = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            dispatcher = Dispatcher.CurrentDispatcher;
            ready.Set();
            Dispatcher.Run();
        })
        {
            IsBackground = true,
            Name = "WPF-STA-tests",
        };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        ready.Wait();
        return dispatcher!;
    }
}
