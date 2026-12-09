<#
  Makes a BACKUP of the Furniture Business database and checks that the backup file is readable.
  Works from any folder:   & "C:\Furnicher ERP\backup-database.ps1"
  Optional:                & "C:\Furnicher ERP\backup-database.ps1" -Database FurnitureBusiness_Dev -BackupFolder "D:\FurnitureBackups"

  This only READS the database. Nothing is changed or deleted.
  The backup file contains ALL your customer and money data. Keep it safe:
  copy it to another drive or a cloud folder, and never put it in git (the "backups" folder is git-ignored).
  See docs/BACKUP.md.
#>
param(
    [string]$Database = "FurnitureBusiness_Dev",
    [string]$Server = "(localdb)\MSSQLLocalDB",
    [string]$BackupFolder = (Join-Path $PSScriptRoot "backups")
)

$ErrorActionPreference = "Stop"

# The database name is put inside SQL text, so only plain names are accepted.
if ($Database -notmatch '^[A-Za-z0-9_]+$') {
    throw "Database name '$Database' is not valid. Use only letters, numbers and underscore."
}

New-Item -ItemType Directory -Force -Path $BackupFolder | Out-Null
$stamp = Get-Date -Format "yyyyMMdd_HHmmss"
$file = Join-Path (Resolve-Path $BackupFolder).Path "${Database}_$stamp.bak"

$connection = New-Object System.Data.SqlClient.SqlConnection "Server=$Server;Database=master;Integrated Security=True;TrustServerCertificate=True"
$connection.Open()
try {
    function Invoke-Sql([string]$sql, [hashtable]$parameters = @{}) {
        $command = $connection.CreateCommand()
        $command.CommandText = $sql
        $command.CommandTimeout = 600
        foreach ($key in $parameters.Keys) { [void]$command.Parameters.AddWithValue($key, $parameters[$key]) }
        return $command.ExecuteScalar()
    }

    $exists = Invoke-Sql "SELECT COUNT(*) FROM sys.databases WHERE name = @name" @{ "@name" = $Database }
    if ($exists -eq 0) { throw "Database '$Database' was not found on $Server." }

    Write-Host "Backing up '$Database' to:" -ForegroundColor Cyan
    Write-Host "  $file"

    # CHECKSUM makes SQL Server verify every page while it writes the backup.
    [void](Invoke-Sql "BACKUP DATABASE [$Database] TO DISK = @file WITH INIT, CHECKSUM, FORMAT, NAME = @label" @{ "@file" = $file; "@label" = "$Database full backup $stamp" })

    Write-Host "Checking the backup file can be restored..." -ForegroundColor Cyan
    [void](Invoke-Sql "RESTORE VERIFYONLY FROM DISK = @file WITH CHECKSUM" @{ "@file" = $file })
}
finally {
    $connection.Close()
}

$size = [math]::Round((Get-Item $file).Length / 1MB, 2)
Write-Host ""
Write-Host "Backup finished and verified: $file ($size MB)" -ForegroundColor Green
Write-Host "Next: copy this file to another drive or a cloud folder. A backup on the same computer does not protect you if the computer is lost." -ForegroundColor Yellow
