using System.IO;
using EntityTracker.Application.GitSync;
using EntityTracker.Domain;
using EntityTracker.Wpf.Services;
using EntityTracker.Wpf.ViewModels;

namespace EntityTracker.Wpf.Tests.ViewModels;

public sealed class ProjectRepositoryCardPathTests
{
    [Fact]
    public void AnUnlinkedCardCannotCopyOrOpenItsPath()
    {
        RecordingClipboard clipboard = new();
        List<string> opened = [];
        ProjectRepositoryCardViewModel card = CreateCard(clipboard, opened);

        Assert.False(card.CopyPathCommand.CanExecute(null));
        Assert.False(card.OpenFolderCommand.CanExecute(null));
    }

    [Fact]
    public void ALinkedCardCopiesItsPathAndOpensItsFolder()
    {
        RecordingClipboard clipboard = new();
        List<string> opened = [];
        ProjectRepositoryCardViewModel card = CreateCard(clipboard, opened);
        string folder = Directory.CreateTempSubdirectory("EntityTrackerRepo").FullName;
        try
        {
            bool raised = false;
            card.CopyPathCommand.CanExecuteChanged += (_, _) => raised = true;

            card.ShowLink(Link(card.ProjectId, folder));

            Assert.True(raised);
            Assert.True(card.CopyPathCommand.CanExecute(null));
            Assert.True(card.OpenFolderCommand.CanExecute(null));

            card.CopyPathCommand.Execute(null);
            card.OpenFolderCommand.Execute(null);

            Assert.Equal([folder], clipboard.Texts);
            Assert.Equal([folder], opened);
        }
        finally
        {
            Directory.Delete(folder);
        }
    }

    [Fact]
    public void AMissingFolderIsNotOpened()
    {
        List<string> opened = [];
        ProjectRepositoryCardViewModel card = CreateCard(new RecordingClipboard(), opened);
        string missing = Path.Combine(Path.GetTempPath(), "EntityTrackerMissing-" + Guid.NewGuid());

        card.ShowLink(Link(card.ProjectId, missing));
        card.OpenFolderCommand.Execute(null);

        Assert.Empty(opened);
    }

    private static ProjectRepositoryCardViewModel CreateCard(IClipboardService clipboard, List<string> opened) =>
        // Only the link's presentation is exercised; the sync service and folder picker are unused.
        new(new ProjectId(Guid.NewGuid()), null!, null!, clipboard: clipboard, openFolder: opened.Add);

    private static ProjectSyncLink Link(Guid projectId, string path) =>
        new(projectId, path, "main", null, null, 0, null, "Synced.", "Synced");

    private sealed class RecordingClipboard : IClipboardService
    {
        public List<string> Texts { get; } = [];

        public void SetPng(byte[] png) { }

        public void SetText(string text) => Texts.Add(text);
    }
}
