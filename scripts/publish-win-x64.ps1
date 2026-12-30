$ErrorActionPreference = 'Stop'

$project = Join-Path $PSScriptRoot '..\DarkClean.csproj'
$output = Join-Path $PSScriptRoot '..\artifacts\win-x64'
$output = [System.IO.Path]::GetFullPath($output)

if (-not (Get-Command dotnet -ErrorAction SilentlyContinue)) {
    throw '.NET 8 SDK was not found. Install the .NET 8 SDK, then run this script again.'
}

Write-Host 'Restoring DarkClean packages...' -ForegroundColor Cyan
dotnet restore $project
if ($LASTEXITCODE -ne 0) { throw 'dotnet restore failed.' }

if (Test-Path $output) { Remove-Item $output -Recurse -Force }
New-Item -ItemType Directory -Path $output -Force | Out-Null

Write-Host 'Publishing self-contained Windows x64 Release...' -ForegroundColor Cyan
dotnet publish $project -c Release -r win-x64 --self-contained true `
    -p:PublishSingleFile=true `
    -p:IncludeNativeLibrariesForSelfExtract=true `
    -p:IncludeAllContentForSelfExtract=true `
    -p:EnableCompressionInSingleFile=true `
    -p:DebugType=None `
    -p:DebugSymbols=false `
    -o $output
if ($LASTEXITCODE -ne 0) { throw 'dotnet publish failed.' }

$exe = Join-Path $output 'DarkClean.exe'
if (-not (Test-Path $exe)) { throw "Publish completed but $exe was not found." }
Write-Host "Release ready: $exe" -ForegroundColor Green

# One zip next to the exe, ready to upload to a GitHub release.
$version = '1.0.0'
try {
    $project_xml = [xml](Get-Content $project)
    $found = $project_xml.Project.PropertyGroup | ForEach-Object { $_.Version } | Where-Object { $_ } | Select-Object -First 1
    if ($found) { $version = $found }
} catch { }

$zip = Join-Path $PSScriptRoot ("..\artifacts\DarkClean-" + $version + "-win-x64.zip")
$zip = [System.IO.Path]::GetFullPath($zip)
if (Test-Path $zip) { Remove-Item $zip -Force }
Compress-Archive -Path $exe -DestinationPath $zip -Force
Write-Host "Release archive ready: $zip" -ForegroundColor Green
