<#
.SYNOPSIS
Copies the agent skills from .agents/skills to .claude/skills.

.DESCRIPTION
The skills are edited in .agents/skills, where Codex reads them. Claude Code reads .claude/skills, which is a
tracked copy rather than a symlink, so every clone has working skills without Windows symlink support. Run
this after changing a skill and commit both folders; a test fails while they differ.
#>
[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'
$repositoryRoot = Split-Path -Parent $PSScriptRoot
$source = Join-Path $repositoryRoot '.agents\skills'
$target = Join-Path $repositoryRoot '.claude\skills'

if (-not (Test-Path -LiteralPath $source -PathType Container)) {
    throw "No skills folder at $source."
}

# A copy, not a merge: a skill or file removed from .agents/skills disappears from .claude/skills too.
if (Test-Path -LiteralPath $target) {
    Remove-Item -LiteralPath $target -Recurse -Force
}

Copy-Item -LiteralPath $source -Destination $target -Recurse
$count = @(Get-ChildItem -LiteralPath $target -Recurse -File).Count
Write-Host "Copied $count skill files from .agents/skills to .claude/skills."
