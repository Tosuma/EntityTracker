using System.Globalization;
using EntityTracker.Application.Workflow;

namespace EntityTracker.Wpf.ViewModels;

/// <summary>
/// The words for an outdated reconciliation: an entity that was reconciled and has changed since.
/// </summary>
public static class ReconciliationOutdatedText
{
    /// <summary>The badge under the status.</summary>
    public const string Label = "Recon. outdated";

    /// <summary>What a screen reader says for the badge, and the export's column header.</summary>
    public const string FullLabel = "Reconciliation outdated";

    /// <summary>"Reconciled 3 Dec 2026. Changed since on 8 Dec 2026." Empty when not outdated.</summary>
    public static string ToolTip(ReconciliationOutdated? outdated)
    {
        if (outdated is null)
            return string.Empty;
        string text = $"Reconciled {FormatDate(outdated.LastReconciledAtUtc)}.";
        return outdated.ChangedAtUtc is { } changed
            ? $"{text} Changed since on {FormatDate(changed)}."
            : text;
    }

    private static string FormatDate(DateTimeOffset timestamp) =>
        timestamp.ToLocalTime().ToString("d MMM yyyy", CultureInfo.CurrentCulture);
}
