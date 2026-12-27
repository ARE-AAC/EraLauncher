$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
$webDir = Join-Path $root "src\EraLauncher.Web"
$hostProj = Join-Path $root "src\EraLauncher.Host\EraLauncher.Host.csproj"
$outRoot = Join-Path $root "publish"

$version = "0.6.2"
$tag = "v$version"
$repo = "ARE-AAC/EraLauncher"
$label = "M5.2"

Write-Host "[1/5] Building Vue 3 frontend..."
Push-Location $webDir
npm run build
if ($LASTEXITCODE -ne 0) { Pop-Location; throw "Frontend npm run build failed with exit code $LASTEXITCODE." }
Pop-Location

$distWeb = Join-Path $webDir "dist"
if (-not (Test-Path (Join-Path $distWeb "index.html"))) {
    throw "Frontend build failed: dist/index.html missing."
}

Write-Host "[2/5] Publishing Framework-Dependent Lite Build (UAC-safe, no portable.flag)..."
$liteDir = Join-Path $outRoot "EraLauncher-$label-Lite-win-x64"
if (Test-Path $liteDir) { Remove-Item -Recurse -Force $liteDir }
dotnet publish $hostProj -c Release -r win-x64 --self-contained false -o $liteDir
if ($LASTEXITCODE -ne 0) { throw "Lite dotnet publish failed with exit code $LASTEXITCODE." }
Copy-Item -Recurse -Force $distWeb (Join-Path $liteDir "web")

Write-Host "[3/5] Publishing Self-Contained Portable Build (Zero .NET Prereq, portable.flag)..."
$portDir = Join-Path $outRoot "EraLauncher-$label-Portable-win-x64"
if (Test-Path $portDir) { Remove-Item -Recurse -Force $portDir }
dotnet publish $hostProj -c Release -r win-x64 --self-contained true -o $portDir
if ($LASTEXITCODE -ne 0) { throw "Portable dotnet publish failed with exit code $LASTEXITCODE." }
Copy-Item -Recurse -Force $distWeb (Join-Path $portDir "web")
Set-Content -Path (Join-Path $portDir "portable.flag") -Value "1" -Encoding ASCII

Write-Host "[4/5] Packaging release ZIPs..."
$liteZipName = "EraLauncher-$label-Lite-win-x64.zip"
$portZipName = "EraLauncher-$label-Portable-win-x64.zip"
$liteZip = Join-Path $outRoot $liteZipName
$portZip = Join-Path $outRoot $portZipName
if (Test-Path $liteZip) { Remove-Item -Force $liteZip }
if (Test-Path $portZip) { Remove-Item -Force $portZip }
Compress-Archive -Path "$liteDir\*" -DestinationPath $liteZip -CompressionLevel Optimal
Compress-Archive -Path "$portDir\*" -DestinationPath $portZip -CompressionLevel Optimal

Write-Host "[5/5] Generating latest.json update manifest with SHA-256 checksums..."
$liteHash = (Get-FileHash $liteZip -Algorithm SHA256).Hash
$portHash = (Get-FileHash $portZip -Algorithm SHA256).Hash
$liteSize = (Get-Item $liteZip).Length
$portSize = (Get-Item $portZip).Length

$manifestObj = [ordered]@{
    version = $version
    tag = $tag
    publishedAt = (Get-Date).ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ssZ")
    releaseUrl = "https://github.com/$repo/releases/tag/$tag"
    notes = "纪元启动器 v$version ($label)`n- 新增在线地图库（接入 MCIM CurseForge Worlds 镜像，6,800+ 张 Java 版世界地图实时检索、中英文搜索、按分类/MC 版本/下载量筛选、历史版本选择与一键导入）`n- 彻底修复陶瓦联机核心（Terracotta）更新后重复下载与每次打开先闪现「需下载」的问题：二进制持久化迁移至 data/runtime/terracotta，热更新与安装程序永久保留，页面切换零闪烁"
    lite = [ordered]@{
        url = "https://github.com/$repo/releases/download/$tag/$liteZipName"
        sha256 = $liteHash
        sizeBytes = $liteSize
    }
    portable = [ordered]@{
        url = "https://github.com/$repo/releases/download/$tag/$portZipName"
        sha256 = $portHash
        sizeBytes = $portSize
    }
}
$manifestPath = Join-Path $outRoot "latest.json"
$manifestObj | ConvertTo-Json -Depth 4 | Set-Content -Path $manifestPath -Encoding UTF8

Get-Item $liteZip, $portZip, $manifestPath | Select-Object Name, @{N='SizeMB';E={[math]::Round($_.Length/1MB,2)}} | Format-Table -AutoSize
