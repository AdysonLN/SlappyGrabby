# Builds source in Debug and runs the offline suites here and in APE. Ends with 0 when all of it passed.
#   tests\run.ps1                  all of them
#   tests\run.ps1 -Quick           those that hold the structure, saved settings and what pairs are told: before every commit
#   tests\run.ps1 Structure,Counts these
#   tests\run.ps1 SkinSurface      APE's surface and hand checks
#   tests\run.ps1 -AtOnce 1        one after another, on a machine that's busy
# The build is a whole one, so that its warnings are all there to be counted.
param([string[]] $Only, [switch] $Quick, [int] $AtOnce = [Math]::Clamp([Environment]::ProcessorCount / 2, 1, 6))
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
$source = Join-Path $root 'source\GrabbySlappy.csproj'
$ape = Join-Path $root 'Ape\Ape.Tests\Ape.Tests.csproj'
$needGame = @('PerfBench')   # (not offline)
$quickOnes = @('Structure', 'Contracts', 'FrameSteps', 'StopAll', 'SettingsStore', 'SupportLog', 'Presence', 'Gone', 'Counts')
# (they count bytes or wait for threads and files: beside others they fail for nothing)
$alone = @('Garbage', 'Background', 'FilesAhead', 'Hooks', 'CrashNote', 'SettingsStore', 'FirstUse')
# What isn't in the repository (docs/refactor/testing.md, section 2), and which suites need it. The plugin builds without.
$assets = [ordered]@{
    'source\Sounds' = @('Fluids')
    'source\LeashFiles' = @('PropModels')
    'source\HeartUi' = @()
    'source\RpProps' = @('AdultOptions', 'Contracts', 'Garbage', 'PropArms', 'PropFaces', 'PropModels', 'PropTake', 'Props')
}

# APE returns after the first named suite. Some checks only run with no arguments.
# SkinSurface already runs skintests.
$apeModes = @(
    'armtests', 'grasptests', 'contacttests', 'pointtests', 'readertests', 'shapetests', 'partstests',
    'crowdtests', 'hittests', 'posingtests', 'bodytests', 'elbowtests', 'steadytests'
)
# (APE's first: two of them take longer than all of ours)
$suites = @(
    [pscustomobject]@{ Name = 'Ape'; Project = $ape; Options = @('--no-build') }
    foreach ($mode in $apeModes) {
        [pscustomobject]@{ Name = "Ape.$mode"; Project = $ape; Options = @('--no-build', '--', $mode) }
    }
    foreach ($dir in Get-ChildItem $PSScriptRoot -Directory) {
        if ($dir.Name -in $needGame) { continue }
        $project = Get-ChildItem $dir.FullName -Filter *.csproj -File | Select-Object -First 1
        if ($project) { [pscustomobject]@{ Name = $dir.Name; Project = $project.FullName; Options = @() } }
    }
)
$named = [bool]$Only
if ($Quick -and !$named) {
    $Only = $quickOnes
    # (what's saved and sent: the rest of it takes longer than all the others here)
    ($suites | Where-Object { $_.Name -eq 'Contracts' }).Options = @('--', 'promises')
}
if ($Only) {
    # (split: from another shell the names come as one)
    $Only = @($Only -split ',') -replace '^Ape\.skintests$', 'SkinSurface'
    $unknown = @($Only | Where-Object { $_ -notin $suites.Name })
    if ($unknown) { Write-Host "no such suite: $($unknown -join ', ')"; exit 2 }
    $suites = @($suites | Where-Object { $_.Name -in $Only })
}

# What's missing is said here, once: the build says nothing of it, and a suite would fail for something else.
$modules = @('Ape\Ape\Ape.csproj', 'Aftertouch\src\Aftertouch\Aftertouch.csproj' | Where-Object { !(Test-Path (Join-Path $root $_)) } | ForEach-Object { $_.Split('\')[0] })
if ($modules) {
    Write-Host "MISSING the submodules $($modules -join ', '): nothing builds without them. Get them with: git submodule update --init"
    Write-Host '        (the structure alone can be checked without: dotnet run --project tests/Structure -- plain)'
    exit 1
}
$dalamud = $env:DALAMUD_HOME ? $env:DALAMUD_HOME : "$env:APPDATA\XIVLauncher\addon\Hooks\dev"
if (!(Test-Path (Join-Path $dalamud 'Dalamud.dll'))) {
    Write-Host "MISSING Dalamud's dev files, looked for in ${dalamud}: nothing builds without them. Start the game with Dalamud once, or set DALAMUD_HOME to where they are."
    exit 1
}
if (!(Test-Path (Join-Path $root 'source\GrabbySlappy.json'))) {
    Write-Host 'MISSING source\GrabbySlappy.json, which isn''t in the repository: nothing builds without it. The last release has it, in latest.zip.'
    exit 1
}
$skipped = @()
foreach ($asset in $assets.Keys) {
    if (Test-Path (Join-Path $root "$asset\*")) { continue }
    $cant = @($assets[$asset] | Where-Object { $_ -in $suites.Name })
    Write-Host "MISSING $asset, which isn't in the repository: the plugin builds without it.$($asset -eq 'source\RpProps' ? ' The last release has it, in latest.zip: GrabbySlappy.RpProps.zip.' : '') $($cant ? "$($named ? "Can't be trusted" : 'Left out'): $($cant -join ', ')" : 'No suite here needs it')"
    if (!$named) { $skipped += $cant }
}
$skipped = @($skipped | Select-Object -Unique)
$suites = @($suites | Where-Object { $_.Name -notin $skipped })

$said = @(dotnet build $source -c Debug --no-incremental -nologo -v q -clp:NoSummary 2>&1 | ForEach-Object { "$_" })
$built = $LASTEXITCODE
$warnings = @($said | Where-Object { $_ -match ': warning ' } | Select-Object -Unique)
if ($built -ne 0) { $said | Where-Object { $_ -match 'error' } | Select-Object -Unique; Write-Host 'FAILED  Debug build'; exit 1 }
Write-Host "ok      Debug build, $($warnings.Count) warnings"

# (APE once before all of them: two suites that build it at the same time get in each other's way)
$first = @($suites | Where-Object { $_.Project -eq $ape -or $_.Name -eq 'SkinSurface' }) ? $ape : (Join-Path $root 'Ape\Ape\Ape.csproj')
dotnet build $first -c Debug -nologo -v q -clp:NoSummary
if ($LASTEXITCODE -ne 0) { Write-Host 'FAILED  Ape build'; exit 1 }

$run = {
    $suite = $_
    $options = $suite.Options
    $clock = [Diagnostics.Stopwatch]::StartNew()
    $said = @(dotnet run --project $suite.Project @options 2>&1 | ForEach-Object { "$_" })
    [pscustomobject]@{ Name = $suite.Name; Passed = $LASTEXITCODE -eq 0; Said = $said; Seconds = [int]$clock.Elapsed.TotalSeconds }
}
$script:failed = 0
function Show-Suite($suite) {
    $said = $suite.Said
    if ($suite.Passed) {
        Write-Host "ok      $($suite.Name), $(@($said | Where-Object { $_ -match '^\s*ok\b' }).Count) checks, $($suite.Seconds) s"
        # (a number that fell and is not written down could rise again unseen)
        $said | Where-Object { $_ -match 'below its limit' } | ForEach-Object { Write-Host "        $_" }
        return
    }
    $script:failed++
    Write-Host "FAILED  $($suite.Name), $($suite.Seconds) s"
    $wrong = @($said | Where-Object { $_ -notmatch '^\s*ok\b' -and $_ -match '\bFAIL\b|error|exception|^\s+at ' })
    $(if ($wrong) { $wrong } else { $said | Select-Object -Last 30 }) | ForEach-Object { Write-Host "        $_" }
}
$suites | Where-Object { $_.Name -notin $alone } | ForEach-Object -Parallel $run -ThrottleLimit $AtOnce | ForEach-Object { Show-Suite $_ }
$suites | Where-Object { $_.Name -in $alone } | ForEach-Object $run | ForEach-Object { Show-Suite $_ }

if ($skipped) { Write-Host "left out, for what's missing: $($skipped -join ', ')" }
Write-Host $(if ($failed) { "$failed of $($suites.Count) suites failed" } else { "all $($suites.Count) suites passed" })
exit $(if ($failed) { 1 } else { 0 })
