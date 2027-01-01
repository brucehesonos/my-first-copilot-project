<#
.SYNOPSIS
  Builds a release package (run on the dev machine, from anywhere in the repo).
.DESCRIPTION
  Produces artifacts\erp-<version>.zip containing:
    app\        framework-dependent publish output (includes Resources\i18n)
    migrate.sql idempotent EF Core migration script (safe to re-run)
  Copy the zip to the server and run scripts\deploy\Deploy-Erp.ps1 there.
.PARAMETER SkipTests
  Skip the test run (not recommended).
#>
[CmdletBinding()]
param(
    [string]$Version = (Get-Date -Format 'yyyyMMdd-HHmm'),
    [switch]$SkipTests
)
$ErrorActionPreference = 'Stop'
$repo = (git -C $PSScriptRoot rev-parse --show-toplevel).Trim()
Set-Location $repo

function Run($exe, $argList) {
    & $exe @argList
    if ($LASTEXITCODE -ne 0) { throw "$exe $($argList -join ' ') failed with exit code $LASTEXITCODE" }
}

if (-not $SkipTests) {
    Write-Host '==> Running tests' -ForegroundColor Cyan
    Run dotnet @('test', 'Erp.sln', '--nologo', '-v', 'q')
}

$stage = Join-Path $repo "artifacts\stage-$Version"
$zip   = Join-Path $repo "artifacts\erp-$Version.zip"
if (Test-Path $stage) { Remove-Item $stage -Recurse -Force }
New-Item -ItemType Directory -Path "$stage\app" -Force | Out-Null

Write-Host '==> Publishing (Release)' -ForegroundColor Cyan
Run dotnet @('publish', 'src\Erp.Web\Erp.Web.csproj', '-c', 'Release', '-o', "$stage\app", '--nologo')

if (-not (Test-Path "$stage\app\Resources\i18n")) { throw 'Resources\i18n is missing from the publish output.' }

Write-Host '==> Generating idempotent migration script' -ForegroundColor Cyan
Run dotnet @('tool', 'restore')
Run dotnet @('ef', 'migrations', 'script', '--idempotent',
    '-p', 'src\Erp.Infrastructure', '-s', 'src\Erp.Web', '-c', 'ErpDbContext',
    '-o', "$stage\migrate.sql")

Set-Content "$stage\VERSION.txt" "$Version`ncommit $((git rev-parse --short HEAD).Trim())" -Encoding ASCII

Write-Host '==> Zipping' -ForegroundColor Cyan
if (Test-Path $zip) { Remove-Item $zip -Force }
Compress-Archive -Path "$stage\*" -DestinationPath $zip
Remove-Item $stage -Recurse -Force

Write-Host "Done: $zip" -ForegroundColor Green
