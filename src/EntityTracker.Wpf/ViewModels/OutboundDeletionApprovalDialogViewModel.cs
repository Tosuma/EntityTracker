using System.ComponentModel;
using System.Globalization;

using EntityTracker.Application;
using EntityTracker.Application.GitSync;

namespace EntityTracker.Wpf.ViewModels;

/// <summary>
/// The approval of repository deletions: the totals per type, a section per Tracker, and for a large deletion the
/// number of entities to type before it can be approved.
/// </summary>
public sealed class OutboundDeletionApprovalDialogViewModel(OutboundDeletions deletions) : INotifyPropertyChanged
{
    /// <summary>Up to this many lines, the sections open expanded, so a small deletion is read at a glance.</summary>
    private const int MaxExpandedItems = 20;

    private string _typedCount = string.Empty;

    public event PropertyChangedEventHandler? PropertyChanged;

    public IReadOnlyList<DeletionSection> Sections { get; } = deletions.Groups.Select(group => new DeletionSection(
        group, deletions.Groups.Sum(static each => each.Items.Count) <= MaxExpandedItems)).ToArray();

    /// <summary>One line per type that loses something, such as "859 of 1,330 entities".</summary>
    public string Totals { get; } = string.Join(Environment.NewLine, new[]
    {
        Total(deletions.Trackers, "Tracker", "Trackers"),
        Total(deletions.Entities, "entity", "entities"),
        Total(deletions.Dependencies, "dependency", "dependencies"),
        Total(deletions.Developers, "developer", "developers")
    }.OfType<string>());

    public bool HasTotals => Totals.Length > 0;

    /// <summary>Whether the number of entities must be typed first.</summary>
    public bool RequiresTypedCount => deletions.IsLarge;

    public string TypedCountPrompt =>
        $"This is a large deletion. Type the number of entities it deletes, {Number(deletions.Entities.Deleted)}, to approve it:";

    public string TypedCount
    {
        get => _typedCount;
        set
        {
            if (_typedCount == value) return;
            _typedCount = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(TypedCount)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(CanApprove)));
        }
    }

    public bool CanApprove => !RequiresTypedCount || IsDeletedCount(TypedCount);

    // With or without the thousands separator the prompt shows.
    private bool IsDeletedCount(string typed)
    {
        string text = typed.Trim();
        return text == deletions.Entities.Deleted.ToString(CultureInfo.InvariantCulture) ||
               text == Number(deletions.Entities.Deleted);
    }

    private static string? Total(DeletionCount count, string one, string many) => count.Deleted == 0
        ? null
        : $"{Number(count.Deleted)} of {Number(count.Total)} {(count.Total == 1 ? one : many)}";

    private static string Number(int value) => value.ToString("N0", CultureInfo.CurrentCulture);
}

/// <summary>One collapsible section of the approval.</summary>
public sealed class DeletionSection(DeletionGroup group, bool isExpanded)
{
    public string Title => group.Title;
    public string Summary => group.Summary;
    public string AutomationName => $"{group.Title}: {group.Summary}";
    public IReadOnlyList<EntityNameText> Items => group.Items;

    /// <summary>A section without items, such as the Project itself, is only its heading.</summary>
    public bool HasItems => group.Items.Count > 0;
    public bool IsHeadingOnly => !HasItems;

    public bool IsExpanded { get; set; } = isExpanded && group.Items.Count > 0;
}
