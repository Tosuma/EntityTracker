# EntityTracker Fluent UI design direction

## Purpose

EntityTracker will adopt Microsoft's Fluent design language while remaining a .NET 10 WPF
application. The redesign is intended to improve information hierarchy, navigation, consistency,
accessibility, and manager-oriented workflows. It is not a rewrite of Domain, Application,
Reporting, or persistence behavior.

The preferred technical baseline is:

```text
Microsoft Fluent / Fluent 2 design language
        ↓
.NET 10 WPF built-in Fluent theme
        ↓
EntityTracker semantic resources and workflows
```

Standard WPF controls and built-in theming should be used where they satisfy the interaction.
EntityTracker must not depend on a third-party Fluent component framework or recreate WinUI
controls solely for visual imitation.

## Audience and product questions

The primary audience is a Team Lead or Project Manager. The interface should help that user answer:

- What needs attention?
- What can be implemented now?
- What is blocked or unresolved?
- What changed during synchronization?
- How far along is each tracker, project, and the complete portfolio?

Terminology should describe work and decisions rather than internal software types, database tables,
or graph implementation details.

## Projects, trackers, and portfolio context

EntityTracker will manage more than one implementation tracker.

- A **Project** groups related implementation tracks.
- A **Tracker** owns an independent set of entities, dependencies, planning metadata, progress, and
  history.
- Unrelated projects remain separate but can be summarized in the same portfolio.
- Related trackers can be compared side by side without loading another file or restarting the
  application.
- SQLite remains one local catalog and working cache. Project and tracker context are first-class
  data, not separate game-save-like database files.

The application opens to a portfolio/project experience and keeps the selected Project and Tracker
visible in the shell. Tracker-scoped pages update in place when the selected tracker changes.

Creating a tracker starts blank or from one of the Project's schemas. A tracker made from a schema
stays linked to it, and the schema's later changes are pushed to it in one review. Copying a tracker
and Sync from source are gone; a tracker that was the source of copies is converted into a schema.

Projects and trackers use a recycle stage before permanent deletion. Permanent purge is separately
guarded by requiring the exact name. Deleting a project affects its complete tracker hierarchy.

## Information architecture

Use a persistent grouped left navigation rather than the current horizontal tab strip.

```text
Portfolio
Project dashboard

Tracker
  Overview
  Dependency graph
  Archived

Utilities
  Help
  Settings
```

Help stays under Utilities. Its topic list changes the article in the page, using the same
keyboard and selection behaviour as Settings.

Ready and Blocked remain Work-status filters within Overview. They are not separate destinations.
Creating an entity is a command, not a destination: **New entity** on the Overview and Dependency
graph toolbars (Ctrl+N) opens a dialog titled with the Tracker it adds to, so the target is never
implicit. (It was a sidebar destination until the 2026-10-18 UI review; see #90.) A Project's Dashboard,
Report, Developers and Schemas pages are tabs under its name, and the sidebar keeps Project dashboard
selected. Opening a schema replaces those tabs with a breadcrumb and the schema's own tabs, so there is
only ever one row of tabs.

The obsolete SharePoint Connections page and configuration are removed. The shell does not expose
a remote connection, repository, or Sync control before a separately approved synchronization
milestone provides working behavior.

## Density and layout

Use a hybrid administration layout:

- keep entity tables compact enough for high row counts;
- give page headings, summaries, dashboards, forms, and review sections more breathing room;
- avoid large decorative whitespace that displaces operational data;
- support the minimum window size, common DPI scaling, and wide desktop layouts;
- use virtualization for long tables and comparison matrices.

Below a window width of 1280 the app uses a compact layout (`Controls/Layout`): the header puts the
context above the Project and Tracker selectors, page toolbars (`PageToolbarStyle`) move under their
heading and wrap, two-pane pages (Developers, dashboard charts) stack, and card rows use fewer
columns. A Git repository card that is synced with nothing to do shows one status row with
**Sync now** and **Details**; it shows everything when unlinked, syncing or needing an action.

The default active entity table shows manager essentials:

- Priority;
- Rank;
- Entity;
- Work status;
- Development status;
- Responsible developer;
- Group;
- Blockers;
- row actions.

Dependency counts and full dependency lists, notes, timestamps, and other secondary
information belong in a read-only right-side details pane. Opening the pane must not interfere with
extended row selection for bulk status updates. Editing remains accessible only through the row
kebab and its guarded modal.

## Fluent visual language

Use the built-in WPF Fluent theme as the control baseline and layer small semantic resources over
it. Do not scatter arbitrary sizes or raw colors through feature XAML.

Shared WPF resources should cover:

- typography roles;
- a compact spacing scale;
- control and row sizing;
- semantic surfaces and borders;
- corner radii where needed;
- focus indication;
- brand and status colors;
- primary, secondary, and destructive command variants.

EntityTracker continues to use the accepted brand palette in
[`DESIGN_GUIDE.md`](DESIGN_GUIDE.md). Coral remains reserved for blocked, rework, destructive,
missing/removal, and error conditions. Retained unresolved import references continue to use the
centralized yellow warning palette.

Status and readiness are displayed as compact labeled badges. Icons and color support the label;
color must never be the only signal.

## Theme behavior

Support `Light`, `Dark`, and `System` appearance modes. `System` is the default and follows Windows.
The choice is local presentation configuration and must not be synchronized as tracker data.

Application resources must be theme-aware. Exported report images retain a stable, accessible
report palette so an export does not unexpectedly change because the operator changed the live
application theme.

## Interaction principles

- Preserve accepted filtering semantics: OR within a column and AND across columns.
- Apply each page's current search, filters and sort to the next Tracker's data when switching
  Trackers, including cleared values. Overview and Archived keep separate views. **Clear filters
  and sort** also clears the page's search text.
- Keep filter and status-sort actions in Fluent column-header flyouts. Do not add a duplicate filter
  pane or applied-filter chip system.
- Preserve lazy entity/dependency search and `Ctrl+F`. Search is a box in the page toolbar
  (Overview, Archived, Developers) with a search icon; the graph's box finds on Enter, without a
  separate Find button.
- Preserve clickable summary cards as status-filter shortcuts.
- Keep bulk status selection atomic and clear selection when context or projection changes.
- Reuse unchanged Tracker data after checking its persisted Project revision. Defer dependency graph
  preparation until its page is active, and apply changes made while it was hidden when it opens.
- Load dashboard charts and comparisons only when their page is shown. Background data changes
  refresh the visible dashboard; hidden dashboards pick up current data when opened.
- Keep Complete/Partial synchronization semantics and actionable review behavior unchanged.
- Keep entity creation warnings non-fatal for deliberately unresolved dependencies.
- Keep archive/restore reversible and archive confirmation difficult to trigger accidentally.
- Prompt before changing tracker context when an edit or synchronization review would be discarded.

## Reporting and comparison

`Progress` becomes `Reports` for tracker-level charts and exports.

Portfolio and Project dashboards also show aggregate progress. Aggregate counts and percentages are
entity-weighted: every active entity instance in every included active tracker contributes to the
total. Tracker-specific cards remain visible so a large tracker does not obscure individual track
performance.

A Project can show an entity comparison matrix across its trackers. Rows match by the established
normalized schema key. Missing entities are explicit. Like the Overview, the matrix opens on every
entity, and its category cards narrow it to the entities in any chosen category. Unrelated projects do
not share an entity matrix.

All aggregation and comparison calculations remain in Application or Reporting. WPF only presents
their query models.

## Accessibility baseline

Accessibility applies to every UX milestone, not only the final audit.

- Every workflow must be operable with a keyboard.
- Focus must remain visible in light and dark themes.
- Icon-only actions require automation names and useful tooltips.
- Status is never communicated by color alone.
- Tab order must follow visual and task order.
- Text and interactive states must retain accessible contrast.
- Dialogs and flyouts must place and restore focus predictably.
- Layouts must remain readable under ordinary Windows DPI scaling.

## Architectural constraints

- WPF remains presentation and composition only.
- Domain and Application must not reference WPF, Fluent resources, or control types.
- Ranking, readiness, synchronization, dependency resolution, validation, persistence, history, and
  reporting calculations stay outside Views and code-behind.
- The redesign may split the current large window into focused Views and presentation models, but
  must not duplicate business rules to simplify binding.
- Tracker scope is explicit at Application and persistence boundaries; do not introduce a mutable
  global tracker singleton.
- Git synchronization is not part of the Fluent roadmap.
