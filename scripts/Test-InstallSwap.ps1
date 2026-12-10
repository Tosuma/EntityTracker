[CmdletBinding()]
param()

. (Join-Path $PSScriptRoot 'Install-Common.ps1')
$testParent = [IO.Path]::GetFullPath([IO.Path]::GetTempPath()).TrimEnd('\', '/')
$testRoot = Join-Path $testParent ('EntityTracker-install-swap-' + [guid]::NewGuid().ToString('N'))
$current = Join-Path $testRoot 'EntityTracker'
$staged = Join-Path $testRoot 'EntityTracker.new'
$previous = Join-Path $testRoot 'EntityTracker.old'

function Assert-Content {
    param([string]$Path, [string]$Expected)
    if (-not (Test-Path -LiteralPath $Path -PathType Leaf) -or
        (Get-Content -LiteralPath $Path -Raw).Trim() -ne $Expected) {
        throw "Expected $Path to contain '$Expected'."
    }
}

function Lock-File {
    param([string]$Path)
    return [IO.File]::Open($Path, [IO.FileMode]::Open, [IO.FileAccess]::Read, [IO.FileShare]::None)
}

# Disposes the lock on another thread after a delay, while the swap is retrying on this one.
function Start-DelayedRelease {
    param([IO.FileStream]$Lock, [int]$DelayMilliseconds)
    $releaser = [powershell]::Create().AddScript({
            param($lock, $delay)
            Start-Sleep -Milliseconds $delay
            $lock.Dispose()
        }).AddArgument($Lock).AddArgument($DelayMilliseconds)
    return [pscustomobject]@{ PowerShell = $releaser; Handle = $releaser.BeginInvoke() }
}

function Wait-Release {
    param($Release)
    $Release.PowerShell.EndInvoke($Release.Handle) | Out-Null
    $Release.PowerShell.Dispose()
}

function Reset-Staged {
    New-Item -ItemType Directory -Path $staged | Out-Null
    Set-Content -LiteralPath (Join-Path $staged 'version.txt') -Value 'new'
}

$fastRetries = @{ MoveAttempts = 3; MoveRetryDelayMilliseconds = 50 }
$patientRetries = @{ MoveAttempts = 40; MoveRetryDelayMilliseconds = 100 }

try {
    New-Item -ItemType Directory -Path $current, $staged -Force | Out-Null
    Set-Content -LiteralPath (Join-Path $current 'version.txt') -Value 'old'
    Set-Content -LiteralPath (Join-Path $staged 'version.txt') -Value 'new'

    # A lock that never clears fails after the last retry and leaves both folders as they were.
    $lock = Lock-File (Join-Path $current 'version.txt')
    try {
        try {
            Invoke-InstallSwap $testRoot $current $staged $previous {} @fastRetries
            throw 'The locked install unexpectedly moved.'
        }
        catch {
            if ($_.Exception.Message -notlike '*install folder is in use*') { throw }
        }
    }
    finally { $lock.Dispose() }
    Assert-Content (Join-Path $current 'version.txt') 'old'
    Assert-Content (Join-Path $staged 'version.txt') 'new'
    if (Test-Path -LiteralPath $previous) { throw 'The failed swap left a previous-install folder.' }

    try {
        Invoke-InstallSwap $testRoot $current $staged $previous { throw 'Activation failed' } @fastRetries
        throw 'The failing activation unexpectedly succeeded.'
    }
    catch {
        if ($_.Exception.Message -notlike '*Activation failed*') { throw }
    }
    Assert-Content (Join-Path $current 'version.txt') 'old'
    if (Test-Path -LiteralPath $previous) { throw 'The previous install was not restored.' }

    # A lock on the current install that clears during the retries does not stop the install.
    Reset-Staged
    $release = Start-DelayedRelease (Lock-File (Join-Path $current 'version.txt')) 300
    try { Invoke-InstallSwap $testRoot $current $staged $previous {} @patientRetries }
    finally { Wait-Release $release }
    Assert-Content (Join-Path $current 'version.txt') 'new'
    if (Test-Path -LiteralPath $previous) { throw 'The retried swap kept the previous install.' }
    if (Test-Path -LiteralPath $staged) { throw 'The retried swap left the staged folder.' }

    # So does a lock on the staged build, for example an antivirus scan of the new files.
    Set-Content -LiteralPath (Join-Path $current 'version.txt') -Value 'old'
    Reset-Staged
    $release = Start-DelayedRelease (Lock-File (Join-Path $staged 'version.txt')) 300
    try { Invoke-InstallSwap $testRoot $current $staged $previous {} @patientRetries }
    finally { Wait-Release $release }
    Assert-Content (Join-Path $current 'version.txt') 'new'
    if (Test-Path -LiteralPath $previous) { throw 'The retried swap kept the previous install.' }

    Write-Host 'Installer swap tests passed.'
}
finally {
    $resolvedRoot = [IO.Path]::GetFullPath($testRoot)
    if ($resolvedRoot.StartsWith($testParent + [IO.Path]::DirectorySeparatorChar,
            [StringComparison]::OrdinalIgnoreCase) -and
        (Test-Path -LiteralPath $resolvedRoot)) {
        Remove-Item -LiteralPath $resolvedRoot -Recurse -Force
    }
}
