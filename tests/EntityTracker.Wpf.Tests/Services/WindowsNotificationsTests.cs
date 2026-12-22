using System.Xml.Linq;
using EntityTracker.Wpf.Services;

namespace EntityTracker.Wpf.Tests.Services;

public sealed class WindowsNotificationsTests
{
    [Fact]
    public void ForUpdate_AnOptionalUpdateOffersToInstallAndGoesAfterWindowsTime()
    {
        WindowsNotice notice = WindowsNotice.ForUpdate("1.4.0", required: false);

        Assert.Equal("EntityTracker 1.4.0 is available", notice.Title);
        Assert.Equal("Install update", notice.ActionText);
        Assert.False(notice.StaysUntilDismissed);
        XElement toast = XElement.Parse(NotificationXml.Build(notice, "action", "open"));
        Assert.Null(toast.Attribute("scenario"));
        Assert.Equal("open", (string?)toast.Attribute("launch"));
    }

    [Fact]
    public void ForUpdate_ARequiredUpdateStaysUntilDismissedWithAButton()
    {
        WindowsNotice notice = WindowsNotice.ForUpdate("2.0.0", required: true);

        Assert.Equal("EntityTracker 2.0.0 is required", notice.Title);
        Assert.True(notice.StaysUntilDismissed);
        XElement toast = XElement.Parse(NotificationXml.Build(notice, "action", "open"));
        // Windows keeps a reminder on screen only when it has a button.
        Assert.Equal("reminder", (string?)toast.Attribute("scenario"));
        Assert.Contains(toast.Descendants("action"), action =>
            (string?)action.Attribute("content") == "Open EntityTracker" &&
            (string?)action.Attribute("arguments") == "action" &&
            (string?)action.Attribute("activationType") == "foreground");
    }

    [Fact]
    public void SyncingBeforeExit_OffersToExitWithoutSyncingAndGoesAfterWindowsTime()
    {
        WindowsNotice notice = WindowsNotice.SyncingBeforeExit;

        Assert.Equal("Exit without syncing", notice.ActionText);
        Assert.False(notice.StaysUntilDismissed);
    }

    [Fact]
    public void Build_EscapesTheText()
    {
        WindowsNotice notice = new("A <b> & \"c\"", "It's <here>", "Go & see", StaysUntilDismissed: false);

        XElement toast = XElement.Parse(NotificationXml.Build(notice, "action", "open"));

        Assert.Equal(["A <b> & \"c\"", "It's <here>"], toast.Descendants("text").Select(text => text.Value));
        Assert.Equal("Go & see", (string?)toast.Descendants("action").First().Attribute("content"));
    }
}
