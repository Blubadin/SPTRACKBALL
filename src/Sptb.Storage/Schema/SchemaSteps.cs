using System.Globalization;
using System.Text.RegularExpressions;

namespace Sptb.Storage.Schema;

/// <summary>One schema step: the SQL that moves the file from <c>ToVersion - 1</c> to <see cref="ToVersion"/>. The runner sets <c>PRAGMA user_version</c>.</summary>
/// <param name="ToVersion">Version after the step (1 = the first schema).</param>
/// <param name="StepId">Name of the step (file name without extension).</param>
/// <param name="Sql">SQL text, possibly several statements.</param>
internal sealed record SchemaStep(int ToVersion, string StepId, string Sql);

/// <summary>
/// The migration plan embedded in the assembly: <c>Schema/Migrations/NNNN_name.sql</c>, where NNNN is the version the step produces. Steps must be
/// 1, 2, 3, ... without gaps (checked on load).
/// </summary>
internal static partial class SchemaSteps
{
    private const string Prefix = "Sptb.Storage.Schema.Migrations.";

    private static readonly Lazy<IReadOnlyList<SchemaStep>> Loaded = new(Load);

    public static IReadOnlyList<SchemaStep> Embedded => Loaded.Value;

    /// <summary>Checks that the versions run 1..N without gaps.</summary>
    public static void Validate(IReadOnlyList<SchemaStep> plan)
    {
        for (var i = 0; i < plan.Count; i++)
        {
            if (plan[i].ToVersion != i + 1)
                throw new InvalidOperationException(string.Create(CultureInfo.InvariantCulture, $"Schema step {plan[i].StepId} produces version {plan[i].ToVersion}, expected {i + 1}."));
        }
    }

    [GeneratedRegex(@"^(\d{4})_[a-z0-9_]+\.sql$", RegexOptions.CultureInvariant)]
    private static partial Regex StepName();

    private static List<SchemaStep> Load()
    {
        var assembly = typeof(SchemaSteps).Assembly;
        var steps = new List<SchemaStep>();
        foreach (var name in assembly.GetManifestResourceNames().Where(n => n.StartsWith(Prefix, StringComparison.Ordinal)).Order(StringComparer.Ordinal))
        {
            var file = name[Prefix.Length..];
            var match = StepName().Match(file);
            if (!match.Success) throw new InvalidOperationException($"Embedded migration {file} is not named NNNN_name.sql.");
            using var stream = assembly.GetManifestResourceStream(name)!;
            using var reader = new StreamReader(stream);
            steps.Add(new SchemaStep(int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture), Path.GetFileNameWithoutExtension(file), reader.ReadToEnd()));
        }

        Validate(steps);
        return steps;
    }
}
