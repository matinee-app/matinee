<#
.SYNOPSIS
    Builds the Matinee checkout this script sits in and runs it on a data folder of its own, apart from the installed
    Matinee's.

.DESCRIPTION
    Works from the main checkout and from any git worktree: it builds the checkout it lives in. The app reads its data
    folder from MATINEE_DATA_DIR, which is set for the launched app only.

    The data folder (-Data) defaults to %LOCALAPPDATA%\Matinee-dev\<checkout folder name>, so two checkouts never share
    one. How it starts:
      (neither switch)  as it was left by the last run (empty the first time: a fresh start, as after installing)
      -Fresh            emptied first: a fresh start
      -Copy             replaced by a copy of the installed Matinee's data (%LOCALAPPDATA%\Matinee), without the image,
                        preview, update and log caches. Sign-ins come along: the copy uses your real accounts.

    The installed Matinee's own folder is never written. The script refuses a -Data that is that folder, and stops if
    this checkout's build is already running (its files would be locked); it never stops a running Matinee itself.

.PARAMETER Data
    The data folder the dev build uses (its profiles, accounts, settings, sign-ins and caches). Defaults to
    %LOCALAPPDATA%\Matinee-dev\<checkout folder name>. Can't be the installed Matinee's folder, %LOCALAPPDATA%\Matinee.

.PARAMETER Copy
    Replace the data folder with a copy of the installed Matinee's data, leaving out the images, trickplay, updates and
    logs caches. The copy uses your real sign-ins: signing out, or removing a profile that has accounts, in the dev
    build ends them for the installed Matinee too. Not with -Fresh.

.PARAMETER Fresh
    Empty the data folder first, for a first-run Matinee with no profiles or accounts. Not with -Copy.

.PARAMETER Configuration
    Debug (the default) or Release. Each has its own build, so use the other one while this checkout's build of one is
    already running: a running build's files are locked.

.PARAMETER NoBuild
    Run the last build of -Configuration without building first.

.EXAMPLE
    .\build\dev\run-dev.ps1 -Copy
    A copy of your real data, to try a change against your own profiles, accounts and settings.

.EXAMPLE
    .\build\dev\run-dev.ps1 -Fresh
    A first-run Matinee, with no profiles or accounts.

.EXAMPLE
    .\build\dev\run-dev.ps1 -Data D:\scratch\matinee-data -Configuration Release
#>
[CmdletBinding()]
param(
    [string] $Data,
    [switch] $Copy,
    [switch] $Fresh,
    [ValidateSet('Debug', 'Release')]
    [string] $Configuration = 'Debug',
    [switch] $NoBuild
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version 3.0

if ($Copy -and $Fresh) { throw 'Pick one of -Copy and -Fresh.' }

$checkout = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
$installed = Join-Path $env:LOCALAPPDATA 'Matinee'
if (-not $Data) { $Data = Join-Path (Join-Path $env:LOCALAPPDATA 'Matinee-dev') (Split-Path $checkout -Leaf) }
$Data = [System.IO.Path]::GetFullPath($Data)
if ($Data.TrimEnd('\') -ieq $installed.TrimEnd('\')) {
    throw "-Data is the installed Matinee's own folder ($installed). Pick another."
}

$project = Join-Path $checkout 'src\Matinee.App'
$exe = Join-Path $project "bin\$Configuration\net10.0\Matinee.exe"

$running = @(Get-Process -Name Matinee -ErrorAction SilentlyContinue | Where-Object {
    try { $_.Path -ieq $exe } catch { $false }
})
if ($running) {
    $other = if ($Configuration -eq 'Debug') { 'Release' } else { 'Debug' }
    throw "This checkout's $Configuration build is already running (process $($running.Id -join ', ')). Close it first, or use -Configuration $other."
}

if ($Fresh -or $Copy) {
    if (Test-Path $Data) { Remove-Item -Recurse -Force $Data }
}
if ($Copy) {
    if (-not (Test-Path $installed)) { throw "There's no installed Matinee data to copy at $installed." }
    robocopy $installed $Data /E /XD images trickplay updates logs /NFL /NDL /NJH /NJS /NP | Out-Null
    if ($LASTEXITCODE -ge 8) { throw "Copying $installed failed (robocopy exit $LASTEXITCODE)." }
    Write-Warning 'The copy uses your real sign-ins: signing out, or removing a profile with accounts, in the dev build ends them for the installed Matinee too.'
}
New-Item -ItemType Directory -Force $Data | Out-Null

if (-not $NoBuild) {
    dotnet build $project -c $Configuration --nologo -v quiet
    if ($LASTEXITCODE -ne 0) { throw "The build failed (exit $LASTEXITCODE)." }
}
if (-not (Test-Path $exe)) { throw "No build at $exe. Run without -NoBuild." }

$previous = $env:MATINEE_DATA_DIR
try {
    $env:MATINEE_DATA_DIR = $Data
    $process = Start-Process -FilePath $exe -WorkingDirectory (Split-Path $exe) -PassThru
}
finally {
    $env:MATINEE_DATA_DIR = $previous
}
Write-Host "Matinee ($Configuration, $checkout) is running as process $($process.Id), on the data in $Data"
