# Builds the Virtual COM Manager installer into .\run
#   pwsh installer\build-installer.ps1 [-Version 0.2.2]
param([string]$Version)

$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$project = Join-Path $root 'src\VComDriver.App\VComDriver.App.csproj'

if (-not $Version) {
    $Version = ([xml](Get-Content $project)).Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1
}

$iscc = @(
    "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe",
    "$env:ProgramFiles\Inno Setup 6\ISCC.exe"
) | Where-Object { Test-Path $_ } | Select-Object -First 1
if (-not $iscc) { throw 'Inno Setup 6 (ISCC.exe) was not found. Install it from https://jrsoftware.org/isdl.php' }

$publish = Join-Path $root 'artifacts\publish'
if (Test-Path $publish) { Remove-Item $publish -Recurse -Force }

Write-Host "Publishing $Version (self-contained win-x64)..."
dotnet publish $project -c Release -r win-x64 --self-contained true -p:Version=$Version -o $publish -nologo
if ($LASTEXITCODE -ne 0) { throw 'dotnet publish failed' }

Write-Host 'Compiling installer...'
& $iscc /Q "/DAppVersion=$Version" "/DPublishDir=$publish" (Join-Path $PSScriptRoot 'VComDriver.iss')
if ($LASTEXITCODE -ne 0) { throw 'ISCC failed' }

$setup = Join-Path $root "run\VirtualComManager-Setup-$Version.exe"
Write-Host "Installer: $setup ($([math]::Round((Get-Item $setup).Length / 1MB, 1)) MB)"
