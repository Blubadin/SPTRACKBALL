using System.Globalization;
using Microsoft.Data.Sqlite;
using Sptb.Domain;

namespace Sptb.Storage.Sqlite;

/// <summary>Small helpers over Microsoft.Data.Sqlite. SQL text is always a constant of this assembly; every value is a parameter (<c>$p0, $p1, ...</c>).</summary>
internal static class Sql
{
    public static SqliteCommand Command(SqliteConnection connection, SqliteTransaction? transaction, string sql, params object?[] args)
    {
        var command = connection.CreateCommand();
        command.Transaction = transaction;
#pragma warning disable CA2100 // SQL text is a constant of this assembly; values are always bound as parameters.
        command.CommandText = sql;
#pragma warning restore CA2100
        for (var i = 0; i < args.Length; i++)
        {
            command.Parameters.AddWithValue("$p" + i.ToString(CultureInfo.InvariantCulture), args[i] ?? DBNull.Value);
        }

        return command;
    }

    public static int Exec(SqliteConnection connection, SqliteTransaction? transaction, string sql, params object?[] args)
    {
        using var command = Command(connection, transaction, sql, args);
        return command.ExecuteNonQuery();
    }

    /// <summary>
    /// Runs a multi-statement script (a schema step) and reads every result set to the end. <see cref="Exec"/> (ExecuteNonQuery) does not report the error
    /// of a statement that comes after one that returned rows (select, pragma, RETURNING); stepping every statement through a reader does.
    /// </summary>
    public static void ExecScript(SqliteConnection connection, SqliteTransaction? transaction, string script)
    {
        using var command = Command(connection, transaction, script);
        using var reader = command.ExecuteReader();
        do
        {
            while (reader.Read())
            {
            }
        }
        while (reader.NextResult());
    }

    public static object? Scalar(SqliteConnection connection, SqliteTransaction? transaction, string sql, params object?[] args)
    {
        using var command = Command(connection, transaction, sql, args);
        var value = command.ExecuteScalar();
        return value is DBNull ? null : value;
    }

    public static long ScalarLong(SqliteConnection connection, SqliteTransaction? transaction, string sql, params object?[] args) =>
        Convert.ToInt64(Scalar(connection, transaction, sql, args) ?? 0L, CultureInfo.InvariantCulture);

    public static List<Row> Query(SqliteConnection connection, SqliteTransaction? transaction, string sql, params object?[] args)
    {
        using var command = Command(connection, transaction, sql, args);
        using var reader = command.ExecuteReader();
        var rows = new List<Row>();
        Dictionary<string, int>? ordinals = null;
        while (reader.Read())
        {
            if (ordinals is null)
            {
                ordinals = new Dictionary<string, int>(StringComparer.Ordinal);
                for (var i = 0; i < reader.FieldCount; i++) ordinals[reader.GetName(i)] = i;
            }

            var values = new object?[reader.FieldCount];
            for (var i = 0; i < values.Length; i++) values[i] = reader.IsDBNull(i) ? null : reader.GetValue(i);
            rows.Add(new Row(ordinals, values));
        }

        return rows;
    }

    // ---- value conversions (ids lower-case "D", times "O" UTC, enums by name)
    public static string Id(Guid id) => id.ToString("D");

    public static string Time(DateTimeOffset at) => at.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture);

    public static object? Value<T>(Known<T> value, Func<T, object> convert) => value.IsKnown ? convert(value.Value) : null;

    public static object? Value<T>(Known<T> value)
        where T : notnull => value.IsKnown ? ToDb(value.Value) : null;

    public static string? Unk<T>(Known<T> value) => value.IsKnown ? null : value.Reason!.Value.ToString();

    private static object ToDb(object value) => value switch
    {
        Guid g => Id(g),
        Enum e => e.ToString(),
        bool b => b ? 1L : 0L,
        DateOnly d => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
        int i => (long)i,
        _ => value,
    };
}

/// <summary>One result row, read by column name.</summary>
internal sealed class Row
{
    private readonly Dictionary<string, int> _ordinals;
    private readonly object?[] _values;

    public Row(Dictionary<string, int> ordinals, object?[] values)
    {
        _ordinals = ordinals;
        _values = values;
    }

    public IEnumerable<string> Columns => _ordinals.Keys;

    public object? this[string column] => _values[_ordinals[column]];

    public string Str(string column) => Convert.ToString(this[column], CultureInfo.InvariantCulture) ?? throw Corrupt(column);

    public string? StrOrNull(string column) => this[column] is null ? null : Str(column);

    public long Long(string column) => this[column] is { } v ? Convert.ToInt64(v, CultureInfo.InvariantCulture) : throw Corrupt(column);

    public long? LongOrNull(string column) => this[column] is null ? null : Long(column);

    public double Dbl(string column) => this[column] is { } v ? Convert.ToDouble(v, CultureInfo.InvariantCulture) : throw Corrupt(column);

    public bool Bool(string column) => Long(column) != 0;

    public Guid Guid(string column) => System.Guid.Parse(Str(column));

    public Guid? GuidOrNull(string column) => this[column] is null ? null : Guid(column);

    public DateTimeOffset Time(string column) => DateTimeOffset.Parse(Str(column), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind);

    public TEnum Enum<TEnum>(string column)
        where TEnum : struct, Enum
    {
        var text = Str(column);
        return System.Enum.TryParse<TEnum>(text, ignoreCase: false, out var value)
            && System.Enum.IsDefined(value)
            && string.Equals(text, value.ToString(), StringComparison.Ordinal)
            ? value
            : throw Corrupt(column);
    }

    /// <summary>Reads the pair <paramref name="column"/> / <c>column_unk</c>.</summary>
    public Known<T> Known<T>(string column, Func<string, T> read, string? unkColumn = null)
    {
        var unk = StrOrNull(unkColumn ?? column + "_unk");
        if (this[column] is null)
        {
            if (unk is null) throw Corrupt(column);
            if (!System.Enum.TryParse<UnknownReason>(unk, ignoreCase: false, out var reason) || !System.Enum.IsDefined(reason) || unk.Any(char.IsDigit))
                throw Corrupt(unkColumn ?? column + "_unk");
            return Domain.Known.Unknown<T>(reason);
        }

        return Domain.Known.Of(read(column));
    }

    private static StorageException Corrupt(string column) =>
        new(StorageErrorCodes.Corrupt, $"Column {column} holds no valid value (missing, or not a known name); the project data breaks the schema rules.");
}
