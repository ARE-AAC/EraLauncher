param([string]$Zip = '')
$ErrorActionPreference = 'Stop'
if ([string]::IsNullOrWhiteSpace($Zip)) {
    $latest = Get-Content -LiteralPath (Join-Path $PSScriptRoot '..\publish\latest.json') -Raw -Encoding UTF8 | ConvertFrom-Json
    $Zip = Join-Path $PSScriptRoot ('..\publish\' + [IO.Path]::GetFileName([Uri]$latest.lite.url))
}
Add-Type -AssemblyName System.IO.Compression.FileSystem
$zipFile = (Resolve-Path -LiteralPath $Zip).Path
$expected = (Get-Content -LiteralPath (Join-Path (Split-Path $zipFile) 'latest.json') -Raw -Encoding UTF8 | ConvertFrom-Json).lite.sha256
if ((Get-FileHash -LiteralPath $zipFile).Hash -ne $expected) { throw 'Lite checksum mismatch' }
Add-Type -TypeDefinition @"
using System;
using System.Runtime.InteropServices;
public static class EraSmokeWindow {
    [DllImport("user32.dll")] public static extern bool IsWindow(IntPtr hwnd);
    [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);
}
"@
$tmpRoot = [IO.Path]::GetFullPath([IO.Path]::GetTempPath()).TrimEnd('\')
$leaf = 'EraSmoke-' + [guid]::NewGuid().ToString('N')
$tmp = Join-Path $tmpRoot $leaf
$exe = Join-Path $tmp 'EraLauncher.exe'
$p = $null
New-Item -ItemType Directory -Path $tmp | Out-Null
try {
    [IO.Compression.ZipFile]::ExtractToDirectory($zipFile, $tmp)
    if (!(Test-Path -LiteralPath (Join-Path $tmp 'web\index.html')) -or
        (Test-Path -LiteralPath (Join-Path $tmp 'portable.flag'))) { throw 'Bad Lite layout' }
    $p = Start-Process -FilePath $exe -WorkingDirectory $tmp -ArgumentList '--smoke-test' -WindowStyle Hidden -PassThru
    Start-Sleep -Seconds 3
    $p.Refresh()
    $alive = !$p.HasExited
    $hwnd = $p.MainWindowHandle
    $owner = [uint32]0
    [void][EraSmokeWindow]::GetWindowThreadProcessId($hwnd,[ref]$owner)
    $valid = [EraSmokeWindow]::IsWindow($hwnd) -and $owner -eq $p.Id -and $p.Path -eq $exe
    "ALIVE=$alive HWND=$hwnd VALID=$valid PID=$($p.Id) OWNER=$owner TITLE=$($p.MainWindowTitle)"
    if (!$alive -or !$valid -or $hwnd -eq [IntPtr]::Zero -or $p.MainWindowTitle -ne '浮星启动器 · StarEra Launcher') {
        throw 'Smoke check failed.'
    }
    $marker = Join-Path $tmp 'smoke.ready'
    for ($i=0; $i -lt 40 -and !(Test-Path -LiteralPath $marker) -and !$p.HasExited; $i++) {
        Start-Sleep -Milliseconds 200
    }
    if ($p.HasExited -or !(Test-Path -LiteralPath $marker) -or (Get-Content -LiteralPath $marker -Raw) -ne 'Vue mounted') {
        throw 'WebView2 did not mount the Vue application.'
    }
    "VUE_READY=True"
} finally {
    if ($p) {
        if (!$p.HasExited -and $p.Path -eq $exe) {
            [void]$p.CloseMainWindow()
            if (!$p.WaitForExit(6000) -and $p.Path -eq $exe) { $p.Kill(); [void]$p.WaitForExit(3000) }
        }
        $p.Dispose()
    }
    for ($i=0; $i -lt 15 -and (Test-Path -LiteralPath $tmp); $i++) {
        $resolved = (Resolve-Path -LiteralPath $tmp).Path
        if ($resolved -ne $tmp -or (Split-Path -Parent $resolved) -ne $tmpRoot -or
            (Split-Path -Leaf $resolved) -ne $leaf -or (Get-Item -LiteralPath $resolved).LinkType) { throw 'Unexpected smoke directory' }
        try { Remove-Item -Recurse -Force -LiteralPath $resolved -ErrorAction Stop } catch { Start-Sleep -Milliseconds 500 }
    }
    if (Test-Path -LiteralPath $tmp) { throw 'Smoke temp still exists' }
    "CLEANED=True TEMP=$tmp"
}
