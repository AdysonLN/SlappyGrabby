# Makes SlappyEars.dll out of SlappyEars.c. Only needed when the .c changes. It takes LLVM (clang and lld-link): winget install LLVM.LLVM
# Unload the plugin first if you've been drunk since it loaded: the game holds on to the dll till then.
Set-Location $PSScriptRoot
$llvm = if (Get-Command clang -ErrorAction SilentlyContinue) { '' } else { "$env:ProgramFiles\LLVM\bin\" }
& "${llvm}clang" --target=x86_64-pc-windows-msvc -O3 -ffp-contract=off -fno-math-errno -Wall -Wno-psabi -ffreestanding -funwind-tables -fasynchronous-unwind-tables -fno-stack-protector -mno-stack-arg-probe -c SlappyEars.c -o SlappyEars.obj
if ($LASTEXITCODE) { exit 1 }
& "${llvm}lld-link" /dll /noentry /nodefaultlib /machine:x64 /subsystem:windows /Brepro /opt:ref /out:SlappyEars.dll SlappyEars.obj
Remove-Item SlappyEars.obj, SlappyEars.lib -ErrorAction SilentlyContinue
