# Shared by backup.ps1 and restore.ps1. Uses their -Server, -SqlUser and -TrustServerCertificate values.

function Invoke-Sql([string] $Query, [string] $InDatabase = 'master') {
    $arguments = @('-S', $Server, '-d', $InDatabase, '-b', '-h', '-1', '-W', '-s', '|')
    if ($SqlUser) { $arguments += @('-U', $SqlUser) } else { $arguments += '-E' }
    if ($TrustServerCertificate) { $arguments += '-C' }
    $output = & sqlcmd @arguments -Q "SET NOCOUNT ON; $Query"
    if ($LASTEXITCODE -ne 0) { throw "SQL Server refused the command:`n$($output -join "`n")" }
    return $output
}

function Copy-Folder([string] $From, [string] $To) {
    New-Item -ItemType Directory -Force -Path $To | Out-Null
    # Half-written uploads and health probes start with a dot and are not part of the data.
    Get-ChildItem -LiteralPath $From -Force | Where-Object { $_.Name -notmatch '^\..*\.(tmp|probe)$' } |
        ForEach-Object { Copy-Item -LiteralPath $_.FullName -Destination $To -Recurse -Force }
}
