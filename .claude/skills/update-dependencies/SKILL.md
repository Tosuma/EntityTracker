---
name: update-dependencies
description: Check that EntityTracker's dependencies are current and update them. Covers the .NET SDK and runtime (global.json, the installer's Docker image and every other pin), all NuGet packages in src, tests and tools (vulnerable ones first, versions kept alike across projects, THIRD-PARTY-NOTICES.txt kept in step) and the pinned GitHub Actions in CI. Applies stable patch and minor updates; lists new majors for the user to choose, and warns when the .NET major or a package major in use is deprecated or nearing the end of its support. Shows what is outdated and an issue draft for approval, then branches, updates, verifies and opens a pull request with green CI. Never merges or releases. Use for "update the packages", "update dependencies", "are we on the latest .NET?" and "check for outdated or vulnerable packages".
---

# Update dependencies: .NET SDK, NuGet packages and CI actions

Goal: every dependency on its newest stable version within its current major, in one focused pull
request with green CI. Read `AGENTS.md` first; its rule on merging and releasing applies throughout.
This skill follows `deliver-change` for the issue, branch, verification, pull request and CI; the
steps below say only what is particular to dependencies.

On Windows, put `gh` on `PATH` first (see `AGENTS.md`).

## 1. Check what is outdated

Collect everything first; change nothing yet. Only **stable** releases count: no previews, release
candidates or nightly builds.

### .NET SDK and runtime

1. The current pin is `global.json` (`sdk.version`). Its major (for example `10.0`) is the channel.
2. Read Microsoft's release metadata for the channel:
   `https://builds.dotnet.microsoft.com/dotnet/release-metadata/<major>.0/releases.json`. Take
   `latest-sdk` and `latest-runtime`, and the newest release's `security` flag and CVE list
   (`cve-list`). Use the feature band in use (`10.0.4xx`) unless a newer band is the only one with
   the fixes; then say so.
3. Check that the SDK image exists, because the installer builds with it:
   `https://mcr.microsoft.com/v2/dotnet/sdk/manifests/<version>` must answer 200 (a HEAD request
   with `Accept: application/vnd.docker.distribution.manifest.list.v2+json`).
4. Check how long the current major is supported:
   `https://builds.dotnet.microsoft.com/dotnet/release-metadata/releases-index.json` gives each
   channel's `release-type` (`lts` or `sts`), `support-phase` and `eol-date`. A newer **major** .NET
   (for example .NET 11 while on 10) is never applied without the user's choice; see step 2,
   "Majors going out of support".

### NuGet packages

```powershell
dotnet restore EntityTracker.slnx
dotnet list EntityTracker.slnx package --vulnerable --include-transitive
dotnet list EntityTracker.slnx package --deprecated
dotnet list EntityTracker.slnx package --outdated
dotnet list EntityTracker.slnx package --outdated --highest-minor
```

- `--highest-minor` gives the newest version within each package's major: that is the target.
  Plain `--outdated` shows whether a newer major also exists.
- The packages that ship with the .NET runtime (`Microsoft.Data.Sqlite`, `Microsoft.Extensions.*`)
  follow the runtime: move them to the runtime version found above, not past it.
- For each package where a newer major exists, check whether the major in use is still maintained:
  it's marked deprecated (`--deprecated`), the package's repository or support policy says it's out
  of support, a vulnerability is fixed only in a newer major, or the newer major has had releases for
  a year while the one in use had none. Record which signal you found.
- A vulnerable **transitive** package is fixed by updating the package that brings it in; only when
  that isn't possible, add a direct reference at the fixed version, and say why in a comment.
- Test-only packages (`xunit`, `Microsoft.NET.Test.Sdk`, `coverlet.collector`, `Jint`,
  `Microsoft.CodeAnalysis.CSharp`, …) are updated by the same rules; they never reach installed apps.

### GitHub Actions

Every `uses:` in `.github/workflows/*.yml` is pinned to a full commit SHA with a version comment
(`actions/checkout@<sha> # v6.0.2`). For each action:

```bash
gh api "repos/<owner>/<repo>/releases?per_page=100" \
  --jq '.[] | select(.draft or .prerelease | not) | .tag_name'  # stable releases, newest first
gh api repos/<owner>/<repo>/commits/<tag> --jq .sha            # the commit a tag points to
```

The target is the newest release within the pinned major. `releases/latest` can already be a new
major (in December 2026 it was `v7` for `actions/checkout`, pinned at `v6`), so pick from the list.
A newer major is reported like any other. Never pin a tag or branch name instead of a SHA.

## 2. Report, and get the issue approved

- **Nothing outdated, and no major going out of support:** say so, with the versions and support
  dates you checked, and stop. No issue, branch or pull
  request.
- **Otherwise:** show the user a table with one row per dependency: current version, target, and
  whether it's a patch, minor or major update, and whether it fixes a security issue (a CVE, a
  vulnerable package, or a .NET release marked `security`). List new majors separately, with what
  they would change (breaking changes, support dates), and **ask** which, if any, to include. Don't
  include a major unless the user chooses it.
- **Majors going out of support.** Staying on a major is only safe while it still gets security fixes.
  Put these at the top of the report, as a recommendation to move to the newer major:
  - the .NET major in use has `support-phase` `eol`, or its `eol-date` is less than six months away;
    name the date and the newest LTS to move to;
  - a package's major in use is deprecated or no longer maintained (step 1), or has a vulnerability
    fixed only in a newer major.
  Say what the move would involve (breaking changes, and for .NET the `TargetFramework` of every
  project, the SDK pins and the CI and installer images). Still let the user choose. A chosen major
  gets its own issue and pull request, separate from the patch and minor updates, so those aren't
  held up by a migration; follow `deliver-change` for it, including tests and screenshots for what
  changes.
- Then draft the issue as `deliver-change` does (Problem, Scope, Acceptance criteria, label
  `enhancement`), show it, and **wait for approval** before creating it.

## 3. Update

Branch from an up-to-date `main` as `<issue#>-<short-slug>` (for example `280-dotnet-10-0-17`).

### Every place that pins the .NET SDK

Change all of them to the same version:

- `global.json` (`sdk.version`); CI's `actions/setup-dotnet` reads it;
- `scripts/Install-Common.ps1` (`FetchSdkVersion`): the installer's fetch image;
  `Test-DockerInstall.ps1` fails until it matches `global.json`;
- `scripts/Test-DockerInstall.ps1` (the expected version and the `sdk` image);
- `docs/DEVELOPMENT.md` and `docs/GETTING_STARTED.md`, where they name the version.

Then search for the old version, so a pin added since this list was written isn't missed:

```powershell
git grep -n "<old SDK version>"
```

Update every hit, or say why it stays (for example, history in a changelog). If you find a new pin,
add it to the list above in this skill (in `.agents/skills/`, then sync).

### NuGet packages

- Edit the `Version` of each `PackageReference`. The repository has no central package management,
  so the same package appears in several projects (`git grep -n 'Include="<package>"' -- '*.csproj'`):
  keep **every** project on the same version.
- `dotnet restore` must not report downgrades (NU1605) or new warnings.

### THIRD-PARTY-NOTICES.txt

It lists every third-party package that ships in the app, with its version, and is packaged with every
release. After changing packages, compare it with what the app really ships:

```powershell
dotnet list src/EntityTracker.Wpf/EntityTracker.Wpf.csproj package --include-transitive
```

- Change each listed version to the resolved one.
- A shipped package that isn't listed gets an entry in the same form (copyright, licence, source),
  taken from the package's own licence and repository. Its licence text must be in `licenses/`
  (MIT and Apache-2.0 are there); for another licence, add the text there and to the list of legal
  files in `scripts/Publish-Windows.ps1`, which fails packaging when one is missing.
- A listed package that no longer ships is removed.
- Packages only for other platforms (`*.NativeAssets.macOS`) don't ship in the Windows package; leave
  them out.

### GitHub Actions

Replace the SHA and the version comment together, in every workflow that uses the action.

## 4. Verify

- Run `scripts/Test-DockerInstall.ps1` when the SDK changed (PowerShell; it needs Docker).
- Run the three required commands from `AGENTS.md`, in the background, and read the summary lines.
  An update can bring new analyzer warnings: compare the build's warnings with `main`'s, and fix new
  ones, or say why they stay.
- For a package with user-visible output (charts, Excel export, reports), check that output by hand or
  with the README screenshot tool, as `deliver-change` describes; regenerate screenshots only if they
  changed.

## 5. The pull request

Open it as `deliver-change` does. The body adds:

- the table from step 2, with links to the release notes;
- the majors that were left out, and why;
- **security:** when an update fixes a security issue, name the CVEs or advisories, and recommend that
  the release containing this change be marked **required** (`docs/DEVELOPMENT.md`, "Is the release
  required?"). That is a recommendation for whoever releases. It gives no permission to merge, tag,
  release or mark anything.

Wait for green CI on the current head, as `deliver-change` step 6 says.

## 6. Stop

Report the issue, the pull request and its CI, what was updated, the majors left out, and any security
fixes. **Do not merge or release.** Hand over to `merge-and-release` only if the user asked for that.
