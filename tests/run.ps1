# Builds source in Debug and runs the offline suites here and in APE. Ends with 0 when all of it passed.
#   tests\run.ps1                  all of them
#   tests\run.ps1 Structure,Counts these
#   tests\run.ps1 SkinSurface      APE's surface and hand checks
# The build is a whole one, so that its warnings are all there to be counted.
param([string[]] $Only)
$ErrorActionPreference = 'Stop'
$source = Join-Path $PSScriptRoot '..\source\GrabbySlappy.csproj'
$ape = Join-Path $PSScriptRoot '..\Ape\Ape.Tests\Ape.Tests.csproj'
$needGame = @('PerfBench')   # (not offline)

# APE returns after the first named suite. Some checks only run with no arguments.
# SkinSurface already runs skintests.
$apeModes = @(
    'pointtests', 'readertests', 'shapetests', 'partstests', 'crowdtests', 'hittests',
    'posingtests', 'bodytests', 'elbowtests', 'steadytests', 'contacttests', 'grasptests', 'armtests'
)
$suites = @(
    foreach ($dir in Get-ChildItem $PSScriptRoot -Directory) {
        if ($dir.Name -in $needGame) { continue }
        $project = Get-ChildItem $dir.FullName -Filter *.csproj -File | Select-Object -First 1
        if ($project) { [pscustomobject]@{ Name = $dir.Name; Project = $project.FullName; Options = @() } }
    }
    [pscustomobject]@{ Name = 'Ape'; Project = $ape; Options = @('--no-build') }
    foreach ($mode in $apeModes) {
        [pscustomobject]@{ Name = "Ape.$mode"; Project = $ape; Options = @('--no-build', '--', $mode) }
    }
)
if ($Only) {
    $Only = $Only -replace '^Ape\.skintests$', 'SkinSurface'
    $unknown = @($Only | Where-Object { $_ -notin $suites.Name })
    if ($unknown) { Write-Host "no such suite: $($unknown -join ', ')"; exit 2 }
    $suites = @($suites | Where-Object { $_.Name -in $Only })
}

$said = @(dotnet build $source -c Debug --no-incremental -nologo -v q -clp:NoSummary 2>&1 | ForEach-Object { "$_" })
$built = $LASTEXITCODE
$warnings = @($said | Where-Object { $_ -match ': warning ' } | Select-Object -Unique)
if ($built -ne 0) { $said | Where-Object { $_ -match 'error' } | Select-Object -Unique; Write-Host 'FAILED  Debug build'; exit 1 }
Write-Host "ok      Debug build, $($warnings.Count) warnings"

if ($ape -in $suites.Project) {
    dotnet build $ape -c Debug -nologo -v q
    if ($LASTEXITCODE -ne 0) { Write-Host 'FAILED  Ape.Tests build'; exit 1 }
}

$failed = 0
foreach ($suite in $suites) {
    $options = $suite.Options
    $said = @(dotnet run --project $suite.Project @options 2>&1 | ForEach-Object { "$_" })
    if ($LASTEXITCODE -eq 0) {
        Write-Host "ok      $($suite.Name), $(@($said | Where-Object { $_ -match '^\s*ok\b' }).Count) checks"
        # (a number that fell and is not written down could rise again unseen)
        $said | Where-Object { $_ -match 'below its limit' } | ForEach-Object { Write-Host "        $_" }
        continue
    }
    $failed++
    Write-Host "FAILED  $($suite.Name)"
    $wrong = @($said | Where-Object { $_ -notmatch '^\s*ok\b' -and $_ -match '\bFAIL\b|error|exception|^\s+at ' })
    $(if ($wrong) { $wrong } else { $said | Select-Object -Last 30 }) | ForEach-Object { Write-Host "        $_" }
}
Write-Host $(if ($failed) { "$failed of $($suites.Count) suites failed" } else { "all $($suites.Count) suites passed" })
exit $(if ($failed) { 1 } else { 0 })
