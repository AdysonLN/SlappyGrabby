# Builds source in Debug and runs every offline suite in this folder. Ends with 0 when all of it passed.
#   tests\run.ps1                  all of them
#   tests\run.ps1 Structure,Counts these
# The build is a whole one, so that its warnings are all there to be counted.
param([string[]] $Only)
$ErrorActionPreference = 'Stop'
$source = Join-Path $PSScriptRoot '..\source\GrabbySlappy.csproj'
$needGame = @('PerfBench')   # (not offline)

$suites = @(Get-ChildItem $PSScriptRoot -Directory | Where-Object { $_.Name -notin $needGame -and (Test-Path (Join-Path $_.FullName '*.csproj')) })
if ($Only) {
    $unknown = @($Only | Where-Object { $_ -notin $suites.Name })
    if ($unknown) { Write-Host "no such suite: $($unknown -join ', ')"; exit 2 }
    $suites = @($suites | Where-Object { $_.Name -in $Only })
}

$said = @(dotnet build $source -c Debug --no-incremental -nologo -v q -clp:NoSummary 2>&1 | ForEach-Object { "$_" })
$built = $LASTEXITCODE
$warnings = @($said | Where-Object { $_ -match ': warning ' } | Select-Object -Unique)
if ($built -ne 0) { $said | Where-Object { $_ -match 'error' } | Select-Object -Unique; Write-Host 'FAILED  Debug build'; exit 1 }
Write-Host "ok      Debug build, $($warnings.Count) warnings"

$failed = 0
foreach ($suite in $suites) {
    $project = (Get-ChildItem $suite.FullName -Filter *.csproj)[0].FullName
    $said = @(dotnet run --project $project 2>&1 | ForEach-Object { "$_" })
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
