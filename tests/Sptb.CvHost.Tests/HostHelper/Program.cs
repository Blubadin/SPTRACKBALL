// Test-only child of the T15 kill test.
//   HostHelper <python.exe> <fake-cv-dir> <run-root>
// Starts the fake CV (scenario hang_child, which starts a grandchild) through CvRunner, waits for "started", prints "READY <cv pid> <out dir>"
// and then waits forever: the parent test kills this process from outside and checks that the whole python tree is gone.
using Sptb.CvHost;

if (args.Length != 3)
{
    Console.Out.WriteLine("FAILED usage");
    return 1;
}

var root = args[2];
var video = Path.Combine(root, "video.mp4");
Directory.CreateDirectory(root);
File.WriteAllBytes(video, [1, 2, 3]);
var started = new ManualResetEventSlim();
var request = new CvRunRequest
{
    VideoPath = video,
    ConfigJson = "{\"contract\":\"cv-io-v1\"}",
    Layout = CvRunLayout.For(Guid.NewGuid(), Guid.NewGuid(), root),
    Device = CvDevice.Cpu,
    ExtraEnvironment = new Dictionary<string, string>
    {
        ["PYTHONPATH"] = args[1],
        ["SPTB_FAKE_SCENARIO"] = "hang_child",
    },
};
var run = CvRunner.Start(request, new CvHostOptions { PythonPath = args[0] }, new Progress(started));
if (!started.Wait(TimeSpan.FromSeconds(60)))
{
    Console.Out.WriteLine("FAILED no started message");
    return 1;
}

Console.Out.WriteLine($"READY {run.ProcessId} {run.Layout.OutDir}");
Console.Out.Flush();
Thread.Sleep(Timeout.Infinite);
return 0;

internal sealed class Progress(ManualResetEventSlim started) : IProgress<CvEvent>
{
    public void Report(CvEvent value)
    {
        if (value is CvStarted)
        {
            started.Set();
        }
    }
}
