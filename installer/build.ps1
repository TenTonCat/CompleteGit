# Publishes CompleteGit and builds installer\out\CompleteGit-Setup-<version>.exe with Inno Setup 6.
# Usage: pwsh installer\build.ps1
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$out = Join-Path $PSScriptRoot 'out'
$app = Join-Path $out 'app'

[xml]$proj = Get-Content (Join-Path $root 'CompleteGit.csproj')
$version = ($proj.Project.PropertyGroup | ForEach-Object { $_.Version } | Where-Object { $_ } | Select-Object -First 1)
if (-not $version) { throw 'No <Version> in CompleteGit.csproj' }

if (Test-Path $app) { Remove-Item -Recurse -Force $app }
dotnet publish (Join-Path $root 'CompleteGit.csproj') -c Release -r win-x64 --self-contained false `
    -p:DebugType=none -o $app
if ($LASTEXITCODE) { throw "dotnet publish failed ($LASTEXITCODE)" }
Get-ChildItem $app -Filter *.xml | Remove-Item

$iscc = @(
    (Get-Command iscc.exe -ErrorAction SilentlyContinue).Source,
    "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe",
    "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe"
) | Where-Object { $_ -and (Test-Path $_) } | Select-Object -First 1
if (-not $iscc) { throw 'Inno Setup 6 not found (winget install JRSoftware.InnoSetup)' }

& $iscc /Q "/DAppVersion=$version" (Join-Path $PSScriptRoot 'CompleteGit.iss')
if ($LASTEXITCODE) { throw "ISCC failed ($LASTEXITCODE)" }
Get-Item (Join-Path $out "CompleteGit-Setup-$version.exe")
