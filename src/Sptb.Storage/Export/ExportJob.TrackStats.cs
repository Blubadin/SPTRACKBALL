using System.Globalization;
using Sptb.Domain;
using Sptb.Storage.Export;
using Sptb.Storage.Sqlite;

namespace Sptb.Storage;

public sealed partial class ProjectStore
{
    private sealed partial class ExportJob
    {
        /// <summary>What the statistics library calculated from this export's own read transaction; null when the export did not ask for the three tables (then the files are exactly those of v1.0).</summary>
        private TrackStatsExportData? _trackStats;

        private long TrackStatsRows() => _trackStats is null ? 0 : _trackStats.Subjects.Count + _trackStats.Teams.Count + _trackStats.Shapes.Count;

        /// <summary>Reads the statistics input in the export transaction, lets the caller's function calculate, and checks what came back fits the tables.</summary>
        private void ReadTrackStats()
        {
            if (_request.TrackStats is not { } request) return;
            _ct.ThrowIfCancellationRequested();
            var source = ReadTrackStatsSource(_c, _t, _request.MatchId);
            _ct.ThrowIfCancellationRequested();
            var data = request.Compute(source) ?? throw new StorageException(StorageErrorCodes.Corrupt, "The track statistics function returned nothing.");
            _ct.ThrowIfCancellationRequested();
            if (string.IsNullOrWhiteSpace(data.EngineName) || string.IsNullOrWhiteSpace(data.EngineVersion))
                throw new StorageException(StorageErrorCodes.Corrupt, "The track statistics result does not name its engine and version.");
            foreach (var m in data.Subjects.Select(s => s.Metrics).Concat(data.Teams.Select(t => t.Metrics)))
            {
                if (m.ZoneMetres.Count != TrackStatsExportConstants.ZoneCount)
                    throw new StorageException(StorageErrorCodes.Corrupt, string.Create(CultureInfo.InvariantCulture, $"The track statistics tables have {TrackStatsExportConstants.ZoneCount} speed zones; a row has {m.ZoneMetres.Count}."));
            }

            _trackStats = data;
        }

        private void WriteTrackStats()
        {
            if (_trackStats is not { } data) return;
            WriteTrackStatsSubjects(data);
            WriteTrackStatsTeams(data);
            WriteTeamShape(data);
        }

        private void WriteTrackStatsSubjects(TrackStatsExportData data)
        {
            var spec = ExportSchema.TrackStatsSubjects;
            using var o = Open(spec);
            foreach (var row in data.Subjects)
            {
                o.Text(row.Scope);
                o.Unk(row.HalfIndex);
                o.Unk(TextOf(row.TeamId));
                o.Unk(Map(row.TeamId, SideText));
                o.Unk(TextOf(row.PlayerId));
                o.Text(string.Join(';', row.TrackIds.Select(Sql.Id)));
                o.Unk(row.Role);
                WriteMetrics(o, row.Metrics);
                o.EndRow();
                RowDone(spec.Name);
            }

            Finish(spec, o);
        }

        private void WriteTrackStatsTeams(TrackStatsExportData data)
        {
            var spec = ExportSchema.TrackStatsTeams;
            using var o = Open(spec);
            foreach (var row in data.Teams)
            {
                o.Text(row.Scope);
                o.Unk(row.HalfIndex);
                o.Unk(TextOf(row.TeamId));
                o.Unk(Map(row.TeamId, SideText));
                o.Long(row.SubjectCount);
                WriteMetrics(o, row.Metrics);
                o.EndRow();
                RowDone(spec.Name);
            }

            Finish(spec, o);
        }

        private static void WriteMetrics(TableOutput o, TrackStatsMetricsRow m)
        {
            o.Double(m.ObservedSeconds);
            o.Long(m.ObservedFrames);
            o.Long(m.PointsGiven);
            o.Long(m.PointsDropped);
            o.Unk(m.WindowFrames);
            o.Unk(m.FractionOfWindow);
            o.Long(m.SpannedFrames);
            o.Unk(m.FractionOfSpan);
            o.Unk(m.TotalDistanceMetres);
            foreach (var zone in m.ZoneMetres) o.Unk(zone);
            o.Unk(m.MaxSpeedKmh);
            o.Unk(m.MeanSpeedKmh);
            o.Unk(m.Sprints);
            o.Double(m.StepSeconds);
            o.Double(m.NoSpeedSeconds);
            o.Double(m.HeldEdgeSeconds);
            o.Double(m.DistanceBelowStationaryMetres);
            o.Double(m.ZoneDeadbandKmh);
        }

        private void WriteTeamShape(TrackStatsExportData data)
        {
            var spec = ExportSchema.TeamShape;
            using var o = Open(spec);
            foreach (var row in data.Shapes)
            {
                o.Text(Sql.Id(row.TeamId));
                o.Text(SideText(row.TeamId));
                o.Text(row.VideoId.Hex);
                o.Long(row.Frame);
                o.Double(row.Seconds);
                o.Unk(row.HalfIndex);
                o.Long(row.PlayersUsed);
                o.Unk(row.WidthMetres);
                o.Unk(row.LengthMetres);
                o.Unk(row.HullAreaSquareMetres);
                o.Unk(row.DefensiveLineHeightMetres);
                o.Unk(row.LineMeansXJson);
                o.Unk(row.LineSpacingsJson);
                o.EndRow();
                RowDone(spec.Name);
            }

            Finish(spec, o);
        }
    }
}
