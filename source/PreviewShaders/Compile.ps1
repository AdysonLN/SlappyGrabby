# Run after editing HandPreview.hlsl. Commit the four outputs so builds also work without the Windows SDK.
param([string]$Compiler = 'fxc.exe')
$ErrorActionPreference = 'Stop'
foreach ($entry in 'MeshVS', 'MeshPS', 'CompositeVS', 'CompositePS') {
    $profile = if ($entry.EndsWith('VS')) { 'vs_5_0' } else { 'ps_5_0' }
    & $Compiler /nologo /T $profile /E $entry /Fo "$PSScriptRoot\$entry.cso" "$PSScriptRoot\HandPreview.hlsl"
    if ($LASTEXITCODE -ne 0) { throw "Failed to compile $entry" }
}
