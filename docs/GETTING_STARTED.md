# Getting Started

This guide walks you through cloning, building, and running EntityTracker for the first time.

## Prerequisites

To install and use EntityTracker:

- Windows 10 (version 2004 or later) or Windows 11
- Git
- [Docker Desktop](https://www.docker.com/products/docker-desktop/) or
  [Rancher Desktop](https://rancherdesktop.io/) with the Docker engine (dockerd/moby) and Linux
  containers, running when you install or update
- Network access to `mcr.microsoft.com` and `nuget.org` (for the .NET SDK image and packages), and
  to the app's GitHub repository

You don't need .NET to install or use EntityTracker: the installer fetches and builds the app inside
Docker containers.

To work on the code, you also need the [.NET SDK 10.0.405](https://dotnet.microsoft.com/download/dotnet/10.0)
(pinned by `global.json`). Verify your SDK version:

```powershell
dotnet --version
# Should output: 10.0.4xx
```

## Install for everyday use

```powershell
git clone https://github.com/Tosuma/EntityTracker.git
cd EntityTracker
.\scripts\Install-EntityTracker.ps1
```

The script installs the newest approved `app-vX.Y.Z` release at
`%LOCALAPPDATA%\Programs\EntityTracker`, creates a **Start Menu** shortcut, and opens it. Keep the
source clone: the installer reads its origin to find releases, and the app uses it to check for
updates.

Everything runs in Docker and reports to the terminal in five numbered steps:

1. **Checking Docker:** Docker must be running with Linux containers.
2. **Fetching:** a .NET SDK container reads the release tags from the clone's origin, fetches the
   release, and checks it is exactly the tag origin lists. It reads the repository without
   credentials (an SSH origin is read over HTTPS), so it must allow anonymous read access.
3. **Building:** the .NET SDK container the release pins (`mcr.microsoft.com/dotnet/sdk`) builds it.
   The first install downloads that image (about 1 GB); later updates reuse it and keep NuGet
   packages in the Docker volume `entitytracker-nuget`.
4. **Saving:** a container copies the build next to the install folder.
5. **Installing:** Windows swaps the new version in, updates the shortcut and opens the app.

The release's source and build live in a temporary Docker volume that is removed afterwards. If the
install or an update says Docker is not running, start Docker Desktop or Rancher Desktop and try
again. Docker must use Linux containers and be allowed to share your user folder (both are the
defaults).

The app checks for new releases at startup, every 15 minutes, and before each Project Git sync.
A new minor or patch release is offered: choose **Update** in its notification or in **Settings ›
About** whenever it suits you; until then the Settings item shows a dot, and everything keeps
working. A new major release, or a release marked required (for example a security fix), is
required: Project Git sync pauses until you update. Finish any open
edit and choose **Close and update**. A terminal window
shows the same five steps, reopens the app when complete, and closes itself after a few seconds. If
the update fails, it stays open with the error: press **R** to retry or any other key to exit; the
older app remains blocked. If the release check is unavailable, local work continues but Project Git
sync pauses until a check succeeds; the notice says what EntityTracker could not reach and why.

If restore fails with `NU1100` errors, check network access to NuGet, then clear the package cache
and retry:

```powershell
docker volume rm entitytracker-nuget
.\scripts\Install-EntityTracker.ps1
```

If an installed app closes for an update but does not reopen, close any update terminal and run the
installer from an up-to-date source checkout in an open PowerShell terminal:

```powershell
git switch main
git pull --ff-only
.\scripts\Install-EntityTracker.ps1
```

This installs the newest approved release using the checkout's installer script. The application
database remains under `%LOCALAPPDATA%\EntityTracker`; reinstalling does not replace it. In
particular, `app-v1.0.0` bundled an installer that could wait for a hidden prompt during an in-app
update, so use this manual path to move from `app-v1.0.0` to `app-v1.0.1` or later.
The installer retries the folder move for a few seconds while the folder is briefly in use.
If Windows still reports that the install folder is in use after closing EntityTracker and the
updater, restart the computer and rerun the installer before opening the app.

## Uninstall

Exit EntityTracker (right-click its icon in the notification area and choose **Exit**), then run from
your clone:

```powershell
.\scripts\Uninstall-EntityTracker.ps1
```

It asks before removing the app from `%LOCALAPPDATA%\Programs\EntityTracker`, the **Start Menu**
shortcut, and any temporary build folders an older version's update left. Your data stays in
`%LOCALAPPDATA%\EntityTracker`, so installing again picks up your Projects and settings. The
source clone is not changed.

- `-RemoveData` also deletes your data: every Project and Tracker on this computer, with settings,
  backups and logs. It asks again first. Projects linked to a Git repository can be imported again
  from it; anything else is gone.
- `-RemoveDockerCache` also deletes the Docker volume `entitytracker-nuget` that speeds up builds,
  and any build volume an interrupted install left. The .NET SDK images stay in Docker, since
  other tools may use them.
- `-Force` skips the questions.

## Run from source for development

```powershell
dotnet run --project src/EntityTracker.Wpf/EntityTracker.Wpf.csproj
```

Source runs do not enforce installed-app updates. They share the same per-user data with the
installed app, so exit one before opening the other: closing the window only hides it in the
notification area, so use **Exit** in the icon's menu.

## First steps

1. **Create a Project** — On the Portfolio, click **New project** and give it a name.
2. **Create a Tracker** — Open the Project dashboard and create a Tracker (e.g. "Core").
3. **Add entities** — On the Tracker's Overview or Dependency graph, choose **New entity** (Ctrl+N)
   and add each entity with the entities it depends on; **Create and add another** keeps the form
   open for the next one. A dependency on a name that is not an entity yet is kept as an unresolved reference
   and connects by itself when you add that entity.
4. **Track progress** — Open the Tracker overview, select entities, and update their
   development status. Use filters and search to find work items.
5. **Share a report** — On the Project dashboard, open **Project report**, choose the Trackers and
   who it is for, and export one offline web page with status distribution, implementation
   history, blocker trends, the dependency graph and every entity.

### Assign developers

Choose **You in this Project** in Settings to identify your local Developer for the selected
Project. The choice stays on this installation; you can change or clear it at any time. Use
**Assign me** in active entity details to assign immediately, or in the entity editor to stage
the assignment until **Save changes**. The action opens guidance to Settings when no available
Developer is selected. Other current Developers remain assigned.

Open an entity or create a new one, then search the Project developer picker and select one or
more available developers. Create new developers from the Project Developers page. Use **Edit** in
an active entity's details pane to open its editor. Entity details show all current assignments
and up to three timeline entries; **View full history** opens the
complete timeline in the details pane, and **Back** returns to the summary. Current assignments
appear newest first, followed by past assignments ordered by when they ended, newest first.
Removing a developer ends their current period; assigning them again starts a new one. Retiring a
developer from the Project dashboard ends all their open assignments, including on archived
entities. The active and archived overviews show each current Developer separately. Use the
**Responsible dev** column filter to find one or more Developers or **(Blank)** for unassigned
entities. All overview column filters start with no checked values, which shows all rows. Check
the values you want and choose **Apply**; **Clear** unchecks them and keeps the menu open.
Ordinary search includes current Developer initials and display names by default; turn off
**Search responsible names** in Settings to search entity names only.

### Turn a copied tracker's source into a schema

Copy tracker and Sync from source are replaced by schemas. If a tracker has been the source of copies,
choose **Convert to schema…** in its card's **…** menu on the Project dashboard. The dialog lists what
happens: a schema is made from the tracker's active entities, the tracker goes to the recycle bin, and
its copies are linked to the schema with their progress kept. Then open **Schemas**, open the new schema
and choose **Push to trackers** to bring the copies in line, deciding where a copy changed the same thing.

## Where data lives

All application data is stored per-user under:

```
%LOCALAPPDATA%\EntityTracker\
```

This includes the SQLite database, settings, backups, and logs. The installed app lives separately
under `%LOCALAPPDATA%\Programs\EntityTracker`. Updating it does not replace the database or your
user-managed Project repositories. Startup applies database migrations after making a backup.

## Run tests

```powershell
dotnet test EntityTracker.slnx --no-build --no-restore
```

## Troubleshooting

| Symptom | Fix |
| --- | --- |
| `NU1100` restore errors | `dotnet nuget locals all --clear` then restore again |
| `global.json` SDK not found | Install the exact SDK version from the [.NET download page](https://dotnet.microsoft.com/download/dotnet/10.0) |
| Build fails on WPF projects | Confirm you are on Windows; WPF is not supported on other platforms |
| Application opens but shows no data | Data is per-user; check `%LOCALAPPDATA%\EntityTracker\entity-tracker.db` exists |
| Installer reports no approved release | Ask the developer to publish the first `app-vX.Y.Z` tag |
| Update fails | Read the error in the update terminal; start Docker or restore network access, then press **R** to retry |
| App closes for an update but does not reopen | Run the installer from the updated source checkout as shown above |
| Local work opens but Project sync is paused | The notification says why the update check failed (sign-in, network, an untrusted folder, or a missing source clone) and what to do; the log has Git's message. Fix it, then select **Retry check** |

## Further reading

- [Development, build, and run guide](DEVELOPMENT.md) — full reference for publishing, CI,
  screenshots, and how dependencies and unresolved references are stored.
- [Architecture rules](architecture/ARCHITECTURE.md) — layering and dependency constraints.
- [Recovery guide](operations/RECOVERY.md) — backup, restore, and data recovery procedures.
