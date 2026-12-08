namespace EntityTracker.Wpf.Services;

/// <summary>Chooses the CSV or Excel file a schema is imported from.</summary>
public interface ISchemaImportFilePicker
{
    /// <summary>The chosen file's path, or null when the choice was cancelled.</summary>
    string? SelectFile(IReadOnlyList<string> patterns);
}
