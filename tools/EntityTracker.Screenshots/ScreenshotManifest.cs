using EntityTracker.Infrastructure.Configuration;

namespace EntityTracker.Screenshots;

internal static class ScreenshotManifest
{
    internal static IReadOnlyList<ApplicationAppearance> Appearances { get; } =
    [
        ApplicationAppearance.Dark,
        ApplicationAppearance.Light
    ];

    internal static IReadOnlyList<string> FileNames { get; } =
    [
        "portfolio.png",
        "project-dashboard.png",
        "project-developers.png",
        "project-developer-retirement.png",
        "project-developers-retired.png",
        "project-report.png",
        "project-report-charts.png",
        "project-schemas.png",
        "schema-editor.png",
        "schema-graph.png",
        "schema-entity-edit.png",
        "schema-push.png",
        "schema-push-sections.png",
        "schema-import-file.png",
        "schema-import-review.png",
        "project-git-repository.png",
        "project-sync-progress.png",
        "project-sync-action-needed.png",
        "closing-sync.png",
        "notification-area-menu.png",
        "project-merge-review.png",
        "deletion-approval.png",
        "deletion-approval-large.png",
        "git-identity.png",
        "git-identity-confirm-cancel.png",
        "sync-states.png",
        "project-comparison.png",
        "tracker-recycle-confirmation.png",
        "tracker-recycle-bin.png",
        "tracker-permanent-delete-confirmation.png",
        "project-dashboard-tracker-restored.png",
        "create-tracker-schema.png",
        "convert-to-schema.png",
        "overview.png",
        "overview-export-menu.png",
        "overview-details.png",
        "dependency-graph.png",
        "dependency-graph-selected.png",
        "dependency-graph-hover.png",
        "dependency-graph-tree.png",
        "dependency-graph-tree-selected.png",
        "dependency-graph-dependents.png",
        "dependency-graph-search.png",
        "dependency-graph-details.png",
        "responsibility-history.png",
        "overview-filter-flyout.png",
        "overview-search.png",
        "overview-missing-entities-as-dependencies.png",
        "add-entity.png",
        "edit-entity.png",
        "edit-entity-dependencies.png",
        "archive-entity-confirmation.png",
        "bulk-edit.png",
        "archived-entity.png",
        "archived-details.png",
        "help.png",
        "settings.png",
        "settings-project.png",
        "settings-tracker.png",
        "settings-sync.png",
        "settings-about.png",
        "update-available.png",
        "app-updated.png",
        "app-update-required.png"
    ];

    internal static string GetAppearanceDirectoryName(ApplicationAppearance appearance) =>
        appearance switch
        {
            ApplicationAppearance.Dark => "dark",
            ApplicationAppearance.Light => "light",
            _ => throw new ArgumentOutOfRangeException(nameof(appearance))
        };
}
