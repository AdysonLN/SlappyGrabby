# Fetches what source/ needs and git hasn't got, out of the last release (latest.zip): the props' pack that lies beside the plugin, and the sounds,
# the leashes' models and the heart's pictures that are in it. Once after a clone. What's there already is left as it is.
#   tests\assets.ps1
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
$source = Join-Path $root 'source'
Add-Type -AssemblyName System.IO.Compression.FileSystem

function Save-Asset([string] $folder, [string] $name, [IO.Stream] $from) {
    $to = Join-Path $source $folder $name
    if (Test-Path $to) { return }
    New-Item -ItemType Directory -Force (Split-Path $to) | Out-Null
    $file = [IO.File]::Create($to)
    try { $from.CopyTo($file) } finally { $file.Dispose() }
    $script:got[$folder]++
}

$got = [ordered]@{ Sounds = 0; LeashFiles = 0; HeartUi = 0; RpProps = 0 }
$zip = [IO.Compression.ZipFile]::OpenRead((Join-Path $root 'latest.zip'))
try {
    # (one pack, whatever it's called: GrabbySlappy.csproj puts every *.pack there beside the plugin under one name)
    if (-not (Test-Path (Join-Path $source 'RpProps\*.pack'))) {
        $pack = $zip.GetEntry('GrabbySlappy.RpProps.pack').Open()
        try { Save-Asset 'RpProps' 'RpProps.pack' $pack } finally { $pack.Dispose() }
    }
    $dll = [IO.MemoryStream]::new()
    $packed = $zip.GetEntry('GrabbySlappy.dll').Open()
    try { $packed.CopyTo($dll) } finally { $packed.Dispose() }
} finally { $zip.Dispose() }

# (by the names GrabbySlappy.csproj gives them. The pictures of PropUi are in git and have the same beginning)
$plugin = [Reflection.Assembly]::Load($dll.ToArray())
foreach ($full in $plugin.GetManifestResourceNames()) {
    if ($full -notmatch '^GrabbySlappy\.(Sounds|Leash|Ui)\.(.+)$') { continue }
    $folder, $name = @{ Sounds = 'Sounds'; Leash = 'LeashFiles'; Ui = 'HeartUi' }[$Matches[1]], $Matches[2]
    if ($folder -eq 'HeartUi' -and (Test-Path (Join-Path $source 'PropUi' $name))) { continue }
    $from = $plugin.GetManifestResourceStream($full)
    try { Save-Asset $folder $name $from } finally { $from.Dispose() }
}
foreach ($folder in $got.Keys) { Write-Host "source\${folder}: $($got[$folder] ? "$($got[$folder]) files written" : 'all there already')" }
