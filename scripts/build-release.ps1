$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
$webDir = Join-Path $root "src\EraLauncher.Web"
$hostProj = Join-Path $root "src\EraLauncher.Host\EraLauncher.Host.csproj"
$outRoot = Join-Path $root "publish"

$version = "0.8.16"
$tag = "v$version"
$repo = "ARE-AAC/EraLauncher"
$label = "M7.16"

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

Write-Host "[4/5] Packaging release ZIPs (Lite + Portable + PortablePatch)..."
$liteZipName = "EraLauncher-$label-Lite-win-x64.zip"
$portZipName = "EraLauncher-$label-Portable-win-x64.zip"
$patchZipName = "EraLauncher-$label-PortablePatch-win-x64.zip"
$liteZip = Join-Path $outRoot $liteZipName
$portZip = Join-Path $outRoot $portZipName
$patchZip = Join-Path $outRoot $patchZipName
if (Test-Path $liteZip) { Remove-Item -Force $liteZip }
if (Test-Path $portZip) { Remove-Item -Force $portZip }
if (Test-Path $patchZip) { Remove-Item -Force $patchZip }

$patchDir = Join-Path $outRoot "EraLauncher-$label-PortablePatch-win-x64"
if (Test-Path $patchDir) { Remove-Item -Recurse -Force $patchDir }
New-Item -ItemType Directory -Path $patchDir -Force | Out-Null

$runtimeVersion = $null
$runtimeFiles = [System.Collections.Generic.HashSet[string]]::new([System.StringComparer]::OrdinalIgnoreCase)
$depsPath = Join-Path $portDir "EraLauncher.deps.json"
if (Test-Path $depsPath) {
    $deps = Get-Content -Path $depsPath -Raw -Encoding UTF8 | ConvertFrom-Json
    foreach ($tfmProp in $deps.targets.PSObject.Properties) {
        if ($null -eq $tfmProp.Value) { continue }
        foreach ($pkgProp in $tfmProp.Value.PSObject.Properties) {
            if ($pkgProp.Name -like "runtimepack.Microsoft.NETCore.App.Runtime.win-x64/*") {
                $runtimeVersion = $pkgProp.Name.Split('/')[1]
            }
            if ($pkgProp.Name -like "runtimepack.Microsoft.NETCore.App.Runtime.win-x64/*" -or
                $pkgProp.Name -like "runtimepack.Microsoft.WindowsDesktop.App.Runtime.win-x64/*") {
                if ($pkgProp.Value.runtime) {
                    foreach ($f in $pkgProp.Value.runtime.PSObject.Properties) { [void]$runtimeFiles.Add([System.IO.Path]::GetFileName($f.Name)) }
                }
                if ($pkgProp.Value.native) {
                    foreach ($f in $pkgProp.Value.native.PSObject.Properties) { [void]$runtimeFiles.Add([System.IO.Path]::GetFileName($f.Name)) }
                }
            }
        }
    }
}
Get-ChildItem -Path $portDir -Force | ForEach-Object {
    if ($_.Name -ieq "portable.flag") { return }
    if (-not $_.PSIsContainer -and $runtimeFiles.Contains($_.Name)) { return }
    Copy-Item -Recurse -Force $_.FullName (Join-Path $patchDir $_.Name)
}

Compress-Archive -Path "$liteDir\*" -DestinationPath $liteZip -CompressionLevel Optimal
Compress-Archive -Path "$portDir\*" -DestinationPath $portZip -CompressionLevel Optimal
Compress-Archive -Path "$patchDir\*" -DestinationPath $patchZip -CompressionLevel Optimal

Write-Host "[5/5] Generating latest.json update manifest with SHA-256 checksums..."
$liteHash = (Get-FileHash $liteZip -Algorithm SHA256).Hash
$portHash = (Get-FileHash $portZip -Algorithm SHA256).Hash
$patchHash = (Get-FileHash $patchZip -Algorithm SHA256).Hash
$liteSize = (Get-Item $liteZip).Length
$portSize = (Get-Item $portZip).Length
$patchSize = (Get-Item $patchZip).Length

$changelogPath = Join-Path $root "CHANGELOG.md"
$releaseNotes = "StarEra Launcher v$version ($label)"
if (Test-Path $changelogPath) {
    $cl = [System.IO.File]::ReadAllText($changelogPath, [System.Text.Encoding]::UTF8)
    $m = [System.Text.RegularExpressions.Regex]::Match($cl, "(?ms)^##\s+\[$([regex]::Escape($version))\].*?(?=^##\s+\[|\z)")
    if ($m.Success) { $releaseNotes = $m.Value.Trim() }
}

$manifestObj = [ordered]@{
    version = $version
    tag = $tag
    publishedAt = (Get-Date).ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ssZ")
    releaseUrl = "https://github.com/$repo/releases/tag/$tag"
    notes = $releaseNotes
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
    portablePatch = [ordered]@{
        url = "https://github.com/$repo/releases/download/$tag/$patchZipName"
        sha256 = $patchHash
        sizeBytes = $patchSize
        runtimeVersion = $runtimeVersion
    }
}
$manifestPath = Join-Path $outRoot "latest.json"
$manifestObj | ConvertTo-Json -Depth 4 | Set-Content -Path $manifestPath -Encoding UTF8

Get-Item $liteZip, $portZip, $patchZip, $manifestPath | Select-Object Name, @{N='SizeMB';E={[math]::Round($_.Length/1MB,2)}} | Format-Table -AutoSize
