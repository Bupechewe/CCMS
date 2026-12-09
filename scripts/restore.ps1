<#
.SYNOPSIS
  Restores a backup made by backup.ps1: the database and the attachment folder.
.DESCRIPTION
  Run on the computer that runs SQL Server, with the API stopped.
  Checks every file against the manifest before changing anything, restores, then checks that every attachment
  the database refers to is present with the recorded SHA-256.
  Without -Replace it refuses to overwrite an existing database or a folder that has files in it. With -Replace the
  database is overwritten; existing folders are renamed aside, not deleted.
.EXAMPLE
  .\restore.ps1 -Server .\SQLEXPRESS -Database ComplaintManagement -StoragePath D:\ccms-private-storage `
    -BackupFolder E:\ccms-backups\ccms-backup-20270101-010000 -TrustServerCertificate
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)] [string] $Server,
    [Parameter(Mandatory)] [ValidatePattern('^[A-Za-z0-9_\-]+$')] [string] $Database,
    [Parameter(Mandatory)] [string] $StoragePath,
    [Parameter(Mandatory)] [string] $BackupFolder,
    [string] $KeysPath,
    [string] $SqlUser,
    [switch] $TrustServerCertificate,
    [switch] $Replace
)

$ErrorActionPreference = 'Stop'
. "$PSScriptRoot\backup-common.ps1"

$folder = (Resolve-Path -LiteralPath $BackupFolder).Path
$manifestPath = Join-Path $folder 'manifest.json'
if (-not (Test-Path -LiteralPath $manifestPath)) { throw 'This folder has no manifest.json, so the backup is unfinished or not a CCMS backup.' }
$manifest = Get-Content -LiteralPath $manifestPath -Raw -Encoding UTF8 | ConvertFrom-Json
foreach ($file in $manifest.files) {
    $path = Join-Path $folder $file.path
    if (-not (Test-Path -LiteralPath $path)) { throw "The backup is missing $($file.path)" }
    if ((Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash -ne $file.sha256) { throw "The backup file $($file.path) has changed" }
}

$exists = (Invoke-Sql "SELECT CASE WHEN DB_ID(N'$Database') IS NULL THEN 0 ELSE 1 END" | Select-Object -First 1).Trim() -eq '1'
if ($exists -and -not $Replace) { throw "The database $Database already exists. Add -Replace to overwrite it." }
foreach ($target in @($StoragePath, $KeysPath) | Where-Object { $_ }) {
    if ((Test-Path -LiteralPath $target) -and (Get-ChildItem -LiteralPath $target -Force | Select-Object -First 1) -and -not $Replace) {
        throw "The folder $target is not empty. Add -Replace to set it aside and restore."
    }
}

$bakSql = (Join-Path $folder 'database.bak').Replace("'", "''")
Invoke-Sql "RESTORE VERIFYONLY FROM DISK = N'$bakSql' WITH CHECKSUM" | Out-Null

# Put the data and log files in this server's default folders, named after the target database.
$dataPath = (Invoke-Sql "SELECT CONVERT(nvarchar(260), SERVERPROPERTY('InstanceDefaultDataPath'))" | Select-Object -First 1).Trim()
$logPath = (Invoke-Sql "SELECT CONVERT(nvarchar(260), SERVERPROPERTY('InstanceDefaultLogPath'))" | Select-Object -First 1).Trim()
$moves = @()
$number = 0
foreach ($line in Invoke-Sql "RESTORE FILELISTONLY FROM DISK = N'$bakSql'") {
    $columns = $line.Split('|')
    if ($columns.Count -lt 3) { continue }
    $number++
    $logical = $columns[0].Replace("'", "''")
    $target = if ($columns[2] -eq 'L') { Join-Path $logPath "${Database}_$number.ldf" } else { Join-Path $dataPath "${Database}_$number.mdf" }
    $moves += "MOVE N'$logical' TO N'$($target.Replace("'", "''"))'"
}
if (-not $moves) { throw 'The backup lists no database files.' }

$restore = "RESTORE DATABASE [$Database] FROM DISK = N'$bakSql' WITH CHECKSUM, RECOVERY, $($moves -join ', ')"
if ($exists) {
    $restore = "ALTER DATABASE [$Database] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; $restore, REPLACE; ALTER DATABASE [$Database] SET MULTI_USER"
}
Invoke-Sql $restore | Out-Null

$stamp = [DateTime]::UtcNow.ToString('yyyyMMdd-HHmmss')
function Restore-Folder([string] $From, [string] $To) {
    if ((Test-Path -LiteralPath $To) -and (Get-ChildItem -LiteralPath $To -Force | Select-Object -First 1)) {
        $aside = "$($To.TrimEnd('\'))-before-restore-$stamp"
        Move-Item -LiteralPath $To -Destination $aside
        Write-Output "Existing folder set aside: $aside"
    }
    Copy-Folder $From $To
}
Restore-Folder (Join-Path $folder 'attachments') $StoragePath
if ($KeysPath -and (Test-Path -LiteralPath (Join-Path $folder 'keys'))) { Restore-Folder (Join-Path $folder 'keys') $KeysPath }

$checked = 0
$problems = 0
foreach ($line in Invoke-Sql 'SELECT StorageKey, Sha256Hash FROM ComplaintAttachments WHERE StorageKey IS NOT NULL AND PurgedAt IS NULL' $Database) {
    $columns = $line.Split('|')
    if ($columns.Count -ne 2) { continue }
    $checked++
    $path = Join-Path $StoragePath "$($columns[0]).bin"
    if (-not (Test-Path -LiteralPath $path) -or (Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash -ne $columns[1]) { $problems++ }
}
if ($problems) { throw "Restored, but $problems of $checked attachments are missing or do not match. Do not start the application on this copy." }
Write-Output "Restore complete: database $Database, $checked attachments verified."
