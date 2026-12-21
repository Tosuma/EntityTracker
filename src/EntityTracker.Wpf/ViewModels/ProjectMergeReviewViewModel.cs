using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows.Input;

using EntityTracker.Application.GitSync;
using EntityTracker.Domain.Collaboration;
using EntityTracker.Wpf.Commands;

namespace EntityTracker.Wpf.ViewModels;

/// <summary>
/// The merge review a sync asks for, laid out as the import review: the conflicts in sections by kind, each
/// with a "for all" for both sides, and a card per conflict. Every conflict needs a choice before the merge
/// applies, and Cancel sync asks twice once anything is chosen.
/// </summary>
public sealed class ProjectMergeReviewViewModel : INotifyPropertyChanged
{
    private bool _isConfirmingCancel;

    public ProjectMergeReviewViewModel(IReadOnlyList<ProjectMergeConflict> conflicts)
    {
        Rows = new ObservableCollection<ProjectMergeChoiceRow>(conflicts.Select(c =>
        {
            ProjectMergeChoiceRow row = new(c);
            row.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName != nameof(ProjectMergeChoiceRow.Choice)) return;
                IsConfirmingCancel = false;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(AllResolved)));
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Summary)));
            };
            return row;
        }));
        Sections = new[]
            {
                Section("Deleted on one side", "One side deleted these and the other changed them.",
                    static kind => kind == ProjectConflictKind.Deletion),
                Section("Changed on both sides", "This computer and the repository both changed these.",
                    static kind => kind is not (ProjectConflictKind.Deletion or ProjectConflictKind.Addition)),
                Section("Added on both sides", "This computer and the repository each added these differently.",
                    static kind => kind == ProjectConflictKind.Addition)
            }
            .Where(static section => section.Rows.Count > 0).ToArray();
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    public ObservableCollection<ProjectMergeChoiceRow> Rows { get; }

    /// <summary>The conflicts by kind, leaving out kinds without any.</summary>
    public IReadOnlyList<ProjectMergeSection> Sections { get; }
    public bool AllResolved => Rows.All(r => r.Choice is not null);

    /// <summary>How many conflicts are decided; unlike a push, the merge needs every one.</summary>
    public string Summary
    {
        get
        {
            int decided = Rows.Count(static row => row.Choice is not null);
            string noun = Rows.Count == 1 ? "conflict" : "conflicts";
            return decided == Rows.Count
                ? $"All {Rows.Count} {noun} decided."
                : $"{decided} of {Rows.Count} {noun} decided. Choose a version for each to apply.";
        }
    }

    public bool IsConfirmingCancel
    {
        get => _isConfirmingCancel;
        private set
        {
            if (_isConfirmingCancel == value) return;
            _isConfirmingCancel = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsConfirmingCancel)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(CancelLabel)));
        }
    }

    public string CancelLabel => IsConfirmingCancel ? "Confirm cancel" : "Cancel sync";
    public string CancelWarning => "The sync stops and nothing is merged.";

    /// <summary>
    /// Whether Cancel sync may close the review now: at once while nothing is chosen, otherwise on the second
    /// Cancel, the first asking to confirm.
    /// </summary>
    public bool RequestCancel()
    {
        if (IsConfirmingCancel || Rows.All(static row => row.Choice is null)) return true;
        IsConfirmingCancel = true;
        return false;
    }

    public void ChooseAll(MergeSide side) => ChooseAll(Rows, side);

    public IReadOnlyDictionary<string, MergeSide> Decisions() =>
        !AllResolved ? throw new InvalidOperationException("Resolve every conflict first.") :
        Rows.ToDictionary(r => r.Conflict.Path, r => r.Choice!.Value);

    private static void ChooseAll(IEnumerable<ProjectMergeChoiceRow> rows, MergeSide side)
    {
        foreach (ProjectMergeChoiceRow row in rows) row.Choice = side;
    }

    private ProjectMergeSection Section(string title, string description, Func<ProjectConflictKind, bool> include)
    {
        ProjectMergeChoiceRow[] rows = Rows.Where(row => include(row.Conflict.Kind)).ToArray();
        return new ProjectMergeSection(title, description, rows,
            new RelayCommand(() => ChooseAll(rows, MergeSide.Local)),
            new RelayCommand(() => ChooseAll(rows, MergeSide.Remote)));
    }
}

/// <summary>A section of the merge review, with a "for all" for each side.</summary>
public sealed record ProjectMergeSection(
    string Title,
    string Description,
    IReadOnlyList<ProjectMergeChoiceRow> Rows,
    ICommand KeepLocalForAllCommand,
    ICommand KeepRemoteForAllCommand)
{
    public string KeepLocalForAllAutomationName => $"Keep this computer's version of every conflict in {Title}";
    public string KeepRemoteForAllAutomationName => $"Keep the repository's version of every conflict in {Title}";
}

public sealed class ProjectMergeChoiceRow(ProjectMergeConflict conflict) : INotifyPropertyChanged
{
    private MergeSide? _choice;
    public event PropertyChangedEventHandler? PropertyChanged;
    public ProjectMergeConflict Conflict { get; } = conflict;
    public string Path => Conflict.Path;
    public string Title => Conflict.Display?.Title ?? Conflict.Path;
    public string Kind => Conflict.Kind.ToString();

    /// <summary>The difference in a sentence, as push review describes a change.</summary>
    public string Description => Conflict.Kind switch
    {
        ProjectConflictKind.Addition => $"This computer and the repository each added {Subject} differently.",
        ProjectConflictKind.Deletion => $"One side deleted {Subject} and the other changed it.",
        _ => $"Both this computer and the repository changed {Subject}."
    };

    /// <summary>Whether there was an earlier value; an addition had none.</summary>
    public bool HasBase => (Conflict.Display?.BaseValue ?? Conflict.BaseValue) is { Length: > 0 } value &&
        value != "Not present";

    private string Subject => Conflict.Display?.Title ?? Conflict.Path;
    public string BaseValue => Conflict.Display?.BaseValue ?? Conflict.BaseValue ?? "Not present";
    public string LocalValue => Conflict.Display?.LocalValue ?? Conflict.LocalValue ?? "Not present";
    public string RemoteValue => Conflict.Display?.RemoteValue ?? Conflict.RemoteValue ?? "Not present";
    public string BaseAutomationName => "Base value for " + Title;
    public string LocalAutomationName => "Local value for " + Title;
    public string RemoteAutomationName => "Remote value for " + Title;
    public string KeepLocalAutomationName => "Keep local value for " + Title;
    public string KeepRemoteAutomationName => "Keep remote value for " + Title;
    public MergeSide? Choice
    {
        get => _choice;
        set
        {
            if (_choice == value) return;
            _choice = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Choice)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsLocal)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsRemote)));
        }
    }
    public bool IsLocal
    {
        get => Choice == MergeSide.Local;
        set { if (value) Choice = MergeSide.Local; }
    }
    public bool IsRemote
    {
        get => Choice == MergeSide.Remote;
        set { if (value) Choice = MergeSide.Remote; }
    }
}
