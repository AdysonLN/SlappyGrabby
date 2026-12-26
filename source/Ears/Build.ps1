# Makes SlappyEars.dll out of SlappyEars.c. Only needed when the .c changes. It takes LLVM (clang and lld-link): winget install LLVM.LLVM
# Run in a copy of this folder and bring SlappyEars.dll and SlappyEars.txt back together. The game may still have the dll open.
$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot
$llvm = if (Get-Command clang -ErrorAction SilentlyContinue) { '' } else { "$env:ProgramFiles\LLVM\bin\" }
$version = @(& "${llvm}clang" --version)
if ($LASTEXITCODE -eq 0 -and $version[0] -match 'clang version \d+\.\d+\.\d+') { $compiler = $Matches[0] }
else { throw "Couldn't tell which clang this is" }
& "${llvm}clang" --target=x86_64-pc-windows-msvc -O3 -ffp-contract=off -fno-math-errno -Wall -Wno-psabi -ffreestanding -funwind-tables -fasynchronous-unwind-tables -fno-stack-protector -mno-stack-arg-probe -c SlappyEars.c -o SlappyEars.obj
if ($LASTEXITCODE) { exit 1 }
& "${llvm}lld-link" /dll /noentry /nodefaultlib /machine:x64 /subsystem:windows /Brepro /opt:ref /out:SlappyEars.dll SlappyEars.obj
if ($LASTEXITCODE) { exit 1 }
Remove-Item SlappyEars.obj, SlappyEars.lib -ErrorAction SilentlyContinue

$sha = [System.Security.Cryptography.SHA256]::Create()
try {
    $bytes = [System.IO.File]::ReadAllBytes("$PSScriptRoot\SlappyEars.dll")
    $hash = [System.BitConverter]::ToString($sha.ComputeHash($bytes)).Replace('-', '')
    # Git stores LF. Fold only CRLF to LF, keeping every other byte, including the final newline.
    $bytes = [System.IO.File]::ReadAllBytes("$PSScriptRoot\SlappyEars.c")
    $encoding = [System.Text.Encoding]::GetEncoding(28591)
    $source = $encoding.GetString($bytes).Replace("`r`n", "`n")
    $sourceHash = [System.BitConverter]::ToString($sha.ComputeHash($encoding.GetBytes($source))).Replace('-', '')
    Set-Content -LiteralPath SlappyEars.txt -Encoding Ascii -Value @($compiler, "SHA-256 $hash", "SlappyEars.c SHA-256 $sourceHash")
} finally { $sha.Dispose() }
