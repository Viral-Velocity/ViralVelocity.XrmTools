<#
.SYNOPSIS
  Builds the four Viral Velocity XrmTools and packs them for the XrmToolBox Tool Library.
.EXAMPLE
  .\build.ps1            # build + pack into .\artifacts
  .\build.ps1 -Install   # also copy the DLLs into your XrmToolBox Plugins folder for testing
#>
param(
    [switch]$Install,
    [string]$Configuration = "Release"
)
$ErrorActionPreference = "Stop"
$root = $PSScriptRoot

dotnet build "$root\ViralVelocity.XrmTools.sln" -c $Configuration
if ($LASTEXITCODE -ne 0) { throw "Build failed" }

dotnet pack "$root\ViralVelocity.XrmTools.sln" -c $Configuration --no-build
if ($LASTEXITCODE -ne 0) { throw "Pack failed" }
Write-Host "Packages are in $root\artifacts" -ForegroundColor Green

if ($Install) {
    $plugins = Join-Path $env:APPDATA "MscrmTools\XrmToolBox\Plugins"
    if (-not (Test-Path $plugins)) { throw "XrmToolBox Plugins folder not found at $plugins. Run XrmToolBox once first." }
    Get-ChildItem "$root\src\*\bin\$Configuration\ViralVelocity.*.dll" | ForEach-Object {
        Copy-Item $_.FullName -Destination $plugins -Force
        Write-Host "Installed $($_.Name)"
    }
    Write-Host "Restart XrmToolBox to load the tools." -ForegroundColor Green
}
