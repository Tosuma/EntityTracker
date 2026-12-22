# EntityTracker

[![CI](https://github.com/Tosuma/EntityTracker/actions/workflows/ci.yml/badge.svg?branch=main)](https://github.com/Tosuma/EntityTracker/actions/workflows/ci.yml)
[![Platform: Windows](https://img.shields.io/badge/platform-Windows-0078D4)](docs/DEVELOPMENT.md)
[![.NET 10](https://img.shields.io/badge/.NET-10.0-512BD4)](global.json)
[![UI: WPF](https://img.shields.io/badge/UI-WPF-0C54C2)](src/EntityTracker.Wpf)
[![License: MIT](https://img.shields.io/badge/license-MIT-yellow.svg)](LICENSE)

EntityTracker is a Windows desktop application for planning database implementation work in
dependency-safe order. It keeps the entities you add and their dependencies, keeps progress
attached to stable entities, highlights blockers, and turns implementation history into useful
progress reports.

![EntityTracker portfolio showing projects and implementation progress](images/light/portfolio.png)

## Why EntityTracker?

Large database schemas are rarely implemented safely in alphabetical order. Tables depend on
other tables, and the plan has to keep up while names change and new entities appear.

EntityTracker keeps those concerns separate:

- each entity's dependencies say what it depends on, by the entity's stable identity, so renames never
  break them;
- a dependency on a name no entity has yet stays visible as an unresolved reference, and connects
  by itself when an entity with that name is added;
- stable entity identities retain status, notes, lifecycle, and history;
- ranking and readiness are recalculated from the dependency graph;
- unresolved and unfinished dependencies remain visible as actionable blockers.

## Highlights

- **Dependency-aware planning** — rank entities so dependencies appear before the entities that
  use them, while keeping references to names no entity has yet as unresolved dependencies.
- **Due dates** — give an entity a date it must be done by; the Overview orders by due date before
  priority, and the entities it depends on inherit the date so they come first.
- **Entity tracking** — create and rename entities, add or remove dependencies, update notes and
  progress, and archive or restore entities.
- **Workflow visibility** — combine Excel-style filters on Responsible dev, Group, Status, and
  Work status; sort workflow statuses in their defined order; click the Entity header to sort
  names A–Z, then Z–A, then back to the default order; and search by entity or responsible name.
- **Progress reporting** — share a Project report with the client or the team: current status,
  implementation history and weekly change, each explained in plain words, and every entity in one
  offline web page; copy or save charts as PNG files.
- **Project portfolio** — compare entity-weighted Project/Tracker progress, persisted trends, and
  normalized entity differences without opening another window or database.
- **Safe catalog management** — create blank or schema-based Trackers and rename, recycle,
  restore, or guardedly purge Projects, Trackers and schemas.
- **Schemas** — describe a Project's shared structure once: which entities exist, their groups and
  how they depend on each other. Create Trackers from a schema and push its later changes to all of
  them in one review.
- **Local-first reliability** — SQLite persistence, automatic daily and pre-migration backups,
  rolling logs, and documented recovery procedures.
- **Accessible Fluent workflow** — built-in .NET 10 WPF Fluent controls, Light/Dark/System themes,
  keyboard-safe dialogs, visible focus, labeled status, and automation names for repeated actions.
- **Replaceable core** — Domain, Application, and Reporting remain independent of WPF, SQLite,
  and future synchronization infrastructure.

## How it works

1. Add the entities you need to build, each with the entities it depends on. A dependency on a name
   that is not an entity yet is kept as an unresolved reference.
2. Use the dependency-safe planning order, readiness, blockers, filters, and search to choose the next work item.
3. Update development status as work progresses; renames keep progress, history, and dependencies.
4. Share a Project report to communicate delivery trends.

Open **Help** in the sidebar for Getting started, Trackers, Schemas, Reports and exports,
Recycle bin, and Git sync. Each topic includes instructions and relevant shortcuts.

## Screenshots

<!-- Generated with scripts/Generate-ReadmeScreenshots.ps1. See docs/DEVELOPMENT.md. -->

The deterministic screenshot suite contains matching [`images/light`](images/light) and
[`images/dark`](images/dark) captures for every state shown below. The README uses the light set
for consistency.

On a Project, select the **Developers** tab to manage that Project's developer directory.
Search by initials or display name in the box above the available-developers list, which scrolls
independently. **New developer** opens a dialog to add one, with **Create and add another** for
several in a row; each row's **⋮** menu edits or retires that developer.
Initials are required and unique among available developers in the Project; retired records can
be restored when their initials are free. Retiring is confirmed once, and can be undone from
**Retired developers**.
The retired list stays hidden until you select **Retired developers**.
In entity creation or editing, search available Project developers and select everyone currently
responsible. Add new developers on the Project Developers page. Removing someone ends their current
assignment; reassigning them starts a new dated period. Entity details show all current assignments
and up to three timeline entries. Select **View full history** for the complete timeline, then
**Back** to return to the entity. Current assignments appear by newest start time, followed by
past assignments by newest end time. Retiring a developer ends all their open assignments, including
archived entities, without deleting their history.

<table>
  <tr>
    <td width="50%">
      <strong>Manage the implementation portfolio</strong><br />
      Compare active Projects using entity-weighted progress summaries.<br /><br />
      <img src="images/light/portfolio.png" alt="EntityTracker portfolio with active project summary cards" />
    </td>
    <td width="50%">
      <strong>Compare related Trackers</strong><br />
      Review aggregate history, per-Tracker context, and actionable entity differences.<br /><br />
      <img src="images/light/project-dashboard.png" alt="EntityTracker project dashboard with tracker summary cards" />
    </td>
  </tr>
  <tr>
    <td width="50%">
      <strong>Create tracked entities</strong><br />
      Add entities with dependencies on existing entities, or on names that are not entities yet.<br /><br />
      <img src="images/light/add-entity.png" alt="New entity dialog for creating a tracked entity and selecting dependencies" />
    </td>
    <td width="50%">
      <strong>Report progress to the client</strong><br />
      Export summaries, explained charts and entities as one offline web page.<br /><br />
      <img src="images/light/project-report.png" alt="Project report page with Tracker selection, audience, progress period and chart images" />
    </td>
  </tr>
  <tr>
    <td width="50%">
      <strong>Edit and rename entities</strong><br />
      Rename an entity to fix a typo, and update development status, internal and shared notes, lifecycle, and dependencies. A rename keeps the entity's progress, history and dependencies.<br /><br />
      <img src="images/light/edit-entity.png" alt="Edit Entity modal with name, status, notes, dependencies, and archive controls" />
    </td>
    <td width="50%">
      <strong>Find your way with Help</strong><br />
      Read how Portfolio, Projects, Trackers, statuses, blockers, reports, and lifecycle actions work.<br /><br />
      <img src="images/light/help.png" alt="EntityTracker Help page" />
    </td>
  </tr>
</table>

| Project developers | Confirm retirement | Retired developers |
| --- | --- | --- |
| ![Project Developers directory with available developers](images/light/project-developers.png) | ![Single initials confirmation for retiring a developer](images/light/project-developer-retirement.png) | ![Retired developers dialog with restore action](images/light/project-developers-retired.png) |

### Import and synchronize an existing Git checkout

Clone and configure a dedicated Project repository with command-line Git first. On the Portfolio,
choose **Import project** and select its clean working-tree root. EntityTracker imports the
snapshot with its stable IDs and history. If its Project name is already used locally, choose a
private name for this installation; the shared snapshot keeps its original name.

If Git has no name or email for your commits yet, import asks for them, with any value already set
filled in. **Save to global Git configuration** is on by default; clear it to save them
only in this repository. **Save and import** carries on with the import. Cancel needs a
second press, **Confirm cancel**, since the Project is then not imported.

![Import asking for the Git name and email, with the name already filled in and the email still to enter](images/light/git-identity.png)

![The Git name and email dialog after pressing Cancel once: Confirm cancel, and a line saying the Project won't be imported](images/light/git-identity-confirm-cancel.png)

The Project dashboard shows the linked repository, checked-out branch, upstream, current sync
state, last result, and the latest sync duration for this session. The buttons beside the
repository's path copy it to the clipboard and open the folder in File Explorer. **Sync now** fetches
and applies upstream changes, merges independent Project edits,
and asks you to review competing changes before committing and pushing. It waits for an unfinished
edit to be saved or closed before applying incoming data. A checkout without an upstream keeps
local commits only. Permanent deletion of a linked Project publishes a tombstone; a member with
concurrent local changes can keep the Project locally as an unlinked copy. Unlinking by itself
leaves both the repository and SQLite data in place. EntityTracker does not clone repositories or
manage credentials, and the only Git settings it changes are that commit name and email. Automatic sync is enabled by default: it checks linked
Projects after startup and every five minutes. In **Settings**, choose 1, 5, 15, 30, or 60 minutes,
or turn it off while keeping **Sync now** available. A Project with an unfinished edit waits until
the edit is saved or closed; other Projects continue. Conflict and deletion review still require
manual action. The deletion review shows how many of the Project's Trackers, entities, dependencies and
developers would go, and asks you to type the number of entities when a deletion is large: more than 20
entities, or at least 5 that are more than 10% of the Project. Routine automatic checks are quiet; a notification stays visible when action is
needed. When a sync brings in changes, the page you are on updates by itself, keeping an open details
pane and the selected rows; other pages show the changes when you open them.

EntityTracker keeps running in the notification area (the hidden icons by the clock) by default.
Closing the window hides it there, and automatic sync and update checks go on. Click the icon to open
the window again. Right-click it for a menu: when Projects last synced, **Sync now**, the **Project
dashboard**, **Overview**, **Settings** and **Help** pages, **Check for updates** (or **Install update**
when one is ready), the data and log folders, and **Exit**. **Check for updates** doesn't open the
window: the menu stays open, says it is checking, then offers **Install update** or says the result.
While an update is waiting, the icon carries a green dot. The menu follows the app's light or dark
appearance. Turn this off in **Settings → General** to have closing the window quit the app.

When an automatic check finds a new version, a Windows notification says so too, whether the window is
open or hidden and with or without the notification area icon. An optional update's notification has
**Install update** and goes after Windows' usual time; a required update's stays on screen until you
dismiss it. Turn these off with **Show Windows notifications** in **Settings → General**; the notices
inside EntityTracker are shown either way.

![The notification area menu: Open EntityTracker, Last synced, Sync now, the pages, updates, the data and log folders, and Exit](images/light/notification-area-menu.png)

Exiting EntityTracker (closing the window when it doesn't keep running in the notification area) syncs
first: it finishes a sync that is running, then syncs every Project with
changes not synced yet, and closes when that is done, whether automatic sync is on or off. The
closing notice has **Close without syncing** for when that takes too long. If a Project can't be
synced (a conflict to review, a sign-in problem, no network), EntityTracker stays open and says
which Project and why; exiting it again then closes without syncing, and the changes sync on the next
start. **Exit** in the notification area menu does this without opening a hidden window: while it syncs,
the icon's tooltip and menu say **Syncing before exit**, and **Exit** becomes **Exit without syncing**. If
that takes over a minute, a Windows notification says so too. Only when the changes can't be synced
does the window open, to say why.

![Closing EntityTracker syncs changes not synced yet first, with Close without syncing in the notice](images/light/closing-sync.png)

The Tracker Overview **Export** menu saves the active entity table as an Excel workbook or CSV file.

![Overview Export menu with Excel and CSV options](images/light/overview-export-menu.png)

In **Settings → Tracker**, choose **Shown entities** to export the current search, filters, and
sort, or **All active entities** to ignore search and filters while keeping the sort. The CSV
separator is also selected there. Choose the file location and name in the save dialog; a
notification reports when the export finishes or fails.

**Settings** is split into categories: **General** (appearance, whether EntityTracker keeps running in
the notification area, and Windows notifications), **Project** (your local Developer
for any Project, independent of the current context), **Tracker** (Overview search, due dates and export, and the dependency graph's display), **Sync**
(automatic Project sync), and **About** (app version).

![Settings General page with the appearance and notification area choices](images/light/settings.png)

![Settings Project page with the Project picker and local Developer choice](images/light/settings-project.png)

![Settings Tracker page with Overview search, due dates and export, and Dependency graph display options](images/light/settings-tracker.png)

![Settings Sync page with automatic Project sync and interval](images/light/settings-sync.png)

![Settings About page with the app version](images/light/settings-about.png)

For slow syncs, the daily application log records stage durations, fetch time, snapshot read time,
and the number of snapshot files read or reused. The remote may still take time to fetch or push;
the application keeps its validation and remote recheck steps in order.

![Illustrative Project dashboard with an upstream Git link, last sync timing, and manual Sync now control](images/light/project-git-repository.png)

**Sync state at a glance.** A linked Project shows its sync state as one icon, the same next to its
name in the header, on its Portfolio card and on the Project dashboard. Hover over it for details.
- **Green check:** synced.
- **Amber cloud with an arrow:** changes on this computer that are not synced yet.
- **Turning arrows:** syncing.
- **Red warning:** sync needs attention.
- **Pause:** sync waits until EntityTracker is updated.

![The Project sync state icons: synced, changes not synced yet, syncing, sync needs attention, and sync paused](images/light/sync-states.png)

Click the header icon to sync now, or, when the sync needs attention, to open the Project dashboard.

The sidebar notification center shows the current sync phase. A completed sync disappears after
a short display time. A sync that needs attention stays visible with a contextual action; the
Project card also retains its detailed status. Notifications are kept for the current session.

The notification center is also where every other action reports its outcome: imported Projects,
bulk updates, chart copies, saved exports, and any failure to load a page, save a
setting, archive or delete an entity, or change developers. Successes disappear after a short
display time; failures stay until you dismiss them. Only input checks, such as an invalid date
range or a search with no matches, and errors inside an open dialog appear next to the controls.

![Project sync progress in the sidebar notification center](images/light/project-sync-progress.png)

![Project sync action needed in the sidebar notification center](images/light/project-sync-action-needed.png)

The merge review has the layout of the schema import and push reviews: the conflicts in sections
(deleted on one side, changed on both sides, added on both sides), each conflict a card with a sentence
saying what both sides changed, then **Keep this computer's** and **Keep the repository's**, each with
the value it keeps, and what it was before when there was an earlier value. Choose a side for each
conflict, or for a whole section or every conflict at once; Apply needs every conflict decided. Once
something is chosen, **Cancel sync** asks you to confirm. Only
changes both sides made differently are asked about; everything else, including what Sync from
source remembers about earlier syncs, is merged automatically.

![Project merge review: conflicts in sections by kind, each with the value each choice keeps](images/light/project-merge-review.png)

Deletions made on this computer are approved before sync removes them from the shared repository. The
dialog starts with the totals, then lists what each Tracker loses in a section that folds away. A large
deletion also needs the number of entities typed.

![Approval of repository deletions: totals at the top, then a section per Tracker listing what it loses](images/light/deletion-approval.png)

![Approval of a large deletion: the sections are collapsed, and Approve deletion is disabled until the number of entities is typed](images/light/deletion-approval-large.png)

### Compare sibling Trackers

The Project matrix aligns active entities by normalized source key and, like the Overview, opens on
every entity. The Trackers of a Project are parallel copies that move at their own pace, so a
different status alone is not flagged. The cards above the matrix count what is out of sync or stuck:

- **Missing**: absent from at least one Tracker.
- **Different scope**: Not relevant in some Trackers and in scope in others.
- **Done vs stuck**: Completed or Reconciled in some Trackers, and blocked, waiting on dependencies or
  in rework in others.
- **Blocked**, **Waiting on dependencies**, **Rework** and **Unresolved**: in that state in any
  Tracker.

The cards work like the Overview's summary cards, with each card's color as a bar along its left edge
(the status color for Blocked, Waiting on dependencies and Rework). Choosing cards adds their entities
together, choosing one again takes it away, and **Total** clears the cards. The search box narrows the
matrix by entity name, together with the cards. Each present cell opens that entity in its Tracker's
Overview after the normal unsaved-work confirmation.

![Project entity comparison with labeled statuses and explicit missing entities](images/light/project-comparison.png)

### Describe a Project's structure with schemas

Open the **Schemas** tab of a Project to see the Project's schemas. A schema lists which
entities exist and how they depend on each other, with an optional group for each. It holds no
progress: statuses, notes and developers belong to the Trackers. **Create schema** names a new one,
asks for its naming style and opens it; a card's **…** menu renames it, changes its naming style or
moves it to the Project's recycle bin, where it can be restored or permanently deleted.

A schema's **naming style** — As written, PascalCase, camelCase, snake_case, SCREAMING_SNAKE_CASE or
kebab-case — spells the names of entities the schema gains, so a new entity typed as "Order line" is
saved as `order_line` in a snake_case schema; the entity dialog shows "Saved as ‹name›" when the
style changes what you typed. A dependency typed in another spelling finds the entity it means.
Changing the style never renames existing entities.

![Schemas page with a card per schema](images/light/project-schemas.png)

An open schema has two tabs. **Entities** lists the schema's entities with their group and number
of dependencies; search (Ctrl+F) narrows the list by name or group and says how many entities it shows. Selecting an entity shows its details
beside the list: its group, what it depends on and what depends on it.

![Schema Entities tab with the selected entity's details](images/light/schema-editor.png)

**Dependency graph** shows the whole schema as a dependency tree; find an entity with its search box
(Ctrl+F), as in a Tracker's graph, and double-click an entity to show its details.

![Schema shown as a dependency tree](images/light/schema-graph.png)

**Edit** in the details, or **New entity** (Ctrl+N) on either tab, opens the entity dialog. As in a Tracker,
**Create and add another** creates the entity and keeps the dialog open for the next one. To add a
dependency, type or choose a name and select **Add**. A name the schema doesn't have yet is offered
as **Add ‹name› to the schema**: saving the entity adds that entity too, so a schema never holds
unresolved references, and you can fill in the new entity's own dependencies afterwards. A dependency
that would make a loop is refused and says why. Removing an entity that others depend on lists them
first, and removes those dependencies with it.

![Editing a schema entity in its dialog](images/light/schema-entity-edit.png)

### Import a schema from a CSV or Excel file

**Import schema** on the Schemas page makes a new schema from a file, with a name (the file's name
to start with) and naming style. **Import** in an open schema brings a file into it, as one of two
kinds:

- **Full schema**: the file is the whole schema, so the schema's entities the file doesn't name are
  offered for removal.
- **Partial update**: only the entities the file names change; the rest are left alone.

The file is a `.csv` (comma, semicolon or tab separated) or the first worksheet of an `.xlsx`. Its
first row names the columns: **Entity** (or Name) and, optionally, **Depends on** (or Dependencies),
in any spelling; other columns, such as a group, are ignored. The import dialog opens with this
description and an example before you choose the file, and a file it can't read says why there. A Depends on cell may list several
names, separated by semicolons, commas, bars or line breaks, and an entity may take several rows, so
a list of one dependency per row works too. Without a Depends on column, entities keep what they
depend on. A name in the file finds the schema's entity in any spelling — `customer_order`,
`CustomerOrder` and `Customer order` are the same entity — and keeps the schema's spelling; entities
the import adds are named in the schema's naming style.

A new schema has nothing to review, since everything in the file is new: **Create schema** makes it
from the whole file at once. Importing into a schema is reviewed first, and nothing changes until you
select **Import**. The review lists every change, and each one is decided
with **Apply** or **Skip**; nothing is chosen for you, and each section has **Apply all** and **Skip
all**. Entities the import would remove come first, then changed dependencies, then new entities;
entities that stay as they are sit folded away under **Unchanged**. Each entity with changed
dependencies also shows what it depends on now and in the file, with the names the import removes or
adds marked, so you can compare the two before deciding. Choices that depend on each other
follow along: skipping a new entity skips the dependencies on it, and removing an entity removes the
dependencies on it. A name that matches more than one entity asks which one it means. A file with a
problem, such as an entity depending on itself or a dependency loop, can't be imported until it is
fixed; for a new schema, the review opens only to show it. **Cancel** discards the import, and asks
to be pressed again once you have decided anything.
An import is refused, and changes nothing, if the schema changed after the review.

![The import's first step: the file's format, the chosen file and how to import it](images/light/schema-import-file.png)

![Reviewing a full import change by change](images/light/schema-import-review.png)

### Export a schema

**Export** in an open schema saves it as an Excel workbook (`.xlsx`) or a CSV file (`.csv`) in the
layout import reads: an **Entity** column and a **Depends on** column, one row per entity, with its
dependencies one per line. Import that file as a new schema to copy the schema to another Project, or
edit it in a spreadsheet and import it back. A CSV file uses the separator chosen for the Overview
export in Settings › Tracker views. Groups aren't exported. A CSV cell that would start with `=`, `+`,
`-` or `@` gets a leading `'` so a spreadsheet doesn't run it as a formula; import removes it again.

Schemas are part of the Project, so Git sync shares them with everyone who has it. Changes made on
different computers are merged: a dependency one person added and another person removed both take
effect, and two entities added with the same name become one.

### Create Trackers from a schema and push changes to them

In **Create tracker**, choose **From schema** and the schema to start from. The new Tracker gets the
schema's entities with their groups and dependencies, all Not started, and stays linked to the
schema. Its dashboard card shows "Schema: ‹name›". The Tracker is free to change: its entities'
statuses, notes, developers, priorities and due dates are its own, and it can rename, regroup, add or
archive entities as it needs.

![Create tracker with From schema chosen](images/light/create-tracker-schema.png)

The schema editor shows the schema's changes since they were last pushed. **Push to trackers** opens
a dialog with one review for every Tracker made from the schema. Each Tracker entity stays linked to its schema
entity by ID, and the push compares three states: the schema now, the schema as each Tracker last took
it, and the Tracker. It lists every change the schema made that a Tracker doesn't have yet, and
nothing is chosen for you: for each change, **Apply** brings it into the Tracker and **Skip** declines
it (hover over either to see exactly what it does). A change the Tracker made itself too is marked.
Changes only the Tracker made are never offered.

The review is laid out like the schema import's. Each Tracker with changes is a block of its own,
open at first and foldable, with its changes in sections: removed entities, renamed and regrouped
entities, changed dependencies (with what the entity depends on in the Tracker and in the schema, so
they can be compared) and new entities. Trackers that already have every change are folded away
together under **Already up to date**.

- A change you leave undecided isn't pushed now and is offered again next time. A Tracker with
  nothing decided is skipped, so whoever looks after that Tracker can push its changes later.
- Each section and each Tracker has **Apply all** and **Skip all**, and each Tracker has **Decide
  later**; Apply all and Skip all for every Tracker are above the list.
- Once something is decided, **Cancel** asks you to confirm, so choices aren't lost by accident.
- An entity added to the schema is added as Not started. If the Tracker already has an entity with
  that name that isn't linked yet, you can link it instead; the next push then offers any difference.
  A declined addition isn't offered again until the schema changes that entity.
- If an existing entity gains a dependency on an entity being added or linked, the review offers
  both choices. To push the dependency, accept both changes for that Tracker.
- An entity removed from the schema is archived in the Tracker, so its progress can be restored; Keep
  Skip leaves it as the Tracker's own entity.
- A declined change isn't asked about again until the schema changes the same thing again.
- A push never changes statuses, notes, developers, priorities, due dates or Filter active.
- A push is refused, and changes nothing, if the schema or a Tracker changed after the review
  opened. Open the review again.

![Push review: each Tracker's changes in sections, to apply, skip or leave for later](images/light/schema-push.png)

![Push review further down: changed dependencies compared, a new entity, and the Trackers already up to date](images/light/schema-push-sections.png)

A Tracker card's **…** menu has **Detach from schema**. A detached Tracker keeps everything it has,
but schema changes no longer reach it, and it can't be attached again. Pushes are off while a schema
is in the recycle bin; permanently deleting it detaches all its Trackers. The links are part of the
Project, so Git sync shares them too.

### Turn a Tracker into a schema

Earlier versions could create a Tracker as a copy of another and bring the source's later changes
over with Sync from source. Schemas replace both. If one of your Trackers has been the source of
copies, choose **Convert to schema…** in its card's **…** menu. The dialog lists what will happen,
and nothing changes until you select **Convert**:

- A schema with the Tracker's name is made from its active entities and the names they depend on that
  have no entity yet, with their groups and dependencies. Archived entities are left out.
- The Tracker goes to the Project's recycle bin. Restoring it brings it back as an independent Tracker.
- Its copies in the same Project are linked to the schema and keep all their progress. Each copy's
  entities are linked through its last sync, so the source's changes the copy hadn't synced yet show
  up in the schema's first push.
- Each other Project on this computer with copies of it gets its own copy of the schema, and those
  copies are linked to it the same way.
- Copies in Projects that aren't on this computer keep their link to the source, and can be converted
  where they are. A copy's link is dropped when its source is permanently deleted.

![Convert to schema lists what happens before anything changes](images/light/convert-to-schema.png)

### Manage Tracker lifecycle

Recycling a Tracker is reversible and returns to its owning Project dashboard. The Project-scoped
recycle bin keeps the removed Tracker available for restore without losing its entities or history;
restoring it also returns to that Project dashboard.

| Recycle confirmation | Project recycle bin | Restored Project dashboard |
| --- | --- | --- |
| ![Confirm recycling a Tracker](images/light/tracker-recycle-confirmation.png) | ![Project recycle bin with a Tracker available to restore](images/light/tracker-recycle-bin.png) | ![Project dashboard after restoring its Tracker](images/light/project-dashboard-tracker-restored.png) |

Permanent deletion is deliberately separate from recycling, lists the affected data, requires the
exact Tracker name, and starts with focus on the safe Cancel action.

![Guarded permanent Tracker deletion confirmation](images/light/tracker-permanent-delete-confirmation.png)

### Find and maintain tracked entities

In **Settings**, choose **You in this Project** from the available Project Developers. This
choice is local to this installation and can differ by Project. **Assign me** in active entity
details adds that Developer immediately; **Assign me** in the editor stages the assignment until
you save. If no available Developer is selected, the action offers a link to Settings. Changing
the choice does not change existing assignments or their history.

Use the dropdown on a supported column header to select individual current Project Developers,
groups, statuses, or work statuses. An entity with several Developers appears under each one;
**(Blank)** finds entities with no current Developer. Selections within a column are alternatives,
while filters on different columns work together. With no values checked, all rows are shown; choose values
and press **Apply** to narrow the list. **Clear** unchecks every value and leaves the menu
open. The sort button beside the column title works like the Entity header: each click sorts
ascending, then descending, then removes the sort, and its arrow shows the current order. Status summary cards remain useful one-click shortcuts: click a card to show only that status,
and click it again to return to **Total**; the sort stays. **% implemented** counts every entity whose
development finished at least once: Completed, Reconciled, Rework needed and Reworking. Its bar shows
those parts, pointing at it lists their counts, and clicking it shows just those entities. The Project
dashboard, its Tracker cards and Portfolio show the same bar and counts under **Implemented**. Ordinary search matches entity names
and, by default, current Developer initials and
display names. Turn off **Search responsible names** in Settings to search entity names only.
Open search with <kbd>Ctrl</kbd>+<kbd>F</kbd>.

Every entity search in the app (Overview and Archived search, the dependency and Group boxes when
adding or editing an entity, and the dependency graph search) matches names the same way: part of
the name, word by word across spaces, snake_case, kebab-case, PascalCase and camelCase ("cust pref"
finds `customer_preference`), and written without spaces ("legalentity" finds `legal entity`,
`legalEntity` and `legal_entity`). Typing is never interrupted when suggestions appear. Switching
Tracker keeps the current search, column filters and sort: they apply immediately to the next
Tracker's data, including when returning to a previously visited Tracker. Overview and Archived keep
separate views. **Clear filters and sort** also clears that page's search text.

Development status keeps the user-set detail: **Rework needed** means work is pending,
**Reworking** means it is active, and **Blocked** manually pauses an entity. Work status shows
Ready for Not started or Rework needed, In progress for development or Reworking, and
Waiting on dependencies for unstarted entities with unmet dependencies. A manually Blocked
entity shows Blocked. The Blockers column shows unmet dependencies during active work.

**Recon. outdated** keeps track of reconciliation through rework. Reconciled stays a status you set,
and the status history remembers it: when a reconciled entity later moves to another status (Rework
needed, say), an amber **Recon. outdated** badge appears under its status, in the Overview, Archived and
the entity's details. Pointing at it gives the dates, for example "Reconciled 3 Dec 2026. Changed since on
8 Dec 2026." Check the entity and set it to Reconciled again to clear the badge; Not relevant hides it too.
The Status filter has a **Recon. outdated** option that lists every such entity, together with any
statuses you check. The Reconciled card counts them under its number, the Project dashboard and Portfolio
list them as "recon. outdated", the internal Project report shows the count when you point at the
Reconciled card, and Overview exports have a **Reconciliation outdated** column.

**Not relevant** marks an entity that is out of scope in this Tracker, though it may matter in a
sibling Tracker. It stays in the Overview and the graph, drawn hollow with a dashed edge (and the Prohibited icon in the graph), blocks nothing that depends on it, and is left out of "% implemented" and the
progress history. The Overview counts it on its own card, and the Tracker comparison shows it as a
status, not as missing, and doesn't flag the difference.

Turn on **Hide Not relevant entities** in **Settings → Tracker** to leave Not relevant entities out of
the Overview tables and the dependency graph. They still count on the Not relevant card and in progress as
before; select that card, or choose Not relevant in the Status filter, to show them. Searching the graph
for one still selects and shows it, and **Shown entities** exports leave hidden ones out. A Project report
has its own choice and leaves them out unless you ask for them (see
[Share a Project report](#share-a-project-report)).

![EntityTracker Responsible dev filter with separate Project Developers and a Blank option](images/light/overview-filter-flyout.png)

![EntityTracker overview filtered by the entity name unit](images/light/overview-search.png)

Archived entities have their own tab and independent search, filters, and Status and Entity sort. They remain
available as read-only records with their progress, notes, and dependencies intact and can be
deliberately restored from the archived view.

The Overview lists entities in planning order: by due date first, then priority, then dependency order.
An entity inherits the earliest due date and the most urgent priority of the entities that
depend on it, because it has to be done before them, so it never sorts after an entity that needs
it. The list has no rank number, because the date and priority grouping would make one look
shuffled; the row order itself is the plan. The **Due** column shows each entity's own due date as day-month-year (26-10-2026). Turn on
**Show inherited due dates** in **Settings → Tracker** to show the inherited date as well. Set or
clear a due date in the entity editor or when adding an entity; the export includes it.

Entity names and each row's **View details** action open a read-only side pane with priorities,
due dates, assignment, full notes, effective dependencies, blockers, and audit timestamps.
Use **Edit** in the details header to open the entity editor. Opening or closing the pane does not
disturb bulk row selection.

To change several entities at once, select their rows on the Overview (Ctrl+click or Shift+click)
and use the toolbar above the list. To change only the status, pick it in **Set status to** and
choose **Apply status**. For anything more, choose **Edit N entities**: the bulk edit panel sets
the development status, the requested priority and the due date, and adds or removes one
responsible developer, on every selected entity in one save. Every field starts at **Keep as is**, so only what you change is
applied; priority and due date can also be cleared, and the other responsible developers stay.
The notification center reports how many entities changed and how many already matched.

![Bulk edit panel setting a priority and adding a responsible developer on four selected entities](images/light/bulk-edit.png)

The notice that confirms a bulk update, or archiving or restoring an entity, has **Undo** for 20 seconds.
Undo puts back what that change changed, in one save, and only the latest change can be undone. It is a
new change, so the charts show both and it syncs like any other edit. An entity changed since then is
left alone, and the notice names it.

Every entity has two kinds of notes. **Internal notes** are only for the team and never appear in
a client report. **Shared notes** are meant for the client and appear in both client and internal
Project reports. Both are synchronized with the Project's Git repository.

The New entity and edit workflows use searchable Fluent suggestion controls. A dependency on a name
that is not an entity yet is added only through the explicit **Add as unresolved** action. It stays
an unresolved reference, and when an entity with that name is added, or an entity is renamed to it,
every dependency on the name connects to that entity. Archive remains a separate reversible action
with confirmation.

![EntityTracker read-only entity details pane](images/light/overview-details.png)

![EntityTracker full responsibility history in the entity details pane](images/light/responsibility-history.png)

![EntityTracker edit modal focused on dependencies and explicit unresolved additions](images/light/edit-entity-dependencies.png)

![EntityTracker reversible archive confirmation naming the selected entity](images/light/archive-entity-confirmation.png)

![Archived EntityTracker entity with its preserved details and Restore entity action](images/light/archived-entity.png)

![EntityTracker read-only archived entity details pane with preserved dependencies](images/light/archived-details.png)

### Understand dependency blockers

Entities with unresolved references—or dependencies that are themselves unresolved—are marked
directly in the overview. Selecting the warning icon explains the graph state and lists the
unresolved names affecting that entity, while the Blockers column shows unresolved or not-yet-
implemented direct dependencies. A dependency on an archived entity is unresolved until the entity
is restored. Permanently deleting an entity others still depend on keeps its name as an unresolved
reference for them.

![EntityTracker overview showing dependency warning icons, missing dependencies, and details for an upstream-unresolved entity](images/light/overview-missing-entities-as-dependencies.png)

### Explore the dependency graph

**Dependency graph** shows the selected Tracker's active entities as a solar system. Foundation
entities without dependencies sit in the centre, with a clearly dominant one, the entity most
others need, in the exact middle. Each ring outward adds one more layer of dependencies, so the map
reads from the centre outward in build order; within a ring, entities earlier in the
dependency-safe rank sit closer to the centre. A lone foundation is the centre itself, and
missing dependencies orbit on the outermost ring, straight out from the entities that need them. A larger dot means more entities refer to it
directly. Entities are placed straight out from what they link to, so chains run outward instead of
across the map, and only direct links are drawn, never ones a longer chain already implies. The most used entities and the foundations keep their names visible at every zoom level, and
names never pile on top of each other. Links stay faint until you hover over an entity; hovering
also shows a card with its status, ring, what it depends on, how many entities it unblocks,
and any missing dependencies. Click an entity to highlight everything it depends on, back
towards the centre, and click it again to clear the selection. Ctrl+click adds more entities to the
selection (or removes one again), and the highlight covers all of them. The **Highlight** choice
next to the filters decides what a selection shows: **Dependencies** (everything it depends on),
**Dependents** (every entity that depends on it, directly or indirectly) or **Direct links** (one
step both ways). Each view remembers its own choice. While an entity is selected,
hovering over others shows their card without changing the highlight; **Focus on selection** hides the rest, and **Hide unconnected** removes
entities without links. Find an entity by name: the search box (Ctrl+F) suggests entities as you
type, with the same word matching as the dependency search, so "cust a" finds `customer_address`
and "CustPref" finds `customer_preference`; use the arrow keys and Enter to pick one, Enter alone to
jump to the best match, and Esc to close the list. Double-click an entity to open its details, drag it to a
new spot, or export the current view as a PNG. The solar system slowly turns around its centre and holds
still while you hover, drag, pan, zoom or have an entity selected; turn this off, or switch on
faint orbit rings for each level, under **Settings → Tracker**.

![EntityTracker dependency graph showing every active entity colored by status](images/light/dependency-graph.png)

![Dependency graph with one entity selected and its dependency chain highlighted](images/light/dependency-graph-selected.png)

![Dependency graph hover card explaining an entity's status, ring and usage](images/light/dependency-graph-hover.png)

![Dependency graph search suggesting entities word by word](images/light/dependency-graph-search.png)

![Dependency graph with two entities Ctrl-selected and everything that depends on them highlighted](images/light/dependency-graph-dependents.png)

![Entity details pane opened from the dependency graph](images/light/dependency-graph-details.png)

Use the view dropdown next to **Fit to view** to switch to a classical **Tree**, which reads from
top to bottom: an entity sits below everything it depends on. Each entity is a rounded box with its
name on top (wrapped at word boundaries for snake_case, PascalCase, camelCase and spaced names, up to
three lines) and a band in its status colour below. Missing dependencies form the top row, and
entities without links sit in their own section at the bottom. Links curve between the boxes and
are arranged to cross as little as possible. By default, clicking an entity in the tree highlights
its direct links up and down, just like hovering over it; the Highlight choice switches this to
dependencies or dependents, and Ctrl+click, Find, the hover card, the filters and the PNG export
work just as in the solar system. The chosen view is remembered.

![Dependency graph as a top-to-bottom tree with status-coloured boxes](images/light/dependency-graph-tree.png)

![Dependency tree zoomed in on a selected entity with its direct links highlighted](images/light/dependency-graph-tree-selected.png)

### Share a Project report

Open the **Report** tab of a Project to create a report for the client, who never
needs EntityTracker. Tick the Trackers to include (one, a few or all), choose who it is for, and
pick the progress period: all history, the last 30, 60 or 90 days, or a custom range. **Export HTML** saves a single web page that works completely offline:
it holds the summary, three progress charts (for all selected Trackers together or one at a time),
and a table of the entities with search and filters. The search matches names the same way as the
app, so "cust pref" and "legalentity" work there too. The status filters always list every status
with its count, so the reader can pick "Reworking" even when nothing is being reworked. Point at a
chart, or focus it and use the arrow keys, to read its values. **Preview in browser** opens the same
page without saving it.

Entities set to **Not relevant** are left out of the report, for the client and for the team: the table
lists neither them nor their names among other entities' dependencies, and its status filters don't offer
Not relevant. Tick **Include Not relevant entities** under **Entities table** on the report page to list
them. The summary and the charts never count them, so those stay the same either way.

The report is written for a client, so its figures explain themselves in words under each one, on
screen and on paper:

- the **summary** says that it covers the technical implementation only, not workshops, mapping
  meetings or other non-technical work;
- **Entities by development status** explains each status. Blocked means work was started and then
  stopped; an entity waiting on a dependency is not blocked. Completed is not final: it can change if
  the physical data model changes;
- **Progress over time** says that implemented entities are those that can be migrated with the tool
  (Rework needed, Reworking, Completed and Reconciled), and that the dashed Active entities line is the
  projected number to migrate, updated during the project. Which lines the chart draws is chosen under
  **Progress over time lines** on the report page. A client report starts with only those two lines;
  an Internal report starts with all of them, adding the entities in progress, not started and blocked, as
  the app does. The notes explain only the lines that are drawn;
- **Weekly implemented change** shows two bars a week: the **net change** (entities that became
  implemented minus those that stopped being implemented, below zero in a week that went backwards)
  and the entities **in progress** at the end of the week.

The report leaves out the dependency graph and the ready vs waiting chart, which clients found hard to
read; both stay in the app.

To get a PDF, use **Print / Save as PDF** in the report. The printed report starts with its title,
the chosen Trackers, a contents list and the summary; charts sit two per row with their explanations
and are never split; and the entity table prints the rows you have searched or filtered for, says
which ones, and repeats its header on every page. Each page carries the report's name and a page
number.

Under **Progress charts** on the same page, the app's four progress charts are shown live for the
chosen period: for all chosen Trackers together or for one of them. Point at a chart to read its values,
and save or copy any chart as a PNG image for slides or e-mails. Saving or copying **Progress over
time** first asks which lines the image shows: a client report starts with Implemented and Active
entities, an internal report with all of them. The live chart always shows all its lines, whatever the
report's own choice. Point at a chart's title for a short
description of what it shows. The pie of development statuses uses standard chart colours, without
borders between the slices. **Progress over time** shows the implemented entities each day, with lines
for the entities in progress, not started and blocked in the same colours as the pie, and a dashed coral
target line at today's number of active entities, so you can see how far along the work is. **Weekly implemented change** shows the
same two bars a week as the report: the net change (entities that became implemented minus those that
stopped being implemented, counted from the entities' own status changes, and below zero in a week that
went backwards) and the entities in progress at the end of the week. **Ready to start vs waiting on dependencies** shows, for
each day, the not started entities that could start and the ones still waiting on a dependency, worked
out from the statuses, dependencies and archived entities as they were that day. Dependencies entered
while setting up a Tracker, before its first status change, don't show as movement. The app records
dependency changes from this version on, so the chart starts on the day you updated to it.

![Progress charts on the Project report page](images/light/project-report-charts.png)

A **Client report** shows progress, statuses, Filter active, shared notes and dependencies, and leaves out
internal notes, developer names and technical details such as missing references; they
are left out of the file itself, not just hidden. An **Internal report** includes everything.
SharePoint usually downloads `.html` files instead of showing them; the downloaded file opens in
any browser.

![Project report page with Tracker selection, audience and progress period](images/light/project-report.png)

## Project status

Product Milestones 1–12, PF-01 through PF-05, and UX-01 through UX-08 are complete. EntityTracker uses
SQLite as its local catalog and working store. Obsolete SharePoint presentation and runtime
configuration have been retired. Manual and automatic Git synchronization are available for
existing checkouts.

A separate
[PF-01–PF-05 product feedback milestone group](docs/milestones/product-feedback/00_README.md)
records the implemented bulk status updates, customer priority, responsible-developer and group
metadata, and column filtering with status-order sorting. The
[RESP-01–RESP-04 Responsibility roadmap](docs/milestones/responsibility/00_README.md) records
completed Project developers, dated assignments, responsibility search, and local `Assign me`.
The independent
[CI-01 engineering milestone](docs/milestones/engineering/ci_01_continuous_integration.md) defines
CI runs the Windows build and tests and checks the Docker installer build for pull requests, pushes
to `main`, and app release tags.
The live badge above reports the current `main` build status.

The [GS-01–GS-05 Git-sync roadmap](docs/milestones/git-sync/00_README.md) now includes portable
snapshots, local linking, existing-checkout import, collaborative merge, and automatic checks. Prepare
and configure a clean dedicated repository outside EntityTracker. Use **Import project** on the
Portfolio for a Project already present in the repository, or **Link repository** on an existing
Project dashboard. **Sync now** merges independent edits, offers conflict review when needed,
commits locally, and uses the configured upstream when present. **Unlink** removes only the local
association. **Settings** controls the application-wide automatic schedule; **Sync now** remains
available when automatic sync is disabled.

See the [milestone status](docs/milestones/milestone_status.md) and complete
[roadmap](docs/milestones/00_README.md) for details.

## Technology and architecture

EntityTracker targets .NET 10 and uses WPF, SQLite, and LiveCharts. The solution keeps
dependencies pointing inward:

```text
WPF composition and presentation
              ↓
Infrastructure and Reporting
              ↓
Application use cases
              ↓
Domain model
```

Business rules do not depend on WPF or infrastructure technologies. Read the
[architecture rules](docs/architecture/ARCHITECTURE.md) and
[collaborative storage status](docs/architecture/COLLABORATIVE_STORAGE.md) for the current storage
boundary. Git is used for Project dashboard link and sync actions and scheduled background passes;
SQLite remains the
runtime store for editing, reporting, and navigation.

## Getting started

EntityTracker runs on Windows. Installing and updating it needs Git and Docker (Docker Desktop or
Rancher Desktop), not .NET: the installer fetches and builds the app in Docker containers. Working on the
code uses the .NET SDK pinned by `global.json`.

See the [getting started guide](docs/GETTING_STARTED.md) for prerequisites, one-command local
installation, updates, and first steps. Colleagues build approved release tags on their own
computers; the app checks for updates and guides them through rebuilding when one arrives.

A new **major** version, or a release marked **required** (for example a security fix), is required:
Project sync pauses and the workspace asks you to close and update. Any other new version is only
offered: a notification says it is available, with
**Update**, Settings and its **About** category show a dot until it is installed, and **Settings ›
About** has **Update** too.
Updating syncs your changes first, as closing does. While a Project sync is running, the button reads
**Update after sync**: the update waits for the sync, then goes ahead, and **Cancel update** in its
notification stops it. An unsaved edit or an open dialog has to be finished first.

The app checks for updates every 15 minutes. **Check for updates** in **Settings › About** checks now,
and a notification says whether EntityTracker is up to date.

**What's new** lists what an update brings, one entry per version: every version after yours, so
versions you skip are included. It shows in **Settings › About** under the update and on the
required-update screen. After an update, a notification says once what changed, with **What's new**, and
Settings › About lists everything since the version you used before. The entries are the release
messages written when each version is released.

![Required app update blocking the workspace, with what the update brings](images/light/app-update-required.png)

![An available update: the notification with Update, the dots on Settings and About, and Update with What's new in Settings › About](images/light/update-available.png)

![After an update: the Updated notification with What's new, and the changes since the previous version in Settings › About](images/light/app-updated.png)

The [development guide](docs/DEVELOPMENT.md) contains complete instructions for publishing, CI,
screenshots, and locating local application data.

## Documentation

- [Getting started](docs/GETTING_STARTED.md)
- [Development, build, and run guide](docs/DEVELOPMENT.md)
- [Design and color guide](docs/design/DESIGN_GUIDE.md)
- [Local backup, logs, and recovery](docs/operations/RECOVERY.md)
- [Architecture rules](docs/architecture/ARCHITECTURE.md)
- [Roadmap and milestones](docs/milestones/00_README.md)

## Contributing

Contributions are welcome. Start with [CONTRIBUTING.md](CONTRIBUTING.md), which explains the
required verification commands and the architectural constraints that keep the core independent
of UI and storage technologies.

## License

EntityTracker is available under the [MIT License](LICENSE).
