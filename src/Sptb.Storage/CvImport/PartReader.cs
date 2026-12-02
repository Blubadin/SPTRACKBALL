using Parquet;
using Parquet.Schema;

namespace Sptb.Storage.CvImport;

/// <summary>Arrow/Parquet column types the contract uses (cv-io-v1 §6: no list types).</summary>
internal enum PartColumnType
{
    Int64,
    Float32,
    Bool,
    Utf8,
}

/// <summary>
/// Reads the columns a part must have into memory, with nulls kept as nulls (cv-io-v1 §6). Unknown extra columns are ignored (v1.x may add columns);
/// a missing required column or a column of another type is <see cref="StorageErrorCodes.CvPartInvalid"/> and refuses the whole run.
/// </summary>
internal sealed class PartTable
{
    private readonly Dictionary<string, object> _columns;

    private PartTable(Dictionary<string, object> columns, int rows)
    {
        _columns = columns;
        RowCount = rows;
    }

    public int RowCount { get; }

    public long?[] Int64(string name) => (long?[])_columns[name];

    public float?[] Float32(string name) => (float?[])_columns[name];

    public bool?[] Bool(string name) => (bool?[])_columns[name];

    public string?[] Utf8(string name) => (string?[])_columns[name];

    /// <summary>Reads every listed part of one kind and concatenates them in manifest order.</summary>
    public static async Task<PartTable> ReadAllAsync(string folder, IReadOnlyList<string> parts, IReadOnlyDictionary<string, PartColumnType> required, CancellationToken cancellationToken)
    {
        var lists = required.ToDictionary(kv => kv.Key, kv => NewList(kv.Value), StringComparer.Ordinal);
        var rows = 0;
        foreach (var part in parts)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (part.Length == 0 || part != Path.GetFileName(part) || part.Contains("..", StringComparison.Ordinal))
                throw Invalid($"part name '{part}' is not a plain file name");
            var path = Path.Combine(folder, part);
            if (!File.Exists(path)) throw Invalid($"part {Path.GetFileName(folder)}/{part} listed in the manifest is missing");
            try
            {
                await using var reader = await ParquetReader.CreateAsync(path, null, cancellationToken).ConfigureAwait(false);
                var fields = reader.Schema.GetDataFields().ToDictionary(f => f.Name, StringComparer.Ordinal);
                foreach (var (name, type) in required)
                {
                    if (!fields.TryGetValue(name, out var field)) throw Invalid($"part {part} has no column '{name}'");
                    // Parquet.Net 6 reports UTF-8 string columns as ReadOnlyMemory<char>; both mean "string".
                    var matches = field.ClrType == ClrTypeOf(type) || (type == PartColumnType.Utf8 && field.ClrType == typeof(ReadOnlyMemory<char>));
                    if (field.IsArray || !matches) throw Invalid($"column '{name}' of part {part} is {field.ClrType.Name}, expected {type}");
                }

                for (var g = 0; g < reader.RowGroupCount; g++)
                {
                    using var group = reader.OpenRowGroupReader(g);
                    var count = checked((int)group.RowCount);
                    foreach (var (name, type) in required)
                    {
                        var field = fields[name];
                        switch (type)
                        {
                            case PartColumnType.Int64:
                                ((List<long?>)lists[name]).AddRange(await ReadStruct<long>(group, field, count, cancellationToken).ConfigureAwait(false));
                                break;
                            case PartColumnType.Float32:
                                ((List<float?>)lists[name]).AddRange(await ReadStruct<float>(group, field, count, cancellationToken).ConfigureAwait(false));
                                break;
                            case PartColumnType.Bool:
                                ((List<bool?>)lists[name]).AddRange(await ReadStruct<bool>(group, field, count, cancellationToken).ConfigureAwait(false));
                                break;
                            default:
                                var strings = new string?[count];
                                await group.ReadAsync(field, strings.AsMemory(), null, cancellationToken).ConfigureAwait(false);
                                ((List<string?>)lists[name]).AddRange(strings);
                                break;
                        }
                    }

                    rows += count;
                }
            }
            catch (Exception error) when (error is IOException or InvalidDataException or NotSupportedException or InvalidOperationException or ArgumentException or OverflowException or FormatException or ParquetException or Parquet.Meta.Proto.ThriftProtocolException)
            {
                throw new StorageException(StorageErrorCodes.CvPartInvalid, $"Part {part} could not be read as Parquet ({error.GetType().Name}). The whole run was refused.", error);
            }
        }

        var columns = lists.ToDictionary(kv => kv.Key, kv => ToArray(kv.Value), StringComparer.Ordinal);
        return new PartTable(columns, rows);
    }

    internal static StorageException Invalid(string what) => new(StorageErrorCodes.CvPartInvalid, $"CV result does not follow cv-io-v1 §6: {what}. The whole run was refused.");

    private static async Task<T?[]> ReadStruct<T>(ParquetRowGroupReader group, DataField field, int count, CancellationToken cancellationToken)
        where T : struct
    {
        if (field.IsNullable)
        {
            var nullable = new T?[count];
            await group.ReadAsync<T>(field, (Memory<T?>)nullable, null, cancellationToken).ConfigureAwait(false);
            return nullable;
        }

        var plain = new T[count];
        await group.ReadAsync<T>(field, (Memory<T>)plain, null, cancellationToken).ConfigureAwait(false);
        return plain.Select(v => (T?)v).ToArray();
    }

    private static Type ClrTypeOf(PartColumnType type) => type switch
    {
        PartColumnType.Int64 => typeof(long),
        PartColumnType.Float32 => typeof(float),
        PartColumnType.Bool => typeof(bool),
        _ => typeof(string),
    };

    private static object NewList(PartColumnType type) => type switch
    {
        PartColumnType.Int64 => new List<long?>(),
        PartColumnType.Float32 => new List<float?>(),
        PartColumnType.Bool => new List<bool?>(),
        _ => new List<string?>(),
    };

    private static object ToArray(object list) => list switch
    {
        List<long?> l => l.ToArray(),
        List<float?> f => f.ToArray(),
        List<bool?> b => b.ToArray(),
        List<string?> s => s.ToArray(),
        _ => throw new InvalidOperationException(),
    };
}
