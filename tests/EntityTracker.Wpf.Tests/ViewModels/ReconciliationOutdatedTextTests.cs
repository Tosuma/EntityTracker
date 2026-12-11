using System.Globalization;
using EntityTracker.Application.Workflow;
using EntityTracker.Wpf.ViewModels;

namespace EntityTracker.Wpf.Tests.ViewModels;

public sealed class ReconciliationOutdatedTextTests
{
    // Noon UTC keeps the local date the same in every usual time zone.
    private static readonly DateTimeOffset Reconciled = new(2026, 12, 3, 12, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset Changed = new(2026, 12, 8, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void ToolTip_GivesTheDatesOnly()
    {
        string expected =
            $"Reconciled {Date(Reconciled)}. Changed since on {Date(Changed)}.";

        Assert.Equal(expected, ReconciliationOutdatedText.ToolTip(new ReconciliationOutdated(Reconciled, Changed)));
    }

    [Fact]
    public void ToolTip_LeavesOutAnUnknownChange()
    {
        Assert.Equal($"Reconciled {Date(Reconciled)}.",
            ReconciliationOutdatedText.ToolTip(new ReconciliationOutdated(Reconciled, null)));
    }

    [Fact]
    public void ToolTip_IsEmptyWhenNotOutdated()
    {
        Assert.Equal(string.Empty, ReconciliationOutdatedText.ToolTip(null));
    }

    private static string Date(DateTimeOffset timestamp) =>
        timestamp.ToLocalTime().ToString("d MMM yyyy", CultureInfo.CurrentCulture);
}
