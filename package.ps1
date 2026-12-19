param(
    [string]$Version = "v1.3.3"
)

$ErrorActionPreference = "Stop"

& (Join-Path $PSScriptRoot "build.ps1")
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

$distDir = Join-Path $PSScriptRoot "dist"
$stageDir = Join-Path $distDir "UUAutoPaste-$Version-win-x64"
$zipPath = Join-Path $distDir "UUAutoPaste-$Version-win-x64.zip"

if (Test-Path $stageDir) { Remove-Item $stageDir -Recurse -Force }
if (Test-Path $zipPath) { Remove-Item $zipPath -Force }
New-Item -ItemType Directory -Path $stageDir -Force | Out-Null

Copy-Item (Join-Path $PSScriptRoot "UUAutoPaste.exe") $stageDir
Copy-Item (Join-Path $PSScriptRoot "README.md") $stageDir
Copy-Item (Join-Path $PSScriptRoot "LICENSE") $stageDir

Compress-Archive -Path (Join-Path $stageDir "*") -DestinationPath $zipPath -Force
Remove-Item $stageDir -Recurse -Force

Write-Output "Packaged: $zipPath"
