# Development, Build, and Run Guide

This guide contains the operational information for building, testing, running, publishing, and
using EntityTracker from source.

## Prerequisites

- Windows 10 or Windows 11
- PowerShell
- Git
- The .NET SDK version selected by [`global.json`](../global.json), currently `10.0.405`. When you
  change it, set `FetchSdkVersion` in `scripts/Install-Common.ps1` to the same version, so the
  installer fetches with the image it then builds with; `Test-DockerInstall.ps1` fails until they
  match. The `update-dependencies` agent skill (`.agents/skills/update-dependencies`) checks the SDK,
  the NuGet packages and CI's actions, and updates every place that pins them.

Visual Studio is optional. All required workflows are available from PowerShell and the .NET CLI.

## Clone and restore

```powershell
git clone https://github.com/Tosuma/EntityTracker.git
cd EntityTracker
dotnet restore EntityTracker.slnx
```

The coding-agent instructions (`AGENTS.md`, which `CLAUDE.md` imports) and skills (`.agents/skills/`)
are shared by Claude Code and Codex. Codex reads the skills from `.agents/skills`; Claude Code reads
`.claude/skills`, a tracked copy of it, so a plain clone works without Windows symlink support. Edit
`.agents/skills`, then run `scripts/Sync-AgentSkills.ps1` and commit both folders. `AgentSkillsTests`
fails while the copy differs.

## Build the complete solution

```powershell
dotnet build EntityTracker.slnx --no-restore
```

For the same configuration used by CI:

```powershell
dotnet build EntityTracker.slnx --configuration Release --no-restore
```

## Run all tests

After a successful build:

```powershell
dotnet test EntityTracker.slnx --no-build --no-restore
```

Use the matching configuration when testing a Release build:

```powershell
dotnet test EntityTracker.slnx --configuration Release --no-build --no-restore
```

## Tracker switching

Tracker switching previously waited for hidden Portfolio charts and the Project dashboard and
comparison table to reload, as well as recreating and loading the developer page. That made the
visible Tracker wait for work on other pages.

Same-Project Tracker-page switches reuse the developer page and leave hidden dashboards alone.
Cached workspaces are reused while the persisted Project revision is unchanged. Any Project edit,
including an incoming Git snapshot or a developer change, raises that revision; the next visit
checks the history baseline and reloads the Tracker. Each workspace records the revision it read
just before its last successful load, including the reload after its own edits, so those edits do
not force another reload. A write during the load, a failed load, or a load skipped because the
editor was open leaves the workspace stale for the next visit. Without a revision store, switches
always reload. A Tracker selected while a dashboard or report is showing still gets its history
baseline checked once, because those pages read it.

Overview and Archived share the loaded Tracker data. The dependency graph's model and layout are
rebuilt only while its page is active; changes made while it is hidden are applied when it is opened.
Dashboard charts and comparisons are loaded only when their page is shown, including at startup.
Edit/catalog/sync notifications refresh only the visible dashboard; hidden pages load current data
when opened. The developer page also loads when opened. Returning to a Tracker page checks the
Project revision so changes made while it was hidden are reflected there too.

## Continuous integration

GitHub Actions runs the same Release restore, build, and test commands for every pull request and
every push to `main` or an `app-vX.Y.Z` tag. A newer run for the same pull request or branch cancels an older run that is
still in progress. The workflow uses a Windows runner and the SDK selected by `global.json`; it
does not require a database, SharePoint access, organization credentials, or repository secrets.

For all three triggers, the workflow runs **Build and test** on Windows and **Build in Docker as
the installer does** on Linux. For a standalone ZIP, follow
[Create a self-contained Windows package](#create-a-self-contained-windows-package).

## Release an installed-app update

### Choose the version number

Release tags are `app-vMAJOR.MINOR.PATCH`. Decide the bump by what the release asks of the people
using EntityTracker, not by how large the change is. Ask: **can everyone keep working without
updating, and without doing anything by hand?**

- **Major** (`2.0.0`): someone is forced to update or to act. Use it when the release:
  - changes the shared Project sync format (`ProjectSnapshot.CurrentFormatVersion`), so older
    versions can no longer sync with a Project this version has written. This counts even though the
    app tells colleagues an update is required: they are still forced to update;
  - changes other shared data so older versions can't read it (for example the Project repository
    layout or tombstones);
  - removes something people rely on, or changes what it means: a feature, a status, a report
    audience, or the meaning of saved data such as dependencies;
  - needs a manual step (re-import, re-clone, export) or a new install requirement (Windows or .NET
    version, install location, update channel).
- **Minor** (`1.11.0`): something new, nothing forced. New features and options; older versions keep
  working alongside, including with data they simply ignore. The sync format version does not change.
- **Patch** (`1.10.1`): nothing new. Fixes, wording, colours, layout and performance.

The app enforces this: a newer major release is required and pauses Project sync until it is
installed. A newer minor or patch release is offered with a notification, a dot on Settings and
**Update** in Settings › About, unless it is marked required.

### Is the release required?

The version number says whether a release is compatible; **required** says whether everyone must
install it. Decide it separately, after the bump. Mark a minor or patch release required when it:

- fixes a security problem, including a .NET or package update that carries security fixes (the app
  ships its own .NET runtime, so those reach people only through a release);
- fixes a bug that can lose or corrupt data, or break Project sync for colleagues.

A major release is always required, without a mark. Everything else is only offered.

A required release behaves exactly like a major one: the workspace asks people to close and update,
and Project sync pauses until they do. The update installs the newest release. Start the release
message with why the release is required, because people read it on the required-update screen.

A release is marked by a lightweight tag `app-required-vX.Y.Z` on the same commit as `app-vX.Y.Z`.
Mark it when releasing with `-Required` (see [Publish the release](#publish-the-release)). To mark a
release that is already published, for a problem found after it shipped:

```powershell
.\scripts\Set-AppReleaseRequired.ps1 -Tag app-v1.10.1
```

It checks that the release exists on `origin` and isn't marked yet, then pushes only the marker; it
never moves a tag. Usually it's better to publish the fix as a new release with `-Required`, because
installed apps then update straight to the fix. Marking a release required forces every installed app
below it to update, so do it only when the rule above applies.

Apps released before required releases existed ignore the markers: for them, a required minor or
patch release is only offered.

The local database (`SqliteDatabase.CurrentSchemaVersion`) and settings (`EntityTrackerSettings.CurrentVersion`)
are upgraded on each machine when the new version starts and force no one else to update, so a change
to them alone does not need a major release.

Tags up to `app-v1.10.0` did not follow this rule (`app-v1.8.0` raised the sync format in a minor
release); they stay as they are.

### Publish the release

1. Merge the update to `main`. Wait for **Build and test** and **Build in Docker as the installer
   does** to pass.
2. In your development checkout, update `main` and run the release script. Choose `Major`, `Minor`,
   or `Patch`, and write the release message that will be stored in the annotated Git tag:

   ```powershell
   git switch main
   git pull --ff-only
   .\scripts\New-AppRelease.ps1 -Bump Minor -Message "Release message" -MainCiPassed
   ```

   Add `-Required` when the release is required (see [Is the release
   required?](#is-the-release-required)): the script then also pushes the `app-required-vX.Y.Z` marker.

   `-MainCiPassed` confirms that both jobs passed on the **main push** run on GitHub. The script
   requires a clean local `main` matching `origin/main`. It reads the latest release tag from
   `origin`, creates the next tag, and pushes only that tag. The first tag is always
   `app-v1.0.0`. Later tags increment the selected component and reset lower components. If a push
   fails, the script leaves the local tag in place and prints a command to retry after you inspect
   the failure. Never move or reuse a pushed release tag.

3. Confirm both jobs pass on the tag's CI run. The tag becomes visible to installed apps as soon as it is
   pushed, so only push a verified release. Protecting `main` with required pull requests does not
   prevent a separate tag push; a tag ruleset can restrict who may create `app-v*` tags.

Run the release-script fixture tests with `.\scripts\Test-New-AppRelease.ps1`. CI also runs them.

The first `app-vX.Y.Z` tag must include the installer and updater scripts. Until it exists, the
first-install script reports that there is no approved release. Use a new higher version for every
update. Breaking shared Project snapshot changes must still increment and validate the snapshot
format version, because a release can appear while an older process is finishing an in-flight sync,
and they are released as a major version (see [Choose the version number](#choose-the-version-number)).

Colleagues clone the app repository once and run `.\scripts\Install-EntityTracker.ps1`. The
installer works through Docker: it needs Docker Desktop or Rancher Desktop with Linux containers, but
no .NET, and it never checks out, builds or changes anything in the clone. It prints five numbered
steps to the terminal, with each container's output below its step:

1. **Docker check:** `docker` exists, the engine runs, and it uses Linux containers; otherwise it stops
   with a plain message.
2. **Fetch:**
   - The origin URL is read from the clone's `.git/config`, so no Git is needed on Windows. It is
     read anonymously: an SSH origin is read over HTTPS, and any user name or token in the URL is
     left out.
   - A container lists the `app-vX.Y.Z` tags and picks the newest, or `-Tag`. It uses the .NET SDK
     image, which includes Git, so every image comes from `mcr.microsoft.com` and Docker is the only
     requirement. The release's SDK version is only known after the fetch, so this image's version
     is pinned in `Install-Common.ps1` (`FetchSdkVersion`).
   - A second container fetches that tag at depth 1 into a per-run volume
     `entitytracker-build-<id>`. It refuses to continue unless the fetched tag has the hash origin
     listed.
   - It keeps the source without `.git`, as `git archive` used to, and returns the SDK version the
     release's `global.json` pins.
3. **Build:** the release's `scripts/Publish-Windows.ps1` runs in `mcr.microsoft.com/dotnet/sdk:<pinned>`
   on the work volume. It is a Linux container, building the WPF app for Windows with
   `EnableWindowsTargeting`; NuGet packages stay in the `entitytracker-nuget` volume.
4. **Save:** the same image copies `artifacts/publish/win-x64` and `app-install.json` to
   `%LOCALAPPDATA%\Programs\EntityTracker.new.<id>` through a bind mount. A write probe runs first;
   when Docker can't write there, it gives the "allow Docker to share this drive" message.
5. **Install:** this runs on Windows, because a Linux container can't do it:
   - wait for the app to exit;
   - swap the folders with `Invoke-InstallSwap`, which retries each folder move (5 attempts, 2 seconds
     apart) while a just-closed app or an antivirus scan holds the folder, and restores the previous
     install on failure;
   - write the Start Menu shortcut and start the app.

   Whatever the outcome, the work volume and any staged folder are then removed.

Container scripts reach the container as base64 environment variables, not as arguments, because
Windows PowerShell 5.1 breaks native arguments that contain quotes. Each `docker run` carries an
`ET_STEP` variable naming its step.

`.\scripts\Test-DockerInstall.ps1` drives the whole installer against a fake `docker` that tells the
containers apart by `ET_STEP`. It checks the failure messages, the images, volumes and mounts, the
swap and the clean-up.

CI's Linux job runs the real containers: it builds the checkout, then fetches, builds and saves the
newest release with the same `Install-Common.ps1` functions. `Publish-Windows.ps1` runs both there
and on Windows, so it must keep working in both.

An exact release can be selected with `-Tag app-v1.0.0` for recovery. Neither script clones or
initializes a repository, configures Git, or manages credentials.

`.\scripts\Uninstall-EntityTracker.ps1` removes what the installer created:
- the app folder and any `EntityTracker.new.*`/`EntityTracker.old.*` folders;
- the Start Menu shortcut;
- the build folders older versions left under `%LOCALAPPDATA%\EntityTracker\updater`;
- with `-RemoveDockerCache`, also the `entitytracker-nuget` volume and any leftover
  `entitytracker-build-*` volumes.

It keeps `%LOCALAPPDATA%\EntityTracker` unless run with `-RemoveData`, refuses while the app is
running, and never touches the source clone. `.\scripts\Test-Uninstall.ps1` checks it against a fake
install; CI also runs it.

The app's update notification starts `Update-EntityTracker.ps1` in a visible Windows PowerShell
console after the app closes:
- It runs the installer in that same console, so the steps show live.
- After a successful install the installer reopens the app, and the console closes itself a few
  seconds later.
- After a failure the console stays open: **R** retries, and any other key exits with the install's
  exit code.
- With redirected input, as in tests, it never waits for a key.

The updater scripts (`Update-EntityTracker.ps1`, `Install-EntityTracker.ps1` and
`Install-Common.ps1`) are read from the release being installed, not from the installed app. The
app verifies the tag against origin the same way the installer does and runs that tag's
`scripts/` copies, so a fix to the updater applies on the update that ships it.
- **Fallback:** if the release cannot be read, the app runs the scripts installed with the current
  version.
- **Older apps:** apps from before this change still run their installed updater once, for the
  update to the first release that contains it.
- **Compatibility:** all installer logic lives in those three files. The updater must keep accepting
  the parameters the app passes (`-SourcePath`, `-Tag`, `-WaitForProcess`, `-UpdaterVersion`,
  `-UpdaterSource`), so already installed apps can run newer updaters.

Run `.\scripts\Test-Updater.ps1` to check, under Windows PowerShell, that the updater passes these
on, shows the installer's output and reports its exit code; CI also runs it.

The updater prints which version of the updater is running, and whether it came from the release
being installed or, after a fallback, from the current app. The installer's first output line names
the same version. Run by hand from a clone, the installer reports `git describe` for the checkout
when Git is available, for example `EntityTracker installer app-v1.5.0 (source checkout)`. CI checks
this with `.\scripts\Test-InstallerVersion.ps1`.

The ZIP includes EntityTracker's `LICENSE.txt`, the runtime dependency inventory in
`THIRD-PARTY-NOTICES.txt`, common license texts, and the upstream .NET and native graphics
third-party notices. Packaging fails if any required legal file cannot be collected.

When CI fails, inspect the first failed step:

- **Set up .NET** — confirm `global.json` selects an SDK available from Microsoft.
- **Restore** — check NuGet availability and package versions.
- **Build** — inspect compiler, analyzer, and WPF XAML diagnostics.
- **Test** — reproduce with the Release test command above; tests must not depend on local data,
  SharePoint, credentials, or execution order.
- **Build in Docker as the installer does** — inspect the failing container step and the published
  files it expects under `artifacts/publish/win-x64`.

## Run the WPF application

From the repository root:

```powershell
dotnet run --project src/EntityTracker.Wpf/EntityTracker.Wpf.csproj
```

Passing `--project` makes the WPF startup project explicit regardless of the current solution or
IDE configuration.

## Create a self-contained Windows package

From PowerShell at the repository root:

```powershell
.\scripts\Publish-Windows.ps1
```

The script publishes a Release build by default and creates:

```text
artifacts\EntityTracker-win-x64.zip
```

The ZIP is self-contained for Windows x64, so a target computer does not need a separate .NET
installation. Extract the ZIP and start `EntityTracker.Wpf.exe`; normal use requires no command
line.

To publish a Debug package explicitly:

```powershell
.\scripts\Publish-Windows.ps1 -Configuration Debug
```

The script replaces its existing publish directory and ZIP under `artifacts`. That directory is
generated output and is ignored by Git.

## Generate README screenshots

EntityTracker includes a Windows-only WPF screenshot utility for keeping the README images
repeatable. From the repository root, generate a preview set with:

```powershell
.\scripts\Generate-ReadmeScreenshots.ps1
```

The default preview is written to `artifacts\readme-screenshots`, with complete `dark` and `light`
subdirectories, and is ignored by Git. Screenshots use the sample app version `1.0.0` by default;
pass `-Version` to show another version. Full-window screenshots are always 1920 × 1080, whatever
screen or display scaling you run the tool on; the tool stops if one is not. Dialogs and page-section
close-ups keep their own size. You can choose another preview directory without replacing
unrelated files:

```powershell
.\scripts\Generate-ReadmeScreenshots.ps1 -Output C:\path\to\preview
```

Inspect every preview image before replacing the tracked README set. Once approved, run:

```powershell
.\scripts\Generate-ReadmeScreenshots.ps1 -UpdateReadme
```

The update command renders and validates the complete manifest in Dark mode and then Light mode
before replacing the files owned by the generator under `images\dark` and `images\light`;
unrelated image assets are preserved. Each open screenshot window switches to the opposite
appearance and back before capture, exercising live Light-to-Dark and Dark-to-Light transitions.
The utility adds the repository's 125-entity synthetic schema, creates two Projects and three
related Trackers, creates fixed status and 90-day history data, and captures the portfolio, Project
dashboard, an illustrative upstream Git repository card with a sample sync duration,
schemas, Convert to schema, overview, entity, progress, archive, destructive confirmation, Help, and
Settings states. It uses a new SQLite database below the
operating-system temporary directory for each appearance and never reads or changes
`%LOCALAPPDATA%\EntityTracker`. The application may remain open while the screenshots are
generated. The linked Git card is an illustrative state backed by a directory inside the
temporary screenshot workspace. Only its displayed path is replaced with a generic example during
capture; the stored path remains the temporary directory. Generation does not create or modify a
Git repository or commit.

CI restores, builds, and tests the screenshot project as part of the solution, but deliberately
does not render or replace README images. Rendering remains an explicit local review workflow.

To create synthetic development statuses and progress history in an existing database, close
EntityTracker and run:

```powershell
.\scripts\Seed-ProgressDemo.ps1 -ConfirmReset `
  -DatabasePath "$env:LOCALAPPDATA\EntityTracker\entity-tracker.db" `
  -ProjectName "Production" -TrackerName "Schema" `
  -Days 90 -Seed 42
```

The Project/Tracker pair is matched case-insensitively, so same-named Trackers in different
Projects remain unambiguous. The command replaces statuses and progress history for that Tracker
only, without a backup; names, notes, dependencies, and archive state are preserved.
Add `-DemoNotes` to also give some entities that have no notes example Internal notes and Shared
notes, so the difference shows in the app and in Project reports; existing notes are never changed.
The README screenshots and sample reports use demo notes.

## Dependencies and unresolved references

A dependency always refers to an entity by its ID, so renaming an entity never breaks the
dependencies on it. A dependency on a name that no entity has yet is stored as a dependency on a
placeholder entity with that name (lifecycle `Placeholder`). Placeholders are not shown as entities;
they appear as unresolved references. When an entity with a placeholder's name is added, it takes
the placeholder's ID, so every dependency on the name connects to it; renaming an entity to a
placeholder's name moves the placeholder's dependents to that entity. A placeholder is removed when
nothing depends on it any more, and permanently deleting an entity others still depend on turns it
back into a placeholder.

A placeholder's ID is derived from its Tracker and its name (`TrackedEntity.PlaceholderId`), so two
colleagues who refer to the same missing name create the same placeholder, and a Git merge keeps
one. When a merge meets a placeholder and a real entity with the same name, it folds the
placeholder into the entity.

## Project snapshots in Git

A linked Project is stored in its repository under `.entitytracker/`, one JSON file per document:
- the manifest and the Project;
- each developer;
- each Tracker (`tracker.json`), with one file per entity, status history event, dependency history
  entry and progress record under it;
- each schema (`schemas/<id>/schema.json`), with one file per schema entity under it;
- a Tracker made from a schema keeps its link in `tracker.json` (`schemaLink`): the schema's ID and,
  per schema entity, the linked Tracker entity and the name, group and dependencies it last took from
  the schema.

Schemas merge field by field like Trackers. A schema entity's dependencies merge as a set (an
addition on one side and a removal on the other both take effect), a dependency on an entity the
other side removed is dropped, and entities both sides added with the same name are folded into one
(`ProjectSnapshotMerger.SettleSchema`).

A Tracker's schema link merges without asking, like the Sync from source baseline: a detach on either
side wins, and a schema entity both sides pushed differently is left out of the baseline, so the next
push links it again by name and asks about any difference (`ProjectSnapshotMerger.MergeSchemaLink`).
After the merge, a link to a schema that is gone is dropped (`SettleSchemaLinks`).

A Tracker's dependency history is only ever added to, so a merge keeps every entry of both sides,
once, in time order.

`ProjectSnapshotJsonCodec` writes them; `ProjectSnapshot.CurrentFormatVersion` is the format.
- **Format 14:** adds a schema's naming style (`namingStyle` in `schema.json`: `AsWritten`,
  `PascalCase`, `CamelCase`, `SnakeCase`, `ScreamingSnakeCase` or `KebabCase`). Older formats have
  none and read as `AsWritten`; a merge treats it as one field. An older app refuses the unknown
  property, so a format 14 Project needs this version or later. The SQLite schema is version 30
  (`schemas.naming_style`, `AsWritten` for existing schemas).
- **Format 13:** adds a Tracker's dependency history: `trackers/<id>/dependency-history/<id>.json`, one
  file per entry. Each entry is a dependency added or removed, an entity's lifecycle state (active,
  archived or placeholder) or an entity leaving the Tracker, at a UTC time, marked as a baseline when
  it records how things already were. An older app would drop it, so a format 13 Project needs this
  version or later. The SQLite schema is version 29 (`entity_dependency_history`, with revision
  triggers); the migration gives every Tracker a baseline of its dependencies and entities as they are.
- **Format 12:** adds a Tracker's schema link (`schemaLink` in `tracker.json`). An older app refuses
  the unknown property, so a format 12 Project needs this version or later. The SQLite schema is
  version 28 (`tracker_schemas`, `tracker_schema_entities` and `tracker_schema_dependencies`, with
  revision triggers).
- **Format 11:** adds the Project's schemas: `schemas/<id>/schema.json` (name, lifecycle and
  timestamps) and `schemas/<id>/entities/<id>.json` (name, group and the IDs of the entities it depends
  on). An older app would drop them, so a format 11 Project needs this version or later. The SQLite
  schema is version 27 (`schemas`, `schema_entities` and `schema_entity_dependencies`, with revision
  triggers).
- **Format 10:** a Sync from source baseline keeps each entity's ID (`id`), and for a copy's entity
  that kept another name, the source name it is paired with (`sourceName`), so a rename is recognised.
  An older app refuses the unknown properties, so a format 10 Project needs this version or later.
  The SQLite schema is version 26 (`entity_id` and `source_name` on the baseline entities; existing
  baselines get the IDs of the entities that have their names).
- **Format 9:** adds an entity's optional due date (`dueDate`, `yyyy-MM-dd`, left out when there is
  none), also in a Sync from source baseline. An older app would drop it, so a format 9 Project needs
  this version or later. The SQLite schema is version 25 (`due_date` columns).
- **Format 8:** adds the development status `NotRelevant`. An older app doesn't know it, so a
  format 8 Project needs this version or later: that release was a major one.
- **Format 7:**
  - files are indented JSON with `\n` line breaks, so a change shows up in a Git diff as the lines
    that changed;
  - a Tracker's Sync from source baseline is nested JSON in `tracker.json` (`syncBaseline`).
    Formats up to 6 kept it as one escaped JSON string (`syncBaselineJson`), which is still read.
- **Line endings:** Git for Windows usually checks text files out with `\r\n` (`core.autocrlf`).
  `SystemGitTransport` therefore hands out every file with `\n`. Comparing them byte for byte
  with what the app writes would otherwise see every file as changed. This loses nothing, because
  the JSON writer escapes line breaks inside values.
- **Read from Git, once per sync:** a sync looks at the checkout several times. `git status` says each
  time whether it is clean, without opening the files, so `SystemGitTransport.InspectAsync` reads the
  content of HEAD with one `git cat-file --batch` and keeps it by object ID until the sync releases its
  lock. Opening each file instead took minutes for 16,000 files on a PC that scans every file it opens.
  Only a file Git was told not to check (`assume-unchanged`, `skip-worktree`) is read from disk.
- **Size limits:** a snapshot can have 100,000 files and 512 MB. Versions up to 12.1.0 refuse more than
  20,000 files, so everyone needs a later version before a Project grows past that.
- **Formats 1–5:** they are read into the snapshot's Legacy fields and converted by
  `ProjectSnapshotUpgrade` (`ProjectSnapshot.FirstCurrentModelFormatVersion` is 6). A newer format
  that only changes the layout, like 7, needs no conversion.

**Git never merges the content of these files.** A sync fast-forwards (`merge --ff-only`) when only
one side moved on. When both did, it reads the common base, the local and the remote snapshot,
merges them field by field (`ProjectSnapshotMerger`) and writes the merge commit itself
(`write-tree`, `commit-tree`, `update-ref`):
- **The common base starts from the last synced commit, not from HEAD:** it is the merge base of
  `ProjectSyncLink.LastCommonCommit` and the remote. The checkout can be ahead of SQLite, when a sync
  stopped after its fast-forward or someone ran `git pull`. From HEAD, everything SQLite hadn't
  received yet would look locally deleted.
- **Only synced objects can be deleted:** if a merge would still delete a Tracker, entity or developer
  that wasn't in the last synced snapshot, sync stops before asking for approval and changes nothing.
- **Large deletions need more than a click:** `OutboundDeletions.IsLarge` is true for more than 20
  entities, or for at least 5 that are more than 10% of the Project's. The approval dialog then asks for
  the number of entities to be typed.
- **Real conflicts go to the user:** only fields both sides changed differently become conflicts,
  for the **Review Project merge** dialog.
- **The baseline is merged automatically:** it is bookkeeping of the last Sync from source, never
  asked about. An entity both sides changed differently is left out of it, so the next Sync from
  source asks about that entity again rather than possibly hiding a difference.
- **A manual merge or rebase stops sync:** if someone ran `git merge` or `git rebase` by hand and
  left it unfinished, sync stops and says to abort it (`git merge --abort` / `git rebase --abort`).
- **Other files changed:** if files outside `.entitytracker` changed on both sides, sync stops and
  asks for command-line Git.

## Settings and current storage behavior

The **Settings** destination controls System, Light, or Dark appearance. The local
settings file also remembers the last valid active Project/Tracker context. SQLite remains the only
active provider; the application does not expose a remote connection or synchronization control.

Settings version 4 stores only appearance and active Project/Tracker context. Versions 1–3 are
read without modification; retired provider and SharePoint fields are ignored, and the next
legitimate settings save atomically writes version 4 without those fields.

## Local application data

EntityTracker stores runtime data for the current Windows user under:

```text
%LOCALAPPDATA%\EntityTracker\
```

The active files and directories are:

```text
entity-tracker.db    SQLite database
git-sync-links.v1.json  local Project-to-repository associations (when used)
settings.json        optional local appearance and last active Project/Tracker context
backups\             automatic SQLite backups
logs\                daily application logs
```

Name columns use the `ENTITY_NAME` collation, which the app registers on every connection. Other
SQLite tools can read the database, but writing to tables with names needs that collation (for
example `EntityNameCollation.Register` on a `Microsoft.Data.Sqlite` connection).

Running from source and running a published ZIP use the same Local Application Data database for
the same Windows user. They therefore show the same tracked data, and the same Git sync links,
unless one process runs under a different user profile or with its own data folder (below).

If the Local Application Data database does not exist and an older `entity-tracker.db` is beside
the executable, EntityTracker copies that legacy database into the local-data folder once. Later
launches always use the local-data copy.

### Testing a build with its own data folder

Set the environment variable `ENTITYTRACKER_DATA_DIR` to a folder, and EntityTracker uses that
folder instead of `%LOCALAPPDATA%\EntityTracker` for everything above: the database, settings,
backups, logs and Git sync links. It doesn't copy a legacy database from beside the executable. An
unset or blank variable changes nothing. The single-instance lock belongs to the data folder, so the
test build can run beside the installed app. The window title then reads **EntityTracker (test
data)**, **Settings › About** shows the test data folder, and the log's start says so.

To try a new build against a copy of production data:

1. Close EntityTracker.
2. Copy `%LOCALAPPDATA%\EntityTracker\entity-tracker.db` into an empty folder. Don't copy
   `git-sync-links.v1.json`, so no Project in the copy is linked to Git.
3. Start the test build with the variable set to that folder, for example:

   ```powershell
   $env:ENTITYTRACKER_DATA_DIR = "$env:USERPROFILE\EntityTracker-test"
   dotnet run --project src/EntityTracker.Wpf/EntityTracker.Wpf.csproj
   ```

   The variable lasts for that PowerShell window only; the installed app, started from the Start
   menu, keeps its usual data.

> [!WARNING]
> - A build with a newer database schema migrates any database it opens. If it opens the production
>   database, the installed app then refuses it ("newer than the supported version"). Always point a
>   test build at a copy.
> - Syncing a linked Project from a build with a newer Git snapshot format pushes that format, and
>   colleagues' apps refuse the Project until they update.
> - Never link the test copy to the shared repository.

See also [Test a new build on a copy of your data](operations/RECOVERY.md#test-a-new-build-on-a-copy-of-your-data).

EntityTracker retains the newest 14 daily logs and 14 automatic daily/pre-migration backups. Read
the [recovery guide](operations/RECOVERY.md) before replacing, restoring, or resetting application
data.

## Logging

### Where the logs are

EntityTracker writes one log file per day to `%LOCALAPPDATA%\EntityTracker\logs\entity-tracker-YYYYMMDD.log`
and keeps the newest 14. **Settings › About › Logs** shows the folder and has an **Open log folder**
button.

Each line looks like this:

```text
2026-10-13T07:41:07.1234567+00:00 [Information] (12) EntityTracker.Application.GitSync.ProjectGitSyncService [Sync 3f9a1c]: Sync finished in 812 ms: UpToDate, ...
```

The parts are:
- time, in UTC;
- level;
- managed thread id;
- category (the class that logged);
- the scopes the line was logged in;
- the message;
- for a failure, the whole exception on the lines below.

Every Git sync operation (Link, Import, Sync, Auto-sync, Unlink) runs in its own scope, such as
`Sync 3f9a1c`. Its Git commands, phases, conflicts and result all carry that scope.

### Levels

| Level | Used for |
|---|---|
| Critical | A crash: an unhandled exception that ends the app. |
| Error | Something failed and was handled, for example by telling the user. Logged with the exception. |
| Warning | An expected, recoverable failure, such as an unreadable settings file that falls back to defaults or a refused push that is retried. Also logged with the exception. |
| Information | What the app did: start and stop, each Git operation and its phases, Git commands that change something (fetch, push, commit, merge and the plumbing behind them), and cancellations the user asked for. |
| Debug | Detail for troubleshooting: read-only Git commands, lock waits, retries, and searches a newer search replaced. |

**Detailed logging:** by default the log holds Information and above. **Settings › About › Detailed
logging (for troubleshooting)** adds Debug, takes effect immediately and is kept in `settings.json`.
The first line of each start says whether it is on ("detailed logging on (Debug)"), and turning it on
or off logs a line too, so a log shows which parts were written with detail.

**Override:** set the environment variable `ENTITYTRACKER_LOG_LEVEL` (`Trace`, `Debug`,
`Information`, `Warning`, `Error` or `Critical`) to override the setting, for example in a support
session. The About page says when an override is active, and so does the start line ("log level
Trace, set by ENTITYTRACKER_LOG_LEVEL").

**Update checks:** a check logs what it decided (installed and newest version, and whether an update
is required, offered or not needed) whenever that changes, and a failed check logs Git's message. A
required update says why: a newer major version, or which release is marked required. Required
markers without their release are named as ignored.
Detailed logging adds each check's Git command with its exit code and time. Closing and updating log
whether they synced first, and an update logs where it was started from.

### Rules for code

- **Every caught exception is logged.** A `catch` block either:
  - logs, with the exception (Error, or Warning for an expected recoverable case);
  - or passes the exception on with `throw` (rethrow, or translate it and keep the original as the
    inner exception). The place that finally handles it logs it once.
  - Cancellation is not an error: it logs one Information line (Debug when a newer request or app
    shutdown caused it).
  - The only exception is the log itself, which can't log its own failure. Such a block says why with
    a `// Not logged: <reason>` comment.

  `LoggingCoverageTests` parses every `catch` block in `src` and fails on one that does none of
  these.
- **Handled Git sync failures:** a UI catch that shows such a failure to the user calls
  `logger.LogHandled(exception, ...)`. The sync operation has already logged the failure in full, so
  this writes only a line that points back to it. A failure that wasn't logged yet is logged in full.
- **Message templates, never interpolation:**
  - use `LogError(exception, "Sync of Project {ProjectId} failed.", id)`, not `$"..."`;
  - name what was being done and the IDs involved.
- **No user content:** never log notes, Filter active, comments or other text users wrote. Merge
  conflicts are logged by field path only, never by value.
- **Secrets:** Git's error output can contain remote URLs with credentials. It is never shown in the
  UI. `SystemGitTransport` logs it (the first 4 KB) only after `LogRedaction.Redact`, which removes
  credentials in URLs, token and password query values, and `Authorization`/`Bearer` values. Pass
  anything that could contain a URL through `LogRedaction` too.
- **Getting a logger:**
  - classes the service container creates take an `ILogger<T>?` constructor parameter that defaults
    to `NullLogger<T>.Instance`;
  - views and other classes it doesn't create use
    `private static readonly ILogger Logger = AppLogging.CreateLogger<T>();`.

## Repository structure

```text
src/       production projects
tests/     automated test projects
tools/     local development utilities
scripts/   publishing and development scripts
docs/      architecture, operations, contracts, and milestones
images/    README screenshots
```

See the [architecture rules](architecture/ARCHITECTURE.md) before changing project references or
moving business behavior between layers.
