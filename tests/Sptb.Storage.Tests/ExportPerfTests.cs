#pragma warning disable CA2100 // test only: the SQL text is built from column names read from this project's own schema, never from input
using System.Diagnostics;
using System.Globalization;
using Microsoft.Data.Sqlite;
using Parquet;
using Sptb.Domain;
using Xunit;
using Xunit.Abstractions;

namespace Sptb.Storage.Tests;

/// <summary>
/// T23 acceptance 9: a whole match (22 tracks of 81,000 points = 1,782,000 track points, 3,000 events, a ball track) exported to CSV, Parquet and Sportscode in at most 60 seconds with at most 1 GiB of memory. The test runs alone, and it
/// prints the real numbers together with the machine load (CPU of every process during the run), because the numbers mean little without it.
/// </summary>
[Collection("Perf")]
[Trait("Category", "Perf")]
public sealed class ExportPerfTests(ITestOutputHelper output)
{
    private const int Tracks = 22;
    private const int PointsPerTrack = 81_000;
    private const int EventCount = 3_000;
    private const double BoundSeconds = 60;
    private const long BoundBytes = 1L << 30;

    private static double AllProcessCpuSeconds()
    {
        double total = 0;
        foreach (var p in Process.GetProcesses())
        {
            try
            {
                total += p.TotalProcessorTime.TotalSeconds;
            }
            catch (Exception error) when (error is InvalidOperationException or System.ComponentModel.Win32Exception or NotSupportedException)
            {
                // a process we may not read (system process, or one that has just ended)
            }
            finally
            {
                p.Dispose();
            }
        }

        return total;
    }

    private static string[] Columns(SqliteConnection c, string table)
    {
        using var command = c.CreateCommand();
        command.CommandText = $"select name from pragma_table_info('{table}') order by cid";
        using var reader = command.ExecuteReader();
        var names = new List<string>();
        while (reader.Read()) names.Add(reader.GetString(0));
        return [.. names];
    }

    [Fact]
    public async Task A_whole_match_of_22_tracks_and_3000_events_exports_in_at_most_60_seconds_and_1_GiB()
    {
        using var temp = new TempFolder();
        var path = temp.File("match.sptb");
        var big = VideoId.Parse(new string('e', 64));
        const long frames = 90_000;
        var oldTrackIds = new List<string>();
        using (var store = ProjectStore.Create(path))
        {
            Kit.Seed(store);
            var verified = Kit.Verified(id: big, frameCount: frames, decoded: frames);
            store.BindVideo(verified, @"C:\video\big.mp4", Kit.Actor);
            store.CreateEvent(Kit.Create(Kit.Event(Guid.NewGuid(), Guid.NewGuid(), 100) with { VideoId = big, Location = Known.Of(new PitchPoint(52.5, 34)), LocationSource = Known.Of(Source.Human) }));
            var run = new CvRunBuilder
            {
                VideoId = big.Hex,
                IndexFrameCount = frames,
                DecodedFrameCount = frames,
                FramesEnd = frames - 1,
                Tracks = [.. CvRunBuilder.Walk(1, 0, PointsPerTrack - 1, 100, 200)],
                Teams = [new TeamRow(1, "player", "a")],
                Ball = [.. Enumerable.Range(0, PointsPerTrack).Select(f => new BallRow(f, f % 7 == 0 ? "not_visible" : "visible", f % 7 == 0 ? null : 500 + (f % 1000), f % 7 == 0 ? null : 300))],
                RowsPerPart = 30_000,
            };
            await store.ImportCvRunAsync(verified, await run.WriteAsync(temp.File("run")), new CvTeamMapping(Known.Of(Kit.Home), Known.Of(Kit.Away)), Kit.Actor);
            oldTrackIds.Add(store.ListTracks(big).Single().Id.ToString("D"));
        }

        // Grow the project with SQL copies of the one real track and the one real event (importing 1.8 million rows through the CV importer would only measure the importer).
        using (var raw = new SqliteConnection($"Data Source={path};Pooling=False"))
        {
            raw.Open();
            using var tx = raw.BeginTransaction();
            var trackColumns = Columns(raw, "tracks");
            var pointColumns = Columns(raw, "track_points");
            var eventColumns = Columns(raw, "events");
            for (var i = 2; i <= Tracks; i++)
            {
                var id = Guid.NewGuid().ToString("D");
                string Pick(string c) => c switch { "id" => "$new", "cv_track_id" => "$cv", _ => c };
                using (var insert = raw.CreateCommand())
                {
                    insert.Transaction = tx;
                    insert.CommandText = $"insert into tracks ({string.Join(", ", trackColumns)}) select {string.Join(", ", trackColumns.Select(Pick))} from tracks where id = $old";
                    insert.Parameters.AddWithValue("$new", id);
                    insert.Parameters.AddWithValue("$cv", 1000 + i);
                    insert.Parameters.AddWithValue("$old", oldTrackIds[0]);
                    Assert.Equal(1, insert.ExecuteNonQuery());
                }

                using var points = raw.CreateCommand();
                points.Transaction = tx;
                points.CommandText = $"insert into track_points ({string.Join(", ", pointColumns)}) select {string.Join(", ", pointColumns.Select(c => c == "track_id" ? "$new" : c))} from track_points where track_id = $old";
                points.Parameters.AddWithValue("$new", id);
                points.Parameters.AddWithValue("$old", oldTrackIds[0]);
                Assert.Equal(PointsPerTrack, points.ExecuteNonQuery());
            }

            for (var i = 1; i < EventCount; i++)
            {
                using var insert = raw.CreateCommand();
                insert.Transaction = tx;
                insert.CommandText = $"insert into events ({string.Join(", ", eventColumns)}) select {string.Join(", ", eventColumns.Select(c => c switch { "id" => "$new", "command_id" => "$cmd", "span_start" => "$at", "span_end" => "$at", _ => c }))} from events where video_id = $video limit 1";
                insert.Parameters.AddWithValue("$new", Guid.NewGuid().ToString("D"));
                insert.Parameters.AddWithValue("$cmd", Guid.NewGuid().ToString("D"));
                insert.Parameters.AddWithValue("$at", 100 + (i * 25L));
                insert.Parameters.AddWithValue("$video", big.Hex);
                Assert.Equal(1, insert.ExecuteNonQuery());
            }

            tx.Commit();
        }

        using var match = ProjectStore.Open(path);
        Assert.Equal(Tracks, match.ListTracks(big).Count);
        Assert.Equal(EventCount, match.ListEvents(Kit.MatchId).Count);

        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        var process = Process.GetCurrentProcess();
        process.Refresh();
        var baselineBytes = process.WorkingSet64;
        long peakBytes = baselineBytes;
        using var stop = new CancellationTokenSource();
        var sampler = Task.Run(async () =>
        {
            while (!stop.IsCancellationRequested)
            {
                using var p = Process.GetCurrentProcess();
                peakBytes = Math.Max(peakBytes, p.WorkingSet64);
                try
                {
                    await Task.Delay(50, stop.Token);
                }
                catch (OperationCanceledException)
                {
                    break;
                }
            }
        });

        var cpuAllBefore = AllProcessCpuSeconds();
        var cpuSelfBefore = process.TotalProcessorTime.TotalSeconds;
        var clock = Stopwatch.StartNew();
        var result = match.ExportData(ExportKit.Request(temp.File("out")));
        clock.Stop();
        var cpuAll = AllProcessCpuSeconds() - cpuAllBefore;
        var cpuSelf = process.TotalProcessorTime.TotalSeconds - cpuSelfBefore;
        await stop.CancelAsync();
        await sampler;
        process.Refresh();

        var wall = clock.Elapsed.TotalSeconds;
        var cores = Environment.ProcessorCount;
        var folder = temp.File("out");
        long sizeCsv = result.Files.Where(f => f.Format == "csv").Sum(f => f.Bytes);
        long sizeParquet = result.Files.Where(f => f.Format == "parquet").Sum(f => f.Bytes);
        output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"export of {Tracks} tracks x {PointsPerTrack} points + {EventCount} events (CSV + Parquet + Sportscode): {wall:0.0} s wall"));
        output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"memory: working set {baselineBytes / 1048576.0:0} MiB before, {peakBytes / 1048576.0:0} MiB peak while exporting (+{(peakBytes - baselineBytes) / 1048576.0:0} MiB); process peak since start {process.PeakWorkingSet64 / 1048576.0:0} MiB"));
        output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"machine load: {cores} logical cores; this process used {cpuSelf:0.0} s CPU; all processes together used {cpuAll:0.0} s CPU in {wall:0.0} s = {cpuAll / wall / cores * 100:0}% of the machine"));
        output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"files: {result.Files.Count}; CSV {sizeCsv / 1048576.0:0} MiB, Parquet {sizeParquet / 1048576.0:0} MiB"));
        foreach (var f in result.Files.Where(f => f.Rows > 100_000)) output.WriteLine($"  {f.Name}: {f.Rows} rows, {f.Bytes / 1048576.0:0.0} MiB");

        Assert.Equal((long)Tracks * PointsPerTrack, result.Files.Single(f => f.Name == "track_points.csv").Rows);
        Assert.Equal((long)Tracks * PointsPerTrack, result.Files.Single(f => f.Name == "track_points.parquet").Rows);
        Assert.Equal((long)Tracks * PointsPerTrack + 1, File.ReadLines(Path.Combine(folder, "track_points.csv")).LongCount());
        await using (var parquet = await ParquetReader.CreateAsync(Path.Combine(folder, "track_points.parquet")))
        {
            Assert.Equal((long)Tracks * PointsPerTrack, Enumerable.Range(0, parquet.RowGroupCount).Sum(g => parquet.OpenRowGroupReader(g).RowCount));
        }

        Assert.Equal(EventCount, result.Files.Single(f => f.Name == "events.csv").Rows);
        Assert.True(wall <= BoundSeconds, $"the export took {wall:0.0} s, the bound is {BoundSeconds} s");
        Assert.True(peakBytes <= BoundBytes, $"the working set peaked at {peakBytes / 1048576.0:0} MiB, the bound is 1024 MiB");
    }
}
