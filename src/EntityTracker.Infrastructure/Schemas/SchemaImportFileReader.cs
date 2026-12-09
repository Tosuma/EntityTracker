using System.Text;

using ClosedXML.Excel;

using EntityTracker.Application.Dependencies;
using EntityTracker.Application.Schemas;

namespace EntityTracker.Infrastructure.Schemas;

/// <summary>
/// Reads a schema import file: CSV (comma, semicolon or tab separated, detected from the header) or the
/// first worksheet of an Excel workbook. The header names an Entity column and, optionally, a Depends on
/// column, in any spelling; other columns are ignored. A Depends on cell may list several names, separated
/// by semicolons, commas, bars or line breaks.
/// </summary>
public sealed class SchemaImportFileReader : ISchemaImportFileReader
{
    private static readonly string[] EntityHeaders = ["ENTITY", "NAME", "ENTITYNAME"];
    private static readonly string[] DependencyHeaders = ["DEPENDSON", "DEPENDENCIES", "DEPENDENCY"];
    private static readonly char[] DependencySeparators = [';', ',', '|', '\r', '\n'];

    public IReadOnlyList<string> Patterns { get; } = ["*.csv", "*.xlsx"];

    public async Task<SchemaImportFile> ReadAsync(string path, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        string fileName = Path.GetFileName(path);
        List<IReadOnlyList<string>> records;
        try
        {
            string extension = Path.GetExtension(path).ToLowerInvariant();
            if (extension == ".csv")
            {
                string text = await File.ReadAllTextAsync(path, Encoding.UTF8, cancellationToken);
                records = ParseCsv(text);
            }
            else if (extension == ".xlsx")
            {
                records = ReadWorkbook(path);
            }
            else
            {
                return SchemaImportFile.Failed(fileName, "Only CSV (.csv) and Excel (.xlsx) files can be imported.");
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or
                                              InvalidDataException or FormatException or ArgumentException or
                                              InvalidOperationException)
        {
            // Not logged: the reason is shown in the import dialog, where the user chose the file.
            return SchemaImportFile.Failed(fileName, $"The file couldn't be read: {exception.Message}");
        }

        return Interpret(fileName, records);
    }

    /// <summary>Turns a file's records (the first being the header) into rows.</summary>
    internal static SchemaImportFile Interpret(string fileName, IReadOnlyList<IReadOnlyList<string>> records)
    {
        int headerIndex = -1;
        for (int index = 0; index < records.Count; index++)
            if (records[index].Any(static cell => cell.Trim().Length > 0))
            {
                headerIndex = index;
                break;
            }

        if (headerIndex < 0)
            return SchemaImportFile.Failed(fileName, "The file is empty.");
        IReadOnlyList<string> header = records[headerIndex];
        int entityColumn = Column(header, EntityHeaders);
        int dependencyColumn = Column(header, DependencyHeaders);
        if (entityColumn < 0)
            return SchemaImportFile.Failed(fileName,
                "The first row must name the columns, with one called Entity (and optionally one called Depends on).");

        List<SchemaImportRow> rows = [];
        for (int index = headerIndex + 1; index < records.Count; index++)
        {
            IReadOnlyList<string> record = records[index];
            string name = Unguard(Cell(record, entityColumn).Trim());
            string[]? dependencies = dependencyColumn < 0
                ? null
                : Unguard(Cell(record, dependencyColumn).Trim()).Split(DependencySeparators,
                    StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            if (name.Length == 0 && (dependencies is null || dependencies.Length == 0)) continue;
            rows.Add(new SchemaImportRow(index + 1, name, dependencies));
        }

        return new SchemaImportFile(fileName, rows, []);
    }

    /// <summary>Reads CSV text into records, with the delimiter the header uses most.</summary>
    internal static List<IReadOnlyList<string>> ParseCsv(string text)
    {
        if (text.Length > 0 && text[0] == '\uFEFF') text = text[1..];
        char delimiter = DetectDelimiter(text);
        List<IReadOnlyList<string>> records = [];
        List<string> record = [];
        StringBuilder cell = new();
        bool quoted = false;
        for (int index = 0; index < text.Length; index++)
        {
            char current = text[index];
            if (quoted)
            {
                if (current != '"')
                {
                    cell.Append(current);
                }
                else if (index + 1 < text.Length && text[index + 1] == '"')
                {
                    cell.Append('"');
                    index++;
                }
                else
                {
                    quoted = false;
                }

                continue;
            }

            if (current == '"' && cell.Length == 0)
            {
                quoted = true;
            }
            else if (current == delimiter)
            {
                record.Add(cell.ToString());
                cell.Clear();
            }
            else if (current is '\r' or '\n')
            {
                if (current == '\r' && index + 1 < text.Length && text[index + 1] == '\n') index++;
                record.Add(cell.ToString());
                cell.Clear();
                records.Add(record);
                record = [];
            }
            else
            {
                cell.Append(current);
            }
        }

        if (cell.Length > 0 || record.Count > 0)
        {
            record.Add(cell.ToString());
            records.Add(record);
        }

        return records;
    }

    private static char DetectDelimiter(string text)
    {
        int end = text.IndexOfAny(['\r', '\n']);
        string header = end < 0 ? text : text[..end];
        char[] candidates = [',', ';', '\t'];
        return candidates.OrderByDescending(candidate => header.Count(c => c == candidate)).First();
    }

    private static List<IReadOnlyList<string>> ReadWorkbook(string path)
    {
        using FileStream stream = new(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        using XLWorkbook workbook = new(stream);
        IXLWorksheet sheet = workbook.Worksheets.First();
        IXLRange? used = sheet.RangeUsed();
        if (used is null) return [];
        int firstColumn = used.FirstColumn().ColumnNumber();
        int lastColumn = used.LastColumn().ColumnNumber();
        List<IReadOnlyList<string>> records = [];
        // Rows before the used range keep their numbers, so a problem names the row Excel shows.
        for (int row = 1; row < used.FirstRow().RowNumber(); row++) records.Add([]);
        foreach (IXLRangeRow row in used.Rows())
        {
            List<string> record = [];
            for (int column = 1; column <= lastColumn; column++)
                record.Add(column < firstColumn ? string.Empty : sheet.Cell(row.RowNumber(), column).GetFormattedString());
            records.Add(record);
        }

        return records;
    }

    private static int Column(IReadOnlyList<string> header, string[] names)
    {
        for (int index = 0; index < header.Count; index++)
            if (names.Contains(EntityNameMatching.LooseKey(header[index]), StringComparer.Ordinal))
                return index;
        return -1;
    }

    /// <summary>
    /// Removes the apostrophe a CSV export puts before a leading formula marker (see
    /// <see cref="SchemaExportFileWriter"/>), so an exported file imports the names it was given.
    /// </summary>
    private static string Unguard(string cell) =>
        cell.Length > 1 && cell[0] == '\'' && SchemaExportFileWriter.FormulaMarkers.Contains(cell[1]) ? cell[1..] : cell;

    private static string Cell(IReadOnlyList<string> record, int column) =>
        column < record.Count ? record[column] : string.Empty;
}
