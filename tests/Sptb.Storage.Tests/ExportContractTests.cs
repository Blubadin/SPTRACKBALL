using Sptb.Storage.Export;
using Xunit;

namespace Sptb.Storage.Tests;

/// <summary>
/// docs/contracts/export-v1.md section 7 is the data dictionary generated from <see cref="ExportSchema"/>. This test fails when the two differ, so the contract cannot drift from the code.
/// To refresh the document after a deliberate change of the schema, run the test once with the environment variable <c>SPTB_WRITE_CONTRACT=1</c>.
/// </summary>
public sealed class ExportContractTests
{
    private const string Begin = "<!-- BEGIN GENERATED: data-dictionary -->";
    private const string End = "<!-- END GENERATED: data-dictionary -->";

    private static string ContractPath()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "docs", "contracts", "export-v1.md"))) directory = directory.Parent;
        return directory is null ? throw new FileNotFoundException("docs/contracts/export-v1.md was not found above the test folder.") : Path.Combine(directory.FullName, "docs", "contracts", "export-v1.md");
    }

    [Fact]
    public void Section_7_of_the_contract_is_exactly_the_dictionary_made_from_the_code()
    {
        var path = ContractPath();
        var text = File.ReadAllText(path).Replace("\r\n", "\n", StringComparison.Ordinal);
        var from = text.IndexOf(Begin, StringComparison.Ordinal);
        var to = text.IndexOf(End, StringComparison.Ordinal);
        Assert.True(from >= 0 && to > from, "the generated block markers are missing");
        var generated = "\n" + DataDictionary.Markdown(withTrackStats: true);
        var current = text[(from + Begin.Length)..to];

        if (Environment.GetEnvironmentVariable("SPTB_WRITE_CONTRACT") == "1")
        {
            File.WriteAllText(path, text[..(from + Begin.Length)] + generated + text[to..], new System.Text.UTF8Encoding(false));
            return;
        }

        Assert.Equal(generated, current);
    }

    [Fact]
    public void The_contract_names_every_file_every_error_code_and_the_format()
    {
        var text = File.ReadAllText(ContractPath());
        Assert.Contains(ExportConstants.FormatName, text, StringComparison.Ordinal);
        foreach (var table in ExportSchema.All.Concat(ExportSchema.TrackStatsTables)) Assert.Contains($"`{table.Name}.csv`", text, StringComparison.Ordinal);
        Assert.Contains(ExportConstants.DictionaryCsvFileName, text, StringComparison.Ordinal);
        Assert.Contains(ExportConstants.DictionaryMarkdownFileName, text, StringComparison.Ordinal);
        Assert.Contains(ExportConstants.ManifestFileName, text, StringComparison.Ordinal);
        Assert.Contains(ExportErrorCodes.DestinationNotEmpty, text, StringComparison.Ordinal);
        foreach (var reason in Enum.GetNames<Sptb.Domain.UnknownReason>()) Assert.Contains($"`{reason}`", text, StringComparison.Ordinal);
    }
}
