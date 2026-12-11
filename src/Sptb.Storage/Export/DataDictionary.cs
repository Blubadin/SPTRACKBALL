using System.Text;

namespace Sptb.Storage.Export;

/// <summary>The data dictionary as Markdown, made from the same column list as the files (<see cref="ExportSchema"/>). docs/contracts/export-v1.md holds the same text between two markers, and a test compares them.</summary>
internal static class DataDictionary
{
    /// <summary>The Markdown text: one table per file, one row per column (Thai and English).</summary>
    /// <param name="withTrackStats">True: the three track statistics tables of export-v1.1 are described too (an export that has them, and section 7 of the contract). False (default): exactly the v1.0 dictionary.</param>
    /// <returns>The text with LF line ends.</returns>
    public static string Markdown(bool withTrackStats = false)
    {
        var sb = new StringBuilder();
        sb.Append("# SPTRACKBALL data dictionary / พจนานุกรมข้อมูล\n\n");
        sb.Append("Format / รูปแบบ: ").Append(ExportConstants.FormatName).Append('\n').Append('\n');
        foreach (var table in withTrackStats ? ExportSchema.AllWithTrackStats : ExportSchema.AllWithDictionary)
        {
            sb.Append("## ").Append(table.Name).Append('\n').Append('\n');
            sb.Append("- TH: ").Append(table.Th).Append('\n');
            sb.Append("- EN: ").Append(table.En).Append('\n');
            sb.Append("- Order / ลำดับแถว: ").Append(table.Order).Append('\n').Append('\n');
            sb.Append("| # | column | type | unit | null | reason column | TH | EN | values |\n");
            sb.Append("|---|---|---|---|---|---|---|---|---|\n");
            for (var i = 0; i < table.Columns.Count; i++)
            {
                var c = table.Columns[i];
                sb.Append("| ").Append(i + 1).Append(" | ").Append(Cell(c.Name)).Append(" | ").Append(c.TypeName).Append(" | ").Append(Cell(c.Unit)).Append(" | ")
                    .Append(c.NullabilityName).Append(" | ").Append(Cell(c.ReasonColumn ?? string.Empty)).Append(" | ").Append(Cell(c.Th)).Append(" | ").Append(Cell(c.En)).Append(" | ")
                    .Append(Cell(c.Values)).Append(" |\n");
            }

            sb.Append('\n');
        }

        return sb.ToString();
    }

    private static string Cell(string text) => text.Replace("|", "\\|", StringComparison.Ordinal).Replace("\r", " ", StringComparison.Ordinal).Replace("\n", " ", StringComparison.Ordinal);
}
