using EntityTracker.Application.Snapshots;

namespace EntityTracker.Application.GitSync;

/// <summary>How many objects of one type a sync would delete, out of how many the repository has.</summary>
public readonly record struct DeletionCount(int Deleted, int Total);

/// <summary>What a sync would delete in one place: a Tracker, the developers, or the Project itself.</summary>
/// <param name="Title">Where, such as "Tracker Delivery".</param>
/// <param name="Summary">How much, such as "2 entities, 1 dependency".</param>
/// <param name="Items">One line per deleted object, with exact entity names marked.</param>
public sealed record DeletionGroup(string Title, string Summary, IReadOnlyList<EntityNameText> Items);

/// <summary>What a sync would delete from the shared repository, for the user to approve.</summary>
public sealed record OutboundDeletions(
    IReadOnlyList<DeletionGroup> Groups,
    DeletionCount Trackers,
    DeletionCount Entities,
    DeletionCount Dependencies,
    DeletionCount Developers)
{
    /// <summary>More entities than this are a large deletion, whatever the size of the Project.</summary>
    public const int LargeEntityCount = 20;

    /// <summary>A larger share of the Project's entities than this is a large deletion too...</summary>
    public const int LargeEntityPercent = 10;

    /// <summary>...from this many entities, so a small Project's routine deletions stay small.</summary>
    public const int LargeShareMinimum = 5;

    /// <summary>Whether the deletion is big enough to need more than one click to approve.</summary>
    public bool IsLarge => Entities.Deleted > LargeEntityCount ||
        (Entities.Deleted >= LargeShareMinimum &&
         Entities.Deleted * 100L > Entities.Total * (long)LargeEntityPercent);

    /// <summary>
    /// Counts what <paramref name="previous"/> has and <paramref name="current"/> doesn't;
    /// a null <paramref name="current"/> deletes the whole Project.
    /// </summary>
    internal static OutboundDeletions Between(ProjectSnapshot previous, ProjectSnapshot? current,
        IReadOnlyList<DeletionGroup> groups)
    {
        // Both sides in the current format, so a format upgrade is not a deletion.
        SnapshotTracker[] before = previous.Trackers.Select(ProjectSnapshotUpgrade.ToCurrentDependencies).ToArray();
        SnapshotTracker[] after = (current?.Trackers ?? []).Select(ProjectSnapshotUpgrade.ToCurrentDependencies).ToArray();
        return new OutboundDeletions(groups,
            Count(before.Select(t => t.Id), after.Select(t => t.Id)),
            Count(Entities(before), Entities(after)),
            Count(Dependencies(before), Dependencies(after)),
            Count((previous.Developers ?? []).Select(d => d.Id), (current?.Developers ?? []).Select(d => d.Id)));

        static IEnumerable<(Guid, Guid)> Entities(IEnumerable<SnapshotTracker> trackers) =>
            trackers.SelectMany(t => t.Entities.Select(e => (t.Id, e.Id)));

        static IEnumerable<(Guid, Guid, Guid)> Dependencies(IEnumerable<SnapshotTracker> trackers) =>
            trackers.SelectMany(t => t.Entities.SelectMany(e =>
                e.Dependencies.Select(d => (t.Id, e.Id, d.DependencyEntityId))));

        static DeletionCount Count<T>(IEnumerable<T> before, IEnumerable<T> after)
        {
            HashSet<T> remaining = after.ToHashSet();
            T[] all = before.ToArray();
            return new DeletionCount(all.Count(item => !remaining.Contains(item)), all.Length);
        }
    }
}
