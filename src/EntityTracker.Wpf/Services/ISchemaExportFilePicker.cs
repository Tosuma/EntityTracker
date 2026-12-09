using EntityTracker.Application.Schemas;

namespace EntityTracker.Wpf.Services;

/// <summary>Chooses the CSV or Excel file a schema is exported to.</summary>
public interface ISchemaExportFilePicker
{
    /// <summary>The chosen file's path, or null when the choice was cancelled.</summary>
    string? SelectPath(SchemaExportFormat format, string suggestedFileName);
}
