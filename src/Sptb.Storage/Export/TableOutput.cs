using System.Globalization;
using System.Text;
using Parquet;
using Parquet.Schema;
using Sptb.Domain;

namespace Sptb.Storage.Export;

/// <summary>
/// Writes the rows of one table to a CSV file and/or a Parquet file at the same time, from one sequence of calls: <c>Long/Double/Bool/Text/Null</c> once per column in the order of the
/// <see cref="TableSpec"/>, then <see cref="EndRow"/>. The type of every call and the number of columns are checked against the spec, and a column that is never empty refuses a null, so a row that does not match the
/// contract cannot be written. Number formats never depend on the culture of the machine (export-v1 section 3).
/// </summary>
internal sealed class TableOutput : IDisposable
{
    /// <summary>Rows per Parquet row group (memory stays at one group of a table).</summary>
    public const int RowGroupRows = 50_000;

    private static readonly UTF8Encoding Utf8Bom = new(encoderShouldEmitUTF8Identifier: true);

    private readonly TableSpec _spec;
    private readonly StreamWriter? _csv;
    private readonly FileStream? _parquetStream;
    private readonly ParquetWriter? _parquet;
    private readonly DataField[] _fields;
    private readonly Array[]? _buffers;
    private readonly int _capacity;
    private int _col;
    private int _batch;
    private bool _completed;

    public TableOutput(TableSpec spec, string? csvPath, string? parquetPath)
    {
        _spec = spec;
        _capacity = RowGroupRows;
        if (csvPath is not null)
        {
            _csv = new StreamWriter(new FileStream(csvPath, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1 << 16), Utf8Bom, 1 << 16) { NewLine = "\r\n" };
            for (var i = 0; i < spec.Columns.Count; i++)
            {
                if (i > 0) _csv.Write(',');
                _csv.Write(Csv(spec.Columns[i].Name));
            }

            _csv.Write("\r\n");
        }

        _fields = [.. spec.Columns.Select(Field)];
        if (parquetPath is not null)
        {
            _parquetStream = new FileStream(parquetPath, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, 1 << 16);
            _parquet = ParquetWriter.CreateAsync(new ParquetSchema(_fields), _parquetStream).GetAwaiter().GetResult();
            _buffers = [.. spec.Columns.Select(NewBuffer)];
        }
    }

    /// <summary>Rows finished so far.</summary>
    public long RowCount { get; private set; }

    public void Long(long value)
    {
        Expect(ColType.Int64);
        _csv?.WriteNumber(value);
        if (_buffers is not null)
        {
            if (Nullable) ((long?[])_buffers[_col])[_batch] = value;
            else ((long[])_buffers[_col])[_batch] = value;
        }

        Advance();
    }

    public void Double(double value)
    {
        Expect(ColType.Float64);
        if (!double.IsFinite(value)) throw new StorageException(StorageErrorCodes.Corrupt, $"Column {_spec.Name}.{_spec.Columns[_col].Name} got a number that is not finite ({value.ToString(CultureInfo.InvariantCulture)}); the export has no NaN or Infinity.");
        _csv?.WriteNumber(value);
        if (_buffers is not null)
        {
            if (Nullable) ((double?[])_buffers[_col])[_batch] = value;
            else ((double[])_buffers[_col])[_batch] = value;
        }

        Advance();
    }

    public void Bool(bool value)
    {
        Expect(ColType.Bool);
        _csv?.Write(value ? "true" : "false");
        if (_buffers is not null)
        {
            if (Nullable) ((bool?[])_buffers[_col])[_batch] = value;
            else ((bool[])_buffers[_col])[_batch] = value;
        }

        Advance();
    }

    public void Text(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        Expect(ColType.String);
        if (value.Length == 0) throw new StorageException(StorageErrorCodes.Corrupt, $"Column {_spec.Name}.{_spec.Columns[_col].Name} got empty text; an empty cell means null in the export, so a value is never the empty string.");
        _csv?.Write(Csv(value));
        if (_buffers is not null) ((string?[])_buffers[_col])[_batch] = value;
        Advance();
    }

    /// <summary>An empty value (CSV) / a null (Parquet). A column that is never empty refuses it.</summary>
    public void Null()
    {
        var spec = _spec.Columns[_col];
        if (spec.Nullability == ColNullability.Never) throw new InvalidOperationException($"Column {_spec.Name}.{spec.Name} is never empty, but a null was written.");
        if (_buffers is not null)
        {
            switch (spec.Type)
            {
                case ColType.Int64: ((long?[])_buffers[_col])[_batch] = null; break;
                case ColType.Float64: ((double?[])_buffers[_col])[_batch] = null; break;
                case ColType.Bool: ((bool?[])_buffers[_col])[_batch] = null; break;
                default: ((string?[])_buffers[_col])[_batch] = null; break;
            }
        }

        Advance();
    }

    /// <summary>The reason column: the name of the reason, or empty when the value is known.</summary>
    public void Reason(UnknownReason? reason)
    {
        if (reason is { } r) Text(r.ToString());
        else Null();
    }

    /// <summary>
    /// Text a person typed that may have been left empty: null or only white space is written as null (the cell is empty, "not entered"), any other text is written as it is. Use this for every column that holds free text.
    /// <see cref="Text"/> stays strict (it refuses "") as the last guard.
    /// </summary>
    public void FreeText(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) Null();
        else Text(value);
    }

    public void Val(Known<long> value)
    {
        if (value.TryGetValue(out var v)) Long(v);
        else Null();
    }

    public void Val(Known<double> value)
    {
        if (value.TryGetValue(out var v)) Double(v);
        else Null();
    }

    public void Val(Known<string> value)
    {
        if (value.TryGetValue(out var v)) Text(v);
        else Null();
    }

    public void Val(Known<bool> value)
    {
        if (value.TryGetValue(out var v)) Bool(v);
        else Null();
    }

    /// <summary>A value that may be unknown and then its reason column (the layout of every <c>Unk</c> column of the spec).</summary>
    public void Unk(Known<long> value)
    {
        Val(value);
        Reason(value.Reason);
    }

    public void Unk(Known<double> value)
    {
        Val(value);
        Reason(value.Reason);
    }

    public void Unk(Known<string> value)
    {
        Val(value);
        Reason(value.Reason);
    }

    public void Unk(Known<bool> value)
    {
        Val(value);
        Reason(value.Reason);
    }

    /// <summary>The two coordinates of a point (or two empty values) and then the one reason column of the group.</summary>
    public void KnownPoint(Known<PitchPoint> value)
    {
        if (value.TryGetValue(out var p))
        {
            Double(p.X);
            Double(p.Y);
        }
        else
        {
            Null();
            Null();
        }

        Reason(value.Reason);
    }

    /// <summary>Ends the row. The number of values must be the number of columns.</summary>
    public void EndRow()
    {
        if (_col != _spec.Columns.Count) throw new InvalidOperationException($"Table {_spec.Name}: a row has {_col} values but the table has {_spec.Columns.Count} columns.");
        _csv?.Write("\r\n");
        _col = 0;
        _batch++;
        RowCount++;
        if (_batch == _capacity) FlushGroup();
    }

    /// <summary>Writes what is left and closes both files. Call once, after the last row.</summary>
    public void Complete()
    {
        if (_completed) return;
        if (_col != 0) throw new InvalidOperationException($"Table {_spec.Name}: Complete was called inside a row.");
        if (_batch > 0) FlushGroup();
        _completed = true;
        _csv?.Flush();
        _csv?.Dispose();
        if (_parquet is not null)
        {
            _parquet.DisposeAsync().AsTask().GetAwaiter().GetResult();
            _parquetStream!.Flush(flushToDisk: false);
            _parquetStream.Dispose();
        }
    }

    public void Dispose()
    {
        if (_completed) return;
        _completed = true;
        _csv?.Dispose();
        if (_parquet is not null)
        {
            try
            {
                _parquet.DisposeAsync().AsTask().GetAwaiter().GetResult();
            }
            catch (Exception error) when (error is IOException or InvalidOperationException or ParquetException)
            {
                // The temp folder is deleted by the caller; the file is not needed any more.
            }

            _parquetStream?.Dispose();
        }
    }

    /// <summary>One CSV field per RFC 4180: quoted when it holds a comma, a quote or a line break; quotes are doubled.</summary>
    internal static string Csv(string value)
    {
        if (value.AsSpan().IndexOfAny(",\"\r\n") < 0) return value;
        return "\"" + value.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"";
    }

    private bool Nullable => _spec.Columns[_col].Nullability != ColNullability.Never;

    private void Expect(ColType type)
    {
        if (_col >= _spec.Columns.Count) throw new InvalidOperationException($"Table {_spec.Name}: more values than columns.");
        var spec = _spec.Columns[_col];
        if (spec.Type != type) throw new InvalidOperationException($"Column {_spec.Name}.{spec.Name} is {spec.TypeName}, but a {type} value was written.");
    }

    private void Advance()
    {
        _col++;
        if (_col < _spec.Columns.Count) _csv?.Write(',');
    }

    private void FlushGroup()
    {
        if (_parquet is null || _buffers is null) return;
        using var group = _parquet.CreateRowGroup();
        for (var i = 0; i < _fields.Length; i++)
        {
            var field = _fields[i];
            var nullable = _spec.Columns[i].Nullability != ColNullability.Never;
            switch (_spec.Columns[i].Type)
            {
                case ColType.Int64 when nullable:
                    group.WriteAsync<long>(field, new ReadOnlyMemory<long?>((long?[])_buffers[i], 0, _batch)).GetAwaiter().GetResult();
                    break;
                case ColType.Int64:
                    group.WriteAsync<long>(field, new ReadOnlyMemory<long>((long[])_buffers[i], 0, _batch)).GetAwaiter().GetResult();
                    break;
                case ColType.Float64 when nullable:
                    group.WriteAsync<double>(field, new ReadOnlyMemory<double?>((double?[])_buffers[i], 0, _batch)).GetAwaiter().GetResult();
                    break;
                case ColType.Float64:
                    group.WriteAsync<double>(field, new ReadOnlyMemory<double>((double[])_buffers[i], 0, _batch)).GetAwaiter().GetResult();
                    break;
                case ColType.Bool when nullable:
                    group.WriteAsync<bool>(field, new ReadOnlyMemory<bool?>((bool?[])_buffers[i], 0, _batch)).GetAwaiter().GetResult();
                    break;
                case ColType.Bool:
                    group.WriteAsync<bool>(field, new ReadOnlyMemory<bool>((bool[])_buffers[i], 0, _batch)).GetAwaiter().GetResult();
                    break;
                default:
                    group.WriteAsync(field, (IReadOnlyCollection<string>)new ArraySegment<string?>((string?[])_buffers[i], 0, _batch)!).GetAwaiter().GetResult();
                    break;
            }
        }

        _batch = 0;
    }

    private static DataField Field(ColumnSpec column)
    {
        var nullable = column.Nullability != ColNullability.Never;
        return column.Type switch
        {
            ColType.Int64 => nullable ? new DataField<long?>(column.Name) : new DataField<long>(column.Name),
            ColType.Float64 => nullable ? new DataField<double?>(column.Name) : new DataField<double>(column.Name),
            ColType.Bool => nullable ? new DataField<bool?>(column.Name) : new DataField<bool>(column.Name),
            _ => new DataField(column.Name, typeof(string), isNullable: nullable),
        };
    }

    private Array NewBuffer(ColumnSpec column)
    {
        var nullable = column.Nullability != ColNullability.Never;
        return column.Type switch
        {
            ColType.Int64 => nullable ? new long?[_capacity] : new long[_capacity],
            ColType.Float64 => nullable ? new double?[_capacity] : new double[_capacity],
            ColType.Bool => nullable ? new bool?[_capacity] : new bool[_capacity],
            _ => new string?[_capacity],
        };
    }
}

/// <summary>Number writers that never use the culture of the machine and never allocate.</summary>
internal static class CsvNumberWriter
{
    public static void WriteNumber(this StreamWriter writer, long value)
    {
        Span<char> buffer = stackalloc char[24];
        value.TryFormat(buffer, out var written, default, CultureInfo.InvariantCulture);
        writer.Write(buffer[..written]);
    }

    /// <summary>The shortest text that reads back as the same double (so CSV and Parquet hold the same number).</summary>
    public static void WriteNumber(this StreamWriter writer, double value)
    {
        Span<char> buffer = stackalloc char[32];
        value.TryFormat(buffer, out var written, default, CultureInfo.InvariantCulture);
        writer.Write(buffer[..written]);
    }
}
