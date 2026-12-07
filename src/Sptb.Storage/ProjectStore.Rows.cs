using System.Globalization;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using Sptb.Storage.Sqlite;

namespace Sptb.Storage;

/// <summary>Row helpers shared by the repository parts: upsert by column map, JSON snapshots for the audit log, audit rows.</summary>
public sealed partial class ProjectStore
{
    private static readonly JsonSerializerOptions SnapshotJson = new() { WriteIndented = false };

    /// <summary>audit_entries.entity_kind of an entry about an event (and of every entry written before schema v2).</summary>
    internal const string AuditKindEvent = "Event";

    /// <summary>audit_entries.entity_kind of an entry about a playlist (schema v2).</summary>
    internal const string AuditKindPlaylist = "Playlist";

    /// <summary>Column map of one row. Keys are column names (constants of this assembly).</summary>
    internal sealed class Cols : Dictionary<string, object?>
    {
        public Cols()
            : base(StringComparer.Ordinal)
        {
        }
    }

    /// <summary>Insert or update by primary key. Column names are constants of this assembly; values are parameters.</summary>
    internal static void Upsert(SqliteConnection c, SqliteTransaction t, string table, string[] key, Cols cols)
    {
        var names = cols.Keys.ToArray();
        var placeholders = names.Select((_, i) => "$p" + i.ToString(CultureInfo.InvariantCulture));
        var updates = names.Where(n => !key.Contains(n, StringComparer.Ordinal)).Select(n => $"{n} = excluded.{n}").ToArray();
        var sql = $"insert into {table} ({string.Join(", ", names)}) values ({string.Join(", ", placeholders)}) on conflict ({string.Join(", ", key)}) do "
                  + (updates.Length == 0 ? "nothing" : "update set " + string.Join(", ", updates));
        Sql.Exec(c, t, sql, names.Select(n => cols[n]).ToArray());
    }

    /// <summary>Updates the columns of an existing row (all except the key).</summary>
    internal static void UpdateRow(SqliteConnection c, SqliteTransaction t, string table, string[] key, Cols cols)
    {
        var names = cols.Keys.Where(n => !key.Contains(n, StringComparer.Ordinal)).ToArray();
        var sets = names.Select((n, i) => $"{n} = $p{i.ToString(CultureInfo.InvariantCulture)}");
        var where = key.Select((k, i) => $"{k} = $p{(names.Length + i).ToString(CultureInfo.InvariantCulture)}");
        var sql = $"update {table} set {string.Join(", ", sets)} where {string.Join(" and ", where)}";
        var args = names.Select(n => cols[n]).Concat(key.Select(k => cols[k])).ToArray();
        if (Sql.Exec(c, t, sql, args) != 1) throw new StorageException(StorageErrorCodes.NotFound, $"No {table} row to update.");
    }

    /// <summary>JSON snapshot of one row (column → value), or null when it does not exist.</summary>
    internal static string? Snapshot(SqliteConnection c, SqliteTransaction t, string table, string keyColumn, object key)
    {
        var rows = Sql.Query(c, t, $"select * from {table} where {keyColumn} = $p0", key);
        if (rows.Count == 0) return null;
        var map = new SortedDictionary<string, object?>(StringComparer.Ordinal);
        foreach (var column in rows[0].Columns) map[column] = rows[0][column];
        return JsonSerializer.Serialize(map, SnapshotJson);
    }

    /// <summary>Column map from a snapshot written by <see cref="Snapshot"/>.</summary>
    internal static Cols FromSnapshot(string json)
    {
        var cols = new Cols();
        using var document = JsonDocument.Parse(json);
        foreach (var property in document.RootElement.EnumerateObject())
        {
            cols[property.Name] = property.Value.ValueKind switch
            {
                JsonValueKind.Null => null,
                JsonValueKind.String => property.Value.GetString(),
                JsonValueKind.Number when property.Value.TryGetInt64(out var l) => l,
                JsonValueKind.Number => property.Value.GetDouble(),
                _ => throw new StorageException(StorageErrorCodes.Corrupt, "An audit snapshot holds an unexpected JSON value."),
            };
        }

        return cols;
    }

    internal static string Json(object value) => JsonSerializer.Serialize(value, SnapshotJson);

    /// <summary>Writes one audit row (domain-v1 §4) and returns its sequence number.</summary>
    internal long Audit(SqliteConnection c, SqliteTransaction t, string actor, string command, Guid commandId, Guid? undoGroupId, string entityId, string? before, string? after,
        string undoState = "None", string entityKind = AuditKindEvent)
    {
        Sql.Exec(c, t,
            "insert into audit_entries(at, actor, command, command_id, undo_group_id, entity_id, before_json, after_json, undo_state, entity_kind) values ($p0, $p1, $p2, $p3, $p4, $p5, $p6, $p7, $p8, $p9)",
            Sql.Time(Now), actor, command, Sql.Id(commandId), undoGroupId is { } g ? Sql.Id(g) : null, entityId, before, after, undoState, entityKind);
        return Sql.ScalarLong(c, t, "select last_insert_rowid()");
    }

    /// <summary>The audit log, oldest first.</summary>
    public IReadOnlyList<Domain.AuditEntry> ListAudit() => _db.Read((c, t) => Sql.Query(c, t, "select * from audit_entries order by seq")
        .Select(r => new Domain.AuditEntry
        {
            Seq = r.Long("seq"),
            At = r.Time("at"),
            Actor = r.Str("actor"),
            Command = r.Str("command"),
            CommandId = r.Guid("command_id"),
            UndoGroupId = r.GuidOrNull("undo_group_id"),
            EntityId = r.Str("entity_id"),
            Before = r.StrOrNull("before_json"),
            After = r.StrOrNull("after_json"),
        })
        .ToList());
}
