<#
  RESTORES a backup made by backup-database.ps1.

  SAFE BY DEFAULT: it restores into a NEW database (name + "_Restored") and never touches your live database.
  Example (look at the old data in a separate copy):
      & "C:\Furnicher ERP\restore-database.ps1" -BackupFile "C:\Furnicher ERP\backups\FurnitureBusiness_Dev_20261208_101500.bak"

  To REPLACE your live database with the backup (this DELETES everything saved after the backup was made):
      & "C:\Furnicher ERP\restore-database.ps1" -BackupFile "<file>" -TargetDatabase FurnitureBusiness_Dev -ReplaceExisting
  Stop the API first (Shift+F5 in Visual Studio). Make a fresh backup before replacing anything.
  See docs/BACKUP.md.
#>
param(
    [Parameter(Mandatory = $true)][string]$BackupFile,
    [string]$TargetDatabase = "",
    [switch]$ReplaceExisting,
    [string]$Server = "(localdb)\MSSQLLocalDB"
)

$ErrorActionPreference = "Stop"

if (-not (Test-Path $BackupFile)) { throw "Backup file not found: $BackupFile" }
$BackupFile = (Resolve-Path $BackupFile).Path

# Default target: <name in the file name> + "_Restored".  FurnitureBusiness_Dev_2026...bak -> FurnitureBusiness_Dev_Restored
if ($TargetDatabase -eq "") {
    $base = [System.IO.Path]::GetFileNameWithoutExtension($BackupFile) -replace '_\d{8}_\d{6}$', ''
    $TargetDatabase = "${base}_Restored"
}
if ($TargetDatabase -notmatch '^[A-Za-z0-9_]+$') {
    throw "Database name '$TargetDatabase' is not valid. Use only letters, numbers and underscore."
}

$connection = New-Object System.Data.SqlClient.SqlConnection "Server=$Server;Database=master;Integrated Security=True;TrustServerCertificate=True"
$connection.Open()
try {
    function New-Command([string]$sql, [hashtable]$parameters = @{}) {
        $command = $connection.CreateCommand()
        $command.CommandText = $sql
        $command.CommandTimeout = 600
        foreach ($key in $parameters.Keys) { [void]$command.Parameters.AddWithValue($key, $parameters[$key]) }
        return $command
    }

    $exists = (New-Command "SELECT COUNT(*) FROM sys.databases WHERE name = @name" @{ "@name" = $TargetDatabase }).ExecuteScalar() -gt 0
    if ($exists -and -not $ReplaceExisting) {
        throw "Database '$TargetDatabase' already exists. Nothing was changed. Choose another -TargetDatabase, or add -ReplaceExisting if you really want to overwrite it."
    }

    # Logical file names inside the backup, and where this SQL Server keeps its data files.
    $reader = (New-Command "RESTORE FILELISTONLY FROM DISK = @file" @{ "@file" = $BackupFile }).ExecuteReader()
    $files = @()
    while ($reader.Read()) { $files += [pscustomobject]@{ Logical = $reader["LogicalName"]; Type = $reader["Type"] } }
    $reader.Close()
    $dataPath = (New-Command "SELECT CAST(SERVERPROPERTY('InstanceDefaultDataPath') AS nvarchar(260))").ExecuteScalar()

    $moves = @(); $i = 0
    foreach ($f in $files) {
        $ext = if ($f.Type -eq "L") { "ldf" } else { "mdf" }
        $moves += "MOVE N'$($f.Logical)' TO N'$($dataPath)${TargetDatabase}_$i.$ext'"
        $i++
    }

    if ($exists) {
        Write-Host "REPLACING database '$TargetDatabase' with the backup..." -ForegroundColor Red
        [void](New-Command "ALTER DATABASE [$TargetDatabase] SET SINGLE_USER WITH ROLLBACK IMMEDIATE").ExecuteNonQuery()
    }
    else {
        Write-Host "Restoring into a NEW database '$TargetDatabase'..." -ForegroundColor Cyan
    }

    $replace = if ($exists) { ", REPLACE" } else { "" }
    try {
        [void](New-Command "RESTORE DATABASE [$TargetDatabase] FROM DISK = @file WITH CHECKSUM, $($moves -join ', ')$replace" @{ "@file" = $BackupFile }).ExecuteNonQuery()
    }
    finally {
        if ($exists) { [void](New-Command "ALTER DATABASE [$TargetDatabase] SET MULTI_USER").ExecuteNonQuery() }
    }
}
finally {
    $connection.Close()
}

Write-Host ""
Write-Host "Restore finished: database '$TargetDatabase' on $Server." -ForegroundColor Green
Write-Host "To use it with the API, point ConnectionStrings:DefaultConnection at '$TargetDatabase' (see docs/SETUP.md)." -ForegroundColor Yellow
