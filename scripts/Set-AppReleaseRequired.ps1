<#
.SYNOPSIS
Marks an already published EntityTracker release as required.

.DESCRIPTION
Pushes the lightweight tag app-required-vX.Y.Z on the commit of the release tag app-vX.Y.Z. Installed apps
below that release then must update before they continue working or sync Projects, and the update installs
the newest release. Use it for a problem found after a release shipped, such as a security fix; see
docs/DEVELOPMENT.md, "Is the release required?". It never moves or replaces a tag. Apps released before
required releases existed ignore the marker and only offer the update.
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)]
    [ValidatePattern('^app-v(0|[1-9]\d*)\.(0|[1-9]\d*)\.(0|[1-9]\d*)$')]
    [string]$Tag
)

$ErrorActionPreference = 'Stop'
$repositoryRoot = Split-Path -Parent $PSScriptRoot

function Invoke-Git {
    param([string[]]$Arguments)
    $result = & git -C $repositoryRoot @Arguments
    if ($LASTEXITCODE -ne 0) {
        throw "git $($Arguments -join ' ') failed with exit code $LASTEXITCODE."
    }
    return $result
}

$marker = 'app-required-v' + $Tag.Substring('app-v'.Length)
$remoteRefs = @(Invoke-Git -Arguments @('ls-remote', '--refs', '--tags', 'origin', "refs/tags/$Tag", "refs/tags/$marker"))
$release = @($remoteRefs | Where-Object { $_ -match "^[0-9a-fA-F]{40}\s+refs/tags/$([regex]::Escape($Tag))$" })
if ($release.Count -ne 1) {
    throw "$Tag is not published on origin. Only a published release can be marked required."
}
if ($remoteRefs | Where-Object { $_ -match "\srefs/tags/$([regex]::Escape($marker))$" }) {
    throw "$Tag is already marked required ($marker exists on origin)."
}
& git -C $repositoryRoot show-ref --verify --quiet "refs/tags/$marker"
if ($LASTEXITCODE -eq 0) {
    throw "A local $marker tag already exists. Inspect it before retrying the push."
}

# The release tag is fetched without force, so a local tag that differs from origin's is never replaced.
$releaseObject = ($release[0] -split '\s+')[0]
Invoke-Git -Arguments @('fetch', '--no-tags', 'origin', "refs/tags/${Tag}:refs/tags/${Tag}") | Out-Null
$localObject = Invoke-Git -Arguments @('rev-parse', "refs/tags/$Tag")
if ($localObject -ne $releaseObject) {
    throw "The local $Tag tag differs from origin's. Inspect it before marking the release required."
}
$commit = Invoke-Git -Arguments @('rev-parse', "refs/tags/$Tag^{commit}")

Write-Host "Marking $Tag required: $marker on $commit"
Invoke-Git -Arguments @('tag', $marker, $commit) | Out-Null
try {
    Invoke-Git -Arguments @('push', 'origin', "refs/tags/${marker}:refs/tags/${marker}") | Out-Null
} catch {
    throw "Could not push $marker. The local tag remains. Inspect the failure, then retry with: git push origin refs/tags/${marker}:refs/tags/${marker}`n$($_.Exception.Message)"
}

Write-Host "Marked $Tag required. Installed apps below it must update before they continue."
