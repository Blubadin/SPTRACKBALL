using System.Text;
using Sptb.Domain;
using Sptb.Storage.Export;

namespace Sptb.Storage;

public sealed partial class ProjectStore
{
    private sealed partial class ExportJob
    {
        /// <summary>The data dictionary (T23, Thai and English): written whatever formats were chosen, because the data cannot be read without it.</summary>
        private void WriteDictionary()
        {
            var spec = ExportSchema.DictionaryTable;
            long rows = 0;
            using (var o = new TableOutput(spec, Path.Combine(_temp, ExportConstants.DictionaryCsvFileName), null))
            {
                foreach (var table in _trackStats is null ? ExportSchema.AllWithDictionary : ExportSchema.AllWithTrackStats)
                {
                    for (var i = 0; i < table.Columns.Count; i++)
                    {
                        var c = table.Columns[i];
                        o.Text(table.Name);
                        o.Long(i + 1);
                        o.Text(c.Name);
                        o.Text(c.TypeName);
                        if (c.Unit.Length == 0) o.Null();
                        else o.Text(c.Unit);
                        o.Text(c.NullabilityName);
                        if (string.IsNullOrEmpty(c.ReasonColumn)) o.Null();
                        else o.Text(c.ReasonColumn);
                        o.Text(c.Th);
                        o.Text(c.En);
                        if (c.Values.Length == 0) o.Null();
                        else o.Text(c.Values);
                        o.EndRow();
                        rows++;
                    }
                }

                o.Complete();
            }

            AddFile(ExportConstants.DictionaryCsvFileName, "dictionary", "csv", spec.Name, rows);
            File.WriteAllText(Path.Combine(_temp, ExportConstants.DictionaryMarkdownFileName), DataDictionary.Markdown(withTrackStats: _trackStats is not null), new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            AddFile(ExportConstants.DictionaryMarkdownFileName, "dictionary", "md", null, null);
        }
    }
}
