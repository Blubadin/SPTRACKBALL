using System.IO;
using System.Windows;
using SpTrackBall.Spikes.T04.Common;

namespace SpTrackBall.Spikes.T04.MediaFoundation;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        bool autoBench = e.Args.Contains("--benchmark", StringComparer.OrdinalIgnoreCase);
        bool diagMode = e.Args.Contains("--diag", StringComparer.OrdinalIgnoreCase);
        string? reportPath = null;
        string? screenshotPath = null;
        for (int i = 0; i < e.Args.Length - 1; i++)
        {
            if (e.Args[i].Equals("--report", StringComparison.OrdinalIgnoreCase))
            {
                reportPath = e.Args[i + 1];
            }
            else if (e.Args[i].Equals("--screenshot", StringComparison.OrdinalIgnoreCase))
            {
                screenshotPath = e.Args[i + 1];
            }
        }

        if (autoBench && screenshotPath == null)
        {
            screenshotPath = Path.Combine(BenchmarkHarness.GetReportsDir(), "mf-overlay-screenshot.png");
        }

        var backend = new MediaFoundationPlayerBackend();
        var win = new SpikePlayerWindow(backend, autoBench, reportPath, screenshotPath, diagMode: diagMode);
        MainWindow = win;
        win.Show();
    }
}
