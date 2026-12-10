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
                foreach (var table in ExportSchema.AllWithDictionary)
                {
                    for (var i = 0; i < table.Columns.Count; i++)
                    {
                        var c = table.Columns[i];
                        o.Text(table.Name);
                        o.Long(i + 1);
                        o.Text(c.Name);
                        o.Text(c.TypeName);
                        o.Text(c.Unit);
                        o.Text(c.NullabilityName);
                        o.Text(c.ReasonColumn ?? string.Empty);
                        o.Text(c.Th);
                        o.Text(c.En);
                        o.Text(c.Values);
                        o.EndRow();
                        rows++;
                    }
                }

                o.Complete();
            }

            AddFile(ExportConstants.DictionaryCsvFileName, "dictionary", "csv", spec.Name, rows);
            File.WriteAllText(Path.Combine(_temp, ExportConstants.DictionaryMarkdownFileName), DataDictionary.Markdown(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            AddFile(ExportConstants.DictionaryMarkdownFileName, "dictionary", "md", null, null);
        }
    }
}
