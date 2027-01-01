# Kinetix ERP - Windows Server 2022 deployment runbook

Target: one Windows Server 2022 VM running IIS + SQL Server 2025 (same VM) and the ASP.NET Core (.NET 9) app
behind HTTPS. Scripts live in `scripts\deploy\`.

| Script | Where it runs | Purpose |
|---|---|---|
| `Publish-Erp.ps1` | dev machine | tests, publishes, generates `migrate.sql`, produces `artifacts\erp-<version>.zip` |
| `Deploy-Erp.ps1` | server (elevated) | backup, offline page, migrate, copy files, smoke test, auto-rollback of files |
| `Backup-ErpDb.ps1` | server | full / log backups with retention (Task Scheduler) |

> On a fresh machine PowerShell blocks unsigned scripts. Run them as
> `powershell -ExecutionPolicy Bypass -File .\Deploy-Erp.ps1 ...` or, for the session,
> `Set-ExecutionPolicy -Scope Process Bypass`.

Important facts about the app (verified in `Program.cs`):

- **Migrations are NOT applied automatically in Production** (only in Development). The deploy script applies them
  from an idempotent SQL script, so they are safe to re-run.
- The first `admin` user is created only if the setting `Seed:AdminPassword` is provided, and it must change the
  password at first sign-in. Password rules: at least 10 characters, with an upper-case letter, a lower-case letter
  and a digit.
- Data Protection keys (login/antiforgery cookies) are stored in `C:\ProgramData\Erp\keys` unless
  `DataProtection:KeysPath` is set. **Back this folder up and never delete it**, otherwise everybody is logged out.
- Connection string key: `ConnectionStrings:ErpDb` (environment variable `ConnectionStrings__ErpDb`).
- The language choice is a browser cookie; nothing to configure on the server.

---

## 1. Decisions and prerequisites

- [ ] DNS name, e.g. `erp.example.com`, pointing at the VM's public IP.
- [ ] TLS certificate for that name (purchased, or free via [win-acme](https://www.win-acme.com/)).
- [ ] Sizing guideline: 4 vCPU / 16 GB RAM / 100 GB SSD for a small team. Put backups on a **separate disk** (`D:`) and
      also copy them off the VM.
- [ ] Cloud firewall / security group: allow inbound **80 and 443** only. Allow **3389 (RDP)** only from your own
      IP or a VPN. **Do not expose 1433.**
- [ ] A strong password for the first admin (`Seed:AdminPassword`).

## 2. Prepare the server (once)

Run in an elevated PowerShell.

```powershell
# 2.1 IIS
Install-WindowsFeature Web-Server, Web-Mgmt-Tools, Web-Stat-Compression, Web-Http-Logging, Web-Filtering

# 2.2 .NET 9 Hosting Bundle (runtime + ASP.NET Core IIS module)
# Download "Hosting Bundle" from https://dotnet.microsoft.com/download/dotnet/9.0 then:
.\dotnet-hosting-9.0.x-win.exe /quiet /norestart
iisreset

# 2.3 Time zone (example)
tzutil /s "China Standard Time"
```

Install **SQL Server 2025** (Database Engine only) and the command-line utilities (`sqlcmd`; the scripts use it). Then
set **max server memory** so SQL Server leaves room for IIS, e.g. on a 16 GB VM use 10 GB:

```powershell
sqlcmd -S localhost -E -C -Q "EXEC sp_configure 'show advanced options',1; RECONFIGURE; EXEC sp_configure 'max server memory (MB)',10240; RECONFIGURE;"
```

## 3. Create the folders, database, site and identities (once)

### 3.1 Folders

```powershell
New-Item -ItemType Directory C:\inetpub\erp, C:\ProgramData\Erp\keys, D:\Backups\Erp, C:\erp-scripts -Force
```

Copy `scripts\deploy\*.ps1` into `C:\erp-scripts`.

### 3.2 Application pool and database access

```powershell
Import-Module WebAdministration
New-WebAppPool ErpPool
Set-ItemProperty IIS:\AppPools\ErpPool managedRuntimeVersion ''          # No Managed Code

icacls C:\inetpub\erp          /grant "IIS AppPool\ErpPool:(OI)(CI)RX" | Out-Null
icacls C:\ProgramData\Erp\keys /grant "IIS AppPool\ErpPool:(OI)(CI)M"  | Out-Null
icacls D:\Backups\Erp          /grant "NT SERVICE\MSSQLSERVER:(OI)(CI)M" | Out-Null   # SQL Server writes backups here
```

Create the database and give the pool identity access (Windows-auth variant, the same server):

```powershell
sqlcmd -S localhost -E -C -Q "CREATE DATABASE ErpDb; ALTER DATABASE ErpDb SET RECOVERY FULL;"
sqlcmd -S localhost -E -C -Q "CREATE LOGIN [IIS APPPOOL\ErpPool] FROM WINDOWS; USE ErpDb; CREATE USER [IIS APPPOOL\ErpPool] FOR LOGIN [IIS APPPOOL\ErpPool]; ALTER ROLE db_owner ADD MEMBER [IIS APPPOOL\ErpPool];"
```

`db_owner` is the safe starting point. Since migrations in Production are applied by the deploy script (run by an
administrator), you may later reduce the pool user to `db_datareader` + `db_datawriter` + `EXECUTE`; verify that on a
staging copy first. If SQL Server runs on a different machine, use a dedicated SQL login and put its credentials in the
connection string instead of `Trusted_Connection=True`.

### 3.3 Secrets as application-pool environment variables

These are stored in `applicationHost.config` for the pool, so they survive every redeploy (web.config is not touched).

```powershell
$appcmd = "$env:windir\system32\inetsrv\appcmd.exe"
function Set-PoolEnv($name, $value) {
    & $appcmd set config -section:system.applicationHost/applicationPools "/-[name='ErpPool'].environmentVariables.[name='$name']" 2>$null | Out-Null
    & $appcmd set config -section:system.applicationHost/applicationPools "/+[name='ErpPool'].environmentVariables.[name='$name',value='$value']" | Out-Null
}
Set-PoolEnv 'ASPNETCORE_ENVIRONMENT'   'Production'
Set-PoolEnv 'ConnectionStrings__ErpDb' 'Server=localhost;Database=ErpDb;Trusted_Connection=True;TrustServerCertificate=True;MultipleActiveResultSets=true'
Set-PoolEnv 'Seed__AdminPassword'      '<strong initial admin password>'
Set-PoolEnv 'DataProtection__KeysPath' 'C:\ProgramData\Erp\keys'
```

Remove the seed password after the first sign-in:
`appcmd set config -section:system.applicationHost/applicationPools "/-[name='ErpPool'].environmentVariables.[name='Seed__AdminPassword']"`.

### 3.4 Website, HTTPS and HTTP to HTTPS redirect

```powershell
New-Website -Name Erp -PhysicalPath C:\inetpub\erp -ApplicationPool ErpPool -HostHeader erp.example.com -Port 80
```

1. Import the certificate (`Import-PfxCertificate`), or run win-acme to issue one for `erp.example.com`.
2. Add an HTTPS (443) binding with that certificate: IIS Manager -> Sites -> Erp -> Bindings.
3. The app already calls `UseHttpsRedirection()` and HSTS in Production, so plain HTTP requests are redirected. If the
   log says "Failed to determine the https port", add `Set-PoolEnv 'ASPNETCORE_HTTPS_PORT' '443'`.

Use `-HealthUrl https://erp.example.com/Account/Login` with `Deploy-Erp.ps1` when the site has a host-header binding
(the default is `https://localhost/Account/Login`, which only works if a matching binding and certificate exist).

### 3.5 Windows firewall

```powershell
New-NetFirewallRule -DisplayName 'ERP HTTP/HTTPS' -Direction Inbound -Protocol TCP -LocalPort 80,443 -Action Allow
# SQL Server 1433 stays closed to the outside.
```

## 4. First deployment

On the **dev machine**:

```powershell
.\scripts\deploy\Publish-Erp.ps1       # runs the test suite (about 3 min), then builds artifacts\erp-<version>.zip
# add -SkipTests only if you have just run them
```

Copy the zip to the server (RDP drive redirection, `scp`, or cloud storage), then on the **server** (elevated):

```powershell
cd C:\erp-scripts
.\Deploy-Erp.ps1 -Package C:\drop\erp-<version>.zip -HealthUrl https://erp.example.com/Account/Login -SkipBackup
```

`-SkipBackup` is only for the very first deployment, when the database is empty.

After it prints `Deployed OK.`:

1. Browse to `https://erp.example.com`, sign in as `admin` with the seed password, and change it.
2. Remove `Seed__AdminPassword` from the pool (section 3.3).
3. Create the users and roles (Administration -> Users), as in `docs\uat\01-end-to-end-user-stories.md`.
4. Install the backup tasks (section 6).

## 5. Routine updates

```powershell
# dev machine
git pull ; .\scripts\deploy\Publish-Erp.ps1
# server
.\Deploy-Erp.ps1 -Package C:\drop\erp-<new version>.zip -HealthUrl https://erp.example.com/Account/Login
```

What the script does, in order: full DB backup -> `app_offline.htm` (users see an "updating" page) -> migrations ->
previous site copied to `C:\inetpub\erp.previous` -> new files mirrored in (`web.config` and `logs` are preserved) ->
offline page removed -> smoke test on the login page. If the copy or the smoke test fails, the site files are
restored from `erp.previous` automatically.

**Rollback notes**

- File rollback is automatic on failure, or manual:
  `robocopy C:\inetpub\erp.previous C:\inetpub\erp /MIR /XF web.config`.
- Migrations are not undone by a file rollback. Keep migrations additive (new columns/tables) so the previous version
  still runs against the newer schema. If a migration must really be undone, restore the backup taken just before the
  deploy (section 6.3); this loses data entered after that moment.

## 6. Backups

### 6.1 Schedule (Task Scheduler)

```powershell
$run = 'powershell.exe -NoProfile -ExecutionPolicy Bypass -File C:\erp-scripts\Backup-ErpDb.ps1'
schtasks /Create /TN "ERP Backup Full" /SC DAILY /ST 01:30 /RU SYSTEM /TR "$run -Type Full -BackupDir D:\Backups\Erp"
schtasks /Create /TN "ERP Backup Log"  /SC MINUTE /MO 30    /RU SYSTEM /TR "$run -Type Log -BackupDir D:\Backups\Erp"
```

- The account running the task needs permission to back up the database. On SQL Server 2025 the local
  Administrators group is not a SQL login by default, so `SYSTEM` will fail unless you grant it, e.g.
  `CREATE LOGIN [NT AUTHORITY\SYSTEM] FROM WINDOWS; USE ErpDb; CREATE USER [NT AUTHORITY\SYSTEM] FOR LOGIN [NT AUTHORITY\SYSTEM]; ALTER ROLE db_backupoperator ADD MEMBER [NT AUTHORITY\SYSTEM];`
  Alternatively run the tasks as the Windows account you used as SQL administrator during setup.
- `Deploy-Erp.ps1` also needs a SQL-authorised account (it runs migrations and a backup): run it as that administrator.
- The SQL Server service account needs write access to the backup folder (done in 3.2). Without it SQL Server returns
  *Operating system error 5 (Access is denied)*.
- Log backups need the FULL recovery model and at least one earlier full backup (the script tells you otherwise).
- `-RetentionDays` (default 14) prunes old `.bak` / `.trn` files. Every full backup is checked with `RESTORE VERIFYONLY`.

### 6.2 Off-VM copy

A backup on the same VM does not survive losing the VM. Copy `D:\Backups\Erp` and `C:\ProgramData\Erp\keys` every
night to cloud object storage or another server (`azcopy`, `aws s3 sync`, or `robocopy` to a file share).

### 6.3 Restore (rehearse this once before go-live)

Stop the site first (drop an `app_offline.htm` into `C:\inetpub\erp`), and remove it afterwards.

```sql
RESTORE DATABASE ErpDb FROM DISK = N'D:\Backups\Erp\ErpDb_full_<stamp>.bak' WITH NORECOVERY, REPLACE;
RESTORE LOG      ErpDb FROM DISK = N'D:\Backups\Erp\ErpDb_log_<stamp>.trn' WITH NORECOVERY;  -- repeat in order
RESTORE DATABASE ErpDb WITH RECOVERY;
```

To rehearse, restore under another name (`WITH MOVE`) and point a staging site at it.

## 7. Monitoring and maintenance

- **Uptime:** an external monitor on `https://erp.example.com/Account/Login` (expect HTTP 200).
- **Logs:** IIS logs in `C:\inetpub\logs\LogFiles`; application errors in Event Viewer -> Windows Logs -> Application
  (source *IIS AspNetCore Module V2*). For a start-up problem, temporarily set `stdoutLogEnabled="true"` in
  `C:\inetpub\erp\web.config` (create the `logs` folder first) and switch it off again afterwards.
- **Disk space:** alert at 80% on `C:` and `D:`.
- **Windows Update:** a monthly patch window; take a backup first and check the site afterwards.
- **Certificate renewal:** win-acme renews automatically through a scheduled task; otherwise set a reminder 30 days
  before expiry.
- **.NET runtime updates:** install newer Hosting Bundle versions, then `iisreset`.

## 8. Go-live checklist

- [ ] HTTPS only, valid certificate, HTTP redirects to HTTPS.
- [ ] Port 1433 closed to the internet; RDP restricted to known IPs or a VPN.
- [ ] `Seed__AdminPassword` removed and the admin password changed; UAT test users removed or disabled.
- [ ] `ASPNETCORE_ENVIRONMENT` is `Production` (no developer exception pages).
- [ ] Backup jobs have run successfully, the off-VM copy works, and a restore has been rehearsed.
- [ ] `C:\ProgramData\Erp\keys` is included in the backup; only the pool identity and administrators can write to it.
- [ ] Windows Defender and Windows Update are on; the local administrator password is strong and unique.
- [ ] Consider a WAF or CDN (Cloudflare, Azure Front Door) in front of the site for rate limiting of the sign-in page.

## 9. Troubleshooting

| Symptom | Likely cause / fix |
|---|---|
| HTTP 500.19 | Hosting Bundle missing, or installed before IIS: reinstall the bundle, then `iisreset`. |
| HTTP 500.30 (start failure) | Read Event Viewer or enable the stdout log. Usually a bad connection string or missing DB permission for `IIS APPPOOL\ErpPool`. |
| Everyone is logged out after a deploy | Keys folder missing or not writable (3.2), or `DataProtection__KeysPath` changed. |
| Cannot sign in on a fresh database | `Seed__AdminPassword` was missing or too weak (10+ chars, upper, lower, digit) when the site first started. Fix it, then `Restart-WebAppPool ErpPool`. |
| Pages show English only | `Resources\i18n` missing from the site folder. Redeploy the package (the publish script refuses to zip without it). |
| "running scripts is disabled" | Use `-ExecutionPolicy Bypass` (see the top of this file). |
| Backup "Access is denied" (error 5) | Grant the SQL Server service account write access to the backup folder (3.2). |
