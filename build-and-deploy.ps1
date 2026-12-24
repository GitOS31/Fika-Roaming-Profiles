param(
    [string]$SptDir = "C:\SPT",
    [string]$Configuration = "Release"
)

$ErrorActionPreference = "Stop"

$dotnet = "$env:LOCALAPPDATA\Microsoft\dotnet\dotnet.exe"
if (-not (Test-Path $dotnet)) { $dotnet = "dotnet" }

$sptRuntime = Join-Path $SptDir "SPT_Runtime"

# 1. Server Mod
$serverProj = Join-Path $PSScriptRoot "RoamingProfiles.Server\RoamingProfiles.Server.csproj"
$serverOut  = Join-Path $sptRuntime "user\mods\RoamingProfiles"
Write-Host "Building RoamingProfiles.Server..." -ForegroundColor Cyan
& $dotnet build $serverProj -c $Configuration -p:SptRuntimeDir="$sptRuntime"
if ($LASTEXITCODE -ne 0) { throw "Server build failed" }
New-Item -ItemType Directory -Force -Path $serverOut | Out-Null
Copy-Item -Force (Join-Path $PSScriptRoot "RoamingProfiles.Server\bin\$Configuration\RoamingProfiles.Server.dll") "$serverOut\"
if (-not (Test-Path "$serverOut\config.json")) {
    Copy-Item -Force (Join-Path $PSScriptRoot "RoamingProfiles.Server\config.json") "$serverOut\"
}
Write-Host "Deployed Server -> $serverOut" -ForegroundColor Green

# 2. Client Plugin
$clientProj = Join-Path $PSScriptRoot "RoamingProfiles.Client\RoamingProfiles.Client.csproj"
$clientOut  = Join-Path $SptDir "BepInEx\plugins\RoamingProfiles"
Write-Host "Building RoamingProfiles.Client..." -ForegroundColor Cyan
& $dotnet build $clientProj -c $Configuration -p:SptDir="$SptDir"
if ($LASTEXITCODE -ne 0) { throw "Client build failed" }
New-Item -ItemType Directory -Force -Path $clientOut | Out-Null
Copy-Item -Force (Join-Path $PSScriptRoot "RoamingProfiles.Client\bin\$Configuration\RoamingProfiles.Client.dll") "$clientOut\"
Write-Host "Deployed Client -> $clientOut" -ForegroundColor Green

# 3. SyncTool CLI/Launcher Helper (framework-dependent .NET 10 win-x64 -> tiny exe!)
$toolProj = Join-Path $PSScriptRoot "RoamingProfiles.SyncTool\RoamingProfiles.SyncTool.csproj"
$toolPub  = Join-Path $PSScriptRoot "RoamingProfiles.SyncTool\bin\$Configuration\publish"
$toolOut  = Join-Path $SptDir "RoamingProfileSync"
Write-Host "Publishing RoamingProfileSync.exe..." -ForegroundColor Cyan
& $dotnet publish $toolProj -c $Configuration -r win-x64 --no-self-contained -o $toolPub
if ($LASTEXITCODE -ne 0) { throw "SyncTool publish failed" }
New-Item -ItemType Directory -Force -Path $toolOut | Out-Null
Copy-Item -Force "$toolPub\*" "$toolOut\"
Write-Host "Deployed SyncTool -> $toolOut\RoamingProfileSync.exe" -ForegroundColor Green
