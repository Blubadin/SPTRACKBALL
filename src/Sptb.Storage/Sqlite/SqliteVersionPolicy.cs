// Adapted from SportScout v2 src/SportScout.Storage/Sqlite/SqliteVersionPolicy.cs (read-only reference, F-01); namespace changed.
using System.Globalization;

namespace Sptb.Storage.Sqlite;

/// <summary>
/// The SQLite version the project store accepts (T26). Versions before 3.51.3 can corrupt a WAL database when several connections
/// checkpoint and reset the WAL at once (the "WAL-reset" bug), so an older library may be used only when it is an approved backport that
/// contains the fix. A backport cannot be recognised by its version number, so it is approved by its exact <c>sqlite_source_id()</c>.
/// </summary>
public static class SqliteVersionPolicy
{
    public static readonly Version Required = new(3, 51, 3);

    /// <summary>True when <paramref name="version"/> (as <c>sqlite_version()</c> prints it) is at least <see cref="Required"/>, or <paramref name="sourceId"/> is an approved backport.</summary>
    public static bool IsAcceptable(string? version, string? sourceId, IReadOnlySet<string> approvedBackportSourceIds)
    {
        ArgumentNullException.ThrowIfNull(approvedBackportSourceIds);
        if (sourceId is not null && approvedBackportSourceIds.Contains(sourceId)) return true;
        return Version.TryParse(version, out var parsed) && parsed >= Required;
    }

    internal static string Describe(string? version) => string.Create(CultureInfo.InvariantCulture, $"SQLite {version ?? "(unknown)"} is older than the required {Required}.");
}
