using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;

namespace SpTrackBall.Spikes.T04.Common;

public sealed class ProcessMetricsSampler : IDisposable
{
    private readonly Process _process = Process.GetCurrentProcess();
    private readonly List<double> _cpuSamples = new();
    private readonly List<double> _workingSetMb = new();
    private readonly List<double> _privateMb = new();
    private readonly List<double> _gpu3DSamples = new();
    private readonly List<double> _gpuDecodeSamples = new();
    private TimeSpan _lastCpuTime;
    private long _lastWallTicks;

    public ProcessMetricsSampler()
    {
        _process.Refresh();
        _lastCpuTime = _process.TotalProcessorTime;
        _lastWallTicks = Stopwatch.GetTimestamp();
    }

    public void SampleCpuAndMemory()
    {
        _process.Refresh();
        long nowTicks = Stopwatch.GetTimestamp();
        TimeSpan nowCpu = _process.TotalProcessorTime;

        double wallSec = (nowTicks - _lastWallTicks) / (double)Stopwatch.Frequency;
        if (wallSec > 0.05)
        {
            double cpuSec = (nowCpu - _lastCpuTime).TotalSeconds;
            double cpuPct = (cpuSec / (wallSec * Environment.ProcessorCount)) * 100.0;
            _cpuSamples.Add(Math.Clamp(cpuPct, 0.0, 100.0));
            _lastCpuTime = nowCpu;
            _lastWallTicks = nowTicks;
        }

        _workingSetMb.Add(_process.WorkingSet64 / (1024.0 * 1024.0));
        _privateMb.Add(_process.PrivateMemorySize64 / (1024.0 * 1024.0));
    }

    /// <summary>
    /// Samples GPU Engine Utilization Percentage for the current process PID via Windows typeperf PDH counters.
    /// Runs asynchronously outside the WPF UI thread so playback isn't stalled.
    /// </summary>
    public async Task<(double gpu3D, double gpuDecode, string method)> SampleGpuOnceAsync(CancellationToken ct = default)
    {
        try
        {
            int pid = _process.Id;
            var psi = new ProcessStartInfo
            {
                FileName = "typeperf.exe",
                Arguments = @"""\GPU Engine(*)\Utilization Percentage"" -sc 1",
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true
            };

            using var p = Process.Start(psi);
            if (p == null)
            {
                return (0, 0, "NOT RUN (failed to start typeperf)");
            }

            string output = await p.StandardOutput.ReadToEndAsync(ct);
            await p.WaitForExitAsync(ct);

            var lines = output.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            // PDH CSV has header line starting with "(PDH-CSV" and sample line(s)
            string? headerLine = null;
            string? dataLine = null;
            foreach (string line in lines)
            {
                if (line.StartsWith("\"(PDH-CSV", StringComparison.Ordinal))
                {
                    headerLine = line;
                }
                else if (headerLine != null && line.StartsWith("\"", StringComparison.Ordinal))
                {
                    dataLine = line;
                    break;
                }
            }

            if (headerLine == null || dataLine == null)
            {
                return (0, 0, "PDH GPU Engine counters returned no PID instances (0% or software render)");
            }

            string[] headers = ParseCsvRow(headerLine);
            string[] values = ParseCsvRow(dataLine);
            double sum3D = 0;
            double sumDecode = 0;

            string pidToken = $"pid_{pid}_";
            int matchedColumns = 0;
            for (int i = 1; i < Math.Min(headers.Length, values.Length); i++)
            {
                if (!headers[i].Contains(pidToken, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }
                matchedColumns++;
                if (!double.TryParse(values[i], NumberStyles.Float, CultureInfo.InvariantCulture, out double v))
                {
                    continue;
                }

                if (headers[i].Contains("engtype_3D", StringComparison.OrdinalIgnoreCase) ||
                    headers[i].Contains("engtype_Copy", StringComparison.OrdinalIgnoreCase))
                {
                    sum3D += v;
                }
                else if (headers[i].Contains("VideoDecode", StringComparison.OrdinalIgnoreCase) ||
                         headers[i].Contains("Video Decode", StringComparison.OrdinalIgnoreCase))
                {
                    sumDecode += v;
                }
            }

            _gpu3DSamples.Add(sum3D);
            _gpuDecodeSamples.Add(sumDecode);
            string detail = matchedColumns > 0
                ? $"Windows PDH GPU Engine (typeperf, {matchedColumns} PID engines)"
                : "Windows PDH GPU Engine (0 PID engines active -> SW decode / DWM-only render)";
            return (sum3D, sumDecode, detail);
        }
        catch (Exception ex)
        {
            return (0, 0, $"PDH error: {ex.Message}");
        }
    }

    public (
        double avgCpu, double peakCpu,
        double avgWsMb, double peakWsMb,
        double avgPrivMb,
        double avgGpu3D, double avgGpuDec, double peakGpu) Summarize()
    {
        static double Avg(List<double> xs) => xs.Count == 0 ? 0 : xs.Average();
        static double Max(List<double> xs) => xs.Count == 0 ? 0 : xs.Max();

        double peakGpu = 0;
        for (int i = 0; i < Math.Min(_gpu3DSamples.Count, _gpuDecodeSamples.Count); i++)
        {
            peakGpu = Math.Max(peakGpu, _gpu3DSamples[i] + _gpuDecodeSamples[i]);
        }

        return (
            Avg(_cpuSamples), Max(_cpuSamples),
            Avg(_workingSetMb), Max(_workingSetMb),
            Avg(_privateMb),
            Avg(_gpu3DSamples), Avg(_gpuDecodeSamples), peakGpu);
    }

    private static string[] ParseCsvRow(string line)
    {
        var result = new List<string>();
        int idx = 0;
        while (idx < line.Length)
        {
            if (line[idx] == '"')
            {
                int end = line.IndexOf('"', idx + 1);
                if (end < 0)
                {
                    result.Add(line[(idx + 1)..]);
                    break;
                }
                result.Add(line.Substring(idx + 1, end - idx - 1));
                idx = end + 1;
                if (idx < line.Length && line[idx] == ',') idx++;
            }
            else
            {
                int comma = line.IndexOf(',', idx);
                if (comma < 0)
                {
                    result.Add(line[idx..]);
                    break;
                }
                result.Add(line.Substring(idx, comma - idx));
                idx = comma + 1;
            }
        }
        return result.ToArray();
    }

    public void Dispose()
    {
        _process.Dispose();
    }
}
