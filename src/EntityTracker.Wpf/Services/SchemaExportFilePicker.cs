using EntityTracker.Application.Schemas;

using Microsoft.Win32;

namespace EntityTracker.Wpf.Services;

public sealed class SchemaExportFilePicker : ISchemaExportFilePicker
{
    public string? SelectPath(SchemaExportFormat format, string suggestedFileName)
    {
        SaveFileDialog dialog = new()
        {
            Title = "Export schema",
            Filter = format == SchemaExportFormat.Excel
                ? "Excel workbook (*.xlsx)|*.xlsx" : "CSV file (*.csv)|*.csv",
            FileName = suggestedFileName,
            DefaultExt = format == SchemaExportFormat.Excel ? ".xlsx" : ".csv",
            AddExtension = true,
            OverwritePrompt = true
        };
        return dialog.ShowDialog() == true ? dialog.FileName : null;
    }
}
