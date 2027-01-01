<#
.SYNOPSIS
  Deploys a package built by Publish-Erp.ps1 (run on the Windows Server, elevated).
.DESCRIPTION
  1. Backs up the database (skipped with -SkipBackup)
  2. Takes the site offline (app_offline.htm)
  3. Applies migrate.sql
  4. Keeps a copy of the current site in <SiteDir>.previous, then copies the new files
     (web.config is preserved; the Data Protection keys live outside the site folder)
  5. Brings the site online and smoke-tests it; on failure the previous files are restored
.EXAMPLE
  .\Deploy-Erp.ps1 -Package C:\drop\erp-20270101-1500.zip
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)] [string]$Package,
    [string]$SiteDir = 'C:\inetpub\erp',
    [string]$Database = 'ErpDb',
    [string]$SqlServer = 'localhost',
    [string]$HealthUrl = 'https://localhost/Account/Login',
    [string]$BackupScript = (Join-Path $PSScriptRoot 'Backup-ErpDb.ps1'),
    [switch]$SkipBackup
)
$ErrorActionPreference = 'Stop'

if (-not ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole('Administrators')) {
    throw 'Run this script from an elevated PowerShell.'
}
if (-not (Test-Path $Package)) { throw "Package not found: $Package" }

$work = Join-Path $env:TEMP ("erp-deploy-" + [guid]::NewGuid().ToString('N'))
Expand-Archive -Path $Package -DestinationPath $work
foreach ($p in 'app\Erp.Web.dll', 'migrate.sql') { if (-not (Test-Path (Join-Path $work $p))) { throw "Package is missing $p" } }

if (-not $SkipBackup) {
    Write-Host '==> Backing up database' -ForegroundColor Cyan
    & $BackupScript -Type Full -Database $Database -Server $SqlServer
}

$offline = Join-Path $SiteDir 'app_offline.htm'
$previous = "$SiteDir.previous"
$deployed = $false
try {
    Write-Host '==> Taking site offline' -ForegroundColor Cyan
    New-Item -ItemType Directory -Path $SiteDir -Force | Out-Null
    Set-Content $offline '<html><body style="font-family:Segoe UI;text-align:center;margin-top:20vh"><h2>Kinetix ERP is being updated</h2><p>Back in a minute.</p></body></html>' -Encoding UTF8

    Write-Host '==> Applying database migrations' -ForegroundColor Cyan
    & sqlcmd -S $SqlServer -d $Database -E -C -b -I -i (Join-Path $work 'migrate.sql')
    if ($LASTEXITCODE -ne 0) { throw 'Migration script failed; site files were not changed.' }

    Write-Host '==> Copying files' -ForegroundColor Cyan
    if (Test-Path $previous) { Remove-Item $previous -Recurse -Force }
    Copy-Item $SiteDir $previous -Recurse
    $deployed = $true
    & robocopy (Join-Path $work 'app') $SiteDir /MIR /NFL /NDL /NJH /NJS /NP /XF app_offline.htm web.config /XD logs | Out-Null
    if ($LASTEXITCODE -ge 8) { throw "robocopy failed ($LASTEXITCODE)" }
    $newWebConfig = Join-Path $work 'app\web.config'
    if (-not (Test-Path (Join-Path $SiteDir 'web.config')) -and (Test-Path $newWebConfig)) { Copy-Item $newWebConfig $SiteDir }
    Copy-Item (Join-Path $work 'VERSION.txt') $SiteDir -Force

    Remove-Item $offline -Force
    Write-Host '==> Smoke test' -ForegroundColor Cyan
    Start-Sleep -Seconds 3
    $ok = $false
    foreach ($i in 1..10) {
        try {
            $r = Invoke-WebRequest $HealthUrl -UseBasicParsing -TimeoutSec 30
            if ($r.StatusCode -eq 200) { $ok = $true; break }
        } catch { Start-Sleep -Seconds 3 }
    }
    if (-not $ok) { throw "Smoke test failed for $HealthUrl" }
    Write-Host 'Deployed OK.' -ForegroundColor Green
}
catch {
    Write-Warning $_.Exception.Message
    if ($deployed -and (Test-Path $previous)) {
        Write-Warning 'Rolling back site files (database migrations are NOT rolled back; they are additive - see the runbook).'
        & robocopy $previous $SiteDir /MIR /NFL /NDL /NJH /NJS /NP /XF app_offline.htm | Out-Null
    }
    if (Test-Path $offline) { Remove-Item $offline -Force }
    throw
}
finally {
    Remove-Item $work -Recurse -Force -ErrorAction SilentlyContinue
}
