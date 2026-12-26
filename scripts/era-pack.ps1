[CmdletBinding()]
param(
    [ValidateSet('pack','dlc')][string]$Mode = 'pack',
    [Parameter(Mandatory)][string]$InputDir,
    [Parameter(Mandatory)][string]$OutputDir,
    [Parameter(Mandatory)][string]$PackId,
    [Parameter(Mandatory)][string]$Name,
    [Parameter(Mandatory)][string]$Version,
    [Parameter(Mandatory)][string]$BaseUrl,
    [string]$McVersion = '1.21.1',
    [ValidateSet('Vanilla','Forge','NeoForge','Fabric','Quilt')][string]$LoaderType = 'Vanilla',
    [string]$LoaderVersion, [string]$Changelog = '', [string]$Previous,
    [string]$DlcCatalogUrl, [switch]$Modrinth, [string]$DlcId,
    [ValidateRange(1,3)][int]$Tier = 1, [string]$RequiresPackMinVersion,
    [string[]]$ConflictsWith, [string[]]$Tags
)
$ErrorActionPreference = 'Stop'
$project = Join-Path $PSScriptRoot '..\src\EraLauncher.Pack\EraLauncher.Pack.csproj'
if ($Mode -eq 'dlc' -and !$DlcId) { throw 'Specify -DlcId for DLC mode' }
$request = @{
    input = (Resolve-Path -LiteralPath $InputDir).Path
    output = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($OutputDir)
    packId = $PackId; name = $Name; version = $Version; baseUrl = $BaseUrl
    mcVersion = $McVersion; loaderType = $LoaderType; loaderVersion = $LoaderVersion
    changelog = $Changelog; modrinth = $Modrinth.IsPresent; dlcId = $DlcId; tier = $Tier
    conflictsWith = $ConflictsWith; tags = $Tags; requiresPackMinVersion = $RequiresPackMinVersion
}
if ($Previous) { $request.previous = (Resolve-Path -LiteralPath $Previous).Path }
if ($DlcCatalogUrl) { $request.dlcCatalogUrl = $DlcCatalogUrl }
$tmp = [IO.Path]::GetTempFileName()
try {
    [IO.File]::WriteAllText($tmp, ($request | ConvertTo-Json -Depth 5), [Text.UTF8Encoding]::new($false))
    dotnet run --project $project --configuration Release -- $Mode $tmp
    if ($LASTEXITCODE -ne 0) { throw "era-pack failed ($LASTEXITCODE)" }
} finally {
    Remove-Item -LiteralPath $tmp -Force
}
