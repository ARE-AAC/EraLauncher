$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
$webDir = Join-Path $root "src\EraLauncher.Web"
$hostProj = Join-Path $root "src\EraLauncher.Host\EraLauncher.Host.csproj"
$outRoot = Join-Path $root "publish"

$version = "0.6.3"
$tag = "v$version"
$repo = "ARE-AAC/EraLauncher"
$label = "M5.3"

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
    notes = "纪元启动器 v$version ($label)`n- 彻底重做在线地图分类：内置 101 张经实测核验、跨分类零重复且 100% 支持一键安装的直链地图分类库，覆盖 8 大真实玩法分类（空岛单方块 / 生存 / 冒险地牢 / 建筑城市 / 跑酷 / 解谜密室 / 恐怖 / 模组世界），切分类 0ms 秒开、无 OneBlock 串味`n- 升级在线地图检索与抗 522 兜底：新增磁盘 30 分钟缓存、10 秒快速超时与无感降级兜底，切换分类即时显示骨架屏并支持一键「联网搜全网 (6,800+)」"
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
