<#
.SYNOPSIS
  Backs up the CCMS database and the attachment folder together, with a file list that restore checks against.
.DESCRIPTION
  Run on the computer that runs SQL Server. Makes <Destination>\ccms-backup-<UTC time>\ containing
  database.bak, attachments\, keys\ (when -KeysPath is given) and manifest.json (SHA-256 of every file).
  The database is backed up first and the files are copied after it, so every file the database refers to is
  already there. The API may keep running.
  The SQL Server service account must be able to write to the destination folder.
.EXAMPLE
  .\backup.ps1 -Server .\SQLEXPRESS -Database ComplaintManagement -StoragePath D:\ccms-private-storage `
    -Destination E:\ccms-backups -TrustServerCertificate -KeepDays 14
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)] [string] $Server,
    [Parameter(Mandatory)] [ValidatePattern('^[A-Za-z0-9_\-]+$')] [string] $Database,
    [Parameter(Mandatory)] [string] $StoragePath,
    [Parameter(Mandatory)] [string] $Destination,
    # The Data Protection key folder, when DataProtection:KeyStore is Folder.
    [string] $KeysPath,
    # SQL sign-in name. The password is read from the SQLCMDPASSWORD environment variable. Omit for Windows sign-in.
    [string] $SqlUser,
    # For a server with a self-signed certificate, such as a local SQL Server Express.
    [switch] $TrustServerCertificate,
    # Delete earlier backup folders older than this many days. 0 keeps everything.
    [int] $KeepDays = 0
)

$ErrorActionPreference = 'Stop'
. "$PSScriptRoot\backup-common.ps1"

if (-not (Test-Path -LiteralPath $StoragePath -PathType Container)) { throw "Attachment folder not found: $StoragePath" }
if ($KeysPath -and -not (Test-Path -LiteralPath $KeysPath -PathType Container)) { throw "Key folder not found: $KeysPath" }

New-Item -ItemType Directory -Force -Path $Destination | Out-Null
$stamp = [DateTime]::UtcNow.ToString('yyyyMMdd-HHmmss')
$folder = Join-Path (Resolve-Path -LiteralPath $Destination).Path "ccms-backup-$stamp"
if (Test-Path -LiteralPath $folder) { throw "A backup folder with this name already exists: $folder" }
New-Item -ItemType Directory -Path $folder | Out-Null

$bak = Join-Path $folder 'database.bak'
$bakSql = $bak.Replace("'", "''")
Invoke-Sql "BACKUP DATABASE [$Database] TO DISK = N'$bakSql' WITH COPY_ONLY, CHECKSUM, INIT" | Out-Null
Invoke-Sql "RESTORE VERIFYONLY FROM DISK = N'$bakSql' WITH CHECKSUM" | Out-Null

Copy-Folder $StoragePath (Join-Path $folder 'attachments')
if ($KeysPath) { Copy-Folder $KeysPath (Join-Path $folder 'keys') }

$files = @(Get-ChildItem -LiteralPath $folder -Recurse -File -Force | ForEach-Object {
    [ordered]@{ path = $_.FullName.Substring($folder.Length + 1); sha256 = (Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).Hash }
})
$manifest = [ordered]@{ createdUtc = [DateTime]::UtcNow.ToString('o'); database = $Database; files = $files }
# Written last: a folder without it is an unfinished backup.
$manifest | ConvertTo-Json -Depth 4 | Set-Content -LiteralPath (Join-Path $folder 'manifest.json') -Encoding UTF8

if ($KeepDays -gt 0) {
    $limit = [DateTime]::UtcNow.AddDays(-$KeepDays).ToString('yyyyMMdd-HHmmss')
    Get-ChildItem -LiteralPath $Destination -Directory |
        Where-Object { $_.Name -match '^ccms-backup-(\d{8}-\d{6})$' -and $Matches[1] -lt $limit -and
            (Test-Path -LiteralPath (Join-Path $_.FullName 'manifest.json')) } |
        ForEach-Object { Remove-Item -LiteralPath $_.FullName -Recurse -Force; Write-Output "Removed old backup $($_.Name)" }
}

Write-Output "Backup complete: $folder ($($files.Count) files)"
