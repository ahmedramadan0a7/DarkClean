$ErrorActionPreference = 'Stop'

# Publishes the single-file exe first, then wraps it in a Windows installer with Inno Setup.
$project = Join-Path $PSScriptRoot '..\DarkClean.csproj'
$project = [System.IO.Path]::GetFullPath($project)
$iss = [System.IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\installer\DarkClean.iss'))

$version = '1.0.0'
try {
    $project_xml = [xml](Get-Content $project)
    $found = $project_xml.Project.PropertyGroup | ForEach-Object { $_.Version } | Where-Object { $_ } | Select-Object -First 1
    if ($found) { $version = $found }
} catch { }

& (Join-Path $PSScriptRoot 'publish-win-x64.ps1')
if ($LASTEXITCODE -ne 0) { throw 'dotnet publish failed.' }

$candidates = @()
foreach ($root in @($env:ProgramFiles, ${env:ProgramFiles(x86)}, (Join-Path $env:LOCALAPPDATA 'Programs'))) {
    if (-not $root) { continue }
    foreach ($edition in @('Inno Setup 7', 'Inno Setup 6')) {
        $candidates += (Join-Path (Join-Path $root $edition) 'ISCC.exe')
    }
}

$iscc = $candidates | Where-Object { $_ -and (Test-Path $_) } | Select-Object -First 1

if (-not $iscc) {
    throw 'Inno Setup was not found (looked for Inno Setup 7 and 6). Install it from https://jrsoftware.org/isdl.php, then run this script again.'
}

Write-Host "Building installer for version $version..." -ForegroundColor Cyan
& $iscc "/DMyAppVersion=$version" $iss
if ($LASTEXITCODE -ne 0) { throw 'Inno Setup compilation failed.' }

$setup = [System.IO.Path]::GetFullPath((Join-Path $PSScriptRoot "..\artifacts\DarkClean-Setup-$version.exe"))
if (-not (Test-Path $setup)) { throw "Setup was not created at $setup." }
Write-Host "Installer ready: $setup" -ForegroundColor Green
