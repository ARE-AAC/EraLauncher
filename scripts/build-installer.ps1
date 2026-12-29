param(
    [string]$Version = '0.8.2',
    [string]$Label = 'M7.2'
)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$iss = Join-Path $root 'installer\EraLauncher.iss'
$srcDir = Join-Path $root "publish\EraLauncher-$Label-Portable-win-x64"
$outDir = Join-Path $root 'publish'

if (!(Test-Path -LiteralPath (Join-Path $srcDir 'EraLauncher.exe'))) {
    throw "Source build not found: $srcDir. Run scripts\build-release.ps1 first."
}

$isccCandidates = @(
    "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe",
    'C:\Program Files (x86)\Inno Setup 6\ISCC.exe',
    'C:\Program Files\Inno Setup 6\ISCC.exe'
)
$iscc = $isccCandidates | Where-Object { Test-Path -LiteralPath $_ } | Select-Object -First 1
if (-not $iscc) {
    $cmd = Get-Command iscc -ErrorAction SilentlyContinue
    if ($cmd) { $iscc = $cmd.Source }
}
if (-not $iscc) {
    throw 'Inno Setup 6 (ISCC.exe) not found. Please install Inno Setup 6 first.'
}

Write-Host "Building StarEra Launcher (浮星启动器) v$Version Windows Installer via $iscc ..."
& $iscc "/DAppVersion=$Version" "/DSourceDir=$srcDir" "/DOutputDir=$outDir" $iss
if ($LASTEXITCODE -ne 0) { throw "ISCC failed with exit code $LASTEXITCODE." }

$exe = Join-Path $outDir "EraLauncher-v$Version-Setup-win-x64.exe"
$hash = (Get-FileHash -LiteralPath $exe -Algorithm SHA256).Hash
$sizeMB = [math]::Round((Get-Item -LiteralPath $exe).Length / 1MB, 2)
Write-Host "OK: $exe ($sizeMB MiB)"
Write-Host "SHA-256: $hash"
