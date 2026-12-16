using EntityTracker.Infrastructure.Configuration;
using EntityTracker.Screenshots;

namespace EntityTracker.Screenshots.Tests;

public sealed class ScreenshotCommandLineTests
{
    [Fact]
    public void Parse_DefaultsToPreviewMode()
    {
        ScreenshotCommandLine result = ScreenshotCommandLine.Parse([]);

        Assert.False(result.UpdateReadme);
        Assert.Null(result.OutputDirectory);
        Assert.False(result.ShowHelp);
        Assert.Null(result.Appearance);
    }

    [Fact]
    public void Parse_RejectsOutputCombinedWithReadmeUpdate()
    {
        ArgumentException exception = Assert.Throws<ArgumentException>(() =>
            ScreenshotCommandLine.Parse(["--output", "preview", "--update-readme"]));

        Assert.Contains("either", exception.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Manifest_HasUniquePngNames()
    {
        Assert.Equal(62, ScreenshotManifest.FileNames.Count);
        Assert.Contains("sync-states.png", ScreenshotManifest.FileNames);
        Assert.Contains("project-schemas.png", ScreenshotManifest.FileNames);
        Assert.Contains("schema-editor.png", ScreenshotManifest.FileNames);
        Assert.Contains("schema-graph.png", ScreenshotManifest.FileNames);
        Assert.Contains("schema-push.png", ScreenshotManifest.FileNames);
        Assert.Contains("create-tracker-schema.png", ScreenshotManifest.FileNames);
        Assert.Contains("schema-entity-edit.png", ScreenshotManifest.FileNames);
        Assert.Contains("project-report.png", ScreenshotManifest.FileNames);
        Assert.Contains("dependency-graph-search.png", ScreenshotManifest.FileNames);
        Assert.Contains("dependency-graph-dependents.png", ScreenshotManifest.FileNames);
        Assert.Contains("dependency-graph-tree.png", ScreenshotManifest.FileNames);
        Assert.Contains("dependency-graph-tree-selected.png", ScreenshotManifest.FileNames);
        Assert.Contains("dependency-graph-hover.png", ScreenshotManifest.FileNames);
        Assert.Contains("dependency-graph.png", ScreenshotManifest.FileNames);
        Assert.Contains("dependency-graph-selected.png", ScreenshotManifest.FileNames);
        Assert.Contains("dependency-graph-details.png", ScreenshotManifest.FileNames);
        Assert.Contains("settings-project.png", ScreenshotManifest.FileNames);
        Assert.Contains("settings-tracker.png", ScreenshotManifest.FileNames);
        Assert.Contains("settings-sync.png", ScreenshotManifest.FileNames);
        Assert.Contains("settings-about.png", ScreenshotManifest.FileNames);
        Assert.Contains("responsibility-history.png", ScreenshotManifest.FileNames);
        Assert.Contains("project-developers.png", ScreenshotManifest.FileNames);
        Assert.Contains("project-developer-retirement.png", ScreenshotManifest.FileNames);
        Assert.Contains("project-developers-retired.png", ScreenshotManifest.FileNames);
        Assert.Contains("project-git-repository.png", ScreenshotManifest.FileNames);
        Assert.Contains("project-sync-progress.png", ScreenshotManifest.FileNames);
        Assert.Contains("project-sync-action-needed.png", ScreenshotManifest.FileNames);
        Assert.Contains("project-merge-review.png", ScreenshotManifest.FileNames);
        Assert.Contains("deletion-approval.png", ScreenshotManifest.FileNames);
        Assert.Contains("deletion-approval-large.png", ScreenshotManifest.FileNames);
        Assert.Contains("git-identity.png", ScreenshotManifest.FileNames);
        Assert.Contains("closing-sync.png", ScreenshotManifest.FileNames);
        Assert.Contains("update-available.png", ScreenshotManifest.FileNames);
        Assert.Contains("git-identity-confirm-cancel.png", ScreenshotManifest.FileNames);
        Assert.Equal(
            ScreenshotManifest.FileNames.Count,
            ScreenshotManifest.FileNames.Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.All(ScreenshotManifest.FileNames, name =>
            Assert.EndsWith(".png", name, StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Manifest_CapturesCompleteDarkAndLightSets()
    {
        Assert.Equal(
            [ApplicationAppearance.Dark, ApplicationAppearance.Light],
            ScreenshotManifest.Appearances);
        Assert.Equal("dark", ScreenshotManifest.GetAppearanceDirectoryName(ApplicationAppearance.Dark));
        Assert.Equal("light", ScreenshotManifest.GetAppearanceDirectoryName(ApplicationAppearance.Light));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            ScreenshotManifest.GetAppearanceDirectoryName(ApplicationAppearance.System));
    }

    [Theory]
    [InlineData("light", ApplicationAppearance.Light)]
    [InlineData("DARK", ApplicationAppearance.Dark)]
    public void Parse_AcceptsAnExplicitRenderAppearance(
        string value,
        ApplicationAppearance expected)
    {
        ScreenshotCommandLine result = ScreenshotCommandLine.Parse(
            ["--appearance", value]);

        Assert.Equal(expected, result.Appearance);
    }

    [Theory]
    [InlineData("system")]
    [InlineData("sepia")]
    public void Parse_RejectsUnsupportedRenderAppearances(string value)
    {
        Assert.Throws<ArgumentException>(() =>
            ScreenshotCommandLine.Parse(["--appearance", value]));
    }
}
