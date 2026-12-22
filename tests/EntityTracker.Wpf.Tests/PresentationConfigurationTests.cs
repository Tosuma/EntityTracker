using System.IO;
using System.Xml.Linq;
using EntityTracker.Domain;

namespace EntityTracker.Wpf.Tests;

public sealed class PresentationConfigurationTests
{
    [Fact]
    public void SettingsDisplaysAppVersion()
    {
        XDocument settings = LoadWpfXaml("Views", "SettingsView.xaml");

        Assert.Contains(settings.Descendants(), element =>
            element.Name.LocalName == "TextBlock" &&
            (string?)element.Attribute("Text") == "App version:");
        Assert.Contains(settings.Descendants(), element =>
            element.Name.LocalName == "TextBlock" &&
            (string?)element.Attribute("Text") == "{Binding AppVersion}");
    }

    [Fact]
    public void SettingsIsSplitIntoCategoryPages()
    {
        XDocument settings = LoadWpfXaml("Views", "SettingsView.xaml");

        Assert.Contains(settings.Descendants(), element =>
            element.Name.LocalName == "ListBox" &&
            (string?)element.Attribute("ItemsSource") == "{Binding SettingsCategories}" &&
            (string?)element.Attribute("SelectedItem") == "{Binding SelectedSettingsCategory, Mode=TwoWay}" &&
            (string?)element.Attribute("AutomationProperties.Name") == "Settings categories");
        foreach (string category in Enum.GetNames<EntityTracker.Wpf.ViewModels.SettingsCategory>())
        {
            Assert.Contains(settings.Descendants(), element =>
                element.Name.LocalName == "DataTrigger" &&
                (string?)element.Attribute("Value") ==
                    $"{{x:Static viewModels:SettingsCategory.{category}}}");
        }
    }

    [Fact]
    public void TrackerSettingsGroupOverviewAndDependencyGraphUnderHeadings()
    {
        XDocument settings = LoadWpfXaml("Views", "SettingsView.xaml");
        XElement page = settings.Descendants().Single(element =>
            (string?)element.Attribute(XName.Get("Name", "http://schemas.microsoft.com/winfx/2006/xaml")) == "TrackerSettingsPage");
        Assert.Equal(["Overview", "Dependency graph"], page.Elements()
            .Where(element => (string?)element.Attribute("Style") == "{StaticResource SettingsGroupHeadingStyle}")
            .Select(element => (string?)element.Attribute("Text")));
        Assert.Contains(page.Descendants(), element =>
            element.Name.LocalName == "CheckBox" &&
            (string?)element.Attribute("Command") == "{Binding ResponsibilitySearch.ToggleCommand}");
        Assert.Contains(page.Descendants(), element =>
            element.Name.LocalName == "CheckBox" &&
            (string?)element.Attribute("Command") == "{Binding GraphSettings.ToggleAnimationCommand}" &&
            (string?)element.Attribute("IsChecked") == "{Binding GraphSettings.IsAnimationEnabled, Mode=OneWay}");
        Assert.Contains(page.Descendants(), element =>
            element.Name.LocalName == "CheckBox" &&
            (string?)element.Attribute("Command") == "{Binding GraphSettings.ToggleRingsCommand}" &&
            (string?)element.Attribute("IsChecked") == "{Binding GraphSettings.ShowRings, Mode=OneWay}");
    }

    [Fact]
    public void NotificationAreaSettingIsACheckBoxOnTheGeneralSettingsPage()
    {
        XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
        XDocument settings = LoadWpfXaml("Views", "SettingsView.xaml");
        XElement general = settings.Descendants().Single(element =>
            (string?)element.Attribute(x + "Name") == "GeneralSettingsPage");
        XElement card = general.Descendants().Single(element =>
            (string?)element.Attribute(x + "Name") == "NotificationAreaSettingsCard");
        Assert.Contains(card.Descendants(), element =>
            element.Name.LocalName == "TextBlock" && (string?)element.Attribute("Text") == "Notification area");
        Assert.Contains(card.Descendants(), element =>
            element.Name.LocalName == "CheckBox" &&
            (string?)element.Attribute("Content") == "Keep running in the notification area" &&
            (string?)element.Attribute("Command") == "{Binding NotificationArea.ToggleCommand}" &&
            (string?)element.Attribute("IsChecked") == "{Binding NotificationArea.IsEnabled, Mode=OneWay}");
        XElement windowsCard = general.Descendants().Single(element =>
            (string?)element.Attribute(x + "Name") == "WindowsNotificationsSettingsCard");
        Assert.Contains(windowsCard.Descendants(), element =>
            element.Name.LocalName == "CheckBox" &&
            (string?)element.Attribute("Content") == "Show Windows notifications" &&
            (string?)element.Attribute("Command") == "{Binding NotificationArea.ToggleWindowsNotificationsCommand}" &&
            (string?)element.Attribute("IsChecked") == "{Binding NotificationArea.ShowWindowsNotifications, Mode=OneWay}");
    }

    [Fact]
    public void HideNotRelevantSettingAndHelpNameStatusesInStatusColouredChips()
    {
        XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
        XDocument settings = LoadWpfXaml("Views", "SettingsView.xaml");
        XElement card = settings.Descendants().Single(element =>
            (string?)element.Attribute(x + "Name") == "NotRelevantSettingsCard");
        Assert.Contains(card.Descendants(), element =>
            element.Name.LocalName == "CheckBox" &&
            (string?)element.Attribute("Content") == "Hide Not relevant entities" &&
            (string?)element.Attribute("Command") == "{Binding NotRelevant.ToggleCommand}" &&
            (string?)element.Attribute("IsChecked") == "{Binding NotRelevant.IsEnabled, Mode=OneWay}");
        XElement settingsChip = Assert.Single(card.Descendants(), IsStatusChip);
        Assert.Equal("{x:Static domain:DevelopmentStatus.NotRelevant}", (string?)settingsChip.Attribute("Tag"));
        Assert.Equal("InlineUIContainer", settingsChip.Parent!.Name.LocalName);
        // A TextBlock's own name leaves out embedded elements, so the card's sentence is named in full.
        Assert.Contains("set to Not relevant out of",
            (string?)settingsChip.Parent.Parent!.Attribute("AutomationProperties.Name"));

        XElement[] helpChips = LoadWpfXaml("Views", "HelpView.xaml").Descendants().Where(IsStatusChip).ToArray();
        Assert.Equal(["Not relevant", "In progress", "Reworking", "Not relevant"],
            helpChips.Select(chip => (string?)chip.Attribute("Content")));
        Assert.All(helpChips, chip => Assert.Equal("InlineUIContainer", chip.Parent!.Name.LocalName));
        Assert.All(helpChips, chip => Assert.Equal("{StaticResource HelpInlineParagraphStyle}",
            (string?)chip.Parent!.Parent!.Attribute("Style")));

        // The shape of inline code, in the body font and the status colours.
        XElement chipStyle = LoadWpfXaml("Themes", "EntityTrackerTypography.xaml").Descendants().Single(element =>
            (string?)element.Attribute(x + "Key") == "StatusChipStyle");
        XElement chipBorder = Assert.Single(chipStyle.Descendants(), element => element.Name.LocalName == "Border");
        Assert.Equal("5,2", (string?)chipBorder.Attribute("Padding"));
        Assert.Equal("4", (string?)chipBorder.Attribute("CornerRadius"));
        Assert.DoesNotContain(chipStyle.Descendants(), element => element.Attribute("FontFamily") is not null);
        string[] statuses = chipStyle.Descendants().Where(element => element.Name.LocalName == "Trigger")
            .Select(element => (string?)element.Attribute("Value") ?? string.Empty).ToArray();
        Assert.Equal(Enum.GetNames<DevelopmentStatus>().Where(name => name != nameof(DevelopmentStatus.NotStarted))
            .Select(name => $"{{x:Static domain:DevelopmentStatus.{name}}}").Order(), statuses.Order());
    }

    private static bool IsStatusChip(XElement element) =>
        element.Name.LocalName == "ContentControl" &&
        (string?)element.Attribute("Style") == "{StaticResource StatusChipStyle}";

    [Fact]
    public void PageToolbarsWrapUnderTheirHeadingAndSearchIsInline()
    {
        XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
        foreach (string view in new[] { "PortfolioView.xaml", "ProjectDashboardView.xaml" })
            Assert.Single(LoadWpfXaml("Views", view).Descendants(), element =>
                element.Name.LocalName == "WrapPanel" &&
                (string?)element.Attribute("Style") == "{StaticResource PageToolbarStyle}");
        XDocument workspace = LoadWpfXaml("Views", "TrackerWorkspaceView.xaml");
        XElement[] toolbars = workspace.Descendants()
            .Where(element => (string?)element.Attribute("Style") == "{StaticResource PageToolbarStyle}")
            .ToArray();
        Assert.Equal(3, toolbars.Length);

        // Overview and Archived search from a box in the toolbar; the graph's box finds on Enter.
        Assert.Contains(toolbars[0].Elements(), element =>
            (string?)element.Attribute(x + "Name") == "OverviewSearchTextBox");
        Assert.Contains(toolbars[2].Elements(), element =>
            (string?)element.Attribute(x + "Name") == "ArchivedSearchTextBox");
        Assert.DoesNotContain(workspace.Descendants(), element =>
            (string?)element.Attribute("Command") == "{Binding FindCommand}");
        Assert.DoesNotContain(workspace.Descendants(), element =>
            ((string?)element.Attribute("Visibility"))?.Contains("SearchOpen", StringComparison.Ordinal) == true);
    }

    [Fact]
    public void DependencyGraphToolbarCannotResizeAndMoveTheMap()
    {
        // Regression: a selection description above the map wrapped onto a second line when an
        // entity was clicked, pushing the map down so a double-click missed the entity.
        XDocument workspace = LoadWpfXaml("Views", "TrackerWorkspaceView.xaml");
        XElement page = workspace.Descendants().Single(element =>
            (string?)element.Attribute(XName.Get("Name", "http://schemas.microsoft.com/winfx/2006/xaml")) == "DependencyGraphPage");
        XElement[] aboveMap = page.Elements()
            .Where(element => (string?)element.Attribute("Grid.Row") is null or "0" or "1" or "2")
            .SelectMany(element => element.DescendantsAndSelf())
            .ToArray();

        Assert.DoesNotContain(aboveMap, element =>
            element.Name.LocalName == "TextBlock" &&
            ((string?)element.Attribute("Text"))?.StartsWith("{Binding", StringComparison.Ordinal) == true &&
            (string?)element.Attribute("TextWrapping") == "Wrap");
        Assert.DoesNotContain(aboveMap, element => element.Attributes().Any(attribute =>
            attribute.Value.Contains("Selected", StringComparison.Ordinal) ||
            attribute.Value.Contains("SelectionDescription", StringComparison.Ordinal)));
    }

    [Fact]
    public void OverviewExportShowsTheExportIconBeforeItsLabel()
    {
        // Regression (#119): a down arrow after "Export" read as a drop-down, not as exporting.
        XDocument workspace = LoadWpfXaml("Views", "TrackerWorkspaceView.xaml");
        XElement button = workspace.Descendants().Single(element =>
            (string?)element.Attribute(XName.Get("Name", "http://schemas.microsoft.com/winfx/2006/xaml")) == "OverviewExportButton");
        XElement label = Assert.Single(button.Elements());

        Assert.Equal("IconLabel", label.Name.LocalName);
        Assert.Equal("Icon.ArrowExportUp", (string?)label.Attribute("IconKey"));
        Assert.Equal("Export", (string?)label.Attribute("Text"));
    }

    [Fact]
    public void TheGitIdentityDialogsCancelButtonFitsBothLabelsWithoutResizing()
    {
        // #125: Cancel turns into "Confirm cancel"; both labels share one cell, the second hidden
        // rather than collapsed, so the button is always as wide as the longer one.
        XDocument dialog = LoadWpfXaml("Views", "GitIdentityDialog.xaml");
        XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
        XElement button = dialog.Descendants().Single(element => (string?)element.Attribute(x + "Name") == "CancelButton");
        XElement cell = Assert.Single(button.Elements(), element => element.Name.LocalName == "Grid");
        XElement[] labels = cell.Elements().Where(element => element.Name.LocalName == "TextBlock").ToArray();

        Assert.Equal(["Cancel", "Confirm cancel"], labels.Select(label => (string?)label.Attribute("Text")));
        Assert.DoesNotContain(dialog.Descendants(), element => element.Attributes().Any(attribute =>
            attribute.Name.LocalName == "Value" && attribute.Value == "Collapsed") &&
            labels.Contains(element.Ancestors().FirstOrDefault(ancestor => ancestor.Name.LocalName == "TextBlock")));
        // Esc does what Cancel does.
        XElement modal = Assert.Single(dialog.Root!.Elements(), element => element.Name.LocalName == "ModalDialog");
        Assert.Equal((string?)button.Attribute("Click"), (string?)modal.Attribute("CancelRequested"));
    }

    [Fact]
    public void WarningIconsAreAmberAndTheProgressBoxesHaveNone()
    {
        // Every Warning icon uses the caution colour, set on the icon or on the button around it; the
        // aggregate progress boxes show their counts without warning icons.
        string views = Path.Combine(FindRepositoryRoot(AppContext.BaseDirectory), "src", "EntityTracker.Wpf", "Views");
        XElement[] icons = Directory.EnumerateFiles(views, "*.xaml")
            .SelectMany(path => XDocument.Load(path).Descendants())
            .Where(element => element.Name.LocalName == "Icon" && (string?)element.Attribute("IconKey") == "Icon.Warning")
            .ToArray();

        Assert.NotEmpty(icons);
        Assert.All(icons, icon => Assert.Contains("Brush.Caution",
            (string?)icon.Attribute("Foreground") ?? string.Concat(icon.Parent!.Descendants()
                .Where(static setter => (string?)setter.Attribute("Property") == "Foreground")
                .Select(static setter => (string?)setter.Attribute("Value"))),
            StringComparison.Ordinal));
        Assert.DoesNotContain(LoadWpfXaml("Views", "AggregateProgressView.xaml").Descendants(),
            static element => element.Name.LocalName == "Icon");
    }

    [Fact]
    public void ClosingTheWindowWaitsForARunningProjectSync()
    {
        string code = File.ReadAllText(Path.Combine(FindRepositoryRoot(AppContext.BaseDirectory),
            "src", "EntityTracker.Wpf", "MainWindow.xaml.cs"));
        int handler = code.IndexOf("private void OnClosing(", StringComparison.Ordinal);
        string body = code[handler..code.IndexOf("private void OnClosed(", StringComparison.Ordinal)];

        Assert.Contains("Closing += OnClosing;", code, StringComparison.Ordinal);
        Assert.Contains("_viewModel.HasActiveProjectSync", body, StringComparison.Ordinal);
        Assert.Contains("e.Cancel = true;", body, StringComparison.Ordinal);
        Assert.Contains("Close();", body, StringComparison.Ordinal);
        // #109: closing syncs the changes not synced yet first, with a way out, and stays open when it can't.
        Assert.Contains("HasUnsyncedProjectChangesAsync", body, StringComparison.Ordinal);
        Assert.Contains("SyncBeforeClosingAsync", body, StringComparison.Ordinal);
        Assert.Contains("\"Close without syncing\"", body, StringComparison.Ordinal);
        Assert.Contains("_updates?.IsRequired == true", body, StringComparison.Ordinal);
    }

    [Fact]
    public void SettingsAbout_ChecksForUpdatesAndUpdatesAfterARunningSync()
    {
        // #214: About checks for updates on demand, and Update waits for a running sync instead of refusing.
        XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
        XDocument settings = LoadWpfXaml("Views", "SettingsView.xaml");
        XElement Named(string name) => settings.Descendants().Single(element => (string?)element.Attribute(x + "Name") == name);

        XElement check = Named("AboutCheckForUpdatesButton");
        XElement update = Named("AboutUpdateButton");
        Assert.Equal("{Binding CheckForUpdatesCommand}", (string?)check.Attribute("Command"));
        Assert.Equal("{StaticResource SecondaryButtonStyle}", (string?)check.Attribute("Style"));
        // Icon and text, at the card's right edge, beside the line each acts on.
        XElement checkLabel = Assert.Single(check.Elements(), static element => element.Name.LocalName == "IconLabel");
        Assert.Equal(("Icon.ArrowClockwise", "Check for updates"), ((string?)checkLabel.Attribute("IconKey"), (string?)checkLabel.Attribute("Text")));
        XElement updateLabel = Assert.Single(update.Elements(), static element => element.Name.LocalName == "IconLabel");
        Assert.Equal(("Icon.ArrowDownload", "{Binding UpdateLabel}"), ((string?)updateLabel.Attribute("IconKey"), (string?)updateLabel.Attribute("Text")));
        foreach (XElement button in new[] { check, update })
        {
            Assert.Equal("Right", (string?)button.Attribute("DockPanel.Dock"));
            Assert.Equal("DockPanel", button.Parent!.Name.LocalName);
        }

        string code = File.ReadAllText(Path.Combine(FindRepositoryRoot(AppContext.BaseDirectory), "src", "EntityTracker.Wpf", "MainWindow.xaml.cs"));
        int start = code.IndexOf("private async Task InstallAvailableUpdateAsync(", StringComparison.Ordinal);
        string install = code[start..code.IndexOf("private UpdateBlocker CurrentUpdateBlocker()", start, StringComparison.Ordinal)];
        Assert.Contains("UpdateWait.UntilFreeAsync(CurrentUpdateBlocker", install, StringComparison.Ordinal);
        Assert.Contains("\"Cancel update\"", install, StringComparison.Ordinal);
        Assert.Contains("_viewModel.OfferUpdateCheck(CheckForUpdatesAsync);", code, StringComparison.Ordinal);
    }

    [Fact]
    public void ANoticesButtonIsNamedForScreenReaders()
    {
        string wpfRoot = Path.Combine(FindRepositoryRoot(AppContext.BaseDirectory), "src", "EntityTracker.Wpf");
        XDocument window = XDocument.Load(Path.Combine(wpfRoot, "MainWindow.xaml"));
        XElement action = window.Descendants().Single(element => element.Name.LocalName == "Button" &&
            (string?)element.Attribute("Command") == "{Binding ActionCommand}");

        Assert.Equal("{Binding ActionLabel}", (string?)action.Attributes()
            .Single(attribute => attribute.Name.LocalName == "AutomationProperties.Name"));
    }

    [Fact]
    public void ANoticeStartsItsEntryAnimationOnceTheWindowIsIdle()
    {
        // #190: an animation started in a frame spent on a slow reload is over before it is first drawn.
        string code = File.ReadAllText(Path.Combine(FindRepositoryRoot(AppContext.BaseDirectory),
            "src", "EntityTracker.Wpf", "MainWindow.xaml.cs"));
        string loaded = code[code.IndexOf("private void OnNotificationLoaded", StringComparison.Ordinal)..];
        loaded = loaded[..loaded.IndexOf("private void AnimateNotificationExit", StringComparison.Ordinal)];

        Assert.True(
            loaded.IndexOf("Dispatcher.BeginInvoke", StringComparison.Ordinal) <
            loaded.IndexOf("scale.BeginAnimation", StringComparison.Ordinal));
        Assert.Contains("DispatcherPriority.ApplicationIdle", loaded, StringComparison.Ordinal);
        // A zero scale leaves the text no width, so the notice would overshoot while opening.
        Assert.Contains("new(1, NotificationClosedScale)", loaded, StringComparison.Ordinal);
        Assert.Contains("new DoubleAnimation(NotificationClosedScale, 1, duration)", loaded, StringComparison.Ordinal);
    }

    [Fact]
    public void TheCoralMenuItemTemplateIsSetTheWayTheFluentStyleSetsItsOwn()
    {
        XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
        XElement style = LoadWpfXaml("Themes", "EntityTrackerComponents.xaml").Descendants()
            .Single(element => (string?)element.Attribute(x + "Key") == "DangerMenuItemStyle");

        // Fluent's MenuItem style chooses a template per role with triggers, and a trigger beats a setter.
        XElement template = style.Descendants().Single(static element => element.Name.LocalName == "ControlTemplate");
        XElement trigger = template.Ancestors().First(static element => element.Name.LocalName == "Trigger");
        Assert.Equal("Role", (string?)trigger.Attribute("Property"));
        Assert.Equal("SubmenuItem", (string?)trigger.Attribute("Value"));
    }

    [Theory]
    [InlineData("PortfolioView.xaml", "OnRecycleProject")]
    [InlineData("ProjectDashboardView.xaml", "OnRecycleTracker")]
    [InlineData("ProjectSchemasView.xaml", "OnRecycleSchema")]
    public void ACardsMenuIsTheNativeDropdownWithACoralRecycle(string view, string recycleHandler)
    {
        string wpfRoot = Path.Combine(FindRepositoryRoot(AppContext.BaseDirectory), "src", "EntityTracker.Wpf");
        XDocument page = XDocument.Load(Path.Combine(wpfRoot, "Views", view));

        XElement recycle = page.Descendants().Single(element => element.Name.LocalName == "MenuItem" &&
            (string?)element.Attribute("Click") == recycleHandler);
        Assert.Equal("Re_cycle", (string?)recycle.Attribute("Header"));
        Assert.Equal("{StaticResource DangerMenuItemStyle}", (string?)recycle.Attribute("Style"));
        Assert.StartsWith("{Binding Name", (string?)recycle.Attributes()
            .Single(attribute => attribute.Name.LocalName == "AutomationProperties.Name"), StringComparison.Ordinal);
        Assert.Equal("_Rename", (string?)recycle.ElementsBeforeSelf().First().Attribute("Header"));
        Assert.Equal("ContextMenu", recycle.Parent!.Name.LocalName);
        Assert.DoesNotContain(page.Descendants(), element => element.Name.LocalName == "Canvas");
    }

    [Theory]
    [InlineData("TrackerWorkspaceView.xaml")]
    [InlineData("ProjectSchemasView.xaml")]
    public void NewEntityIsAPagesPrimaryAction(string view)
    {
        XDocument page = LoadWpfXaml("Views", view);

        IEnumerable<XElement> newEntity = page.Descendants().Where(static element =>
            element.Name.LocalName == "Button" &&
            ((string?)element.Attribute("Command"))?.Contains("OpenCreateEntityCommand", StringComparison.Ordinal) == true ||
            (string?)element.Attribute(XName.Get("Name", "http://schemas.microsoft.com/winfx/2006/xaml")) == "NewSchemaEntityButton");
        Assert.NotEmpty(newEntity);
        Assert.All(newEntity, static button =>
            Assert.Equal("{StaticResource PrimaryButtonStyle}", (string?)button.Attribute("Style")));
    }

    [Theory]
    [InlineData("PortfolioView.xaml", "OnOpenProject", null)]
    [InlineData("ProjectDashboardView.xaml", "OnOpenTracker", null)]
    [InlineData("ProjectSchemasView.xaml", null, "OpenSchemaCommand")]
    public void OpeningACardIsItsPrimaryAction(string view, string? click, string? command)
    {
        XElement open = LoadWpfXaml("Views", view).Descendants().Single(element =>
            element.Name.LocalName == "Button" &&
            (click is not null
                ? (string?)element.Attribute("Click") == click
                : ((string?)element.Attribute("Command"))?.Contains(command!, StringComparison.Ordinal) == true));

        Assert.Equal("{StaticResource PrimaryButtonStyle}", (string?)open.Attribute("Style"));
    }

    [Fact]
    public void ExportIsSecondaryAndRetiringIsCoral()
    {
        XDocument workspace = LoadWpfXaml("Views", "TrackerWorkspaceView.xaml");
        Assert.Equal("{StaticResource SecondaryButtonStyle}", (string?)workspace.Descendants()
            .Single(static element => (string?)element.Attribute(XName.Get("Name", "http://schemas.microsoft.com/winfx/2006/xaml")) == "OverviewExportButton")
            .Attribute("Style"));
        Assert.Equal("{StaticResource SecondaryButtonStyle}", (string?)workspace.Descendants()
            .Single(static element => (string?)element.Attribute("Command") == "{Binding ExportPngCommand}")
            .Attribute("Style"));

        XElement retire = LoadWpfXaml("Views", "ProjectDevelopersView.xaml").Descendants()
            .Single(static element => (string?)element.Attribute("Content") == "_Retire developer");
        Assert.Equal("{StaticResource DangerButtonStyle}", (string?)retire.Attribute("Style"));
    }

    [Fact]
    public void SyncNowIsThePrimaryActionOnlyWhileSomethingIsWaiting()
    {
        XDocument dashboard = LoadWpfXaml("Views", "ProjectDashboardView.xaml");
        XName name = XName.Get("Name", "http://schemas.microsoft.com/winfx/2006/xaml");
        XElement primary = dashboard.Descendants().Single(element => (string?)element.Attribute(name) == "SyncNowPrimaryButton");
        XElement quiet = dashboard.Descendants().Single(element => (string?)element.Attribute(name) == "SyncNowQuietButton");

        Assert.Equal("{StaticResource PrimaryButtonStyle}", (string?)primary.Attribute("Style"));
        Assert.Contains("HasPendingAction", (string?)primary.Attribute("Visibility"), StringComparison.Ordinal);
        Assert.Equal("{StaticResource SecondaryButtonStyle}", (string?)quiet.Attribute("Style"));
        Assert.Contains("HasNoPendingAction", (string?)quiet.Attribute("Visibility"), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("PortfolioView.xaml", 1)]
    [InlineData("ProjectDashboardView.xaml", 1)]
    [InlineData("ProjectDevelopersView.xaml", 1)]
    [InlineData("ProjectReportView.xaml", 1)]
    [InlineData("ProjectSchemasView.xaml", 2)]
    [InlineData("HelpView.xaml", 1)]
    [InlineData("SettingsView.xaml", 1)]
    [InlineData("TrackerWorkspaceView.xaml", 3)]
    public void EveryPageUsesTheSharedHeader(string view, int headers)
    {
        XDocument page = LoadWpfXaml("Views", view);

        Assert.Equal(headers, page.Descendants().Count(static element => element.Name.LocalName == "PageHeader"));
        // A breadcrumb is the one heading a page writes itself, and it goes inside the header.
        Assert.All(page.Descendants().Where(static element =>
                (string?)element.Attribute("Style") == "{StaticResource PageHeadingTextStyle}"),
            static heading => Assert.Equal("PageHeader.Heading", heading.Parent!.Name.LocalName));
    }

    [Theory]
    [InlineData("AggregateProgressView.xaml")]
    [InlineData("PortfolioView.xaml")]
    [InlineData("ProjectDashboardView.xaml")]
    [InlineData("ProjectReportView.xaml")]
    [InlineData("SettingsView.xaml")]
    public void SectionHeadingsAndRepeatedValuesTakeTheirSizeFromTheTheme(string view)
    {
        XDocument page = LoadWpfXaml("Views", view);

        // Anything at a heading's size or larger has a named role; smaller text may still set its own size.
        Assert.DoesNotContain(page.Descendants(), static element =>
            element.Name.LocalName is "TextBlock" or "Label" &&
            int.TryParse((string?)element.Attribute("FontSize"), out int size) && size >= 16);
    }

    [Fact]
    public void ALabelUsedAsASectionHeadingHasTheThemesTextColour()
    {
        // A style of its own replaces the Fluent Label style, colour included, so dark mode needs this.
        XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
        XElement label = LoadWpfXaml("Themes", "EntityTrackerTypography.xaml").Descendants()
            .Single(element => (string?)element.Attribute(x + "Key") == "SectionHeadingLabelStyle");

        Assert.Contains(label.Elements(), static setter =>
            (string?)setter.Attribute("Property") == "Foreground" &&
            (string?)setter.Attribute("Value") == "{DynamicResource Brush.Text.Primary}");
    }

    [Fact]
    public void ExportingTheReportUsesTheSameIconAsExportingTheOverview()
    {
        XElement label = LoadWpfXaml("Views", "ProjectReportView.xaml").Descendants()
            .Single(static element => (string?)element.Attribute("Command") == "{Binding ExportCommand}")
            .Elements().Single(static element => element.Name.LocalName == "IconLabel");
        XElement overview = LoadWpfXaml("Views", "TrackerWorkspaceView.xaml").Descendants()
            .Single(static element => (string?)element.Attribute(XName.Get("Name", "http://schemas.microsoft.com/winfx/2006/xaml")) == "OverviewExportButton")
            .Elements().Single(static element => element.Name.LocalName == "IconLabel");

        Assert.Equal("Export HTML", (string?)label.Attribute("Text"));
        Assert.Equal((string?)overview.Attribute("IconKey"), (string?)label.Attribute("IconKey"));
    }

    [Theory]
    [InlineData("ProjectDashboardView.xaml", "ProjectDashboard")]
    [InlineData("ProjectReportView.xaml", "ProjectReport")]
    [InlineData("ProjectDevelopersView.xaml", "Developers")]
    [InlineData("ProjectSchemasView.xaml", "Schemas")]
    public void ProjectPagesCarryTheProjectTabsUnderTheName(string view, string page)
    {
        XElement tabs = Assert.Single(LoadWpfXaml("Views", view).Descendants(), static element =>
            element.Name.LocalName == "ProjectTabs");

        Assert.Equal(page, (string?)tabs.Attribute("Current"));
        Assert.Equal("PageHeader.Tabs", tabs.Parent!.Name.LocalName);
        Assert.NotNull(tabs.Parent.Parent!.Attribute("Title"));
    }

    [Fact]
    public void TabsKeepTheRoomOfTheirBoldLabelAndSitOnALine()
    {
        XName key = XName.Get("Key", "http://schemas.microsoft.com/winfx/2006/xaml");
        XName name = XName.Get("Name", "http://schemas.microsoft.com/winfx/2006/xaml");
        XDocument components = LoadWpfXaml("Themes", "EntityTrackerComponents.xaml");

        XElement keeper = components.Descendants().Single(element => (string?)element.Attribute(name) == "TabWidthKeeper");
        Assert.Equal("Hidden", (string?)keeper.Attribute("Visibility"));
        Assert.Equal("SemiBold", (string?)keeper.Attribute("FontWeight"));

        XElement line = components.Descendants().Single(element => (string?)element.Attribute(key) == "TextTabControlStyle")
            .Descendants().Single(static element => element.Name.LocalName == "Border");
        Assert.Equal("0,0,0,1", (string?)line.Attribute("BorderThickness"));

        // TabPanel takes a tab's own margin off its width, which cuts off the highlight's right corners.
        XElement tab = components.Descendants().Single(element => (string?)element.Attribute(key) == "TextTabItemStyle");
        Assert.DoesNotContain(tab.Elements(), static setter => (string?)setter.Attribute("Property") == "Margin");
    }

    [Fact]
    public void AnOpenSchemaHasABreadcrumbInPlaceOfTheProjectTabs()
    {
        XDocument schemas = LoadWpfXaml("Views", "ProjectSchemasView.xaml");
        XElement editor = schemas.Descendants().Single(static element =>
            (string?)element.Attribute(XName.Get("Name", "http://schemas.microsoft.com/winfx/2006/xaml")) == "SchemaEditorPage");

        Assert.DoesNotContain(editor.Descendants(), static element => element.Name.LocalName == "ProjectTabs");
        Assert.Contains(editor.Descendants(), static element =>
            (string?)element.Attribute("Command") == "{Binding DataContext.BackToListCommand, ElementName=SchemasRoot}");
    }

    [Fact]
    public void SettingsGroupsAreTheSameSizeAsOtherSectionHeadings()
    {
        XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
        XElement group = LoadWpfXaml("Views", "SettingsView.xaml").Descendants()
            .Single(element => (string?)element.Attribute(x + "Key") == "SettingsGroupHeadingStyle");

        Assert.Equal("{StaticResource SectionHeadingTextStyle}", (string?)group.Attribute("BasedOn"));
        Assert.DoesNotContain(group.Elements(), static setter => (string?)setter.Attribute("Property") == "FontSize");
    }

    [Fact]
    public void NotificationsAnimateInAndOutRegardlessOfTheWindowsAnimationSetting()
    {
        string wpfRoot = Path.Combine(FindRepositoryRoot(AppContext.BaseDirectory), "src", "EntityTracker.Wpf");
        XDocument window = XDocument.Load(Path.Combine(wpfRoot, "MainWindow.xaml"));
        XElement template = window.Descendants().Single(element => element.Name.LocalName == "DataTemplate" &&
            ((string?)element.Attribute("DataType"))?.Contains("NotificationItem", StringComparison.Ordinal) == true);
        XElement closing = template.Descendants().Single(element => element.Name.LocalName == "DataTrigger" &&
            (string?)element.Attribute("Binding") == "{Binding IsClosing}");

        // The exit is measured and played from code: slide out of the window, then close the space.
        Assert.DoesNotContain(closing.Descendants(), element => element.Name.LocalName == "Storyboard");
        Assert.Contains(closing.Elements(), element => element.Name.LocalName == "Setter" &&
            (string?)element.Attribute("Property") == "IsHitTestVisible" && (string?)element.Attribute("Value") == "False");
        Assert.Contains(template.Descendants(), element => element.Name.LocalName == "ScaleTransform");
        // Changes of size (e.g. a sync finishing) glide instead of jumping.
        XElement resizer = template.Descendants().Single(element => element.Name.LocalName == "SmoothHeightDecorator");
        Assert.Contains(resizer.Elements(), element =>
            (string?)element.Attribute("{http://schemas.microsoft.com/winfx/2006/xaml}Name") == "NotificationCard");
        string code = File.ReadAllText(Path.Combine(wpfRoot, "MainWindow.xaml.cs"));
        Assert.Contains("AnimateNotificationExit", code, StringComparison.Ordinal);
        Assert.DoesNotContain("ClientAreaAnimation", code, StringComparison.Ordinal);
        Assert.Contains("MainWindow.NotificationExitDuration",
            File.ReadAllText(Path.Combine(wpfRoot, "App.xaml.cs")), StringComparison.Ordinal);
        Assert.True(MainWindow.NotificationExitDuration >= MainWindow.NotificationSlideOut + MainWindow.NotificationCollapse);

        // The panel has no padding that would vanish at once when the last card leaves.
        XElement panel = window.Descendants().Single(element => element.Name.LocalName == "Border" &&
            element.Descendants().Any(child => (string?)child.Attribute("{http://schemas.microsoft.com/winfx/2006/xaml}Name") == "NotificationScrollViewer"));
        Assert.Null(panel.Attribute("Padding"));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(226)]
    [InlineData(400)]
    public void LeavingNotificationsTravelPastTheWindowsLeftEdge(double rightEdge)
    {
        double distance = MainWindow.SlideOutDistance(rightEdge);

        Assert.True(distance < 0);
        Assert.True(rightEdge + distance < 0, "The card's right edge must end left of the window.");
    }

    [Fact]
    public void ActionOutcomesAreReportedInTheNotificationCenterNotOnThePage()
    {
        string wpfRoot = Path.Combine(FindRepositoryRoot(AppContext.BaseDirectory), "src", "EntityTracker.Wpf");
        // Results and errors of actions go to the sidebar notification center; only inline validation,
        // search hints and errors inside modal dialogs stay next to their controls.
        string[] removed =
        [
            "{Binding OperationMessage}", "OverviewErrorMessage", "Progress.ExportMessage", "Progress.ErrorMessage",
            "ArchiveErrorMessage", "PurgeErrorMessage", "CopyMessage", "PortfolioReporting.ErrorMessage",
            "ProjectReporting.ErrorMessage", "Developers.ErrorMessage", "Appearance.ErrorMessage",
            "LocalIdentity.ErrorMessage", "ResponsibilitySearch.ErrorMessage", "OverviewExport.ErrorMessage",
            "GraphSettings.ErrorMessage", "AutoSync.ErrorMessage", "{Binding HasMessage"
        ];
        string[] pages = ["MainWindow.xaml", Path.Combine("Views", "TrackerWorkspaceView.xaml"),
            Path.Combine("Views", "PortfolioView.xaml"), Path.Combine("Views", "ProjectDashboardView.xaml"),
            Path.Combine("Views", "AggregateProgressView.xaml"), Path.Combine("Views", "ProjectDevelopersView.xaml"),
            Path.Combine("Views", "SettingsView.xaml"), Path.Combine("Views", "HelpView.xaml")];

        // What a dialog shows inside itself is not on the page.
        static string OutsideDialogs(string path)
        {
            XDocument document = XDocument.Load(path);
            document.Descendants().Where(static element => element.Name.LocalName == "ModalDialog").ToList()
                .ForEach(static dialog => dialog.Remove());
            return document.ToString(SaveOptions.DisableFormatting);
        }

        string[] offenders = pages
            .SelectMany(page => removed
                .Where(binding => OutsideDialogs(Path.Combine(wpfRoot, page)).Contains(binding, StringComparison.Ordinal))
                .Select(binding => $"{page}: {binding}"))
            .ToArray();
        Assert.Empty(offenders);
        Assert.DoesNotContain("{Binding ErrorMessage}",
            File.ReadAllText(Path.Combine(wpfRoot, "Views", "AggregateProgressView.xaml")), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("DependencyGraphSearchBox", "Label", "{Binding ChooseSuggestionCommand}")]
    [InlineData("ManualDependencyComboBox", "SourceName", "{Binding ManualCreation.AddExistingCommand}")]
    [InlineData("EditorDependencyComboBox", "SourceName", "{Binding Editor.AddExistingCommand}")]
    [InlineData("ManualGroupComboBox", null, "{Binding ManualCreation.UseGroupSuggestionCommand}")]
    [InlineData("EditorGroupComboBox", null, "{Binding Editor.UseGroupSuggestionCommand}")]
    public void EverySuggestingBoxUsesTheSharedSuggestionComboBox(string name, string? displayMember, string choose)
    {
        XDocument workspace = LoadWpfXaml("Views", "TrackerWorkspaceView.xaml");
        XElement box = workspace.Descendants().Single(element =>
            (string?)element.Attribute(XName.Get("Name", "http://schemas.microsoft.com/winfx/2006/xaml")) == name);

        Assert.Equal("SuggestionComboBox", box.Name.LocalName);
        Assert.Equal("{StaticResource SuggestionComboBoxStyle}", (string?)box.Attribute("Style"));
        Assert.Equal(displayMember, (string?)box.Attribute("DisplayMemberPath"));
        Assert.Equal(choose, (string?)box.Attribute("ChooseCommand"));
        Assert.Null(box.Attribute("SelectedItem"));
    }

    [Fact]
    public void NoPlainComboBoxOpensItsOwnSuggestionList()
    {
        string[] offenders = Directory.EnumerateFiles(Path.Combine(FindRepositoryRoot(AppContext.BaseDirectory),
                "src", "EntityTracker.Wpf"), "*.xaml", SearchOption.AllDirectories)
            .Where(path => !path.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}") &&
                           !path.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}"))
            .SelectMany(path => XDocument.Load(path).Descendants()
                .Where(element => element.Name.LocalName == "ComboBox" && element.Attribute("IsDropDownOpen") is not null)
                .Select(element => $"{Path.GetFileName(path)}: {(string?)element.Attribute(XName.Get("Name", "http://schemas.microsoft.com/winfx/2006/xaml"))}"))
            .ToArray();

        Assert.Empty(offenders);
    }

    private static readonly XName PlaceholderText = XName.Get("Placeholder.Text", "clr-namespace:EntityTracker.Wpf.Controls");

    [Fact]
    public void EveryEditableTextFieldExplainsWhatToTypeWithAPlaceholder()
    {
        string[] offenders = Directory.EnumerateFiles(Path.Combine(FindRepositoryRoot(AppContext.BaseDirectory),
                "src", "EntityTracker.Wpf"), "*.xaml", SearchOption.AllDirectories)
            .Where(path => !path.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}") &&
                           !path.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}"))
            .SelectMany(path => XDocument.Load(path).Descendants()
                .Where(element =>
                    (element.Name.LocalName == "TextBox" && (string?)element.Attribute("IsReadOnly") != "True") ||
                    element.Name.LocalName == "SuggestionComboBox" ||
                    (element.Name.LocalName == "ComboBox" && (string?)element.Attribute("IsEditable") == "True"))
                .Where(element => string.IsNullOrWhiteSpace((string?)element.Attribute(PlaceholderText)))
                // The notes fields are explained by their label and help line, so they stay empty.
                .Where(element => (string?)element.Attribute("AutomationProperties.Name") is not ("Internal notes" or "Shared notes"))
                .Select(element => $"{Path.GetFileName(path)}: " +
                    ((string?)element.Attribute(XName.Get("Name", "http://schemas.microsoft.com/winfx/2006/xaml")) ??
                     (string?)element.Attribute("AutomationProperties.Name"))))
            .ToArray();

        Assert.Empty(offenders);
    }

    [Fact]
    public void DependencyGraphSearchSuggestsLikeTheDependencySearchAndOpensWithCtrlF()
    {
        XDocument workspace = LoadWpfXaml("Views", "TrackerWorkspaceView.xaml");
        XElement search = workspace.Descendants().Single(element =>
            (string?)element.Attribute(XName.Get("Name", "http://schemas.microsoft.com/winfx/2006/xaml")) == "DependencyGraphSearchBox");

        Assert.Equal("SuggestionComboBox", search.Name.LocalName);
        Assert.Equal("Find entity in dependency graph", (string?)search.Attribute("AutomationProperties.Name"));
        Assert.Equal("{Binding Suggestions}", (string?)search.Attribute("ItemsSource"));
        Assert.Equal("{Binding SearchText, UpdateSourceTrigger=PropertyChanged}", (string?)search.Attribute("Text"));
        Assert.Equal("{Binding IsSuggestionsOpen}", (string?)search.Attribute("IsDropDownOpen"));
        Assert.Equal("{Binding ChooseSuggestionCommand}", (string?)search.Attribute("ChooseCommand"));
        Assert.Equal("{Binding FindCommand}", (string?)search.Attribute("SubmitCommand"));
        Assert.Equal("Label", (string?)search.Attribute("DisplayMemberPath"));
        // Ctrl+F focuses the box; its hint must not pop up just because it has the keyboard focus.
        Assert.Equal("False", (string?)search.Attribute("ToolTipService.ShowsToolTipOnKeyboardFocus"));

        string code = File.ReadAllText(Path.Combine(FindRepositoryRoot(AppContext.BaseDirectory),
            "src", "EntityTracker.Wpf", "Views", "TrackerWorkspaceView.xaml.cs"));
        int open = code.IndexOf("public bool TryOpenCurrentSearch()", StringComparison.Ordinal);
        int graphBranch = code.IndexOf("MainWindowTab.DependencyGraph", open, StringComparison.Ordinal);
        Assert.True(open >= 0 && graphBranch > open && graphBranch < code.IndexOf("GetCurrentEntityTable();", open, StringComparison.Ordinal));
        Assert.Contains("DependencyGraphSearchBox.Focus()", code, StringComparison.Ordinal);
        // Esc closes the suggestions, then leaves the search box for the map.
        Assert.Contains("DependencyGraphSearchBox.IsKeyboardFocusWithin", code, StringComparison.Ordinal);
        Assert.Contains("DependencyGraphCanvas.Focus()", code, StringComparison.Ordinal);
    }

    [Fact]
    public void DependencyGraphHighlightDropdownSitsInTheFilterRow()
    {
        XDocument workspace = LoadWpfXaml("Views", "TrackerWorkspaceView.xaml");
        XElement selector = workspace.Descendants().Single(element =>
            (string?)element.Attribute(XName.Get("Name", "http://schemas.microsoft.com/winfx/2006/xaml")) == "DependencyHighlightSelector");

        Assert.Equal("ComboBox", selector.Name.LocalName);
        Assert.Equal("Dependency highlight", (string?)selector.Attribute("AutomationProperties.Name"));
        Assert.Equal("{Binding HighlightMode, Mode=TwoWay}", (string?)selector.Attribute("SelectedValue"));
        Assert.Contains("Ctrl+click", (string?)selector.Attribute("ToolTip"), StringComparison.Ordinal);
        Assert.Contains(selector.ElementsBeforeSelf(), element => (string?)element.Attribute("Content") == "Hide unconnected");
    }

    [Fact]
    public void DependencyGraphViewDropdownSitsLeftOfFitToView()
    {
        XDocument workspace = LoadWpfXaml("Views", "TrackerWorkspaceView.xaml");
        XElement selector = workspace.Descendants().Single(element =>
            (string?)element.Attribute(XName.Get("Name", "http://schemas.microsoft.com/winfx/2006/xaml")) == "DependencyGraphViewSelector");

        Assert.Equal("ComboBox", selector.Name.LocalName);
        Assert.Equal("Dependency graph view", (string?)selector.Attribute("AutomationProperties.Name"));
        Assert.Equal("{Binding View, Mode=TwoWay}", (string?)selector.Attribute("SelectedValue"));
        XElement? next = selector.ElementsAfterSelf().FirstOrDefault();
        Assert.Equal("{Binding FitToViewCommand}", (string?)next?.Attribute("Command"));
    }

    [Fact]
    public void DependencyGraphIsATrackerPageWithAccessibleMap()
    {
        XDocument workspace = LoadWpfXaml("Views", "TrackerWorkspaceView.xaml");
        Assert.Contains(workspace.Descendants(), element =>
            element.Name.LocalName == "TabItem" &&
            (string?)element.Attribute("Tag") == "{x:Static viewModels:MainWindowTab.DependencyGraph}");
        Assert.Contains(workspace.Descendants(), element =>
            element.Name.LocalName == "DependencyGraphCanvas" &&
            (string?)element.Attribute("Graph") == "{Binding}" &&
            (string?)element.Attribute("AutomationProperties.Name") == "Dependency graph");

        XDocument window = LoadWpfXaml("MainWindow.xaml");
        Assert.Contains(window.Descendants(), element =>
            element.Name.LocalName == "ListBox" &&
            (string?)element.Attribute("ItemsSource") == "{Binding SidebarGroups}" &&
            (string?)element.Attribute("SelectedItem") == "{Binding SelectedSidebarEntry, Mode=TwoWay}");
    }

    [Fact]
    public void AutomaticSyncSettingsAndProjectStatusAreAccessible()
    {
        XDocument settings = LoadWpfXaml("Views", "SettingsView.xaml");
        Assert.Contains(settings.Descendants(), element =>
            element.Name.LocalName == "CheckBox" &&
            (string?)element.Attribute("AutomationProperties.Name") == "Enable automatic Project sync" &&
            (string?)element.Attribute("Command") == "{Binding AutoSync.ToggleCommand}");
        Assert.Equal(5, settings.Descendants().Count(element =>
            element.Name.LocalName == "RadioButton" &&
            (string?)element.Attribute("GroupName") == "AutoSyncInterval"));
        XDocument dashboard = LoadWpfXaml("Views", "ProjectDashboardView.xaml");
        // The sync state is the shared icon (a polite live region itself), with its sentence beside it.
        Assert.Contains(dashboard.Descendants(), element =>
            element.Name.LocalName == "SyncStatusIcon" &&
            (string?)element.Attribute("ProjectId") == "{Binding ProjectId}");
    }

    [Fact]
    public void App_EnablesBuiltInSystemFluentTheme()
    {
        XDocument document = LoadWpfXaml("App.xaml");

        Assert.Equal("System", (string?)document.Root?.Attribute("ThemeMode"));
    }

    [Fact]
    public void Theme_IsSplitIntoPaletteIconsTypographyAndComponentsWithOnlyDangerButtonAndSummaryCardTemplates()
    {
        XDocument theme = LoadWpfXaml("Themes", "EntityTrackerTheme.xaml");
        string[] sources = theme
            .Descendants()
            .Where(element => element.Name.LocalName == "ResourceDictionary")
            .Select(element => (string?)element.Attribute("Source"))
            .OfType<string>()
            .ToArray();

        Assert.Equal(
        [
            "EntityTrackerPalette.xaml",
            "EntityTrackerIcons.xaml",
            "EntityTrackerTypography.xaml",
            "EntityTrackerComponents.xaml"
        ],
            sources);

        // Only the danger button and menu item and the summary filter card (shared by the Overview and the Entity
        // comparison) replace a Fluent template.
        XDocument components = LoadWpfXaml("Themes", "EntityTrackerComponents.xaml");
        XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
        string[] templatedStyles = components.Descendants()
            .Where(static element => element.Name.LocalName == "ControlTemplate")
            .Select(element => (string?)element.Ancestors().Last(static ancestor => ancestor.Name.LocalName == "Style")
                .Attribute(x + "Key") ?? string.Empty)
            .Distinct()
            .ToArray();
        Assert.Equal(["SummaryFilterButtonStyle", "DangerButtonStyle", "DangerMenuItemStyle", "TextTabControlStyle", "TextTabItemStyle", "NavigationListItemStyle"], templatedStyles);
    }

    [Fact]
    public void ComponentStyles_ExtendBuiltInFluentControlStyles()
    {
        XDocument components = LoadWpfXaml("Themes", "EntityTrackerComponents.xaml");
        XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
        string[] controlTypes =
        [
            "Button",
            "ToggleButton",
            "TextBox",
            "ComboBox",
            "CheckBox",
            "RadioButton",
            "TabControl",
            "TabItem",
            "ProgressBar",
            "ToolTip"
        ];

        foreach (string controlType in controlTypes)
        {
            XElement style = Assert.Single(components.Descendants(), element =>
                element.Name.LocalName == "Style" &&
                element.Attribute(x + "Key") is null &&
                (string?)element.Attribute("TargetType") == $"{{x:Type {controlType}}}");
            Assert.Equal(
                $"{{StaticResource {{x:Type {controlType}}}}}",
                (string?)style.Attribute("BasedOn"));
        }
    }

    [Fact]
    public void DataGridStyle_UsesPixelScrollingWithRecyclingVirtualization()
    {
        XDocument components = LoadWpfXaml("Themes", "EntityTrackerComponents.xaml");
        XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
        XElement style = Assert.Single(components.Descendants(), element =>
            element.Name.LocalName == "Style" &&
            (string?)element.Attribute(x + "Key") == "EntityTrackerDataGridStyle");
        Dictionary<string, string?> setters = style.Elements()
            .Where(static element => element.Name.LocalName == "Setter")
            .ToDictionary(
                element => (string)element.Attribute("Property")!,
                element => (string?)element.Attribute("Value"));

        Assert.Equal("True", setters["VirtualizingPanel.IsVirtualizing"]);
        Assert.Equal("Recycling", setters["VirtualizingPanel.VirtualizationMode"]);
        Assert.Equal("Pixel", setters["VirtualizingPanel.ScrollUnit"]);
    }

    [Fact]
    public void Palette_UsesDynamicFluentColorsForThemeAwareSemantics()
    {
        XDocument palette = LoadWpfXaml("Themes", "EntityTrackerPalette.xaml");
        Dictionary<string, string> aliases = new()
        {
            ["Brush.Text.Primary"] = "TextFillColorPrimary",
            ["Brush.Text.Secondary"] = "TextFillColorSecondary",
            ["Brush.Surface.Page"] = "ApplicationBackgroundColor",
            ["Brush.Surface.Card"] = "CardBackgroundFillColorDefault",
            ["Brush.Control.Input"] = "ControlSolidFillColorDefault",
            ["Brush.Border.Default"] = "DividerStrokeColorDefault",
            ["Brush.Focus"] = "FocusStrokeColorOuter"
        };
        XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";

        foreach ((string key, string target) in aliases)
        {
            XElement resource = Assert.Single(palette.Descendants(), element =>
                (string?)element.Attribute(x + "Key") == key);
            Assert.Equal("SolidColorBrush", resource.Name.LocalName);
            Assert.Equal(
                $"{{DynamicResource {target}}}",
                (string?)resource.Attribute("Color"));
        }
    }

    [Fact]
    public void Buttons_ShowIconsNotTextSymbolsAndNameEveryIconOnlyButton()
    {
        string wpfRoot = Path.Combine(FindRepositoryRoot(AppContext.BaseDirectory), "src", "EntityTracker.Wpf");
        string[] symbols = ["☰", "⋮", "✕", "×", "▼", "↑", "↓", "⚠", "✓", "↻"];
        List<XElement> iconOnly = [];

        foreach (string file in Directory.EnumerateFiles(wpfRoot, "*.xaml", SearchOption.AllDirectories)
                     .Where(path => !path.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}",
                         StringComparison.Ordinal) && !path.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}",
                         StringComparison.Ordinal)))
        {
            foreach (XElement button in XDocument.Load(file).Descendants()
                         .Where(element => element.Name.LocalName is "Button" or "ToggleButton"))
            {
                string content = ((string?)button.Attribute("Content"))?.Trim() ?? string.Empty;
                Assert.False(symbols.Contains(content), $"{Path.GetFileName(file)}: a button shows '{content}'; use an icon.");

                XElement[] children = button.Elements().Where(child => !child.Name.LocalName.Contains('.')).ToArray();
                if (children.Length == 1 && children[0].Name.LocalName == "Icon") iconOnly.Add(button);
            }
        }

        // An icon says what the button does; its tooltip and automation name carry the words.
        Assert.True(iconOnly.Count >= 6);
        Assert.All(iconOnly, button =>
        {
            Assert.False(string.IsNullOrWhiteSpace((string?)button.Attribute("AutomationProperties.Name")), button.ToString());
            Assert.False(string.IsNullOrWhiteSpace((string?)button.Attribute("ToolTip")), button.ToString());
        });
    }

    [Fact]
    public void HelpOffersAnArticleForEachTopicAndStartsWithGettingStarted()
    {
        XDocument help = LoadWpfXaml("Views", "HelpView.xaml");
        XElement topicList = help.Descendants().Single(element => element.Name.LocalName == "ListBox");
        Assert.Equal("Help topics", (string?)topicList.Attribute("AutomationProperties.Name"));
        Assert.Equal("{StaticResource NavigationListItemStyle}", (string?)topicList.Attribute("ItemContainerStyle"));
        Assert.Equal("0", (string?)topicList.Attribute("SelectedIndex"));

        XElement[] items = topicList.Elements().ToArray();
        Assert.Equal(
            new[] { "Getting started", "Trackers", "Schemas", "Reports and exports", "Recycle bin", "Git sync" },
            items.Select(item => (string?)item.Attribute("Content")));

        XNamespace xaml = "http://schemas.microsoft.com/winfx/2006/xaml";
        XElement[] articles = help.Descendants().Where(element => element.Name.LocalName == "DataTemplate").ToArray();
        Assert.Equal(items.Length, articles.Length);
        Assert.Equal(
            articles.Select(article => $"{{StaticResource {(string?)article.Attribute(xaml + "Key")}}}"),
            items.Select(item => (string?)item.Attribute("Tag")));
        Assert.All(articles, article =>
        {
            Assert.Equal("StackPanel", Assert.Single(article.Elements()).Name.LocalName);
            Assert.Contains(article.Descendants(), heading =>
                (string?)heading.Attribute("Style") == "{StaticResource HelpTopicHeadingStyle}" &&
                (string?)heading.Attribute("Text") == "{Binding}");
        });

        XElement scrollViewer = help.Descendants().Single(element => element.Name.LocalName == "ScrollViewer");
        Assert.Equal("False", (string?)scrollViewer.Attribute("Focusable"));
        Assert.Equal("False", (string?)scrollViewer.Attribute("CanContentScroll"));
        Assert.NotNull(topicList.Attribute("PreviewKeyDown"));

        XElement reader = Assert.Single(scrollViewer.Elements());
        Assert.Equal("ContentPresenter", reader.Name.LocalName);
        Assert.Equal("{Binding SelectedValue, ElementName=HelpTopicList}", (string?)reader.Attribute("ContentTemplate"));
        Assert.Equal("{Binding SelectedItem.Content, ElementName=HelpTopicList}", (string?)reader.Attribute("Content"));
    }

    [Fact]
    public void HelpDistinguishesLiteralPathsSchemaValuesAndKeysFromBodyText()
    {
        XDocument help = LoadWpfXaml("Views", "HelpView.xaml");
        string[] tokens =
        [
            @"%LOCALAPPDATA%\EntityTracker\backups\v<schema-version>",
            "snake_case", "Order line", "order_line", "Entity", "Depends on",
            "Ctrl+1", "Ctrl+2", "Ctrl+3", "Ctrl+N", "Ctrl+F", "Ctrl+E", "Ctrl+click",
            "F5", "Esc", "Enter", "Tab", "+", "−", "0"
        ];
        XElement[] inlineCode = help.Descendants().Where(element =>
            element.Name.LocalName == "ContentControl" &&
            (string?)element.Attribute("Style") == "{StaticResource InlineCodeStyle}")
            .ToArray();
        Assert.All(tokens, token => Assert.Contains(inlineCode, code => (string?)code.Attribute("Content") == token));
        Assert.All(inlineCode, code => Assert.Equal("InlineUIContainer", code.Parent!.Name.LocalName));

        XNamespace xaml = "http://schemas.microsoft.com/winfx/2006/xaml";
        XElement codeStyle = LoadWpfXaml("Themes", "EntityTrackerTypography.xaml").Descendants().Single(element =>
            (string?)element.Attribute(xaml + "Key") == "InlineCodeStyle");
        XElement background = Assert.Single(codeStyle.Descendants(), element => element.Name.LocalName == "Border");
        Assert.Equal("5,2", (string?)background.Attribute("Padding"));
        Assert.Equal("4", (string?)background.Attribute("CornerRadius"));

        XElement shortcut = inlineCode.Single(code => (string?)code.Attribute("Content") == "Ctrl+1");
        XElement paragraph = Assert.IsType<XElement>(shortcut.Parent?.Parent);
        Assert.Equal("Press Ctrl+1 for Overview, Ctrl+2 for Dependency graph, or Ctrl+3 for Archived. Press F5 to refresh.",
            string.Concat(paragraph.Elements().Select(inline =>
                (string?)inline.Attribute("Text") ?? (string?)Assert.Single(inline.Elements()).Attribute("Content"))));
    }

    [Fact]
    public void SchemaReviewAndEntityConfirmationTextUsesTheSharedInlineRenderer()
    {
        (string view, string[] bindings)[] targets =
        [
            ("ProjectSchemasView.xaml",
            [
                "SentenceText", "InTrackerText", "InSchemaText", "LabelText", "LockReasonText"
            ]),
            ("TrackerWorkspaceView.xaml", ["Editor.ArchiveConfirmationText", "Editor.PurgeConfirmationText"])
        ];

        foreach (var (view, bindings) in targets)
        {
            XDocument xaml = LoadWpfXaml("Views", view);
            Assert.All(bindings, binding => Assert.Contains(xaml.Descendants(), element =>
                element.Name.LocalName == "EntityNameTextBlock" &&
                (string?)element.Attribute("EntityText") == $"{{Binding {binding}}}"));
        }
    }

    [Fact]
    public void LegacySchemaSynchronization_IsGone_AndHelpOnlyImportsProjectsAndSchemas()
    {
        string mainWindow = LoadWpfXaml("MainWindow.xaml").ToString(SaveOptions.DisableFormatting);
        string workspace = LoadWpfXaml("Views", "TrackerWorkspaceView.xaml").ToString(SaveOptions.DisableFormatting);
        XDocument help = LoadWpfXaml("Views", "HelpView.xaml");
        string helpText = help.ToString(SaveOptions.DisableFormatting);

        Assert.DoesNotContain("SchemaSynchronization", mainWindow, StringComparison.Ordinal);
        Assert.DoesNotContain("Schema synchronization", mainWindow, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("SchemaSynchronization", workspace, StringComparison.Ordinal);
        Assert.DoesNotContain("ImportCsv", workspace, StringComparison.Ordinal);
        Assert.Contains(help.Descendants(), element =>
            element.Name.LocalName == "PageHeader" && (string?)element.Attribute("Title") == "Help");
        Assert.DoesNotContain("PostgreSQL", helpText, StringComparison.Ordinal);
        Assert.DoesNotContain("Copy SQL", helpText, StringComparison.Ordinal);
        // A Tracker no longer imports CSV files. The file instructions belong to Schemas.
        XNamespace xaml = "http://schemas.microsoft.com/winfx/2006/xaml";
        XElement schemaTopic = help.Descendants().Single(element =>
            (string?)element.Attribute(xaml + "Key") == "SchemasTopic");
        Assert.Contains("Import schema", schemaTopic.ToString(), StringComparison.Ordinal);
        Assert.Contains("Import project", helpText, StringComparison.Ordinal);
        // Importing and exporting a schema file are both explained there, and nowhere else.
        XElement[] fileInstructions = help.Descendants().Where(element =>
            ((string?)element.Attribute("Text"))?.Contains("CSV", StringComparison.Ordinal) == true).ToArray();
        Assert.Equal(2, fileInstructions.Length);
        Assert.All(fileInstructions, element => Assert.Contains(schemaTopic, element.Ancestors()));
    }

    [Fact]
    public void MainWindow_ComposesTypedPersistentShellWithoutLegacyDestinations()
    {
        XDocument document = LoadWpfXaml("MainWindow.xaml");
        string text = document.ToString(SaveOptions.DisableFormatting);
        // The sidebar lists the shell's navigation entries; ShellViewModelTests checks which they are.
        Assert.Contains(document.Descendants(), element =>
            element.Name.LocalName == "ListBox" &&
            (string?)element.Attribute("ItemsSource") == "{Binding SidebarGroups}");
        Assert.Contains(document.Descendants(), element =>
            element.Name.LocalName == "ListBox" &&
            (string?)element.Attribute("ItemsSource") == "{Binding UtilityItems}");
        Assert.DoesNotContain(document.Descendants(), element => element.Name.LocalName == "ToggleButton");
        // Progress reporting lives in the Project report, opened from the Project dashboard.
        Assert.DoesNotContain("ShellDestination.Reports", text, StringComparison.Ordinal);
        Assert.DoesNotContain("Connections", text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Git", text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(document.Descendants(), element =>
            element.Name.LocalName == "TabControl");
        Assert.Contains(document.Descendants(), element =>
            element.Name.LocalName == "TrackerWorkspaceView");
        Assert.Contains(document.Descendants(), element =>
            element.Name.LocalName == "ComboBox" &&
            (string?)element.Attribute("AutomationProperties.LabeledBy") is not null);
    }

    [Fact]
    public void SearchShortcut_IsHandledAtWindowScopeForSidebarKeyboardFocus()
    {
        XDocument shell = LoadWpfXaml("MainWindow.xaml");
        Assert.Equal(
            "OnWindowPreviewKeyDown",
            (string?)shell.Root?.Attribute("PreviewKeyDown"));

        string repositoryRoot = FindRepositoryRoot(AppContext.BaseDirectory);
        string shellCode = File.ReadAllText(Path.Combine(
            repositoryRoot,
            "src",
            "EntityTracker.Wpf",
            "MainWindow.xaml.cs"));
        Assert.Contains("WorkspaceView.TryOpenCurrentSearch()", shellCode, StringComparison.Ordinal);
    }

    [Fact]
    public void MergeReviewDialog_ProvidesKeyboardAndScreenReaderContext()
    {
        XDocument review = LoadWpfXaml("Views", "ProjectMergeReviewDialog.xaml");
        // A large dialog in the main window: the control keeps Tab inside and gives the title its heading
        // level; each conflict is a heading below it.
        XElement root = Assert.Single(review.Root!.Elements(), e => e.Name.LocalName == "ModalDialog");
        Assert.Equal("Review Project merge conflicts", (string?)root.Attribute("Title"));
        Assert.Equal("Large", (string?)root.Attribute("Size"));
        Assert.Contains(review.Descendants(), e =>
            (string?)e.Attribute("AutomationProperties.HeadingLevel") == "Level3");
        Assert.Contains(review.Descendants(), e =>
            (string?)e.Attribute("AutomationProperties.Name") == "{Binding BaseAutomationName}");
        Assert.Contains(review.Descendants(), e =>
            (string?)e.Attribute("AutomationProperties.Name") == "{Binding LocalAutomationName}");
        Assert.Contains(review.Descendants(), e =>
            (string?)e.Attribute("AutomationProperties.Name") == "{Binding RemoteAutomationName}");
        // Esc cancels the sync, as Cancel sync does.
        XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
        XElement cancel = review.Descendants().Single(e => (string?)e.Attribute(x + "Name") == "CancelButton");
        Assert.Equal((string?)cancel.Attribute("Click"), (string?)root.Attribute("CancelRequested"));
    }

    [Fact]
    public void CatalogModal_TrapsKeyboardFocusAndExposesSafeCancelAction()
    {
        XDocument document = LoadWpfXaml("Views", "CatalogModalView.xaml");
        XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
        // The dialog keeps Tab inside and closes on Esc, as Cancel does.
        XElement dialog = Assert.Single(document.Root!.Elements(), element =>
            element.Name.LocalName == "ModalDialog");
        XElement cancel = Assert.Single(document.Descendants(), element =>
            (string?)element.Attribute(x + "Name") == "CancelButton");
        Assert.Equal((string?)cancel.Attribute("Command"), (string?)dialog.Attribute("CancelCommand"));
    }

    [Fact]
    public void InteractionCorrections_UseOpaquePopupsReliableHitAreasAndRowActivation()
    {
        XDocument workspace = LoadWpfXaml("Views", "TrackerWorkspaceView.xaml");
        XDocument filterHeader = LoadWpfXaml("Controls", "FilterableColumnHeader.xaml");
        XDocument catalog = LoadWpfXaml("Views", "CatalogModalView.xaml");
        XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";

        XElement overviewGrid = Assert.Single(workspace.Descendants(), element =>
            (string?)element.Attribute(x + "Name") == "OverviewDataGrid");
        Assert.Equal(
            "OnEntityDataGridMouseDoubleClick",
            (string?)overviewGrid.Attribute("MouseDoubleClick"));
        Assert.Contains(workspace.Descendants(), element =>
            element.Name.LocalName == "EventSetter" &&
            (string?)element.Attribute("Event") == "PreviewMouseMove" &&
            (string?)element.Attribute("Handler") == "OnDataGridPreviewMouseMove");

        XElement popupSurface = Assert.Single(filterHeader.Descendants(), element =>
            element.Name.LocalName == "Border" &&
            (string?)element.Attribute("Width") == "300");
        Assert.Equal(
            "{DynamicResource Brush.Surface.Page}",
            (string?)popupSurface.Attribute("Background"));

        string repositoryRoot = FindRepositoryRoot(AppContext.BaseDirectory);
        string mainWindowCode = File.ReadAllText(Path.Combine(
            repositoryRoot,
            "src",
            "EntityTracker.Wpf",
            "MainWindow.xaml.cs"));
        Assert.Contains("MouseWheelScrollRouter", mainWindowCode, StringComparison.Ordinal);
        Assert.Contains("PreviewMouseWheel += OnPreviewMouseWheel", mainWindowCode, StringComparison.Ordinal);

        // The catalog dialogs cover the whole window, so they dim it more.
        XElement modalRoot = Assert.Single(catalog.Root!.Elements(), element =>
            element.Name.LocalName == "ModalDialog");
        Assert.Equal("True", (string?)modalRoot.Attribute("UsesStrongScrim"));
        XElement error = Assert.Single(catalog.Descendants(), element =>
            (string?)element.Attribute("Text") == "{Binding ErrorMessage}");
        Assert.Equal("ScrollViewer", error.Parent?.Name.LocalName);
        Assert.Equal(
            "{StaticResource ErrorMessageStyle}",
            (string?)error.Parent?.Parent?.Attribute("Style"));
    }

    [Theory]
    [InlineData("TrackerWorkspaceView.xaml")]
    [InlineData("ProjectDashboardView.xaml")]
    public void StatusBadges_CentreTheirTextAndShortenLongLabels(string view)
    {
        XDocument document = LoadWpfXaml("Views", view);
        XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";

        XElement[] labels = document.Descendants()
            .Where(element => element.Name.LocalName == "TextBlock" && (string?)element.Attribute(x + "Name") == "BadgeText")
            .ToArray();

        Assert.Equal(2, labels.Length);
        Assert.All(labels, label =>
        {
            Assert.Equal("Center", (string?)label.Attribute("VerticalAlignment"));
            Assert.Equal("CharacterEllipsis", (string?)label.Attribute("TextTrimming"));
        });

        // Room around the label: more at the sides than above and below.
        XElement[] boxes = labels.Select(static label => label.Parent!).ToArray();
        Assert.All(boxes, box => Assert.Equal("12,5", (string?)box.Attribute("Padding")));
    }

    [Theory]
    [InlineData("PortfolioView.xaml")]
    [InlineData("ProjectDashboardView.xaml")]
    public void PageHeaders_StayPutWhileThePageScrollsAndHaveNoSubtitle(string view)
    {
        XDocument document = LoadWpfXaml("Views", view);
        XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";

        XElement header = Assert.Single(document.Descendants(), element => (string?)element.Attribute(x + "Name") == "PageHeader");

        Assert.DoesNotContain(header.Ancestors(), static ancestor => ancestor.Name.LocalName == "ScrollViewer");
        Assert.Equal("0", (string?)header.Attribute("Grid.Row"));
        Assert.DoesNotContain(header.Descendants(), static element =>
            (string?)element.Attribute("Style") == "{StaticResource PageDescriptionTextStyle}");
        Assert.Contains(document.Descendants(), static element =>
            element.Name.LocalName == "ScrollViewer" && (string?)element.Attribute("Grid.Row") == "1");
    }

    [Fact]
    public void EntityEditor_DeveloperListReachesDownToTheGroupField()
    {
        XDocument document = LoadWpfXaml("Views", "TrackerWorkspaceView.xaml");
        XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";

        XElement column = Assert.Single(document.Descendants(), element => (string?)element.Attribute(x + "Name") == "EditorDeveloperColumn");
        XElement list = Assert.Single(document.Descendants(), element => (string?)element.Attribute(x + "Name") == "EditorDeveloperList");

        Assert.Equal("{Binding ActualHeight, ElementName=EditorProgressFields}", (string?)column.Attribute("Height"));
        Assert.Null(list.Attribute("MaxHeight"));
        // The list fills the rest of the column, in a frame that shows how far it reaches.
        Assert.Same(column.Elements().Last(), list.Parent);
    }

    [Fact]
    public void EntityTables_CentreTheirTextColumnsVertically()
    {
        XDocument components = LoadWpfXaml("Themes", "EntityTrackerComponents.xaml");
        XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
        XElement style = Assert.Single(components.Descendants(), element =>
            (string?)element.Attribute(x + "Key") == "CenteredCellTextStyle");
        Assert.Contains(style.Elements(), setter =>
            (string?)setter.Attribute("Property") == "VerticalAlignment" && (string?)setter.Attribute("Value") == "Center");

        // Every text column in the Overview and Archived tables uses it; template columns centre their own content.
        XElement[] columns = LoadWpfXaml("Views", "TrackerWorkspaceView.xaml").Descendants()
            .Where(static element => element.Name.LocalName == "DataGridTextColumn")
            .ToArray();
        Assert.Equal(5, columns.Length);
        Assert.All(columns, column =>
            Assert.Equal("{StaticResource CenteredCellTextStyle}", (string?)column.Attribute("ElementStyle")));
    }

    [Fact]
    public void Overview_WorkStatusColumnFitsWaitingOnDependencies()
    {
        XDocument document = LoadWpfXaml("Views", "TrackerWorkspaceView.xaml");

        XElement column = Assert.Single(document.Descendants(), static element =>
            element.Name.LocalName == "DataGridTemplateColumn" &&
            element.Descendants().Any(static child => ((string?)child.Attribute("Filter"))?.Contains("ActiveTable.WorkStatusFilter", StringComparison.Ordinal) == true));

        Assert.True(double.Parse((string)column.Attribute("Width")!, System.Globalization.CultureInfo.InvariantCulture) >= 200);
    }

    [Fact]
    public void EntityTables_CentreStatusBadgesInTheirCellsWithRoomAround()
    {
        XDocument document = LoadWpfXaml("Views", "TrackerWorkspaceView.xaml");

        XElement[] cells = document.Descendants()
            .Where(element => element.Name.LocalName == "ContentControl" &&
                              ((string?)element.Attribute("ContentTemplate"))?.Contains("StatusBadgeTemplate", StringComparison.Ordinal) == true &&
                              element.Ancestors().Any(static ancestor => ancestor.Name.LocalName == "DataGridTemplateColumn"))
            .ToArray();

        Assert.Equal(3, cells.Length);
        Assert.All(cells, cell =>
        {
            Assert.Equal("Center", (string?)cell.Attribute("HorizontalAlignment"));
            Assert.Equal("Center", (string?)cell.Attribute("VerticalAlignment"));
            Assert.Equal("4,0", (string?)cell.Attribute("Margin"));
        });
    }

    [Theory]
    [InlineData("TrackerWorkspaceView.xaml")]
    [InlineData("ProjectDashboardView.xaml")]
    public void StatusBadges_TakeFillAndTextFromTheirStatusVariables(string view)
    {
        XDocument document = LoadWpfXaml("Views", view);
        XElement[] triggers = document.Descendants()
            .Where(element => element.Name.LocalName == "DataTrigger" &&
                              ((string?)element.Attribute("Value"))?.StartsWith("{x:Static ", StringComparison.Ordinal) == true &&
                              element.Elements().Any(setter => (string?)setter.Attribute("TargetName") == "Badge"))
            .ToArray();

        Assert.Equal(14, triggers.Length);
        foreach (XElement trigger in triggers)
        {
            string value = (string)trigger.Attribute("Value")!;
            string status = value[(value.LastIndexOf('.') + 1)..^1];
            // #73: Not relevant is hollow, so its badge shows the dashed edge drawn over it.
            Assert.Equal(status == "NotRelevant", trigger.Elements().Any(setter =>
                (string?)setter.Attribute("TargetName") == "HollowEdge" &&
                (string?)setter.Attribute("Value") == "Visible"));
            string brush = value.Contains("DevelopmentStatus.", StringComparison.Ordinal)
                ? $"Brush.Status.{status}"
                : $"Brush.WorkStatus.{status}";
            Assert.Contains(trigger.Elements(), setter => (string?)setter.Attribute("TargetName") == "Badge" &&
                (string?)setter.Attribute("Property") == "Background" &&
                (string?)setter.Attribute("Value") == $"{{DynamicResource {brush}}}");
            Assert.Contains(trigger.Elements(), setter => (string?)setter.Attribute("TargetName") == "BadgeText" &&
                (string?)setter.Attribute("Property") == "Foreground" &&
                (string?)setter.Attribute("Value") == $"{{DynamicResource {brush}.Text}}");
        }
    }

    [Fact]
    public void AccessibilityAudit_ProvidesHeadingsNamesAndRemovesHiddenTabsFromKeyboardOrder()
    {
        XDocument typography = LoadWpfXaml("Themes", "EntityTrackerTypography.xaml");
        XDocument workspace = LoadWpfXaml("Views", "TrackerWorkspaceView.xaml");
        XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";

        XElement pageHeading = Assert.Single(typography.Descendants(), element =>
            (string?)element.Attribute(x + "Key") == "PageHeadingTextStyle");
        Assert.Contains(pageHeading.Elements(), element =>
            (string?)element.Attribute("Property") == "AutomationProperties.HeadingLevel" &&
            (string?)element.Attribute("Value") == "Level1");

        XElement tabControl = Assert.Single(workspace.Descendants(), element =>
            element.Name.LocalName == "TabControl");
        Assert.Equal("False", (string?)tabControl.Attribute("Focusable"));
        Assert.Equal("False", (string?)tabControl.Attribute("IsTabStop"));
        Assert.All(workspace.Descendants().Where(element => element.Name.LocalName == "TabItem"), tab =>
        {
            Assert.Equal("False", (string?)tab.Attribute("Focusable"));
            Assert.Equal("False", (string?)tab.Attribute("IsTabStop"));
        });

        string[] namedWorkspaceElements =
        [
            "OverviewSearchTextBox",
            "OverviewDataGrid",
            "ArchivedSearchTextBox",
            "ArchivedDataGrid",
            "EditorStatusComboBox"
        ];
        Assert.All(namedWorkspaceElements, name =>
        {
            XElement element = Assert.Single(workspace.Descendants(), candidate =>
                (string?)candidate.Attribute(x + "Name") == name);
            Assert.False(string.IsNullOrWhiteSpace(
                (string?)element.Attribute("AutomationProperties.Name")));
        });
    }

    [Fact]
    public void TrackerWorkspace_SummaryFilterButtonsUseThemeAwarePrimaryText()
    {
        XDocument document = LoadWpfXaml("Themes", "EntityTrackerComponents.xaml");
        XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";

        XElement style = Assert.Single(document.Descendants(), element =>
            element.Name.LocalName == "Style" &&
            (string?)element.Attribute(x + "Key") == "SummaryFilterButtonStyle");
        XElement foregroundSetter = Assert.Single(style.Elements(), element =>
            element.Name.LocalName == "Setter" &&
            (string?)element.Attribute("Property") == "Foreground");

        Assert.Equal(
            "{DynamicResource Brush.Text.Primary}",
            (string?)foregroundSetter.Attribute("Value"));
    }

    [Fact]
    public void SettingsAbout_ShowsTheSidebarsUpdateDotWhileAnUpdateIsAvailable()
    {
        // #162: Settings › About is where an update is installed, so its category carries the same green dot
        // as Settings in the sidebar while an update is available.
        XDocument settings = LoadWpfXaml("Views", "SettingsView.xaml");
        XDocument window = LoadWpfXaml("MainWindow.xaml");
        XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
        XElement list = Assert.Single(settings.Descendants(), element =>
            (string?)element.Attribute(x + "Name") == "SettingsCategoryList");
        XElement dot = Assert.Single(list.Descendants(), element =>
            (string?)element.Attribute(x + "Name") == "UpdateBadge");
        XElement sidebarDot = Assert.Single(window.Descendants(), element =>
            element.Name.LocalName == "Ellipse" && (string?)element.Attribute(x + "Name") == "Badge");

        foreach (string attribute in new[] { "Width", "Height", "Fill" })
        {
            Assert.Equal((string?)sidebarDot.Attribute(attribute), (string?)dot.Attribute(attribute));
        }

        Assert.Equal("Collapsed", (string?)dot.Attribute("Visibility"));
        Assert.Contains("AvailableUpdateVersion", (string?)dot.Attribute("ToolTip"), StringComparison.Ordinal);
        XElement[] conditions = list.Descendants()
            .Where(static element => element.Name.LocalName == "MultiDataTrigger")
            .SelectMany(static trigger => trigger.Descendants().Where(static element => element.Name.LocalName == "Condition"))
            .ToArray();
        Assert.Equal(4, conditions.Length);
        Assert.Equal(2, conditions.Count(static condition =>
            (string?)condition.Attribute("Value") == "{x:Static viewModels:SettingsCategory.About}"));
        Assert.Equal(2, conditions.Count(static condition =>
            ((string?)condition.Attribute("Binding"))?.Contains("DataContext.IsUpdateAvailable", StringComparison.Ordinal) == true &&
            (string?)condition.Attribute("Value") == "True"));
    }

    [Theory]
    [InlineData("Views", "SettingsView.xaml", "AboutWhatsNew")]
    [InlineData("", "MainWindow.xaml", "UpdateBlockWhatsNew")]
    public void WhatsNewListsTheReleaseNotesWhereUpdatesAreOffered(string folder, string file, string name)
    {
        // Settings › About and the required-update screen say what an update brings (and, after one,
        // what changed), one entry per version, in a scroll area.
        XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
        XDocument document = folder.Length == 0 ? LoadWpfXaml(file) : LoadWpfXaml(folder, file);
        XElement panel = Assert.Single(document.Descendants(), element => (string?)element.Attribute(x + "Name") == name);

        Assert.Equal("{Binding WhatsNew}", (string?)panel.Attribute("DataContext"));
        Assert.StartsWith("{Binding HasEntries", (string?)panel.Attribute("Visibility"), StringComparison.Ordinal);
        XElement list = Assert.Single(panel.Descendants(), element => element.Name.LocalName == "ItemsControl");
        Assert.Equal("{Binding Entries}", (string?)list.Attribute("ItemsSource"));
        Assert.Equal("{StaticResource ReleaseNoteTemplate}", (string?)list.Attribute("ItemTemplate"));
        Assert.Equal("ScrollViewer", list.Parent!.Name.LocalName);
    }

    [Theory]
    [InlineData("AggregateProgressView.xaml", 1)]
    [InlineData("ProjectDashboardView.xaml", 1)]
    [InlineData("PortfolioView.xaml", 1)]
    [InlineData("TrackerWorkspaceView.xaml", 1)]
    public void EveryImplementedNumberShowsWhatItIsMadeOf(string file, int expected)
    {
        // "Implemented" explains itself without a description: its parts as a bar, their counts on hover.
        XElement[] bars = LoadWpfXaml("Views", file).Descendants()
            .Where(static element => element.Name.LocalName == "ImplementedComposition")
            .ToArray();

        Assert.Equal(expected, bars.Length);
        Assert.All(bars, bar =>
        {
            Assert.All(new[] { "Completed", "Reconciled", "ReworkNeeded", "Reworking", "Total" },
                property => Assert.StartsWith("{Binding ", (string?)bar.Attribute(property), StringComparison.Ordinal));
            // The hover belongs to the whole number around the bar, not only to the thin bar.
            XElement owner = bar.Ancestors().First(ancestor => ancestor.Elements()
                .Any(child => child.Name.LocalName.EndsWith(".ToolTip", StringComparison.Ordinal)));
            Assert.Contains(owner.Descendants(), element => element.Name.LocalName == "ImplementedBreakdown");
        });
    }

    [Fact]
    public void TheOverviewImplementedCardFiltersToWhatItCounts()
    {
        XElement bar = LoadWpfXaml("Views", "TrackerWorkspaceView.xaml").Descendants()
            .Single(static element => element.Name.LocalName == "ImplementedComposition");
        XElement card = bar.Ancestors().First(static ancestor => ancestor.Name.LocalName == "Button");

        Assert.Equal("{Binding SelectImplementedSummaryCommand}", (string?)card.Attribute("Command"));
        Assert.Contains(card.Descendants(), static element =>
            element.Name.LocalName == "Style" &&
            (string?)element.Attribute("BasedOn") == "{StaticResource SummaryFilterButtonStyle}");
        Assert.Contains(card.Descendants(), static element =>
            (string?)element.Attribute("Binding") == "{Binding IsImplementedSummarySelected}");
        Assert.Equal("{Binding RelevantEntityCount}", (string?)bar.Attribute("Total"));
    }

    [Theory]
    [InlineData("TrackerWorkspaceView.xaml", "DevelopmentStatusBadgeTemplate")]
    [InlineData("TrackerWorkspaceView.xaml", "WorkStatusBadgeTemplate")]
    [InlineData("ProjectDashboardView.xaml", "ComparisonDevelopmentStatusBadgeTemplate")]
    [InlineData("ProjectDashboardView.xaml", "ComparisonWorkStatusBadgeTemplate")]
    public void StatusBadgesHaveNoBorder(string file, string templateKey)
    {
        // Status badges are their fill and text only, in both themes; only the "Not present" placeholder in
        // the comparison keeps a border, as it is no status.
        XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
        XElement template = Assert.Single(LoadWpfXaml("Views", file).Descendants(), element =>
            element.Name.LocalName == "DataTemplate" && (string?)element.Attribute(x + "Key") == templateKey);
        XElement badge = Assert.Single(template.Descendants(), element => (string?)element.Attribute(x + "Name") == "Badge");

        Assert.Null(badge.Attribute("BorderBrush"));
        Assert.DoesNotContain(template.Descendants(), setter =>
            setter.Name.LocalName == "Setter" &&
            (string?)setter.Attribute("TargetName") == "Badge" &&
            (string?)setter.Attribute("Property") == "BorderBrush" &&
            (string?)setter.Parent?.Attribute("Value") != "{x:Null}");
    }

    [Fact]
    public void TrackerWorkspace_SummaryCardsShowAStatusEdgeAndABoxOnlyOnHoverOrSelection()
    {
        XDocument document = LoadWpfXaml("Views", "TrackerWorkspaceView.xaml");
        XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
        XElement style = Assert.Single(LoadWpfXaml("Themes", "EntityTrackerComponents.xaml").Descendants(), element =>
            element.Name.LocalName == "Style" &&
            (string?)element.Attribute(x + "Key") == "SummaryFilterButtonStyle");
        string? Setter(XElement owner, string property) => (string?)owner.Elements()
            .SingleOrDefault(element => element.Name.LocalName == "Setter" &&
                (string?)element.Attribute("Property") == property)?.Attribute("Value");

        // At rest no box: only the status edge (bound to the card's Tag).
        Assert.Equal("Transparent", Setter(style, "Background"));
        Assert.Equal("Transparent", Setter(style, "BorderBrush"));
        XElement edge = Assert.Single(style.Descendants(), element =>
            (string?)element.Attribute(x + "Name") == "StatusEdge");
        Assert.Equal("5", (string?)edge.Attribute("Width"));
        Assert.Contains("Binding Tag", (string?)edge.Attribute("Fill"), StringComparison.Ordinal);
        Assert.Null(edge.Attribute("Stroke"));

        // Hover shows a rounded box, like a sidebar item; a click never draws a focus border over the card.
        XElement hover = Assert.Single(style.Descendants(), element =>
            element.Name.LocalName == "Trigger" && (string?)element.Attribute("Property") == "IsMouseOver");
        Assert.Equal("{DynamicResource Brush.Surface.Hover}", Setter(hover, "Background"));
        Assert.Equal("6", (string?)style.Descendants().Single(element =>
            (string?)element.Attribute(x + "Name") == "Card").Attribute("CornerRadius"));
        Assert.DoesNotContain(style.Descendants(), element =>
            (string?)element.Attribute("Property") == "IsKeyboardFocused");

        // Each status card carries its status colour as the edge; Total has none. Selected shows the box.
        XElement[] cards = document.Descendants()
            .Where(element => element.Name.LocalName == "Button" &&
                (string?)element.Attribute("Command") == "{Binding SelectOverviewStatusCommand}")
            .ToArray();
        Assert.Equal(Enum.GetValues<EntityTracker.Domain.DevelopmentStatus>().Length, cards.Length);
        Assert.All(cards, card =>
        {
            Assert.StartsWith("{DynamicResource Brush.Status.", (string?)card.Attribute("Tag"), StringComparison.Ordinal);
            XElement selected = Assert.Single(card.Descendants(), element => element.Name.LocalName == "DataTrigger");
            Assert.Equal("{DynamicResource Brush.Surface.Selected}", Setter(selected, "Background"));
            Assert.Equal("{DynamicResource Brush.Border.Medium}", Setter(selected, "BorderBrush"));
            Assert.DoesNotContain(card.Descendants(), element =>
                element.Name.LocalName == "Setter" && (string?)element.Attribute("Value") == "{DynamicResource Brush.Accent}");
        });
        XElement total = Assert.Single(document.Descendants(), element =>
            element.Name.LocalName == "Button" &&
            (string?)element.Attribute("Command") == "{Binding ActiveTable.ClearAllFiltersCommand}" &&
            element.Descendants().Any(text => (string?)text.Attribute("Text") == "Total"));
        Assert.Null(total.Attribute("Tag"));
    }

    [Fact]
    public void TrackerWorkspace_EditorSurfacesUseThemeAwarePageBackground()
    {
        XDocument document = LoadWpfXaml("Views", "TrackerWorkspaceView.xaml");
        XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
        // The dialog control draws its card on the page colour.
        foreach (string dialogName in new[] { "EditorOverlay", "ArchiveConfirmationDialog", "PurgeConfirmationDialog" })
            Assert.Equal("ModalDialog", Assert.Single(document.Descendants(), element =>
                (string?)element.Attribute(x + "Name") == dialogName).Name.LocalName);

        XElement editorSurface = Assert.Single(document.Descendants(), element =>
            (string?)element.Attribute(x + "Name") == "EditorOverlay");
        Assert.DoesNotContain(
            editorSurface.Descendants(),
            element => (string?)element.Attribute("Background") ==
                "{DynamicResource Brush.Surface.Card}");
    }

    [Fact]
    public void TrackerWorkspace_EditorOverlayBlocksPointerInputWithoutDisablingFluentContent()
    {
        XDocument document = LoadWpfXaml("Views", "TrackerWorkspaceView.xaml");
        XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";

        XElement applicationContent = Assert.Single(document.Descendants(), element =>
            (string?)element.Attribute(x + "Name") == "ApplicationContent");
        XElement contentStyle = Assert.Single(
            applicationContent.Elements(),
            element => element.Name.LocalName == "DockPanel.Style");
        XElement editorTrigger = Assert.Single(contentStyle.Descendants(), element =>
            element.Name.LocalName == "DataTrigger" &&
            (string?)element.Attribute("Binding") == "{Binding Editor.IsOpen}");
        XElement inputSetter = Assert.Single(editorTrigger.Elements(), element =>
            element.Name.LocalName == "Setter");

        Assert.Equal("IsHitTestVisible", (string?)inputSetter.Attribute("Property"));
        Assert.Equal("False", (string?)inputSetter.Attribute("Value"));
        Assert.DoesNotContain(
            contentStyle.Descendants(),
            element => element.Name.LocalName == "Setter" &&
                (string?)element.Attribute("Property") == "IsEnabled");

        // The dialog control keeps the focus inside.
        XElement editorOverlay = Assert.Single(document.Descendants(), element =>
            (string?)element.Attribute(x + "Name") == "EditorOverlay");
        Assert.Equal("ModalDialog", editorOverlay.Name.LocalName);
    }

    [Fact]
    public void TrackerWorkspace_BulkEditOpensAPanelLikeTheEditorWithEveryBulkField()
    {
        // #163: the toolbar keeps the quick status change and opens one panel for status, priority, due
        // date and responsible, which blocks the page and keeps the focus inside, as the entity editor does.
        XDocument document = LoadWpfXaml("Views", "TrackerWorkspaceView.xaml");
        XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
        XElement Named(string name) => Assert.Single(document.Descendants(), element =>
            (string?)element.Attribute(x + "Name") == name);

        XElement toolbar = Named("BulkEditToolbar");
        string[] toolbarControls = toolbar.Descendants()
            .Where(element => element.Name.LocalName is "ComboBox" or "Button")
            .Select(element => (string?)element.Attribute(x + "Name") ?? string.Empty)
            .ToArray();
        Assert.Equal(["BulkStatusComboBox", "ApplyBulkStatusButton", "OpenBulkEditButton"], toolbarControls);
        Assert.Equal("{Binding SelectedBulkStatus}", (string?)Named("BulkStatusComboBox").Attribute("SelectedValue"));
        XElement applyStatusButton = Named("ApplyBulkStatusButton");
        Assert.Equal("{Binding ApplyBulkStatusCommand}", (string?)applyStatusButton.Attribute("Command"));
        Assert.Equal("{StaticResource SecondaryButtonStyle}", (string?)applyStatusButton.Attribute("Style"));
        XElement openButton = Named("OpenBulkEditButton");
        Assert.Equal("{Binding OpenBulkEditCommand}", (string?)openButton.Attribute("Command"));
        Assert.Equal("{StaticResource PrimaryButtonStyle}", (string?)openButton.Attribute("Style"));

        XElement overlay = Named("BulkEditOverlay");
        Assert.Equal("ModalDialog", overlay.Name.LocalName);
        Assert.Equal("{Binding BulkEdit.IsOpen}", (string?)overlay.Attribute("IsOpen"));
        Dictionary<string, string?> fields = overlay.Descendants()
            .Where(element => element.Name.LocalName is "ComboBox" or "DatePicker")
            .ToDictionary(element => (string)element.Attribute(x + "Name")!,
                element => (string?)(element.Attribute("SelectedItem") ?? element.Attribute("SelectedDate")));
        Assert.Equal(new Dictionary<string, string?>
        {
            ["BulkEditStatusComboBox"] = "{Binding BulkEdit.SelectedStatus}",
            ["BulkEditPriorityComboBox"] = "{Binding BulkEdit.SelectedPriority}",
            ["BulkEditDueDateComboBox"] = "{Binding BulkEdit.SelectedDueDateMode}",
            ["BulkEditDueDatePicker"] = "{Binding BulkEdit.DueDate}",
            ["BulkEditResponsibilityComboBox"] = "{Binding BulkEdit.SelectedResponsibilityMode}",
            ["BulkEditDeveloperComboBox"] = "{Binding BulkEdit.SelectedDeveloper}"
        }, fields);
        string[] commands = overlay.Descendants()
            .Where(element => element.Name.LocalName == "Button")
            .Select(element => (string?)element.Attribute("Command") ?? string.Empty)
            .ToArray();
        Assert.Equal(["{Binding ApplyBulkEditCommand}", "{Binding CancelBulkEditCommand}"], commands);

        XElement applicationContent = Named("ApplicationContent");
        Assert.Contains(applicationContent.Elements().Single(element => element.Name.LocalName == "DockPanel.Style")
                .Descendants(),
            element => element.Name.LocalName == "DataTrigger" &&
                (string?)element.Attribute("Binding") == "{Binding BulkEdit.IsOpen}");
    }

    [Fact]
    public void TrackerWorkspace_CreationAndEditorUseFluentSuggestionControlsAndResponsiveSections()
    {
        XDocument document = LoadWpfXaml("Views", "TrackerWorkspaceView.xaml");
        XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";

        string[] editableSuggestionControls =
        [
            "ManualGroupComboBox",
            "EditorGroupComboBox",
            "ManualDependencyComboBox",
            "EditorDependencyComboBox"
        ];
        foreach (string name in editableSuggestionControls)
        {
            XElement comboBox = Assert.Single(document.Descendants(), element =>
                (string?)element.Attribute(x + "Name") == name);
            // Editable, without the built-in text search, through the one shared suggestion style.
            Assert.Equal("SuggestionComboBox", comboBox.Name.LocalName);
            Assert.Equal("{StaticResource SuggestionComboBoxStyle}", (string?)comboBox.Attribute("Style"));
        }

        foreach (string name in new[] { "ManualDependencyComboBox", "EditorDependencyComboBox" })
        {
            XElement comboBox = Assert.Single(document.Descendants(), element =>
                (string?)element.Attribute(x + "Name") == name);
            Assert.Equal("{StaticResource SuggestionComboBoxStyle}", (string?)comboBox.Attribute("Style"));
            Assert.Contains("DependencyQuery", (string?)comboBox.Attribute("Text"));
            Assert.Contains("Suggestions", (string?)comboBox.Attribute("ItemsSource"));
            Assert.Null(comboBox.Attribute("SelectedItem"));
            Assert.Contains("IsDependencySuggestionsOpen", (string?)comboBox.Attribute("IsDropDownOpen"));
            Assert.Contains("RefreshDependencySuggestionsCommand", (string?)comboBox.Attribute("RefreshCommand"));
            Assert.Contains("AddExistingCommand", (string?)comboBox.Attribute("ChooseCommand"));
        }

        XDocument components = LoadWpfXaml("Themes", "EntityTrackerComponents.xaml");
        XElement dependencyStyle = Assert.Single(components.Descendants(), element =>
            (string?)element.Attribute(x + "Key") == "SuggestionComboBoxStyle");
        Dictionary<string, string?> setters = dependencyStyle.Elements()
            .Where(element => element.Name.LocalName == "Setter")
            .ToDictionary(element => (string)element.Attribute("Property")!,
                element => (string?)element.Attribute("Value"));
        Assert.Equal("True", setters["IsEditable"]);
        Assert.Equal("False", setters["IsTextSearchEnabled"]);
        Assert.Equal("True", setters["StaysOpenOnEdit"]);
        Assert.False(setters.ContainsKey("DisplayMemberPath"), "Each box decides what its suggestions show.");
        Assert.Equal("240", setters["MaxDropDownHeight"]);
        Assert.Equal("True", setters["ScrollViewer.CanContentScroll"]);
        Assert.Equal("Pixel", setters["VirtualizingPanel.ScrollUnit"]);
        Assert.Equal("Recycling", setters["VirtualizingPanel.VirtualizationMode"]);
        Assert.Contains(dependencyStyle.Descendants(), element =>
            element.Name.LocalName == "VirtualizingStackPanel");

        // The large dialog uses the room the page has, up to its width.
        XElement editorSurface = Assert.Single(document.Descendants(), element =>
            (string?)element.Attribute(x + "Name") == "EditorOverlay");
        Assert.Null(editorSurface.Attribute("MinWidth"));
        Assert.Equal("Large", (string?)editorSurface.Attribute("Size"));
        Assert.Contains(editorSurface.Descendants(), element =>
            (string?)element.Attribute("Visibility") ==
            "{Binding Editor.ShowStandaloneSections, Converter={StaticResource BooleanToVisibilityConverter}}");
        Assert.Contains(editorSurface.Descendants(), element =>
            (string?)element.Attribute("Visibility") ==
            "{Binding Editor.ShowArchivedSections, Converter={StaticResource BooleanToVisibilityConverter}}");

        XElement identityCard = Assert.Single(document.Descendants(), element =>
            (string?)element.Attribute("Style") == "{StaticResource EntityTrackerCardStyle}" &&
            element.Descendants().Any(descendant =>
                (string?)descendant.Attribute("Text") == "Identity and planning"));
        XElement dependencyCard = Assert.Single(document.Descendants(), element =>
            (string?)element.Attribute(x + "Name") == "ManualDependenciesSection");
        Assert.Equal("16", (string?)identityCard.Attribute("Padding"));
        Assert.Equal("16", (string?)dependencyCard.Attribute("Padding"));
    }

    [Fact]
    public void FeatureXaml_ContainsNoRawColorsOutsideThePalette()
    {
        string wpfRoot = Path.Combine(
            FindRepositoryRoot(AppContext.BaseDirectory),
            "src",
            "EntityTracker.Wpf");
        string palettePath = Path.Combine(wpfRoot, "Themes", "EntityTrackerPalette.xaml");
        string[] offenders = Directory
            .EnumerateFiles(wpfRoot, "*.xaml", SearchOption.AllDirectories)
            .Where(path => !string.Equals(path, palettePath, StringComparison.OrdinalIgnoreCase))
            .Where(path => System.Text.RegularExpressions.Regex.IsMatch(
                File.ReadAllText(path),
                "#[0-9A-Fa-f]{3,8}"))
            .ToArray();

        Assert.Empty(offenders);
    }

    [Fact]
    public void WpfProject_DoesNotReferenceAThirdPartyThemeFramework()
    {
        string repositoryRoot = FindRepositoryRoot(AppContext.BaseDirectory);
        XDocument project = XDocument.Load(Path.Combine(
            repositoryRoot,
            "src",
            "EntityTracker.Wpf",
            "EntityTracker.Wpf.csproj"));
        string[] packages = project
            .Descendants("PackageReference")
            .Select(element => (string?)element.Attribute("Include"))
            .OfType<string>()
            .ToArray();

        Assert.DoesNotContain(packages, package =>
            package.Contains("ModernWpf", StringComparison.OrdinalIgnoreCase) ||
            package.Contains("Wpf.Ui", StringComparison.OrdinalIgnoreCase) ||
            package.Contains("Fluent", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void TrackerWorkspace_DeclaresOnlyTheSupportedFilterableColumns()
    {
        XDocument document = LoadWpfXaml("Views", "TrackerWorkspaceView.xaml");

        string[] configuredFilters = document
            .Descendants()
            .Where(element => element.Name.LocalName == "FilterableColumnHeader")
            .Select(element => (string?)element.Attribute("Filter"))
            .OfType<string>()
            .ToArray();

        Assert.Equal(
        [
            "{Binding Data.ActiveTable.WorkStatusFilter, Source={StaticResource WorkspaceProxy}}",
            "{Binding Data.ActiveTable.StatusFilter, Source={StaticResource WorkspaceProxy}}",
            "{Binding Data.ActiveTable.ResponsibleDeveloperFilter, Source={StaticResource WorkspaceProxy}}",
            "{Binding Data.ActiveTable.GroupFilter, Source={StaticResource WorkspaceProxy}}",
            "{Binding Data.ArchivedTable.StatusFilter, Source={StaticResource WorkspaceProxy}}",
            "{Binding Data.ArchivedTable.ResponsibleDeveloperFilter, Source={StaticResource WorkspaceProxy}}",
            "{Binding Data.ArchivedTable.GroupFilter, Source={StaticResource WorkspaceProxy}}"
        ],
            configuredFilters);
    }

    [Fact]
    public void TrackerWorkspace_EntityColumnsSortFromTheirHeader()
    {
        // #168: the Entity column has no filter, so its header sorts on click and shows the sort with an arrow.
        XDocument document = LoadWpfXaml("Views", "TrackerWorkspaceView.xaml");

        XElement[] headers = document.Descendants()
            .Where(element => element.Name.LocalName == "SortableColumnHeader")
            .ToArray();

        Assert.Equal(2, headers.Length);
        foreach ((XElement header, string table) in headers.Zip(["ActiveTable", "ArchivedTable"]))
        {
            Assert.Equal("Entity", (string?)header.Attribute("Title"));
            Assert.Equal(
                $"{{Binding Data.{table}.CycleEntitySortCommand, Source={{StaticResource WorkspaceProxy}}}}",
                (string?)header.Attribute("Command"));
            Assert.Equal(
                $"{{Binding Data.{table}.IsEntitySortAscending, Source={{StaticResource WorkspaceProxy}}}}",
                (string?)header.Attribute("IsAscending"));
            Assert.Equal(
                $"{{Binding Data.{table}.IsEntitySortDescending, Source={{StaticResource WorkspaceProxy}}}}",
                (string?)header.Attribute("IsDescending"));
        }

        string control = LoadWpfXaml("Controls", "SortableColumnHeader.xaml").ToString(SaveOptions.DisableFormatting);
        Assert.Contains("IconKey=\"Icon.ArrowUp\"", control);
        Assert.Contains("IconKey=\"Icon.ArrowDown\"", control);
        Assert.Contains("AutomationProperties.Name=\"{Binding Description, ElementName=Root}\"", control);
    }

    [Fact]
    public void TrackerWorkspace_UsesManagerColumnsBadgesAndReadOnlyDetailsPane()
    {
        XDocument document = LoadWpfXaml("Views", "TrackerWorkspaceView.xaml");
        XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
        XElement overviewGrid = Assert.Single(document.Descendants(), element =>
            (string?)element.Attribute(x + "Name") == "OverviewDataGrid");
        XElement columns = Assert.Single(overviewGrid.Elements(), element =>
            element.Name.LocalName == "DataGrid.Columns");
        XElement[] configuredColumns = columns.Elements().ToArray();

        // The dependency rank only breaks ties in the order; its number is not shown.
        Assert.Equal(9, configuredColumns.Length);
        // The Overview orders by due date before priority, so Due comes first.
        Assert.Equal("Due", (string?)configuredColumns[0].Attribute("Header"));
        Assert.Equal("{Binding Due}", (string?)configuredColumns[0].Attribute("Binding"));
        Assert.Equal("Priority", (string?)configuredColumns[1].Attribute("Header"));
        Assert.Contains(configuredColumns[2].Descendants(), element =>
            element.Name.LocalName == "SortableColumnHeader" && (string?)element.Attribute("Title") == "Entity");
        Assert.Contains(configuredColumns[7].Descendants(), element =>
            (string?)element.Attribute("Text") == "Blockers");
        Assert.Null(configuredColumns[8].Attribute("Header"));
        Assert.DoesNotContain(document.Descendants(), element =>
            (string?)element.Attribute("Header") == "Rank" ||
            (string?)element.Attribute("Text") == "{Binding Rank}");
        Assert.DoesNotContain(columns.DescendantsAndSelf(), element =>
            ((string?)element.Attribute("Binding"))?.Contains("Provenance", StringComparison.Ordinal) == true ||
            ((string?)element.Attribute("Binding"))?.Contains("Notes", StringComparison.Ordinal) == true ||
            ((string?)element.Attribute("Binding"))?.Contains("DependencyCount", StringComparison.Ordinal) == true);

        Assert.Contains(document.Descendants(), element =>
            (string?)element.Attribute(x + "Key") == "DevelopmentStatusBadgeTemplate");
        Assert.Contains(document.Descendants(), element =>
            (string?)element.Attribute(x + "Key") == "WorkStatusBadgeTemplate");

        XElement detailsPane = Assert.Single(document.Descendants(), element =>
            (string?)element.Attribute(x + "Name") == "EntityDetailsPane");
        Assert.Equal(
            "{DynamicResource Brush.Surface.Page}",
            (string?)detailsPane.Attribute("Background"));
        Assert.DoesNotContain(detailsPane.Descendants(), element =>
            element.Name.LocalName is "TextBox" or "ComboBox" or "CheckBox" or "DatePicker");
        Assert.Contains(detailsPane.Descendants(), element =>
            (string?)element.Attribute("AutomationProperties.Name") == "Close entity details");
        Assert.Contains(detailsPane.Descendants(), element =>
            (string?)element.Attribute("Text") == "{Binding EffectiveDueDate}");
        Assert.Contains(document.Descendants(), element =>
            (string?)element.Attribute("Command") ==
            "{Binding DataContext.OpenEntityDetailsCommand, RelativeSource={RelativeSource AncestorType=UserControl}}");
    }

    [Fact]
    public void EntityEditor_UsesSearchOnlyDeveloperPickerAndPaddedTwoColumnCards()
    {
        XDocument document = LoadWpfXaml("Views", "TrackerWorkspaceView.xaml");
        XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
        XElement header = Assert.Single(document.Descendants(), element =>
            (string?)element.Attribute("Text") == "Progress and ownership");
        XElement card = header.Ancestors().First(element => element.Name.LocalName == "Border");
        Assert.Equal("16", (string?)card.Attribute("Padding"));
        XElement columns = Assert.Single(card.Descendants(), element =>
            element.Name.LocalName == "Grid.ColumnDefinitions" &&
            element.Elements().Any(column => (string?)column.Attribute("Width") == "3*"));
        Assert.Equal(["3*", "16", "2*"], columns.Elements()
            .Select(column => (string?)column.Attribute("Width")));
        XElement dependencies = Assert.Single(document.Descendants(), element =>
            (string?)element.Attribute(x + "Name") == "EditorDependenciesSection");
        Assert.Equal("16", (string?)dependencies.Attribute("Padding"));
        XElement developerSearch = Assert.Single(card.Descendants(), element =>
            (string?)element.Attribute(x + "Name") == "EditorDeveloperSearchBox");
        Assert.Equal("Search developers by initials or name", (string?)developerSearch.Attribute(PlaceholderText));
        Assert.DoesNotContain(document.Descendants(), element =>
            (string?)element.Attribute("Content") == "Create developer" ||
            ((string?)element.Attribute("Text"))?.Contains("DeveloperPicker.NewInitials", StringComparison.Ordinal) == true);
        Assert.Contains(document.Descendants(), element =>
            (string?)element.Attribute("AutomationProperties.Name") == "Back to entity details");
    }

    [Fact]
    public void FilterActive_AppearsOnceInDetailsAndOnceInEditor()
    {
        XDocument document = LoadWpfXaml("Views", "TrackerWorkspaceView.xaml");
        Assert.Single(document.Descendants(), element =>
            element.Name.LocalName == "TextBlock" &&
            (string?)element.Attribute("Text") == "{Binding FilterActive}");
        Assert.Single(document.Descendants(), element =>
            element.Name.LocalName == "TextBox" &&
            (string?)element.Attribute("Text") ==
            "{Binding Editor.EditedFilterActive, UpdateSourceTrigger=PropertyChanged}");
        Assert.Equal(2, document.Descendants().Count(element =>
            element.Name.LocalName == "TextBlock" &&
            (string?)element.Attribute("Text") == "Filter active"));
    }

    [Fact]
    public void Notes_AreLabelledInternalAndSharedInDetailsAndEditor()
    {
        XDocument document = LoadWpfXaml("Views", "TrackerWorkspaceView.xaml");
        Assert.DoesNotContain(document.Descendants(), element => (string?)element.Attribute("Text") == "Notes");
        Assert.Equal(2, document.Descendants().Count(element =>
            element.Name.LocalName == "TextBlock" && (string?)element.Attribute("Text") == "Internal notes"));
        Assert.Equal(2, document.Descendants().Count(element =>
            element.Name.LocalName == "TextBlock" && (string?)element.Attribute("Text") == "Shared notes"));
        Assert.Single(document.Descendants(), element =>
            element.Name.LocalName == "TextBlock" && (string?)element.Attribute("Text") == "{Binding SharedNotes}");
        XElement shared = Assert.Single(document.Descendants(), element =>
            element.Name.LocalName == "TextBox" &&
            (string?)element.Attribute("Text") == "{Binding Editor.EditedSharedNotes, UpdateSourceTrigger=PropertyChanged}");
        Assert.Equal("Shared notes", (string?)shared.Attribute("AutomationProperties.Name"));
        XElement internalNotes = Assert.Single(document.Descendants(), element =>
            element.Name.LocalName == "TextBox" &&
            (string?)element.Attribute("Text") == "{Binding Editor.EditedNotes, UpdateSourceTrigger=PropertyChanged}");
        Assert.Equal("Never shown in client report", (string?)internalNotes.Attribute("AutomationProperties.HelpText"));
    }

    [Theory]
    [InlineData("ProjectReportView.xaml", 4)]
    [InlineData("AggregateProgressView.xaml", 2)]
    public void ProgressChartTitles_ShowAShortDescriptionWhenPointedAt(string view, int charts)
    {
        XElement[] titles = LoadWpfXaml("Views", view).Descendants()
            .Where(static element => element.Name.LocalName == "TextBlock")
            .Where(element => Enum.GetValues<EntityTracker.Reporting.ProgressChartKind>().Any(kind =>
                (string?)element.Attribute("Text") == EntityTracker.Reporting.ProgressChartPresentationBuilder.GetTitle(kind)))
            .ToArray();

        Assert.Equal(charts, titles.Length);
        Assert.All(titles, title =>
        {
            EntityTracker.Reporting.ProgressChartKind kind = Enum.GetValues<EntityTracker.Reporting.ProgressChartKind>()
                .Single(item => EntityTracker.Reporting.ProgressChartPresentationBuilder.GetTitle(item) ==
                                (string?)title.Attribute("Text"));
            string description = EntityTracker.Reporting.ProgressChartPresentationBuilder.GetDescription(kind);
            Assert.Equal(description, (string?)title.Attribute("ToolTip"));
            Assert.Equal(description, (string?)title.Attribute("AutomationProperties.HelpText"));
        });
    }

    [Fact]
    public void ProjectReport_ShowsFourLiveChartsEachWithSaveAndCopyImage()
    {
        XDocument document = LoadWpfXaml("Views", "ProjectReportView.xaml");
        XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
        XElement charts = Assert.Single(document.Descendants(), element =>
            (string?)element.Attribute(x + "Name") == "ReportProgressCharts");

        Assert.Single(charts.Descendants(), element => element.Name.LocalName == "PieChart");
        Assert.Equal(3, charts.Descendants().Count(element => element.Name.LocalName == "CartesianChart"));
        Assert.Equal(4, charts.Descendants().Count(element =>
            (string?)element.Attribute("Command") == "{Binding Charts.SaveChartCommand}"));
        Assert.Equal(4, charts.Descendants().Count(element =>
            (string?)element.Attribute("Command") == "{Binding Charts.CopyChartCommand}"));
        Assert.Contains(document.Descendants(), element =>
            (string?)element.Attribute("ItemsSource") == "{Binding Charts.ScopeOptions}");
    }

    [Fact]
    public void CreateTracker_OffersBlankAndFromSchema_AndATrackerCanBeConvertedToASchema()
    {
        XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
        XDocument catalog = LoadWpfXaml("Views", "CatalogModalView.xaml");
        Assert.Equal(["Blank", "From schema"], catalog.Descendants()
            .Where(static element => element.Name.LocalName == "RadioButton" &&
                                     (string?)element.Attribute("GroupName") == "CreationMode")
            .Select(static element => (string?)element.Attribute("Content")));
        Assert.DoesNotContain(catalog.Descendants(), element =>
            (string?)element.Attribute(x + "Name") == "TrackerSyncSection");
        XElement Named(XDocument document, string name) => Assert.Single(document.Descendants(), element =>
            (string?)element.Attribute(x + "Name") == name);
        Assert.Equal("{Binding ConversionLines}", (string?)Named(catalog, "ConversionLines").Attribute("ItemsSource"));
        Assert.Equal("{Binding ConfirmConvertCommand}", (string?)Named(catalog, "ConfirmConvertButton").Attribute("Command"));

        XDocument dashboard = LoadWpfXaml("Views", "ProjectDashboardView.xaml");
        Assert.DoesNotContain(dashboard.Descendants(), element =>
            (string?)element.Attribute(x + "Name") == "SyncTrackerAction");
        XElement convert = Named(dashboard, "ConvertTrackerAction");
        Assert.Equal("OnConvertTracker", (string?)convert.Attribute("Click"));
        Assert.Equal("{Binding CanConvertToSchema, Converter={StaticResource BooleanToVisibilityConverter}}",
            (string?)convert.Attribute("Visibility"));
    }

    [Fact]
    public void EntityEditor_OffersALabelledNameFieldWithErrorAndWarning()
    {
        XDocument document = LoadWpfXaml("Views", "TrackerWorkspaceView.xaml");
        XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
        XElement section = Assert.Single(document.Descendants(), element =>
            (string?)element.Attribute(x + "Name") == "EditorNameSection");

        XElement name = Assert.Single(section.Descendants(), element => element.Name.LocalName == "TextBox");
        Assert.Equal("{Binding Editor.EditedName, UpdateSourceTrigger=PropertyChanged}", (string?)name.Attribute("Text"));
        Assert.Equal("{Binding Editor.CanEditName}", (string?)name.Attribute("IsEnabled"));
        Assert.Equal("{Binding ElementName=EditorNameLabel}", (string?)name.Attribute("AutomationProperties.LabeledBy"));
        Assert.Contains(section.Descendants(), element => (string?)element.Attribute("Text") == "{Binding Editor.NameError}");
        // Sync from source recognises a renamed entity, so a rename in a copied Tracker needs no warning.
        Assert.DoesNotContain(section.Descendants(), element => element.Name.LocalName == "Border" &&
            (string?)element.Attribute("Style") == "{StaticResource WarningMessageStyle}");
        // No explanatory text under the Name heading.
        Assert.DoesNotContain(section.Descendants(), element => element.Name.LocalName == "TextBlock" &&
            element.Attribute("Text") is { } text && !text.Value.StartsWith('{'));
    }

    [Fact]
    public void EntityTables_KeepDeveloperBoxesOnOneRow()
    {
        string xaml = File.ReadAllText(Path.Combine(FindRepositoryRoot(AppContext.BaseDirectory), "src", "EntityTracker.Wpf", "Views",
            "TrackerWorkspaceView.xaml"));

        Assert.Equal(2, xaml.Split("<ItemsControl ItemsSource=\"{Binding DeveloperItems}\">").Length - 1);
        Assert.Equal(2, xaml.Split("<ItemsPanelTemplate><controls:SingleRowPanel /></ItemsPanelTemplate>").Length - 1);
    }

    [Fact]
    public void ProjectComparison_FilterCardsLookLikeTheOverviewSummaryCards()
    {
        // The comparison's cards share the Overview's summary card style: a coloured edge (the status colour
        // where a category is one, otherwise a neutral Green 60), and one selected look. Total comes first,
        // with no edge, and clears the cards, so there is no Show all check box or Clear filter button.
        XDocument document = LoadWpfXaml("Views", "ProjectDashboardView.xaml");
        string? Setter(XElement owner, string property) => (string?)owner.Elements()
            .SingleOrDefault(element => element.Name.LocalName == "Setter" &&
                (string?)element.Attribute("Property") == property)?.Attribute("Value");
        XElement panel = document.Descendants()
            .Where(static element => element.Name.LocalName == "WrapPanel")
            .Single(static element => element.Descendants().Any(static descendant =>
                (string?)descendant.Attribute("Command") == "{Binding ProjectReporting.SelectCategoryCommand}"));
        XElement[] cards = panel.Elements()
            .Where(static element => element.Name.LocalName == "Button" &&
                element.Descendants().Any(static descendant =>
                    (string?)descendant.Attribute("BasedOn") == "{StaticResource SummaryFilterButtonStyle}"))
            .ToArray();

        Assert.Equal(
            ["Total", "Missing", "Different scope", "Done vs stuck", "Blocked", "Waiting on dependencies", "Rework", "Unresolved"],
            cards.Select(static card => (string?)card.Descendants().First(static element =>
                element.Name.LocalName == "TextBlock").Attribute("Text")));
        Assert.Equal(
            [
                null,
                "{DynamicResource Brush.Brand.Green60}",
                "{DynamicResource Brush.Brand.Green60}",
                "{DynamicResource Brush.Brand.Green60}",
                "{DynamicResource Brush.Status.Blocked}",
                "{DynamicResource Brush.WorkStatus.WaitingOnDependencies}",
                "{DynamicResource Brush.Status.ReworkNeeded}",
                "{DynamicResource Brush.Brand.Green60}",
            ],
            cards.Select(static card => (string?)card.Attribute("Tag")));
        Assert.Equal("{Binding ProjectReporting.ClearCategoryCommand}", (string?)cards[0].Attribute("Command"));
        Assert.All(cards, card =>
        {
            XElement selected = Assert.Single(card.Descendants(), element => element.Name.LocalName == "DataTrigger");
            Assert.Equal("{DynamicResource Brush.Surface.Selected}", Setter(selected, "Background"));
            Assert.Equal("{DynamicResource Brush.Border.Medium}", Setter(selected, "BorderBrush"));
            Assert.StartsWith("{Binding ProjectReporting.", (string?)card.Attribute("AutomationProperties.ItemStatus"), StringComparison.Ordinal);
        });
        Assert.DoesNotContain(panel.Elements(), static element => element.Name.LocalName == "ToggleButton");
        Assert.DoesNotContain(document.Descendants(), static element => element.Name.LocalName == "CheckBox");
        XElement search = Assert.Single(document.Descendants(), static element =>
            element.Name.LocalName == "TextBox" &&
            (string?)element.Attribute("Text") == "{Binding ProjectReporting.SearchQuery, UpdateSourceTrigger=PropertyChanged}");
        Assert.False(string.IsNullOrWhiteSpace((string?)search.Attribute("AutomationProperties.Name")));
        Assert.Single(document.Descendants(), static element =>
            (string?)element.Attribute("Command") == "{Binding ProjectReporting.ClearCategoryCommand}");
    }

    [Fact]
    public void ProjectComparison_UsesSmoothPixelScrollingWithVirtualization()
    {
        XDocument document = LoadWpfXaml("Views", "ProjectDashboardView.xaml");
        XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
        XElement comparisonGrid = Assert.Single(document.Descendants(), element =>
            element.Name.LocalName == "DataGrid" &&
            (string?)element.Attribute(x + "Name") == "ComparisonGrid");

        Assert.Equal("True", (string?)comparisonGrid.Attribute("ScrollViewer.CanContentScroll"));
        Assert.Equal("True", (string?)comparisonGrid.Attribute("EnableRowVirtualization"));
        Assert.Equal("True", (string?)comparisonGrid.Attribute("VirtualizingPanel.IsVirtualizing"));
        Assert.Equal("Pixel", (string?)comparisonGrid.Attribute("VirtualizingPanel.ScrollUnit"));
        Assert.Equal("Recycling", (string?)comparisonGrid.Attribute("VirtualizingPanel.VirtualizationMode"));
    }

    [Fact]
    public void AggregateProgress_SeparatesWaitingOnDependenciesFromManualBlocks()
    {
        XDocument document = LoadWpfXaml("Views", "AggregateProgressView.xaml");
        string xaml = document.ToString(SaveOptions.DisableFormatting);

        Assert.Contains(document.Descendants(), element =>
            element.Name.LocalName == "UniformGrid" && (string?)element.Attribute("Columns") == "6");
        Assert.Contains("{Binding Report.ManagerSummary.WaitingOnDependenciesEntityCount}", xaml, StringComparison.Ordinal);
        Assert.Contains("{Binding Report.ManagerSummary.ManuallyBlockedEntityCount}", xaml, StringComparison.Ordinal);
        Assert.Contains(document.Descendants(), element =>
            element.Name.LocalName == "TextBlock" && (string?)element.Attribute("Text") == "Waiting on dependencies");
        Assert.Contains(document.Descendants(), element =>
            element.Name.LocalName == "TextBlock" && (string?)element.Attribute("Text") == "Entities by development status");
    }

    [Fact]
    public void ColumnHeaders_MarkAppliedFiltersAndSortsWithAThemeAwareBrush()
    {
        string header = LoadWpfXaml("Controls", "FilterableColumnHeader.xaml").ToString(SaveOptions.DisableFormatting);

        Assert.DoesNotContain("Brush.Brand.", header, StringComparison.Ordinal);
        Assert.Contains("{DynamicResource AccentFillColorDefaultBrush}", header, StringComparison.Ordinal);
    }

    [Fact]
    public void FilterPopup_SortsWithOneCyclingIconButtonOnTheTitleRowSoTheValueListKeepsTheRoom()
    {
        // #253: the text sort buttons and the hint wrapped onto several rows, leaving room for only three values.
        // One button now cycles the sort like the Entity header, and its icon shows the current sort.
        XDocument header = LoadWpfXaml("Controls", "FilterableColumnHeader.xaml");
        XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
        string icons = File.ReadAllText(Path.Combine(FindRepositoryRoot(AppContext.BaseDirectory), "src", "EntityTracker.Wpf", "Themes", "EntityTrackerIcons.xaml"));

        XElement sortButton = Assert.Single(header.Descendants(), element =>
            (string?)element.Attribute(x + "Name") == "SortButton");
        Assert.Equal("{Binding CycleSortCommand}", (string?)sortButton.Attribute("Command"));
        Assert.Equal("{StaticResource IconButtonStyle}", (string?)sortButton.Attribute("Style"));
        Assert.Equal("{Binding SortDescription}", (string?)sortButton.Attribute("ToolTip"));
        Assert.Equal("{Binding SortDescription}", (string?)sortButton.Attribute("AutomationProperties.Name"));
        Assert.Equal("{Binding CanSort, Converter={StaticResource BooleanToVisibilityConverter}}", (string?)sortButton.Attribute("Visibility"));
        Assert.Equal("DockPanel", sortButton.Parent!.Name.LocalName);
        Assert.Contains(sortButton.Parent.Elements(), element =>
            element.Name.LocalName == "TextBlock" && (string?)element.Attribute("Text") == "{Binding Title}");

        // Unsorted, ascending and descending each have their own icon.
        XElement iconStyle = Assert.Single(sortButton.Descendants(), element => element.Name.LocalName == "Style");
        string IconFor(XElement parent) => (string)Assert.Single(parent.Elements(), element =>
            element.Name.LocalName == "Setter" && (string?)element.Attribute("Property") == "IconKey").Attribute("Value")!;
        Assert.Equal("Icon.ArrowSort", IconFor(iconStyle));
        XElement[] triggers = iconStyle.Descendants().Where(element => element.Name.LocalName == "DataTrigger").ToArray();
        Assert.Equal("Icon.ArrowSortUp", IconFor(Assert.Single(triggers, t => (string?)t.Attribute("Binding") == "{Binding IsSortAscending}")));
        Assert.Equal("Icon.ArrowSortDown", IconFor(Assert.Single(triggers, t => (string?)t.Attribute("Binding") == "{Binding IsSortDescending}")));
        foreach (string icon in new[] { "Icon.ArrowSort", "Icon.ArrowSortUp", "Icon.ArrowSortDown" })
        {
            Assert.Contains($"x:Key=\"{icon}\"", icons, StringComparison.Ordinal);
        }

        // Clear and Apply sit at opposite ends of the footer, not side by side.
        XElement apply = Assert.Single(header.Descendants(), element =>
            element.Name.LocalName == "Button" && (string?)element.Attribute("Content") == "Apply");
        Assert.Equal("False", (string?)apply.Parent!.Attribute("LastChildFill"));
        Assert.Equal("Right", (string?)apply.Attribute("DockPanel.Dock"));
        XElement clear = Assert.Single(apply.Parent.Elements(), element => (string?)element.Attribute("Command") == "{Binding ClearFilterCommand}");
        Assert.Equal("Clear", (string?)clear.Attribute("Content"));

        string text = header.ToString(SaveOptions.DisableFormatting);
        Assert.DoesNotContain("Select values, then Apply", text, StringComparison.Ordinal);
        Assert.DoesNotContain("Content=\"Ascending\"", text, StringComparison.Ordinal);
        Assert.DoesNotContain("Icon.Dismiss", text, StringComparison.Ordinal);

        XElement popupSurface = Assert.Single(header.Descendants(), element =>
            element.Name.LocalName == "Border" && (string?)element.Attribute("Width") == "300");
        Assert.Equal("520", (string?)popupSurface.Attribute("MaxHeight"));
        XElement valueList = Assert.Single(header.Descendants(), element => element.Name.LocalName == "ScrollViewer");
        Assert.Equal("320", (string?)valueList.Attribute("MaxHeight"));
    }

    [Fact]
    public void ColumnHeaders_UseTheFlatHeaderButtonAndTakeClicksOnTheWholeHeader()
    {
        // The whole header takes the click, so the button draws no box of its own.
        foreach ((string file, string button) in new[] { ("FilterableColumnHeader", "MenuButton"), ("SortableColumnHeader", "SortButton") })
        {
            XDocument control = LoadWpfXaml("Controls", file + ".xaml");
            XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
            XElement element = Assert.Single(control.Descendants(), item => (string?)item.Attribute(x + "Name") == button);
            Assert.Equal("{StaticResource ColumnHeaderButtonStyle}", (string?)element.Attribute("Style"));
            Assert.Contains(
                $"ColumnHeaderClickForwarder.Attach(this, {button});",
                File.ReadAllText(Path.Combine(FindRepositoryRoot(AppContext.BaseDirectory), "src", "EntityTracker.Wpf", "Controls", file + ".xaml.cs")),
                StringComparison.Ordinal);
        }
    }

    [Fact]
    public void EntityForms_ShowAllowedWarningsAsWarningsAndErrorsAsErrors()
    {
        XDocument workspace = LoadWpfXaml("Views", "TrackerWorkspaceView.xaml");

        foreach (string prefix in new[] { "ManualCreation", "Editor" })
        {
            Assert.Equal("{StaticResource WarningMessageStyle}", MessageStyle(workspace, $"{prefix}.HasWarnings"));
            Assert.Equal("{StaticResource ErrorMessageStyle}", MessageStyle(workspace, $"{prefix}.HasErrors"));
        }
        Assert.Equal("{StaticResource WarningMessageStyle}", MessageStyle(workspace, "Editor.HasPriorityUnresolvedDependencies"));
        Assert.Equal("{StaticResource WarningMessageStyle}", MessageStyle(workspace, "HasGraphIssue"));

        static string? MessageStyle(XDocument document, string visibilityPath) =>
            (string?)Assert.Single(document.Descendants(), element =>
                element.Name.LocalName == "Border" &&
                ((string?)element.Attribute("Visibility"))?.StartsWith($"{{Binding {visibilityPath},", StringComparison.Ordinal) == true)
            .Attribute("Style");
    }

    [Fact]
    public void TrackerWorkspace_PagesHaveNoTabFrameOrExtraMargin()
    {
        XDocument workspace = LoadWpfXaml("Views", "TrackerWorkspaceView.xaml");
        XElement tabControl = Assert.Single(workspace.Descendants(), element => element.Name.LocalName == "TabControl");

        Assert.Null(tabControl.Attribute("Margin"));
        Assert.Equal("0", (string?)tabControl.Attribute("Padding"));
        Assert.Equal("0", (string?)tabControl.Attribute("BorderThickness"));
        Assert.Equal("Transparent", (string?)tabControl.Attribute("Background"));
    }

    [Fact]
    public void OutboundDeletionApproval_NeverApprovesOnEnter()
    {
        XDocument dialog = LoadWpfXaml("Views", "OutboundDeletionApprovalDialog.xaml");
        XElement approve = Assert.Single(dialog.Descendants(), element =>
            element.Name.LocalName == "Button" && (string?)element.Attribute("Content") == "Approve deletion");
        XElement cancel = Assert.Single(dialog.Descendants(), element =>
            element.Name.LocalName == "Button" && (string?)element.Attribute("Content") == "Cancel");

        Assert.Null(approve.Attribute("IsDefault"));
        Assert.Equal("{Binding CanApprove}", (string?)approve.Attribute("IsEnabled"));
        Assert.Equal("True", (string?)cancel.Attribute("IsDefault"));
    }

    [Fact]
    public void VisibleButtonLabels_StartTheirAccessibleNames()
    {
        XDocument dashboard = LoadWpfXaml("Views", "ProjectDashboardView.xaml");

        Assert.All(dashboard.Descendants().Where(element =>
            element.Name.LocalName == "Button" && element.Attribute("Content") is { } content &&
            !content.Value.StartsWith('{') && element.Attribute("AutomationProperties.Name") is { } name &&
            !name.Value.StartsWith('{')), button =>
            Assert.StartsWith((string)button.Attribute("Content")!,
                (string)button.Attribute("AutomationProperties.Name")!, StringComparison.OrdinalIgnoreCase));
    }

    [Theory]
    [InlineData("Views", "TrackerWorkspaceView.xaml", "Archive entity", "CancelArchiveButton")]
    [InlineData("Views", "TrackerWorkspaceView.xaml", "Permanently delete", "CancelPurgeButton")]
    [InlineData("Views", "OutboundDeletionApprovalDialog.xaml", "Approve deletion", "CancelButton")]
    [InlineData("Views", "ProjectMergeReviewDialog.xaml", "Apply choices", "CancelButton")]
    [InlineData("Views", "ProjectSchemasView.xaml", "Push", "SchemaPushCancelButton")]
    [InlineData("Views", "ProjectDevelopersView.xaml", "_Retire developer", "CancelRetirementButton")]
    public void DialogFooters_PutTheCommitFirstAndAPlainCancelLast(string folder, string file, string commit, string cancelName)
    {
        XDocument document = LoadWpfXaml(folder, file);
        XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
        XElement cancel = Assert.Single(document.Descendants(), element =>
            (string?)element.Attribute(x + "Name") == cancelName);
        XElement commitButton = Assert.Single(cancel.Parent!.Elements(), element =>
            (string?)element.Attribute("Content") == commit);

        Assert.True(commitButton.IsBefore(cancel));
        Assert.NotEqual("{StaticResource PrimaryButtonStyle}", (string?)cancel.Attribute("Style"));
        // Esc does what Cancel does: through the dialog control, or IsCancel in a window of its own.
        XElement? dialog = cancel.Ancestors().FirstOrDefault(static element => element.Name.LocalName == "ModalDialog");
        if (dialog is null)
            Assert.Equal("True", (string?)cancel.Attribute("IsCancel"));
        else
            Assert.Equal((string?)cancel.Attribute("Command"), (string?)dialog.Attribute("CancelCommand"));
    }

    [Fact]
    public void ProjectPages_StartAnOpenSchemasHeadingWithABreadcrumbBackToTheDashboard()
    {
        XDocument document = LoadWpfXaml("Views", "ProjectSchemasView.xaml");

        Assert.DoesNotContain(document.Descendants(), element =>
            (string?)element.Attribute("Content") == "Back to project");
        Assert.Contains(document.Descendants(), element =>
            (string?)element.Attribute("Style") == "{StaticResource BreadcrumbLinkStyle}" &&
            (string?)element.Attribute("CommandParameter") == "{x:Static viewModels:ShellDestination.ProjectDashboard}");
        // The heading is centred in a row as tall as a toolbar, as on the dashboard, so the breadcrumb
        // doesn't sit higher on a page without toolbar buttons beside it.
        Assert.All(document.Descendants().Where(static element =>
                (string?)element.Attribute("Style") == "{StaticResource PageHeadingTextStyle}"),
            static heading => Assert.True(
                (string?)heading.Attribute("VerticalAlignment") == "Center" ||
                (string?)heading.Parent?.Attribute("VerticalAlignment") == "Center",
                "A page heading must be vertically centred in its row."));
    }

    [Fact]
    public void SchemaNamingStyle_IsChosenInTheCatalogDialog_ChangedFromTheCardMenu_AndShownInTheEntityDialog()
    {
        XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
        XDocument catalog = LoadWpfXaml("Views", "CatalogModalView.xaml");
        XElement Named(XDocument document, string name) => Assert.Single(document.Descendants(), element =>
            (string?)element.Attribute(x + "Name") == name);

        XElement panel = Named(catalog, "SchemaNamingStylePanel");
        Assert.Equal("{Binding ShowsNamingStyle, Converter={StaticResource BooleanToVisibilityConverter}}",
            (string?)panel.Attribute("Visibility"));
        XElement comboBox = Named(catalog, "NamingStyleComboBox");
        Assert.Equal("{Binding NamingStyleOptions}", (string?)comboBox.Attribute("ItemsSource"));
        Assert.Equal("{Binding SelectedNamingStyle}", (string?)comboBox.Attribute("SelectedItem"));
        Assert.Equal("{Binding ElementName=NamingStyleLabel}", (string?)comboBox.Attribute("AutomationProperties.LabeledBy"));
        Assert.Equal("{Binding SelectedNamingStyle.Example}", (string?)Named(catalog, "NamingStyleExample").Attribute("Text"));
        // Save serves the naming style dialog as well as the name dialogs.
        Assert.Contains(catalog.Descendants(), static element => element.Name.LocalName == "Button" &&
            (string?)element.Attribute("Command") == "{Binding SubmitNameCommand}" &&
            (string?)element.Attribute("Visibility") == "{Binding ShowsSave, Converter={StaticResource BooleanToVisibilityConverter}}");

        XDocument page = LoadWpfXaml("Views", "ProjectSchemasView.xaml");
        Assert.Equal(["_Rename", "_Naming style…", "Re_cycle"], page.Descendants()
            .Where(static element => element.Name.LocalName == "MenuItem")
            .Select(static element => (string?)element.Attribute("Header")));
        XElement savedAs = Named(page, "SchemaEntitySavedAs");
        Assert.Equal("{Binding SavedAsText}", (string?)savedAs.Attribute("Text"));
        Assert.Equal("{Binding HasSavedAsText, Converter={StaticResource BooleanToVisibilityConverter}}",
            (string?)savedAs.Attribute("Visibility"));
    }

    [Fact]
    public void SchemaExport_IsOfferedBesideImportInTheEditor_AsAnExcelOrCsvChoice()
    {
        XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
        XDocument page = LoadWpfXaml("Views", "ProjectSchemasView.xaml");
        XElement Named(string name) => Assert.Single(page.Descendants(), element =>
            (string?)element.Attribute(x + "Name") == name);

        // Export comes just before Import, as on the Overview: a secondary button that opens a menu.
        XElement export = Named("SchemaExportButton");
        Assert.Equal(("{StaticResource SecondaryButtonStyle}", "Export schema", "OnSchemaExportButtonClick"),
            ((string?)export.Attribute("Style"), (string?)export.Attribute("AutomationProperties.Name"),
                (string?)export.Attribute("Click")));
        Assert.Equal("{Binding DataContext.CanExport, ElementName=SchemasRoot, Converter={StaticResource BooleanToVisibilityConverter}}",
            (string?)export.Attribute("Visibility"));
        XElement label = Assert.Single(export.Elements());
        Assert.Equal(("Icon.ArrowExportUp", "Export"),
            ((string?)label.Attribute("IconKey"), (string?)label.Attribute("Text")));
        XElement popup = Named("SchemaExportPopup");
        Assert.Equal(("SchemaExportPopup", "ImportIntoSchemaButton"),
            ((string?)export.ElementsAfterSelf().First().Attribute(x + "Name"),
                (string?)popup.ElementsAfterSelf().First().Attribute(x + "Name")));
        Assert.Equal(("{Binding DataContext, ElementName=SchemasRoot}", "False"),
            ((string?)popup.Attribute("DataContext"), (string?)popup.Attribute("StaysOpen")));
        Assert.Equal(
            [
                ("Excel workbook (.xlsx)", "{x:Static schemas:SchemaExportFormat.Excel}"),
                ("CSV file (.csv)", "{x:Static schemas:SchemaExportFormat.Csv}")
            ],
            popup.Descendants().Where(static element => element.Name.LocalName == "Button")
                .Select(static button => ((string?)button.Attribute("Content"),
                    (string?)button.Attribute("CommandParameter"))));
        Assert.All(popup.Descendants().Where(static element => element.Name.LocalName == "Button"),
            static button => Assert.Equal("{Binding ExportCommand}", (string?)button.Attribute("Command")));
    }

    [Fact]
    public void SchemaImport_IsOfferedOnTheListAndInTheEditor_AndReviewedInALargeDialog()
    {
        XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
        XDocument page = LoadWpfXaml("Views", "ProjectSchemasView.xaml");
        XElement Named(string name) => Assert.Single(page.Descendants(), element =>
            (string?)element.Attribute(x + "Name") == name);

        // Import comes before Create schema and New entity, as the secondary choice.
        XElement importSchema = Named("ImportSchemaButton");
        Assert.Equal(("{StaticResource SecondaryButtonStyle}", "CreateSchemaButton"),
            ((string?)importSchema.Attribute("Style"),
                (string?)importSchema.ElementsAfterSelf().First().Attribute(x + "Name")));
        XElement importInto = Named("ImportIntoSchemaButton");
        Assert.Equal(("{Binding DataContext.ImportIntoSchemaCommand, ElementName=SchemasRoot}", "NewSchemaEntityButton"),
            ((string?)importInto.Attribute("Command"), (string?)importInto.ElementsAfterSelf().First().Attribute(x + "Name")));
        // Both say what they do with the Arrow import icon.
        Assert.Equal([("Icon.ArrowImport", "Import schema"), ("Icon.ArrowImport", "Import")],
            new[] { importSchema, importInto }.Select(static button => Assert.Single(button.Elements()))
                .Select(static label => ((string?)label.Attribute("IconKey"), (string?)label.Attribute("Text"))));

        // The dialog sits over the page and its other dialogs, except the entity dialog it never opens with.
        XElement dialog = Named("SchemaImportDialog");
        Assert.Equal(("95", "Large", "{Binding Import}", "{Binding CancelCommand}"),
            ((string?)dialog.Attribute("Panel.ZIndex"), (string?)dialog.Attribute("Size"),
                (string?)dialog.Attribute("DataContext"), (string?)dialog.Attribute("CancelCommand")));
        Assert.Equal("SchemasRoot", (string?)dialog.Parent!.Attribute(x + "Name"));
        // Its first step says what the file must look like, with an example, before a file is chosen.
        XElement options = Named("SchemaImportOptions");
        XElement[] steps = options.Elements().ToArray();
        Assert.True(Array.IndexOf(steps, Named("SchemaImportExample")) <
                    Array.IndexOf(steps, Named("SchemaImportChooseFileButton").Parent!));
        Assert.Equal(["Entity", "Depends on"], Named("SchemaImportExample").Descendants()
            .Where(static element => (string?)element.Attribute("Grid.Row") == "0")
            .Select(static element => (string?)element.Attribute("Text")));
        Assert.Equal("{Binding ChooseFileCommand}", (string?)Named("SchemaImportChooseFileButton").Attribute("Command"));
        Assert.Equal("{Binding FileProblem}", (string?)Named("SchemaImportFileProblem").Attribute("Text"));
        Assert.Equal("{Binding IsFullMode, Mode=TwoWay}", (string?)Named("SchemaImportFullOption").Attribute("IsChecked"));
        Assert.Equal("{Binding IsPartialMode, Mode=TwoWay}", (string?)Named("SchemaImportPartialOption").Attribute("IsChecked"));
        // A new schema is created from the first step, which says so, and shows why it was refused there.
        Assert.Equal("{Binding ContinueLabel}", (string?)Named("SchemaImportContinueButton").Attribute("Content"));
        XElement optionsError = Named("SchemaImportOptionsError");
        Assert.Equal(("{Binding ErrorMessage}", "{Binding HasError, Converter={StaticResource BooleanToVisibilityConverter}}"),
            ((string?)optionsError.Attribute("Text"), (string?)optionsError.Parent!.Attribute("Visibility")));
        Assert.Contains(optionsError.Parent!, steps);
        Assert.Equal("{Binding ImportLabel}", (string?)Named("SchemaImportButton").Attribute("Content"));
        Assert.Equal("{Binding CancelLabel}", (string?)Named("SchemaImportCancelButton").Attribute("AutomationProperties.Name"));

        // Every change is an Apply/Skip pair in a review card; each section can be decided at once.
        XElement sections = Named("SchemaImportSections");
        string[] choices = sections.Descendants().Where(static element => element.Name.LocalName == "RadioButton")
            .Select(static element => (string?)element.Attribute("IsChecked") ?? string.Empty).ToArray();
        Assert.Equal(["{Binding IsApplied, Mode=TwoWay}", "{Binding IsSkipped, Mode=TwoWay}"], choices);
        Assert.All(sections.Descendants().Where(static element => element.Name.LocalName == "RadioButton"),
            static choice => Assert.Equal("{StaticResource ReviewChoiceStyle}", (string?)choice.Attribute("Style")));
        Assert.Contains(sections.Descendants(), static element =>
            (string?)element.Attribute("Style") == "{StaticResource ReviewItemCardStyle}");
        Assert.Equal(["{Binding ApplyAllCommand}", "{Binding SkipAllCommand}"], sections.Descendants()
            .Where(static element => element.Name.LocalName == "Button")
            .Select(static element => (string?)element.Attribute("Command")));

        // A card of changed dependencies shows what the entity depends on now and in the file, above the changes.
        XElement comparison = Named("SchemaImportComparison");
        Assert.Equal("{Binding HasComparison, Converter={StaticResource BooleanToVisibilityConverter}}",
            (string?)comparison.Attribute("Visibility"));
        Assert.Equal(["{Binding NowText}", "{Binding InFileText}"], comparison.Elements()
            .Select(static element => (string?)element.Attribute("EntityText")));
        Assert.Equal("ItemsControl", comparison.ElementsAfterSelf().First().Name.LocalName);

        // Unchanged entities are folded away.
        XElement unchanged = Named("SchemaImportUnchanged");
        Assert.Equal("Expander", unchanged.Name.LocalName);
        Assert.Null(unchanged.Attribute("IsExpanded"));
        Assert.DoesNotMatch("#[0-9A-Fa-f]{6}", dialog.ToString(SaveOptions.DisableFormatting));
    }

    [Fact]
    public void Schemas_AreReachedFromTheProjectTabsAndEditedThroughDetailsAndADialog()
    {
        XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
        XElement open = Assert.Single(LoadWpfXaml("Views", "ProjectTabs.xaml").Descendants(), element =>
            (string?)element.Attribute(x + "Name") == "SchemasTab");
        Assert.Equal("Schemas", (string?)open.Attribute("Header"));
        Assert.Equal("{Binding CanManageSchemas, Converter={StaticResource BooleanToVisibilityConverter}}",
            (string?)open.Attribute("Visibility"));
        Assert.Contains(LoadWpfXaml("MainWindow.xaml").Descendants(), element =>
            element.Name.LocalName == "ProjectSchemasView" &&
            (string?)element.Attribute("Visibility") == "{Binding IsSchemas, Converter={StaticResource BooleanToVisibilityConverter}}");

        XDocument page = LoadWpfXaml("Views", "ProjectSchemasView.xaml");
        XElement Named(string name) => Assert.Single(page.Descendants(), element =>
            (string?)element.Attribute(x + "Name") == name);
        Assert.Equal("{Binding Schemas}", (string?)Named("SchemaCards").Attribute("ItemsSource"));
        Assert.Equal("{Binding CreateSchemaCommand}", (string?)Named("CreateSchemaButton").Attribute("Command"));
        XElement grid = Named("SchemaEntityGrid");
        Assert.Equal("True", (string?)grid.Attribute("IsReadOnly"));
        Assert.Equal("{Binding SelectedRow, Mode=TwoWay}", (string?)grid.Attribute("SelectedItem"));
        // Entities and Dependency graph are tabs, not a radio-button switch.
        Assert.DoesNotContain(page.Descendants(), element => element.Name.LocalName == "RadioButton" &&
            (string?)element.Attribute("GroupName") == "SchemaView");
        XElement tabs = Named("SchemaViewTabs");
        Assert.Equal("TabControl", tabs.Name.LocalName);
        Assert.Equal("{Binding SelectedViewIndex, Mode=TwoWay}", (string?)tabs.Attribute("SelectedIndex"));
        Assert.Equal(["Entities", "Dependency graph"], tabs.Elements()
            .Where(static element => element.Name.LocalName == "TabItem")
            .Select(static element => (string?)element.Attribute("Header")));
        // The tabs highlight on hover like the app's buttons, and mark the selected tab with a bar, not a
        // filled box.
        Assert.Equal("{StaticResource TextTabItemStyle}", (string?)tabs.Attribute("ItemContainerStyle"));
        XElement tabStyle = LoadWpfXaml("Themes", "EntityTrackerComponents.xaml").Descendants().Single(static element =>
            (string?)element.Attribute(XName.Get("Key", "http://schemas.microsoft.com/winfx/2006/xaml")) == "TextTabItemStyle");
        XElement tabTemplate = Assert.Single(tabStyle.Descendants(), static element =>
            element.Name.LocalName == "ControlTemplate" && (string?)element.Attribute("TargetType") == "TabItem");
        XElement hover = Assert.Single(tabTemplate.Descendants(), static element =>
            element.Name.LocalName == "Trigger" && (string?)element.Attribute("Property") == "IsMouseOver");
        Assert.Contains(hover.Elements(), static setter =>
            (string?)setter.Attribute("Value") == "{DynamicResource Brush.Surface.Hover}");
        XElement selected = Assert.Single(tabTemplate.Descendants(), static element =>
            element.Name.LocalName == "Trigger" && (string?)element.Attribute("Property") == "IsSelected");
        Assert.DoesNotContain(selected.Elements(), static setter => (string?)setter.Attribute("Property") == "Background");
        Assert.Contains(selected.Elements(), static setter => (string?)setter.Attribute("TargetName") == "SelectionBar");
        // Both tabs search as a Tracker's pages do: the Entities tab filters, with a count and a no-matches
        // state; the graph finds an entity; Ctrl+F goes to the open tab's search.
        Assert.Equal("{Binding SearchText, UpdateSourceTrigger=PropertyChanged}",
            (string?)Named("SchemaSearchBox").Attribute("Text"));
        Assert.Equal("Search entities (Ctrl+F)", Named("SchemaSearchBox").Attributes()
            .Single(static attribute => attribute.Name.LocalName == "Placeholder.Text").Value);
        Assert.Contains(Named("SchemaNoMatches").Descendants(), static element =>
            (string?)element.Attribute("Command") == "{Binding ClearSearchCommand}");
        XElement graphSearch = Named("SchemaGraphSearchBox");
        Assert.Equal("{Binding Graph}", (string?)graphSearch.Attribute("DataContext"));
        Assert.Equal("{Binding FindCommand}", (string?)graphSearch.Attribute("SubmitCommand"));
        // The window passes the keys on, so Ctrl+F and Esc work wherever the focus is.
        Assert.Contains(LoadWpfXaml("MainWindow.xaml").Descendants(), static element =>
            element.Name.LocalName == "ProjectSchemasView" &&
            element.Attributes().Any(static attribute => attribute.Name.LocalName == "Name" && attribute.Value == "SchemasView"));
        string window = File.ReadAllText(Path.Combine(FindRepositoryRoot(AppContext.BaseDirectory), "src", "EntityTracker.Wpf", "MainWindow.xaml.cs"));
        Assert.Contains("SchemasView.HandleShortcut(e)", window, StringComparison.Ordinal);
        // New entity is in the toolbar both pages share.
        Assert.Equal("{Binding NewEntityCommand}", (string?)Named("NewSchemaEntityButton").Attribute("Command"));
        // The details pane is read-only: it has text and Edit, no input fields.
        XElement details = Named("SchemaEntityDetailsPane");
        Assert.DoesNotContain(details.Descendants(), element => element.Name.LocalName is "TextBox" or "ComboBox");
        Assert.Equal("{Binding DataContext.EditCommand, ElementName=SchemaEditorPage}",
            (string?)Named("EditSchemaEntityButton").Attribute("Command"));
        // The dialog's fields are labelled, a dependency is added by typing or choosing a name, and a new
        // entity can be created with the dialog kept open, as in a Tracker.
        Assert.Equal("{Binding Form}", (string?)Named("SchemaEntityDialog").Attribute("DataContext"));
        // Esc closes the dialog from any field, as Cancel does.
        Assert.Equal("{Binding CancelCommand}", (string?)Named("SchemaEntityDialog").Attribute("CancelCommand"));
        Assert.Equal("{Binding CreateAnotherCommand}",
            (string?)Named("CreateAnotherSchemaEntityButton").Attribute("Command"));
        Assert.Equal("Create and add another", (string?)Named("CreateAnotherSchemaEntityButton").Attribute("Content"));
        Assert.Equal("{Binding ElementName=SchemaEntityNameLabel}",
            (string?)Named("SchemaEntityNameBox").Attribute("AutomationProperties.LabeledBy"));
        Assert.Equal("{Binding ElementName=SchemaEntityGroupLabel}",
            (string?)Named("SchemaEntityGroupBox").Attribute("AutomationProperties.LabeledBy"));
        Assert.Equal("True", (string?)Named("SchemaDependencyBox").Attribute("IsEditable"));
        Assert.Contains(Named("SchemaRemoveConfirmation").Descendants(), element =>
            (string?)element.Attribute("Command") == "{Binding ConfirmRemoveCommand}");
        Assert.Equal("{Binding}", (string?)Named("SchemaGraphCanvas").Attribute("Graph"));

        XDocument catalog = LoadWpfXaml("Views", "CatalogModalView.xaml");
        XElement recycled = Assert.Single(catalog.Descendants(), element =>
            (string?)element.Attribute(x + "Name") == "RecycledSchemasSection");
        Assert.Contains(recycled.Descendants(), element => (string?)element.Attribute("Click") == "OnRestoreSchema");
        Assert.Contains(recycled.Descendants(), element => (string?)element.Attribute("Click") == "OnPurgeSchema");
    }

    [Fact]
    public void Trackers_AreCreatedFromASchemaPushedToAndDetached()
    {
        XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
        XElement Named(XDocument document, string name) => Assert.Single(document.Descendants(), element =>
            (string?)element.Attribute(x + "Name") == name);

        XDocument catalog = LoadWpfXaml("Views", "CatalogModalView.xaml");
        XElement fromSchema = Named(catalog, "FromSchemaOption");
        Assert.Equal("From schema", (string?)fromSchema.Attribute("Content"));
        Assert.Equal("OnSchemaChecked", (string?)fromSchema.Attribute("Checked"));
        XElement schemaBox = Named(catalog, "SchemaSourceBox");
        Assert.Equal("{Binding ElementName=SchemaSourceLabel}", (string?)schemaBox.Attribute("AutomationProperties.LabeledBy"));
        Assert.Equal("{Binding SelectedSchema}", (string?)schemaBox.Attribute("SelectedItem"));
        Assert.Equal("{Binding ConfirmDetachCommand}", (string?)Named(catalog, "ConfirmDetachButton").Attribute("Command"));
        Assert.Contains(Named(catalog, "DetachConfirmationSection").Descendants(), element =>
            (string?)element.Attribute("Text") == "{Binding DetachText}");

        XDocument dashboard = LoadWpfXaml("Views", "ProjectDashboardView.xaml");
        Assert.Equal("{Binding SchemaText}", (string?)Named(dashboard, "TrackerSchemaText").Attribute("Text"));
        XElement detach = Named(dashboard, "DetachTrackerAction");
        Assert.Equal("OnDetachTracker", (string?)detach.Attribute("Click"));
        Assert.Equal("{Binding HasSchema, Converter={StaticResource BooleanToVisibilityConverter}}",
            (string?)detach.Attribute("Visibility"));

        XDocument schemas = LoadWpfXaml("Views", "ProjectSchemasView.xaml");
        Assert.Equal("{Binding OpenReviewCommand}", (string?)Named(schemas, "PushSchemaButton").Attribute("Command"));
        Assert.Equal("{Binding PendingChanges}", (string?)Named(schemas, "SchemaPendingChanges")
            .Descendants().Single(element => element.Name.LocalName == "ItemsControl").Attribute("ItemsSource"));
        XElement review = Named(schemas, "SchemaPushReview");
        Assert.Equal("{Binding Push}", (string?)review.Attribute("DataContext"));
        // The review covers the details pane, so its buttons are never hidden; the entity dialog stays on top.
        int ZIndex(string name) => int.Parse((string?)Named(schemas, name).Attribute("Panel.ZIndex") ?? "0",
            System.Globalization.CultureInfo.InvariantCulture);
        Assert.True(ZIndex("SchemaPushReview") > ZIndex("SchemaEntityDetailsPane"));
        Assert.True(ZIndex("SchemaEntityDialog") > ZIndex("SchemaPushReview"));
        Assert.Equal("{Binding ApplyCommand}", (string?)Named(schemas, "ApplyPushButton").Attribute("Command"));
        // As the import review: Apply all and Skip all for everything, for each tracker and for each section;
        // each tracker folds, can be left for later, and holds its changes in sections as Apply/Skip pairs.
        Assert.Equal(3, review.Descendants().Count(element =>
            (string?)element.Attribute("Command") == "{Binding ApplyAllCommand}"));
        Assert.Equal(3, review.Descendants().Count(element =>
            (string?)element.Attribute("Command") == "{Binding SkipAllCommand}"));
        Assert.Contains(review.Descendants(), element =>
            (string?)element.Attribute("Command") == "{Binding DecideLaterCommand}");
        Assert.Equal("{Binding IsExpanded, Mode=TwoWay}", (string?)Named(schemas, "SchemaPushTracker").Attribute("IsExpanded"));
        Assert.Equal("{Binding Sections}", (string?)Named(schemas, "SchemaPushSections").Attribute("ItemsSource"));
        Assert.Equal(["{Binding IsApplied, Mode=TwoWay}", "{Binding IsSkipped, Mode=TwoWay}"], Named(schemas, "SchemaPushSections")
            .Descendants().Where(static element => element.Name.LocalName == "RadioButton")
            .Select(static element => (string?)element.Attribute("IsChecked")));
        Assert.Equal("{Binding HasComparison, Converter={StaticResource BooleanToVisibilityConverter}}",
            (string?)Named(schemas, "SchemaPushComparison").Attribute("Visibility"));
        // Up-to-date trackers are folded away together; Cancel asks to confirm, keeping its width.
        Assert.Equal("{Binding UpToDateHeader}", (string?)Named(schemas, "SchemaPushUpToDate").Attribute("Header"));
        Assert.Equal("{Binding CancelLabel}", (string?)Named(schemas, "SchemaPushCancelButton").Attribute("AutomationProperties.Name"));
        // The untouched fields are a line of their own.
        Assert.Equal("A push never changes statuses, notes, developers, priorities, due dates or Filter active.",
            (string?)Named(schemas, "SchemaPushUntouched").Attribute("Text"));
    }

    [Fact]
    public void NewEntity_OpensAnOverlayFromTheOverviewAndGraphToolbars()
    {
        XDocument workspace = LoadWpfXaml("Views", "TrackerWorkspaceView.xaml");
        XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";

        Assert.DoesNotContain(workspace.Descendants(), element =>
            element.Name.LocalName == "TabItem" && (string?)element.Attribute("Header") == "Add entity");
        XElement overlay = Assert.Single(workspace.Descendants(), element =>
            (string?)element.Attribute(x + "Name") == "CreationOverlay");
        Assert.Equal("ModalDialog", overlay.Name.LocalName);
        Assert.Equal("{Binding ManualCreation.IsOpen}", (string?)overlay.Attribute("IsOpen"));
        Assert.Contains(overlay.Descendants(), element =>
            (string?)element.Attribute("Command") == "{Binding ManualCreation.CreateAnotherCommand}");
        Assert.Equal(2, workspace.Descendants().Count(element =>
            ((string?)element.Attribute("Command"))?.Contains("OpenCreateEntityCommand", StringComparison.Ordinal) == true));
    }

    [Theory]
    [InlineData("CatalogModalView.xaml", 1)]
    [InlineData("ProjectDevelopersView.xaml", 3)]
    [InlineData("ProjectSchemasView.xaml", 3)]
    [InlineData("TrackerWorkspaceView.xaml", 5)]
    public void EveryInAppDialogIsAModalDialog(string view, int dialogs)
    {
        XDocument page = LoadWpfXaml("Views", view);

        Assert.Equal(dialogs, page.Descendants().Count(static element => element.Name.LocalName == "ModalDialog"));
        // No page dims itself by hand any more.
        Assert.DoesNotContain(page.Descendants(), static element =>
            ((string?)element.Attribute("Background"))?.StartsWith("{DynamicResource Brush.Overlay", StringComparison.Ordinal) == true);
        // Each title has the same style, through the control.
        Assert.DoesNotContain(page.Descendants(), static element =>
            element.Name.LocalName == "TextBlock" && (string?)element.Attribute("FontSize") is "20" or "22");
    }

    [Theory]
    [InlineData("GitIdentityDialog.xaml")]
    [InlineData("ProjectMergeReviewDialog.xaml")]
    [InlineData("OutboundDeletionApprovalDialog.xaml")]
    public void ImportAndSyncAskInTheMainWindowNotInAWindowOfTheirOwn(string view)
    {
        XDocument dialog = LoadWpfXaml("Views", view);

        Assert.Equal("UserControl", dialog.Root!.Name.LocalName);
        XElement modal = Assert.Single(dialog.Root.Elements(), element => element.Name.LocalName == "ModalDialog");
        Assert.Equal("True", (string?)modal.Attribute("UsesStrongScrim"));
        Assert.Contains(LoadWpfXaml("Views", "InAppDialogsView.xaml").Descendants(), element =>
            element.Name.LocalName == Path.GetFileNameWithoutExtension(view));
        Assert.Contains(LoadWpfXaml("MainWindow.xaml").Descendants(), static element =>
            element.Name.LocalName == "InAppDialogsView" && (string?)element.Attribute("DataContext") == "{Binding Dialogs}");
    }

    [Fact]
    public void ButtonLabels_NeverEndInAnEllipsis_WhileMenuItemsMayOpenDialogsWithOne()
    {
        string wpf = Path.Combine(FindRepositoryRoot(AppContext.BaseDirectory), "src", "EntityTracker.Wpf");
        XElement[] elements = Directory.GetFiles(wpf, "*.xaml", SearchOption.AllDirectories)
            .Where(static file => !file.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}") &&
                                  !file.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}"))
            .SelectMany(static file => XDocument.Load(file).Descendants())
            .ToArray();
        string[] buttonLabels = elements
            .Where(static element => element.Name.LocalName.EndsWith("Button", StringComparison.Ordinal))
            .SelectMany(static button => new[] { (string?)button.Attribute("Content") }
                .Concat(button.Descendants().Select(static child => (string?)child.Attribute("Text"))))
            .OfType<string>()
            .ToArray();

        Assert.NotEmpty(buttonLabels);
        Assert.DoesNotContain(buttonLabels, static label => label.EndsWith('…') || label.EndsWith("...", StringComparison.Ordinal));
        Assert.Contains(elements, static element =>
            element.Name.LocalName == "MenuItem" && ((string?)element.Attribute("Header"))?.EndsWith('…') == true);
    }

    [Fact]
    public void EveryPageKeepsItsHeaderInPlaceWhileItsContentScrolls()
    {
        // A header inside the scrolling content scrolls away with it, Project tabs included.
        string views = Path.Combine(FindRepositoryRoot(AppContext.BaseDirectory), "src", "EntityTracker.Wpf", "Views");
        XElement[] headers = Directory.GetFiles(views, "*.xaml")
            .SelectMany(static file => XDocument.Load(file).Descendants())
            .Where(static element => element.Name.LocalName == "PageHeader")
            .ToArray();

        Assert.NotEmpty(headers);
        Assert.All(headers, static header =>
            Assert.DoesNotContain(header.Ancestors(), static ancestor => ancestor.Name.LocalName == "ScrollViewer"));
    }

    [Fact]
    public void EveryTablesTextIsCentredInItsRow()
    {
        string views = Path.Combine(FindRepositoryRoot(AppContext.BaseDirectory), "src", "EntityTracker.Wpf", "Views");
        XElement[] columns = Directory.GetFiles(views, "*.xaml")
            .SelectMany(static file => XDocument.Load(file).Descendants())
            .Where(static element => element.Name.LocalName == "DataGridTextColumn")
            .ToArray();

        Assert.NotEmpty(columns);
        Assert.All(columns, static column =>
            Assert.Equal("{StaticResource CenteredCellTextStyle}", (string?)column.Attribute("ElementStyle")));
    }

    [Fact]
    public void SettingsCategoriesUseTheSidebarsSelectedLook()
    {
        XElement list = LoadWpfXaml("Views", "SettingsView.xaml").Descendants().Single(static element =>
            (string?)element.Attribute(XName.Get("Name", "http://schemas.microsoft.com/winfx/2006/xaml")) == "SettingsCategoryList");
        XElement itemStyle = list.Descendants().First(static element => element.Name.LocalName == "Style");

        Assert.Equal("{StaticResource NavigationListItemStyle}", (string?)itemStyle.Attribute("BasedOn"));

        // Selecting or focusing an item changes only colours, never sizes, so the list never moves.
        XElement style = LoadWpfXaml("Themes", "EntityTrackerComponents.xaml").Descendants().Single(static element =>
            (string?)element.Attribute(XName.Get("Key", "http://schemas.microsoft.com/winfx/2006/xaml")) == "NavigationListItemStyle");
        Assert.DoesNotContain(style.Descendants(), static element => element.Name.LocalName == "Setter" &&
            (string?)element.Attribute("Property") is "BorderThickness" or "Padding" or "Margin" or "FontWeight" &&
            element.Ancestors().Any(static ancestor => ancestor.Name.LocalName == "Trigger"));
        // No box around a clicked item: only the keyboard's focus outline, as in the sidebar.
        Assert.DoesNotContain(style.Descendants(), static element =>
            element.Name.LocalName == "Trigger" && (string?)element.Attribute("Property") == "IsKeyboardFocused");
    }

    [Fact]
    public void TheGitCardsDetailsUnfoldInPlace()
    {
        XDocument dashboard = LoadWpfXaml("Views", "ProjectDashboardView.xaml");
        XElement details = dashboard.Descendants().Single(static element =>
            (string?)element.Attribute(XName.Get("Name", "http://schemas.microsoft.com/winfx/2006/xaml")) == "RepositoryDetails");

        Assert.Equal("Expander", details.Name.LocalName);
        Assert.Equal("{Binding ShowDetails, Mode=TwoWay}", (string?)details.Attribute("IsExpanded"));
        Assert.DoesNotContain(dashboard.Descendants(), static element =>
            element.Name.LocalName == "Button" && (string?)element.Attribute("Content") is "Details" or "Hide details");
    }

    [Fact]
    public void SavingTheProgressChartAsksWhichLinesInADialog()
    {
        XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
        XDocument report = LoadWpfXaml("Views", "ProjectReportView.xaml");
        XElement dialog = report.Descendants().Single(element => (string?)element.Attribute(x + "Name") == "ChartLinesDialog");

        Assert.Equal("ModalDialog", dialog.Name.LocalName);
        Assert.Equal("{Binding ProjectReport.Charts.LineChoice}", (string?)dialog.Attribute("DataContext"));
        Assert.Equal("{Binding CancelCommand}", (string?)dialog.Attribute("CancelCommand"));
        XElement lines = dialog.Descendants().Single(element => (string?)element.Attribute(x + "Name") == "ChartLineOptions");
        Assert.Equal("{Binding Lines}", (string?)lines.Attribute("ItemsSource"));
        Assert.Contains(lines.Descendants(), static element =>
            element.Name.LocalName == "CheckBox" && (string?)element.Attribute("IsChecked") == "{Binding IsIncluded, Mode=TwoWay}");

        // The report has its own lines, in its options, apart from the charts and their images.
        XElement reportLines = report.Descendants().Single(element => (string?)element.Attribute(x + "Name") == "ReportLineOptions");
        Assert.Equal("{Binding ReportLines}", (string?)reportLines.Attribute("ItemsSource"));
        Assert.Contains(reportLines.Descendants(), static element =>
            element.Name.LocalName == "CheckBox" && (string?)element.Attribute("IsChecked") == "{Binding IsIncluded, Mode=TwoWay}");
        Assert.DoesNotContain(reportLines.Ancestors(), static element => element.Name.LocalName == "ModalDialog");
        Assert.Contains(report.Descendants(), static element =>
            (string?)element.Attribute("Text") == "{Binding ReportLinesMessage}");
    }

    [Fact]
    public void TheReportPageOffersToIncludeNotRelevantEntitiesNamedByTheirChip()
    {
        XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
        XElement option = LoadWpfXaml("Views", "ProjectReportView.xaml").Descendants().Single(element =>
            (string?)element.Attribute(x + "Name") == "ReportIncludeNotRelevant");

        Assert.Equal("CheckBox", option.Name.LocalName);
        Assert.Equal("{Binding IncludeNotRelevant, Mode=TwoWay}", (string?)option.Attribute("IsChecked"));
        // The label's chip is an embedded element, which an automatic name would leave out.
        Assert.Equal("Include Not relevant entities in the report", (string?)option.Attribute("AutomationProperties.Name"));
        XElement chip = Assert.Single(option.Descendants(), IsStatusChip);
        Assert.Equal("{x:Static domain:DevelopmentStatus.NotRelevant}", (string?)chip.Attribute("Tag"));
        Assert.Equal("Not relevant", (string?)chip.Attribute("Content"));
        Assert.Equal("InlineUIContainer", chip.Parent!.Name.LocalName);
    }

    [Fact]
    public void DevelopersAreAddedAndEditedInADialogFromTheHeaderAndTheRowMenu()
    {
        XDocument page = LoadWpfXaml("Views", "ProjectDevelopersView.xaml");
        XName name = XName.Get("Name", "http://schemas.microsoft.com/winfx/2006/xaml");
        XElement Named(string value) => page.Descendants().Single(element => (string?)element.Attribute(name) == value);

        Assert.Equal("{Binding Developers.OpenNewCommand}", (string?)Named("NewDeveloperButton").Attribute("Command"));
        Assert.Equal("{StaticResource PrimaryButtonStyle}", (string?)Named("NewDeveloperButton").Attribute("Style"));
        XElement dialog = Named("DeveloperDialog");
        Assert.Equal("ModalDialog", dialog.Name.LocalName);
        Assert.Equal("{Binding Developers.IsFormOpen}", (string?)dialog.Attribute("IsOpen"));
        Assert.Equal("{Binding Developers.CreateAnotherCommand}", (string?)Named("CreateAnotherDeveloperButton").Attribute("Command"));
        // Validation stays in the dialog, next to the fields.
        Assert.Contains(dialog.Descendants(), static element => (string?)element.Attribute("Text") == "{Binding Developers.ErrorMessage}");
        // Each row's actions are in its "⋮" menu, with Retire coral, and no form stays open beside the list.
        XElement menu = Named("DeveloperActionsButton").Descendants().Single(static element => element.Name.LocalName == "ContextMenu");
        Assert.Equal(["_Edit", "_Retire"], menu.Elements().Select(static item => (string?)item.Attribute("Header")));
        Assert.Equal("{StaticResource DangerMenuItemStyle}", (string?)menu.Elements().Last().Attribute("Style"));
        Assert.DoesNotContain(page.Descendants(), element =>
            element.Name.LocalName == "TextBox" && !element.Ancestors().Any(ancestor => ancestor.Name.LocalName == "ModalDialog") &&
            (string?)element.Attribute(name) != "DeveloperSearchBox");
    }

    [Theory]
    [InlineData("ProjectSchemasView.xaml")]
    [InlineData("ProjectMergeReviewDialog.xaml")]
    public void BothReviewsShareOneLayout(string view)
    {
        XDocument page = LoadWpfXaml("Views", view);
        string[] styles = page.Descendants().Select(static element => (string?)element.Attribute("Style") ?? "").ToArray();

        foreach (string style in new[] { "ReviewSummaryTextStyle", "ReviewItemCardStyle", "ReviewSentenceTextStyle", "ReviewChoiceStyle" })
            Assert.Contains($"{{StaticResource {style}}}", styles);
    }

    [Fact]
    public void MergeReviewShowsTheValuesInItsChoices()
    {
        XDocument review = LoadWpfXaml("Views", "ProjectMergeReviewDialog.xaml");
        XElement[] choices = review.Descendants().Where(static element => element.Name.LocalName == "RadioButton").ToArray();

        Assert.Equal(["Keep this computer's", "Keep the repository's"], choices.Select(static choice => (string?)choice.Attribute("Content")));
        // Each choice is followed by the value it keeps, readable in full before choosing.
        Assert.All(choices, static choice => Assert.Equal("TextBox", ((XElement)choice.NextNode!).Name.LocalName));
        Assert.Contains(review.Descendants(), static element =>
            (string?)element.Attribute("Visibility") == "{Binding HasBase, Converter={StaticResource BooleanToVisibilityConverter}}");
    }

    [Fact]
    public void PushReviewIsALargeDialogThatEscCancels()
    {
        XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
        XElement review = LoadWpfXaml("Views", "ProjectSchemasView.xaml").Descendants().Single(element =>
            (string?)element.Attribute(x + "Name") == "SchemaPushReview");

        Assert.Equal("ModalDialog", review.Name.LocalName);
        Assert.Equal("Large", (string?)review.Attribute("Size"));
        Assert.Equal("{Binding CancelReviewCommand}", (string?)review.Attribute("CancelCommand"));
    }

    [Fact]
    public void Shell_DimsAndDisablesTheSidebarAndHeaderWhileAPageDialogIsOpen()
    {
        XDocument window = LoadWpfXaml("MainWindow.xaml");
        XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";

        foreach (string name in new[] { "SidebarDialogScrim", "HeaderDialogScrim", "WorkspaceMarginDialogScrim" })
            Assert.Equal("{Binding IsPageDialogOpen, Converter={StaticResource BooleanToVisibilityConverter}}",
                (string?)Assert.Single(window.Descendants(), element =>
                    (string?)element.Attribute(x + "Name") == name).Attribute("Visibility"));
        Assert.Equal(2, window.Descendants().Count(element =>
            element.Name.LocalName == "DataTrigger" &&
            (string?)element.Attribute("Binding") == "{Binding IsPageDialogOpen}"));

        // #151: the margin around the page is dimmed as a frame exactly as wide as that margin, so the
        // page's own dimmed area is not dimmed twice.
        XElement margin = Assert.Single(window.Descendants(), element =>
            (string?)element.Attribute(x + "Name") == "WorkspaceMarginDialogScrim");
        Assert.Equal("{Binding Margin, ElementName=WorkspaceArea}", (string?)margin.Attribute("BorderThickness"));
        Assert.Equal("{DynamicResource Brush.Overlay}", (string?)margin.Attribute("BorderBrush"));
        Assert.Null(margin.Attribute("Background"));
    }

    private static XDocument LoadWpfXaml(params string[] relativePath)
    {
        string repositoryRoot = FindRepositoryRoot(AppContext.BaseDirectory);
        return XDocument.Load(Path.Combine(
            [repositoryRoot, "src", "EntityTracker.Wpf", .. relativePath]));
    }

    private static string FindRepositoryRoot(string startDirectory)
    {
        DirectoryInfo? current = new(startDirectory);
        while (current is not null)
        {
            if (File.Exists(Path.Combine(current.FullName, "EntityTracker.slnx")))
            {
                return current.FullName;
            }

            current = current.Parent;
        }

        throw new DirectoryNotFoundException(
            $"Could not locate EntityTracker.slnx above '{startDirectory}'.");
    }
}
