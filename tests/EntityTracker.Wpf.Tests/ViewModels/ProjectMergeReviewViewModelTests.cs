using EntityTracker.Application.GitSync;
using EntityTracker.Domain.Collaboration;
using EntityTracker.Wpf.ViewModels;

namespace EntityTracker.Wpf.Tests.ViewModels;

/// <summary>A merge conflict reads as push review's changes do: a sentence, then the values to choose from.</summary>
public sealed class ProjectMergeReviewViewModelTests
{
    [Fact]
    public void AChangeBothSidesMadeSaysSoAndShowsWhatItWasBefore()
    {
        ProjectMergeChoiceRow row = Row(ProjectConflictKind.Field, "Check stock levels");

        Assert.Equal("Both this computer and the repository changed Orders: internal notes.", row.Description);
        Assert.True(row.HasBase);
        Assert.Equal("Check stock levels", row.BaseValue);
    }

    [Fact]
    public void AnAdditionHasNoEarlierValueToShow()
    {
        ProjectMergeChoiceRow row = Row(ProjectConflictKind.Addition, "Not present");

        Assert.Equal("This computer and the repository each added Orders: internal notes differently.", row.Description);
        Assert.False(row.HasBase);
    }

    [Fact]
    public void TheSummaryCountsWhatIsDecidedAndApplyNeedsEveryOne()
    {
        ProjectMergeReviewViewModel review = new([Conflict("a", ProjectConflictKind.Field, "x"), Conflict("b", ProjectConflictKind.Field, "y")]);
        Assert.Equal("0 of 2 conflicts decided. Choose a version for each to apply.", review.Summary);
        Assert.False(review.AllResolved);

        review.Rows[0].IsLocal = true;
        Assert.Equal("1 of 2 conflicts decided. Choose a version for each to apply.", review.Summary);

        review.ChooseAll(MergeSide.Remote);
        Assert.Equal("All 2 conflicts decided.", review.Summary);
        Assert.True(review.AllResolved);
        Assert.All(review.Decisions().Values, static side => Assert.Equal(MergeSide.Remote, side));
    }

    [Fact]
    public void ConflictsAreInSectionsByKindEachWithAForAllPerSide()
    {
        ProjectMergeReviewViewModel review = new([
            Conflict("a", ProjectConflictKind.Field, "x"), Conflict("b", ProjectConflictKind.Addition, "Not present"),
            Conflict("c", ProjectConflictKind.Relationship, "y")
        ]);

        // As the import review: removals first, then changes, then additions; kinds without conflicts are left out.
        Assert.Equal(["Changed on both sides", "Added on both sides"], review.Sections.Select(static s => s.Title));
        Assert.Equal(["a", "c"], review.Sections[0].Rows.Select(static row => row.Path));
        review.Sections[0].KeepRemoteForAllCommand.Execute(null);
        Assert.Equal([MergeSide.Remote, null, MergeSide.Remote], review.Rows.Select(static row => row.Choice));
        review.Sections[1].KeepLocalForAllCommand.Execute(null);
        Assert.True(review.AllResolved);
    }

    [Fact]
    public void CancelSyncAsksToConfirmOnceAConflictIsChosen()
    {
        ProjectMergeReviewViewModel review = new([Conflict("a", ProjectConflictKind.Deletion, "x")]);
        Assert.Equal("Deleted on one side", Assert.Single(review.Sections).Title);
        Assert.Equal("Cancel sync", review.CancelLabel);
        Assert.True(review.RequestCancel());

        review.Rows[0].IsLocal = true;
        Assert.False(review.RequestCancel());
        Assert.True(review.IsConfirmingCancel);
        Assert.Equal("Confirm cancel", review.CancelLabel);
        // A new choice takes the question back; asked again, the second Cancel closes the review.
        review.Rows[0].IsRemote = true;
        Assert.False(review.IsConfirmingCancel);
        Assert.False(review.RequestCancel());
        Assert.True(review.RequestCancel());
    }

    private static ProjectMergeChoiceRow Row(ProjectConflictKind kind, string baseValue) =>
        new(Conflict("Tracker/1", kind, baseValue));

    private static ProjectMergeConflict Conflict(string path, ProjectConflictKind kind, string baseValue) =>
        new(path, kind, baseValue, "Local", "Remote")
        {
            Display = new ProjectMergeConflictDisplay("Orders: internal notes", baseValue,
                "Add invoice validation before release", "Coordinate rollout with the fulfillment team")
        };
}
