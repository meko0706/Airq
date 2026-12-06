[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'
$localDotnet = Join-Path $env:LOCALAPPDATA 'Microsoft\dotnet\dotnet.exe'
$dotnet = if (Test-Path -LiteralPath $localDotnet) { $localDotnet } else { 'dotnet' }
$root = $PSScriptRoot
$release = Join-Path $root 'Release'

& $dotnet build (Join-Path $root 'AirQLive.sln') -c Release --nologo
if ($LASTEXITCODE -ne 0) { throw 'Build fehlgeschlagen.' }

& $dotnet run --project (Join-Path $root 'AirQLive.SelfTest\AirQLive.SelfTest.csproj') -c Release --no-build
if ($LASTEXITCODE -ne 0) { throw 'Tests fehlgeschlagen.' }

& $dotnet publish (Join-Path $root 'AirQLive\AirQLive.csproj') -c Release -r win-x64 --self-contained true --nologo `
    -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:DebugType=None -p:DebugSymbols=false `
    -o $release
if ($LASTEXITCODE -ne 0) { throw 'Veröffentlichung fehlgeschlagen.' }

Write-Host "`nFertig: $(Join-Path $release 'AirQLive.exe')" -ForegroundColor Green
