using EntityTracker.Application.GitSync;

namespace EntityTracker.Application.Tests.GitSync;

public sealed class OutboundDeletionsTests
{
    [Theory]
    [InlineData(859, 1330, true)]
    [InlineData(21, 5000, true)]
    [InlineData(20, 5000, false)]
    [InlineData(20, 200, false)]
    [InlineData(20, 199, true)]
    [InlineData(5, 49, true)]
    [InlineData(5, 50, false)]
    [InlineData(4, 4, false)]
    [InlineData(0, 0, false)]
    public void ADeletionIsLargeAboveTwentyEntitiesOrTenPercentFromFive(int deleted, int total, bool large)
    {
        OutboundDeletions deletions = new([], default, new DeletionCount(deleted, total), default, default);

        Assert.Equal(large, deletions.IsLarge);
    }
}
