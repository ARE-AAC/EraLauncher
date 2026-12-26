$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
$webDir = Join-Path $root "src\EraLauncher.Web"
$hostProj = Join-Path $root "src\EraLauncher.Host\EraLauncher.Host.csproj"
$outRoot = Join-Path $root "publish"

Write-Host "[1/4] Building Vue 3 frontend..."
Push-Location $webDir
npm run build
if ($LASTEXITCODE -ne 0) { Pop-Location; throw "Frontend npm run build failed with exit code $LASTEXITCODE." }
Pop-Location

$distWeb = Join-Path $webDir "dist"
if (-not (Test-Path (Join-Path $distWeb "index.html"))) {
    throw "Frontend build failed: dist/index.html missing."
}

Write-Host "[2/4] Publishing Framework-Dependent Lite Build (UAC-safe, no portable.flag)..."
$liteDir = Join-Path $outRoot "EraLauncher-M1.5-Lite-win-x64"
if (Test-Path $liteDir) { Remove-Item -Recurse -Force $liteDir }
dotnet publish $hostProj -c Release -r win-x64 --self-contained false -o $liteDir
if ($LASTEXITCODE -ne 0) { throw "Lite dotnet publish failed with exit code $LASTEXITCODE." }
Copy-Item -Recurse -Force $distWeb (Join-Path $liteDir "web")

Write-Host "[3/4] Publishing Self-Contained Portable Build (Zero .NET Prereq, portable.flag)..."
$portDir = Join-Path $outRoot "EraLauncher-M1.5-Portable-win-x64"
if (Test-Path $portDir) { Remove-Item -Recurse -Force $portDir }
dotnet publish $hostProj -c Release -r win-x64 --self-contained true -o $portDir
if ($LASTEXITCODE -ne 0) { throw "Portable dotnet publish failed with exit code $LASTEXITCODE." }
Copy-Item -Recurse -Force $distWeb (Join-Path $portDir "web")
Set-Content -Path (Join-Path $portDir "portable.flag") -Value "1" -Encoding ASCII

Write-Host "[4/4] Packaging release ZIPs..."
$liteZip = Join-Path $outRoot "EraLauncher-M1.5-Lite-win-x64.zip"
$portZip = Join-Path $outRoot "EraLauncher-M1.5-Portable-win-x64.zip"
if (Test-Path $liteZip) { Remove-Item -Force $liteZip }
if (Test-Path $portZip) { Remove-Item -Force $portZip }
Compress-Archive -Path "$liteDir\*" -DestinationPath $liteZip -CompressionLevel Optimal
Compress-Archive -Path "$portDir\*" -DestinationPath $portZip -CompressionLevel Optimal

Get-Item $liteZip, $portZip | Select-Object Name, @{N='SizeMB';E={[math]::Round($_.Length/1MB,2)}} | Format-Table -AutoSize
