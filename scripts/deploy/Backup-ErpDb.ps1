<#
.SYNOPSIS
  Backs up the ERP database (run on the SQL Server host; schedule with Task Scheduler).
.DESCRIPTION
  -Type Full  : full backup (nightly)
  -Type Log   : transaction-log backup (every 15-60 min; requires FULL recovery model + one prior full backup)
  Files go to <BackupDir>\<Database>_<type>_<timestamp>.bak|.trn and files older than -RetentionDays are deleted.
  Uses Windows auth of the account running the script (needs BACKUP DATABASE permission).
.EXAMPLE
  .\Backup-ErpDb.ps1 -Type Full
  .\Backup-ErpDb.ps1 -Type Log -RetentionDays 7
#>
[CmdletBinding()]
param(
    [ValidateSet('Full', 'Log')] [string]$Type = 'Full',
    [string]$Database = 'ErpDb',
    [string]$Server = 'localhost',
    [string]$BackupDir = 'D:\Backups\Erp',
    [int]$RetentionDays = 14
)
$ErrorActionPreference = 'Stop'

function Sql($query) {
    $out = & sqlcmd -S $Server -E -C -b -h -1 -W -Q $query 2>&1
    if ($LASTEXITCODE -ne 0) { throw "sqlcmd failed: $out" }
    $out
}

New-Item -ItemType Directory -Path $BackupDir -Force | Out-Null
$stamp = Get-Date -Format 'yyyyMMdd_HHmmss'

if ($Type -eq 'Full') {
    $file = Join-Path $BackupDir "${Database}_full_$stamp.bak"
    Sql "BACKUP DATABASE [$Database] TO DISK = N'$file' WITH COMPRESSION, CHECKSUM, INIT, STATS = 10" | Out-Null
    Sql "RESTORE VERIFYONLY FROM DISK = N'$file' WITH CHECKSUM" | Out-Null
}
else {
    $recovery = (Sql "SET NOCOUNT ON; SELECT recovery_model_desc FROM sys.databases WHERE name = N'$Database'") | Select-Object -First 1
    if ($recovery -ne 'FULL') { throw "Log backups need the FULL recovery model (currently '$recovery'). Run: ALTER DATABASE [$Database] SET RECOVERY FULL; then take a full backup." }
    $file = Join-Path $BackupDir "${Database}_log_$stamp.trn"
    Sql "BACKUP LOG [$Database] TO DISK = N'$file' WITH COMPRESSION, CHECKSUM, INIT" | Out-Null
}

Get-ChildItem $BackupDir -Include *.bak, *.trn -Recurse |
    Where-Object LastWriteTime -lt (Get-Date).AddDays(-$RetentionDays) |
    Remove-Item -Force

Write-Host "Backup OK: $file ($([math]::Round((Get-Item $file).Length / 1MB, 1)) MB)"
