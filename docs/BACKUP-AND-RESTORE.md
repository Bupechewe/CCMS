# Backup and restore

CCMS keeps data in two places that belong together: the SQL Server database and the private attachment folder (`AttachmentStorage:RootPath`). A database without its files is an incomplete copy. Two scripts in `scripts/` handle both. They run in Windows PowerShell on the computer that runs SQL Server and need `sqlcmd`.

## What else to keep

| Item | Why | How |
|---|---|---|
| Data Protection keys | Emailed links and saved retry results stop working without them | With `DataProtection:KeyStore` = `Database` they are in the database backup. With `Folder`, pass `-KeysPath` |
| `Security:CodeHashKey`, `Jwt:SigningKey` | Without the code key, backup codes stop working | Keep a copy in a password manager. They are not in the backup |
| The other production settings | Needed to rebuild the server | Keep a private copy outside Git |

## Make a backup

Create the destination folder once and let the SQL Server service write to it. For a default Express installation:

```powershell
New-Item -ItemType Directory -Force E:\ccms-backups
icacls E:\ccms-backups /grant 'NT Service\MSSQL$SQLEXPRESS:(OI)(CI)M'
```

Then:

```powershell
.\scripts\backup.ps1 -Server .\SQLEXPRESS -Database <database> -StoragePath <attachment folder> `
  -Destination E:\ccms-backups -TrustServerCertificate
```

- Add `-KeysPath <folder>` when the keys are kept in a folder.
- Add `-SqlUser <name>` for a SQL sign-in, with the password in the `SQLCMDPASSWORD` environment variable.
- Add `-KeepDays 14` to delete backup folders older than 14 days. The default keeps everything.
- Leave out `-TrustServerCertificate` when SQL Server has a certificate the computer trusts.

Each run makes `ccms-backup-<UTC time>\` with `database.bak`, `attachments\`, `keys\` (if given) and `manifest.json`, which lists the SHA-256 of every file. A folder without `manifest.json` is an unfinished backup. The API may keep running: the database is copied first and the files after it.

## Restore

Stop the API first.

```powershell
.\scripts\restore.ps1 -Server .\SQLEXPRESS -Database <database> -StoragePath <attachment folder> `
  -BackupFolder E:\ccms-backups\ccms-backup-<time> -TrustServerCertificate
```

The script checks every backup file against the manifest, restores the database and the files, then checks that every attachment the database refers to is present with the recorded hash. It refuses to overwrite an existing database or a folder with files in it. `-Replace` overwrites the database and renames existing folders aside (`...-before-restore-<time>`); delete those once the restore is confirmed.

After a restore:

1. Start the API and open `/api/health`.
2. Sign in and open a complaint that has an attachment; download it.
3. Accounts deleted after the backup was taken are back. The account deletion job anonymizes again those whose grace period has ended, but a deletion requested after the backup is not known to the restored copy: repeat it.
4. Check the notification queue before turning on `NotificationDelivery:Enabled`, so that old emails are not sent again.

## Schedule it (on the chosen server)

Nothing is scheduled yet. On Windows, once, from an administrator PowerShell, with paths for that server:

```powershell
$arguments = '-NoProfile -ExecutionPolicy Bypass -File "C:\ccms\scripts\backup.ps1" -Server .\SQLEXPRESS ' +
  '-Database <database> -StoragePath "D:\ccms-private-storage" -Destination "E:\ccms-backups" -TrustServerCertificate -KeepDays 14'
Register-ScheduledTask -TaskName 'CCMS nightly backup' `
  -Action (New-ScheduledTaskAction -Execute 'powershell.exe' -Argument $arguments) `
  -Trigger (New-ScheduledTaskTrigger -Daily -At 01:00) `
  -User '<service account>' -Password (Read-Host 'Password for the service account')
```

The task account needs permission to read the attachment folder, write to the destination and back up the database.

- Copy the backups to a second place that is not the database server (another computer or cloud storage). Keeping weekly copies there for four weeks is a sensible start.
- Backups contain personal data. Keep them on encrypted storage with access limited to the people who restore. SQL Server Express cannot encrypt backup files itself.
- Make a failed run visible: check the task's last result daily, or send an alert from a wrapper script when it is not 0.
- Rehearse a restore onto a spare database after setting up, and again after any change to the setup.

SQL Server on Linux needs its own scheduling and shell versions of these steps; the scripts are written for Windows.

## Recovering a lost server

1. Install SQL Server, the .NET 11 runtime and the web server.
2. Put back the production settings and keys.
3. Restore the newest good backup with the script.
4. Deploy the API and web application of the same version, then apply any newer migrations.
5. Check `/api/health`, sign in, download an attachment.
6. Point the domain at the new server.

## Rehearsal record

8 December 2026, on a throwaway database and temporary folders on the development computer (SQL Server Express): 3 complaints, 3 messages and 3 attachments. Backed up, dropped the database and deleted the attachment folder, restored. Row counts and row checksums of the complaint, message and attachment tables matched, all 3 file hashes matched, and the application served the restored attachments with the recorded size and hash. A changed backup file was refused, an existing database was not overwritten without `-Replace`, and with `-Replace` the existing folder was set aside.
