$ErrorActionPreference = 'Stop'
$project = Join-Path $PSScriptRoot '..\DarkClean.csproj'
dotnet restore $project
if ($LASTEXITCODE -ne 0) { throw 'dotnet restore failed.' }
dotnet build $project -c Debug
if ($LASTEXITCODE -ne 0) { throw 'dotnet build failed.' }
