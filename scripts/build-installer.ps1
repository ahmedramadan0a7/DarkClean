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

# The .iss keeps literal values on purpose (no ISPP #define, which Inno Setup 7 stopped resolving
# the way it used to), so the version is written into a resolved copy next to it before compiling.
# The copy sits in the same folder, so every relative path in the script keeps working.
$resolved = [System.IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\installer\DarkClean.resolved.iss'))
$content = Get-Content -LiteralPath $iss -Raw
$content = [regex]::Replace($content, '(?m)^AppVersion=.*$', "AppVersion=$version")
$content = [regex]::Replace($content, '(?m)^AppVerName=.*$', "AppVerName=DarkClean $version")
$content = [regex]::Replace($content, '(?m)^OutputBaseFilename=.*$', "OutputBaseFilename=DarkClean-Setup-$version")
# Inno Setup reads an LF-only script as a single line, so the resolved copy is written with CRLF.
$content = [regex]::Replace($content, "\r?\n", "`r`n")
[System.IO.File]::WriteAllText($resolved, $content, (New-Object System.Text.UTF8Encoding($false)))

Write-Host "Building installer for version $version..." -ForegroundColor Cyan
try {
    & $iscc $resolved
    if ($LASTEXITCODE -ne 0) { throw 'Inno Setup compilation failed.' }
}
finally {
    if (Test-Path $resolved) { Remove-Item $resolved -Force }
}

$setup = [System.IO.Path]::GetFullPath((Join-Path $PSScriptRoot "..\artifacts\DarkClean-Setup-$version.exe"))
if (-not (Test-Path $setup)) { throw "Setup was not created at $setup." }
Write-Host "Installer ready: $setup" -ForegroundColor Green
