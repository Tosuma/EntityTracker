using Microsoft.Win32;

namespace EntityTracker.Wpf.Services;

public sealed class SchemaImportFilePicker : ISchemaImportFilePicker
{
    public string? SelectFile(IReadOnlyList<string> patterns)
    {
        string all = string.Join(';', patterns);
        OpenFileDialog dialog = new()
        {
            Title = "Import schema",
            Filter = $"Schema files ({all})|{all}|CSV file (*.csv)|*.csv|Excel workbook (*.xlsx)|*.xlsx",
            CheckFileExists = true,
            Multiselect = false
        };
        return dialog.ShowDialog() == true ? dialog.FileName : null;
    }
}
