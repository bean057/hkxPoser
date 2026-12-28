<#
.SYNOPSIS
  Build hkxPoser (Release) and deploy the exe to the installed tool folder.

.DESCRIPTION
  1. Builds hkxPoser.sln in Release with Visual Studio's MSBuild.
  2. Backs up the installed hkxPoser.exe as hkxPoser.exe.bak-yyyyMMdd-HHmmss.
  3. Copies only hkxPoser.exe / hkxPoser.exe.config and hkxposer-cli.exe, props.fx
     and photo\*.py; data, resources and bin stay untouched.

.EXAMPLE
  .\scripts\build-release.ps1
  .\scripts\build-release.ps1 -NoDeploy
  .\scripts\build-release.ps1 -Target 'D:\util\hkxPoser-sse-002'
#>
param(
    [string]$Target = 'D:\util\hkxPoser-sse-002',
    [switch]$NoDeploy
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot

$vswhere = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio\Installer\vswhere.exe'
$msbuild = & $vswhere -latest -requires Microsoft.Component.MSBuild -find 'MSBuild\**\Bin\MSBuild.exe' | Select-Object -First 1
if (-not $msbuild) { throw 'MSBuild not found (install Visual Studio with .NET desktop development).' }

& $msbuild (Join-Path $root 'hkxPoser.sln') /p:Configuration=Release /v:m /nologo
if ($LASTEXITCODE -ne 0) { throw "Build failed (exit $LASTEXITCODE)." }

$built = Join-Path $root 'Release\hkxPoser.exe'
Write-Host "Built: $built"
if ($NoDeploy) { return }

if (-not (Test-Path $Target)) { throw "Deploy target not found: $Target" }
$running = Get-Process hkxPoser -ErrorAction SilentlyContinue |
    Where-Object { $_.Path -and $_.Path.StartsWith($Target, [StringComparison]::OrdinalIgnoreCase) }
if ($running) { throw "hkxPoser is running from $Target (PID $($running.Id -join ', ')). Close it and run again." }

$installed = Join-Path $Target 'hkxPoser.exe'
if (Test-Path $installed) {
    $backup = "$installed.bak-$(Get-Date -Format 'yyyyMMdd-HHmmss')"
    Copy-Item $installed $backup
    Write-Host "Backup: $backup"
}
Copy-Item $built $Target -Force
Copy-Item (Join-Path $root 'Release\hkxPoser.exe.config') $Target -Force
# command-line tool (same folder: it uses bin\ and resources\ of the install)
foreach ($name in 'hkxposer-cli.exe', 'hkxposer-cli.exe.config') {
    $file = Join-Path $root "Release\$name"
    if (Test-Path $file) { Copy-Item $file $Target -Force }
}
# shaders the editor compiles at start (props.fx: floor grid and scene props; shader.fx is not replaced)
foreach ($name in 'props.fx') {
    Copy-Item (Join-Path $root "Release\$name") $Target -Force
}
# photo -> pose scripts (Pose > Pose from Image, hkxposer-cli image-pose)
New-Item -ItemType Directory -Force (Join-Path $Target 'photo') | Out-Null
Copy-Item (Join-Path $root 'Release\photo\*.py') (Join-Path $Target 'photo') -Force
New-Item -ItemType Directory -Force (Join-Path $Target 'data\props') | Out-Null
Write-Host "Deployed to $Target"
