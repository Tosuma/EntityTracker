using System.Globalization;

using EntityTracker.Application.GitSync;
using EntityTracker.Wpf.ViewModels;

namespace EntityTracker.Wpf.Tests.ViewModels;

public sealed class OutboundDeletionApprovalDialogViewModelTests
{
    [Fact]
    public void TotalsShowOneLinePerTypeThatLosesSomething()
    {
        OutboundDeletionApprovalDialogViewModel approval = new(new OutboundDeletions(
            [], new(1, 1), new(1859, 2330), default, new(0, 4)));

        Assert.Equal(["1 of 1 Tracker", $"{Number(1859)} of {Number(2330)} entities"],
            approval.Totals.Split(Environment.NewLine));
    }

    [Fact]
    public void OnlyHistoryDeletedShowsNoTotals() =>
        Assert.False(new OutboundDeletionApprovalDialogViewModel(
            new OutboundDeletions(["History"], default, default, default, default)).HasTotals);

    [Fact]
    public void ASmallDeletionIsApprovedWithoutTyping()
    {
        OutboundDeletionApprovalDialogViewModel approval = new(Entities(3, 100));

        Assert.False(approval.RequiresTypedCount);
        Assert.True(approval.CanApprove);
    }

    [Fact]
    public void ALargeDeletionIsApprovedOnlyOnceItsNumberOfEntitiesIsTyped()
    {
        OutboundDeletionApprovalDialogViewModel approval = new(Entities(1859, 2330));
        List<string?> changed = [];
        approval.PropertyChanged += (_, e) => changed.Add(e.PropertyName);
        Assert.True(approval.RequiresTypedCount);
        Assert.Contains(Number(1859), approval.TypedCountPrompt, StringComparison.Ordinal);
        Assert.False(approval.CanApprove);

        approval.TypedCount = "185";
        Assert.False(approval.CanApprove);
        approval.TypedCount = "2330";
        Assert.False(approval.CanApprove);
        approval.TypedCount = " 1859 ";
        Assert.True(approval.CanApprove);
        approval.TypedCount = Number(1859);
        Assert.True(approval.CanApprove);
        Assert.Contains(nameof(approval.CanApprove), changed);
    }

    private static OutboundDeletions Entities(int deleted, int total) =>
        new([], default, new(deleted, total), default, default);

    private static string Number(int value) => value.ToString("N0", CultureInfo.CurrentCulture);
}
