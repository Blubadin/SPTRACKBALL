using Sptb.Storage.Schema;
using Sptb.Storage.Sqlite;

namespace Sptb.Storage;

/// <summary>Options of <see cref="ProjectStore"/>. There is deliberately no switch that turns off the location, lock or integrity checks.</summary>
public sealed class ProjectStoreOptions
{
    /// <summary>Default options.</summary>
    public static ProjectStoreOptions Default { get; } = new();

    /// <summary>SQLite busy timeout, whole seconds 1-300 (Microsoft.Data.Sqlite re-applies it per statement from the command timeout).</summary>
    public int BusyTimeoutSeconds { get; init; } = 5;

    /// <summary>Exact <c>sqlite_source_id()</c> values of approved backports older than <see cref="SqliteVersionPolicy.Required"/>. Empty by default.</summary>
    public IReadOnlySet<string> ApprovedBackportSourceIds { get; init; } = new HashSet<string>(StringComparer.Ordinal);

    /// <summary>App version written into a new project.</summary>
    public string AppVersion { get; init; } = typeof(ProjectStore).Assembly.GetName().Version?.ToString() ?? "0.0.0";

    /// <summary>Tests only: fake machine for the location policy.</summary>
    internal IStorageLocationEnvironment? LocationEnvironment { get; init; }

    /// <summary>Tests only: a migration plan other than the embedded one (acceptance 3 adds a test-only 1 → 2 step).</summary>
    internal IReadOnlyList<SchemaStep>? SchemaPlan { get; init; }

    /// <summary>Tests only: clock.</summary>
    internal TimeProvider? Clock { get; init; }

    internal IReadOnlyList<SchemaStep> Plan => SchemaPlan ?? SchemaSteps.Embedded;

    internal int TargetVersion => Plan.Count == 0 ? 0 : Plan[^1].ToVersion;

    internal TimeProvider Time => Clock ?? TimeProvider.System;
}
