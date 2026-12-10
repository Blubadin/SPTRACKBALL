using Sptb.Domain;
using Sptb.Storage.Export;
using Xunit;

namespace Sptb.Storage.Tests;

/// <summary>T16p M1: the export says which camera model a calibration is, with its numbers, and what its 9 matrix values map. Written before the export code (red first).</summary>
public sealed class ExportCalibrationModelTests
{
    private static readonly Guid HomographyId = Guid.Parse("00000000-0000-0000-0000-00000000cb01");
    private static readonly Guid CylinderId = Guid.Parse("00000000-0000-0000-0000-00000000cb02");
    private static readonly Guid InvalidCylinderId = Guid.Parse("00000000-0000-0000-0000-00000000cb03");
    private static readonly double[] Matrix = [0.05, 0.001, -0.5, 0.002, 0.06, -1.25, 0.00001, 0.00002, 1];
    private static readonly string Actor = "tester";

    private static Calibration Make(Guid id, long start, long end, CalibrationModelKind kind, double[] parameters, bool valid = true, double[]? matrix = null) => new()
    {
        Id = id, VideoId = Kit.VideoId, ValidSpan = new FrameSpan(start, end), G1Side = Known.Of(ImageSide.Left),
        Pairs = [new CalibrationPair(new ImagePoint(10.5, 20.25), new PitchPoint(0, 0)), new CalibrationPair(new ImagePoint(1900, 30), new PitchPoint(105, 0))],
        Homography = matrix ?? Matrix, ReprojectionErrorPx = Known.Of(1.5), CheckErrorM = Known.Of(0.25), IsValid = valid, ConfirmedBy = Known.Of("user"),
        ModelKind = kind, ModelParams = parameters,
    };

    private static ExportProjectLite Build()
    {
        var temp = new TempFolder();
        var store = ProjectStore.Create(temp.File("p.sptb"));
        Kit.Seed(store);
        store.SaveCalibration(Make(HomographyId, 0, 99, CalibrationModelKind.Homography, []), Actor);
        store.SaveCalibration(Make(CylinderId, 100, 199, CalibrationModelKind.Cylinder, [1519.2844994, 511.1489756]), Actor);
        store.SaveCalibration(Make(InvalidCylinderId, 200, 299, CalibrationModelKind.Cylinder, [], valid: false, matrix: new double[9]), Actor);
        store.ExportData(ExportKit.Request(temp.File("out")));
        return new ExportProjectLite(temp, store, temp.File("out"));
    }

    private sealed record ExportProjectLite(TempFolder Temp, ProjectStore Store, string Folder) : IDisposable
    {
        public void Dispose()
        {
            Store.Dispose();
            Temp.Dispose();
        }
    }

    private static int RowOf(ReadTable table, Guid id) => Enumerable.Range(0, table.Rows.Count).Single(i => (string?)table.Cell(i, "calibration_id") == id.ToString("D"));

    [Fact]
    public void A_cylinder_calibration_exports_its_kind_its_numbers_and_what_the_matrix_maps()
    {
        using var p = Build();
        var table = CsvReader.Read(Path.Combine(p.Folder, "calibrations.csv"), ExportSchema.Calibrations);
        var row = RowOf(table, CylinderId);
        Assert.Equal("cylinder", table.Cell(row, "model"));
        Assert.Equal("[1519.2844994,511.1489756]", table.Cell(row, "model_params"));
        Assert.Equal("straightened_image_to_pitch", table.Cell(row, "matrix_maps"));
        Assert.Equal(Matrix[0], table.Cell(row, "h00"));
        Assert.Equal(1.0, table.Cell(row, "h22"));
    }

    [Fact]
    public void A_homography_calibration_exports_as_before_with_empty_params_and_the_picture_matrix()
    {
        using var p = Build();
        var table = CsvReader.Read(Path.Combine(p.Folder, "calibrations.csv"), ExportSchema.Calibrations);
        var row = RowOf(table, HomographyId);
        Assert.Equal("homography", table.Cell(row, "model"));
        Assert.Equal("[]", table.Cell(row, "model_params"));
        Assert.Equal("image_to_pitch", table.Cell(row, "matrix_maps"));
        // the columns that existed before keep their names and positions; the two new ones are the last two
        string[] before = ["calibration_id", "video_id", "model", "valid_start_frame", "valid_end_frame", "is_valid", "g1_side"];
        Assert.Equal(before, table.Columns.Take(before.Length));
        Assert.Equal(["model_params", "matrix_maps"], table.Columns.TakeLast(2));
        Assert.Equal(1.0, table.Cell(row, "h22"));
    }

    [Fact]
    public void An_invalid_cylinder_calibration_has_no_matrix_and_still_says_what_it_is()
    {
        using var p = Build();
        var table = CsvReader.Read(Path.Combine(p.Folder, "calibrations.csv"), ExportSchema.Calibrations);
        var row = RowOf(table, InvalidCylinderId);
        Assert.Equal("cylinder", table.Cell(row, "model"));
        Assert.Equal("[]", table.Cell(row, "model_params"));
        Assert.Null(table.Cell(row, "h00"));
        Assert.Equal("NoCalibration", table.Cell(row, "homography_unknown_reason"));
    }

    [Fact]
    public async Task Csv_and_parquet_hold_the_same_calibration_rows_including_the_new_columns()
    {
        using var p = Build();
        var csv = CsvReader.Read(Path.Combine(p.Folder, "calibrations.csv"), ExportSchema.Calibrations);
        var parquet = await ParquetTableReader.ReadAsync(Path.Combine(p.Folder, "calibrations.parquet"));
        Assert.Equal(csv.Columns, parquet.Columns);
        Assert.Equal(3, csv.Rows.Count);
        Assert.Equal(csv.Rows.Count, parquet.Rows.Count);
        for (var r = 0; r < csv.Rows.Count; r++)
        {
            for (var c = 0; c < csv.Columns.Length; c++)
            {
                Assert.True(Equals(csv.Rows[r][c], parquet.Rows[r][c]), $"row {r} column {csv.Columns[c]}: CSV and Parquet differ");
            }
        }
    }

    [Fact]
    public void The_dictionary_says_in_both_languages_what_the_matrix_maps_for_each_model()
    {
        var spec = ExportSchema.Calibrations;
        var maps = spec.Columns.Single(c => c.Name == "matrix_maps");
        Assert.Contains("cylinder", maps.En, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("cylinder", maps.Th, StringComparison.OrdinalIgnoreCase);
        var h = spec.Columns.Single(c => c.Name == "h00");
        Assert.Contains("matrix_maps", h.En);
        Assert.Contains("matrix_maps", h.Th);
        Assert.Contains("cylinder", spec.Columns.Single(c => c.Name == "model").Values);
        Assert.Contains("homography", spec.Columns.Single(c => c.Name == "model").Values);
        Assert.Equal("string", spec.Columns.Single(c => c.Name == "model_params").Type.ToString().ToLowerInvariant());
    }
}
