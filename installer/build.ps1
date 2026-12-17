# Build FotoZoom lalu buat installer.  Jalankan:  powershell -ExecutionPolicy Bypass -File installer\build.ps1
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent

dotnet build "$root\FotoZoom.csproj" -c Release -nologo -v q
if ($LASTEXITCODE -ne 0) { throw "dotnet build gagal" }

$iscc = @(
    "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe",
    "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe",
    "$env:ProgramFiles\Inno Setup 6\ISCC.exe"
) | Where-Object { Test-Path $_ } | Select-Object -First 1
if (-not $iscc) { throw "Inno Setup 6 tidak ditemukan. Pasang: winget install JRSoftware.InnoSetup" }

& $iscc /Q "$PSScriptRoot\FotoZoom.iss"
if ($LASTEXITCODE -ne 0) { throw "ISCC gagal" }
Get-ChildItem "$PSScriptRoot\Output\*.exe" | Select-Object Name, Length, LastWriteTime
