using System.Text;

using ClosedXML.Excel;

using EntityTracker.Application.Schemas;

namespace EntityTracker.Infrastructure.Schemas;

/// <summary>
/// Writes a schema export in the layout <see cref="SchemaImportFileReader"/> reads: an Entity column and a
/// Depends on column, with one dependency per line in the cell. The file is written beside the target and
/// moved over it once complete, so a failed export leaves an existing file as it was.
/// </summary>
public sealed class SchemaExportFileWriter : ISchemaExportFileWriter
{
    /// <summary>Characters that make a spreadsheet read a CSV cell as a formula.</summary>
    internal const string FormulaMarkers = "=+-@";

    public async Task WriteAsync(string path, SchemaExportFormat format, IReadOnlyList<SchemaExportRow> rows,
        char csvDelimiter, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentNullException.ThrowIfNull(rows);
        string fullPath = Path.GetFullPath(path);
        string directory = Path.GetDirectoryName(fullPath)!;
        string temporaryPath = Path.Combine(directory,
            $".{Path.GetFileName(fullPath)}.{Guid.NewGuid():N}" +
            (format == SchemaExportFormat.Excel ? ".xlsx" : ".tmp"));
        try
        {
            if (format == SchemaExportFormat.Csv)
                await WriteCsvAsync(temporaryPath, rows, csvDelimiter, cancellationToken);
            else
                await Task.Run(() => WriteExcel(temporaryPath, rows, cancellationToken), cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            File.Move(temporaryPath, fullPath, overwrite: true);
        }
        finally
        {
            if (File.Exists(temporaryPath)) File.Delete(temporaryPath);
        }
    }

    private static async Task WriteCsvAsync(string path, IReadOnlyList<SchemaExportRow> rows, char delimiter,
        CancellationToken cancellationToken)
    {
        await using FileStream stream = new(path, FileMode.CreateNew, FileAccess.Write, FileShare.None, 4096,
            useAsync: true);
        await using StreamWriter writer = new(stream, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
        await writer.WriteLineAsync(
            $"{Escape(SchemaExportRows.EntityHeader, delimiter)}{delimiter}{Escape(SchemaExportRows.DependsOnHeader, delimiter)}");
        foreach (SchemaExportRow row in rows)
        {
            cancellationToken.ThrowIfCancellationRequested();
            await writer.WriteLineAsync(
                $"{Escape(row.Name, delimiter)}{delimiter}{Escape(DependencyCell(row), delimiter)}");
        }

        await writer.FlushAsync(cancellationToken);
    }

    private static void WriteExcel(string path, IReadOnlyList<SchemaExportRow> rows,
        CancellationToken cancellationToken)
    {
        using XLWorkbook workbook = new();
        IXLWorksheet sheet = workbook.AddWorksheet("Schema");
        sheet.Cell(1, 1).Value = SchemaExportRows.EntityHeader;
        sheet.Cell(1, 2).Value = SchemaExportRows.DependsOnHeader;
        sheet.Row(1).Style.Font.Bold = true;
        sheet.SheetView.FreezeRows(1);
        for (int index = 0; index < rows.Count; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            // Text values, so a name that starts with "=" stays a name rather than becoming a formula.
            sheet.Cell(index + 2, 1).Value = rows[index].Name;
            sheet.Cell(index + 2, 2).Value = DependencyCell(rows[index]);
        }

        sheet.Column(2).Style.Alignment.WrapText = true;
        sheet.Range(1, 1, Math.Max(1, rows.Count + 1), 2).SetAutoFilter();
        sheet.Columns().AdjustToContents(1, Math.Min(rows.Count + 1, 200));
        workbook.SaveAs(path);
    }

    /// <summary>One dependency per line: import splits on line breaks, which an entity name can't hold.</summary>
    private static string DependencyCell(SchemaExportRow row) => string.Join("\n", row.DependencyNames);

    private static string Escape(string value, char delimiter)
    {
        // A leading formula marker can execute when a CSV is opened in a spreadsheet; import removes the guard.
        string guarded = value.Length > 0 && FormulaMarkers.Contains(value[0]) ? "'" + value : value;
        return guarded.IndexOfAny([delimiter, '"', '\r', '\n']) >= 0
            ? "\"" + guarded.Replace("\"", "\"\"") + "\""
            : guarded;
    }
}
