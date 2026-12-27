$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
$webDir = Join-Path $root "src\EraLauncher.Web"
$hostProj = Join-Path $root "src\EraLauncher.Host\EraLauncher.Host.csproj"
$outRoot = Join-Path $root "publish"

$version = "0.6.1"
$tag = "v$version"
$repo = "ARE-AAC/EraLauncher"
$label = "M5.1"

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
    notes = "纪元启动器 v$version ($label)`n- 新增整合包安全卸载弹窗：支持移出列表或彻底删盘释放空间，卸载前可选自动备份全部世界存档为 ZIP，外部纳管目录强保护防误删`n- 新增实例内容管理：支持 Mod 一键启用/禁用，以及单个 Mod、光影包、资源包、世界存档的精准卸载`n- 设置页新增存储空间概览与清理：一键清理下载缓存、增量更新旧备份、CAS 去重池或卸载 1.13 GB 本地汉化模型`n- 资源 → 地图上线首批 7 张实测核验开源精选地图、分类筛选与社区投稿模板，项目采用 MITNC-1.1 协议并接入 GitHub Actions 自动 CI"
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
