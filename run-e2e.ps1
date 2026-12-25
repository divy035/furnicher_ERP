<#
  Runs the END-TO-END tests: a real browser (Edge) against a real, PRODUCTION-mode server, on a throw-away database.

  Run from any folder:        & "C:\Furnicher ERP\run-e2e.ps1"
  Only one test file:         & "C:\Furnicher ERP\run-e2e.ps1" -Spec 03
  Only tests with some words: & "C:\Furnicher ERP\run-e2e.ps1" -Grep "concurrent"
  Re-use a release you built: & "C:\Furnicher ERP\run-e2e.ps1" -ReuseRelease "C:\path\to\release"

  What it does (and cleans up afterwards, even if a test fails):
    1. builds a release (API + web app) in a temp folder, with publish-release.ps1;
    2. creates the throw-away database FurnitureBusiness_E2E with the real "migrate" command
       (a database with that name is DELETED first - it exists only for these tests);
    3. creates the first admin with the real "create-admin" command (random password, never shown or saved);
    4. proves that the server REFUSES to start with unsafe production settings;
    5. starts the server in Production mode over HTTPS with a throw-away self-signed certificate;
    6. runs the browser tests (e2e\tests), then restarts the server with the REAL default rate limits for the rate-limit test;
    6c. BACKUP/RESTORE: takes a backup with backup-database.ps1, restores it into FurnitureBusiness_E2E_Restored with
       restore-database.ps1, compares every table (row count + checksums) and starts the server on the restored copy
       to check that the same admin can log in and the API shows exactly the same data;
    7. checks the server log for errors and leaked secrets;
    8. stops the server, drops FurnitureBusiness_E2E and FurnitureBusiness_E2E_Restored, removes the certificate and the temp files.
  It never touches FurnitureBusiness_Dev or any other database. Docs: e2e\README.md
#>
param(
    [string]$Spec = "",
    [string]$Grep = "",
    [string]$ReuseRelease = "",
    [string]$SqlServer = "(localdb)\MSSQLLocalDB",
    [int]$HttpsPort = 7443,
    [int]$HttpPort = 7480
)

$ErrorActionPreference = "Stop"
$root = $PSScriptRoot
$e2eDatabase = "FurnitureBusiness_E2E"      # the ONLY database this script ever creates or drops
$work = Join-Path $env:TEMP ("furniture-e2e-" + [guid]::NewGuid().ToString("N").Substring(0, 8))
$results = New-Object System.Collections.ArrayList
$failed = $false
$serverProcess = $null
$cert = $null
$releaseDir = $null
$createdRelease = $false

function Write-Step([string]$text) { Write-Host "`n=== $text" -ForegroundColor Cyan }
function Add-Result([string]$name, [bool]$ok, [string]$detail = "") {
    [void]$script:results.Add([pscustomobject]@{ Name = $name; Ok = $ok; Detail = $detail })
    if ($ok) { Write-Host "PASS  $name" -ForegroundColor Green } else { Write-Host "FAIL  $name   $detail" -ForegroundColor Red; $script:failed = $true }
}
function New-Secret([int]$bytes) { $b = New-Object byte[] $bytes; [Security.Cryptography.RandomNumberGenerator]::Create().GetBytes($b); return ([BitConverter]::ToString($b) -replace '-', '') }

function Invoke-MasterSql([string]$sql) {
    $connection = New-Object System.Data.SqlClient.SqlConnection "Server=$SqlServer;Database=master;Integrated Security=True;TrustServerCertificate=True"
    $connection.Open()
    try { $command = $connection.CreateCommand(); $command.CommandText = $sql; $command.CommandTimeout = 120; return $command.ExecuteScalar() }
    finally { $connection.Close() }
}
function Remove-ThrowawayDatabase([string]$name) {
    # The ONLY two databases this script is allowed to drop. Anything else is refused.
    if ($name -ne "FurnitureBusiness_E2E" -and $name -ne "FurnitureBusiness_E2E_Restored") { throw "Refusing to drop '$name'." }
    $exists = Invoke-MasterSql "SELECT COUNT(*) FROM sys.databases WHERE name = N'$name'"
    if ($exists -gt 0) {
        [void](Invoke-MasterSql "ALTER DATABASE [$name] SET SINGLE_USER WITH ROLLBACK IMMEDIATE")
        [void](Invoke-MasterSql "DROP DATABASE [$name]")
    }
}
function Remove-E2eDatabase {
    Remove-ThrowawayDatabase "FurnitureBusiness_E2E_Restored"
    Remove-ThrowawayDatabase "FurnitureBusiness_E2E"
}

# One fingerprint per table (row count + a checksum of every row), to prove a restored copy is identical.
function Get-TableFingerprints([string]$database) {
    $connection = New-Object System.Data.SqlClient.SqlConnection "Server=$SqlServer;Database=$database;Integrated Security=True;TrustServerCertificate=True"
    $connection.Open()
    try {
        $names = New-Object System.Collections.ArrayList
        $command = $connection.CreateCommand()
        $command.CommandText = "SELECT QUOTENAME(s.name) + '.' + QUOTENAME(t.name) FROM sys.tables t JOIN sys.schemas s ON s.schema_id = t.schema_id ORDER BY 1"
        $reader = $command.ExecuteReader()
        while ($reader.Read()) { [void]$names.Add($reader.GetString(0)) }
        $reader.Close()
        $result = @{}
        foreach ($table in $names) {
            $command = $connection.CreateCommand()
            $command.CommandTimeout = 120
            $command.CommandText = "SELECT CONCAT(COUNT_BIG(*), ':', CHECKSUM_AGG(CHECKSUM(*))) FROM $table"
            $result[$table] = [string]$command.ExecuteScalar()
        }
        return $result
    }
    finally { $connection.Close() }
}

# What the business can see through the API: counts and report totals. Same text before and after a restore = same data.
function Get-ApiSnapshot {
    Push-Location $e2eFolder
    try { return (Invoke-Native "node" @("--no-warnings", "scripts/snapshot.mjs")) } finally { Pop-Location }
}

function Invoke-Native([string]$file, [string[]]$arguments, [string]$stdin = $null) {
    # Windows PowerShell 5.1 treats text a program writes to stderr as an error when $ErrorActionPreference is "Stop".
    $previous = $ErrorActionPreference
    $ErrorActionPreference = "Continue"
    try {
        if ($null -ne $stdin) { $output = $stdin | & $file @arguments 2>&1 } else { $output = & $file @arguments 2>&1 }
        return [pscustomobject]@{ ExitCode = $LASTEXITCODE; Output = (($output | ForEach-Object { "$_" }) -join "`n") }
    }
    finally { $ErrorActionPreference = $previous }
}

function Wait-ForServer([System.Diagnostics.Process]$process, [string]$url, [int]$seconds = 60) {
    $deadline = (Get-Date).AddSeconds($seconds)
    while ((Get-Date) -lt $deadline) {
        if ($process.HasExited) { return $false }
        # curl.exe ships with Windows 10/11; -k accepts the throw-away self-signed certificate (only for this health check).
        $code = (& curl.exe -k -s -o NUL -w "%{http_code}" --max-time 3 $url 2>$null)
        if ($code -eq "200") { return $true }
        Start-Sleep -Milliseconds 500
    }
    return $false
}

function Start-Server([string]$logName) {
    $out = Join-Path $work "$logName.out.log"
    $err = Join-Path $work "$logName.err.log"
    $p = Start-Process -FilePath "dotnet" -ArgumentList "Furniture.Api.dll" -WorkingDirectory $releaseDir -PassThru -WindowStyle Hidden `
        -RedirectStandardOutput $out -RedirectStandardError $err
    return [pscustomobject]@{ Process = $p; Out = $out; Err = $err }
}
function Stop-Server($server) {
    if ($server -and -not $server.Process.HasExited) { Stop-Process -Id $server.Process.Id -Force; [void]$server.Process.WaitForExit(15000) }
}

function Set-ServerEnvironment([bool]$relaxedRateLimits) {
    $env:ASPNETCORE_ENVIRONMENT = "Production"
    $env:ASPNETCORE_URLS = "https://localhost:$HttpsPort;http://localhost:$HttpPort"
    $env:AllowedHosts = "localhost"
    $env:ConnectionStrings__DefaultConnection = $script:connectionString
    $env:Jwt__SigningKey = $script:jwtKey
    $env:Kestrel__Certificates__Default__Path = $script:pfxPath
    $env:Kestrel__Certificates__Default__Password = $script:pfxPassword
    Remove-Item Env:\Seed__DevelopmentData -ErrorAction SilentlyContinue
    if ($relaxedRateLimits) {
        $env:RateLimiting__LoginPermitLimit = "100000"
        $env:RateLimiting__SensitivePermitLimit = "100000"
    }
    else {
        Remove-Item Env:\RateLimiting__LoginPermitLimit -ErrorAction SilentlyContinue
        Remove-Item Env:\RateLimiting__SensitivePermitLimit -ErrorAction SilentlyContinue
    }
}

try {
    New-Item -ItemType Directory -Force -Path $work | Out-Null

    # ---------------------------------------------------------------- 0) checks
    Write-Step "0. Checking the tools"
    foreach ($tool in "dotnet", "node", "npm") { if (-not (Get-Command $tool -ErrorAction SilentlyContinue)) { throw "$tool was not found on PATH." } }
    [void](Invoke-MasterSql "SELECT 1")   # LocalDB reachable?
    foreach ($port in $HttpsPort, $HttpPort) {
        if (Get-NetTCPConnection -LocalPort $port -State Listen -ErrorAction SilentlyContinue) { throw "Port $port is already in use. Stop the program using it, or choose other ports with -HttpsPort / -HttpPort." }
    }
    Add-Result "tools and LocalDB are available, ports $HttpsPort/$HttpPort are free" $true

    $e2eFolder = Join-Path $root "e2e"
    if (-not (Test-Path (Join-Path $e2eFolder "node_modules"))) {
        Write-Host "Installing the test tools (npm ci)..."
        Push-Location $e2eFolder; try { npm ci; if ($LASTEXITCODE -ne 0) { throw "npm ci failed in e2e." } } finally { Pop-Location }
    }

    # ---------------------------------------------------------------- 1) release
    Write-Step "1. The release (what would be deployed)"
    if ($ReuseRelease -ne "") {
        $releaseDir = (Resolve-Path $ReuseRelease).Path
        Write-Host "Re-using $releaseDir"
    }
    else {
        $releaseDir = Join-Path $work "release"
        & (Join-Path $root "publish-release.ps1") -OutputDir $releaseDir
        $createdRelease = $true
    }
    Add-Result "release built and checked (no development settings, web app inside)" ((Test-Path (Join-Path $releaseDir "wwwroot\index.html")) -and -not (Test-Path (Join-Path $releaseDir "appsettings.Development.json")))

    # ---------------------------------------------------------------- 2) throw-away certificate + settings
    Write-Step "2. Throw-away certificate and settings"
    $cert = New-SelfSignedCertificate -Subject "CN=localhost" -DnsName "localhost" -CertStoreLocation "Cert:\CurrentUser\My" `
        -KeyAlgorithm RSA -KeyLength 2048 -KeyExportPolicy Exportable -NotAfter (Get-Date).AddDays(2) -FriendlyName "furniture-e2e-temporary"
    $script:pfxPassword = New-Secret 16
    $script:pfxPath = Join-Path $work "localhost.pfx"
    [void](Export-PfxCertificate -Cert $cert -FilePath $script:pfxPath -Password (ConvertTo-SecureString $script:pfxPassword -AsPlainText -Force))
    $script:jwtKey = New-Secret 40
    $script:connectionString = "Server=$SqlServer;Database=$e2eDatabase;Trusted_Connection=True;MultipleActiveResultSets=true;TrustServerCertificate=True"
    $adminUser = "e2eadmin"
    $adminPassword = "Aa1-" + (New-Secret 12)
    Set-ServerEnvironment $true
    Add-Result "temporary certificate and random secrets created (never saved in the project)" $true

    # ---------------------------------------------------------------- 3) database via the real commands
    Write-Step "3. Database: migrate + create-admin (the real deployment commands)"
    Remove-E2eDatabase
    Push-Location $releaseDir
    try {
        $migrate1 = Invoke-Native "dotnet" @("Furniture.Api.dll", "migrate")
        Add-Result "migrate builds the new database from nothing (exit code 0)" (($migrate1.ExitCode -eq 0) -and ($migrate1.Output -match "Applying \d+ migration")) $migrate1.Output
        $migrate2 = Invoke-Native "dotnet" @("Furniture.Api.dll", "migrate")
        Add-Result "migrate a second time changes nothing" (($migrate2.ExitCode -eq 0) -and ($migrate2.Output -match "already up to date")) $migrate2.Output

        $create1 = Invoke-Native "dotnet" @("Furniture.Api.dll", "create-admin", "--username", $adminUser, "--full-name", "E2E Admin") $adminPassword
        Add-Result "create-admin creates the first administrator (password read from standard input)" (($create1.ExitCode -eq 0) -and ($create1.Output -match "created")) $create1.Output
        $create2 = Invoke-Native "dotnet" @("Furniture.Api.dll", "create-admin", "--username", "second", "--full-name", "Second") $adminPassword
        Add-Result "create-admin refuses to create a second 'first' admin" ($create2.ExitCode -ne 0) $create2.Output
        Add-Result "the admin password is not printed by the commands" (-not (($migrate1.Output + $create1.Output + $create2.Output).Contains($adminPassword)))
    }
    finally { Pop-Location }

    # ---------------------------------------------------------------- 4) unsafe settings must stop the server
    Write-Step "4. The server must REFUSE to start with unsafe production settings"
    $unsafeCases = @(
        @{ Name = "AllowedHosts is '*'"; Var = "AllowedHosts"; Value = "*"; Expect = "AllowedHosts" },
        @{ Name = "sample-data switch is on"; Var = "Seed__DevelopmentData"; Value = "true"; Expect = "Seed__DevelopmentData" },
        @{ Name = "connection string is still the placeholder"; Var = "ConnectionStrings__DefaultConnection"; Value = "SET_VIA_ENVIRONMENT_VARIABLE_OR_SECRET_MANAGER"; Expect = "ConnectionStrings__DefaultConnection" },
        @{ Name = "Jwt signing key is the placeholder"; Var = "Jwt__SigningKey"; Value = "SET_VIA_USER_SECRETS_OR_ENVIRONMENT_VARIABLE"; Expect = "SigningKey" }
    )
    foreach ($case in $unsafeCases) {
        Set-ServerEnvironment $true
        Set-Item -Path ("Env:\" + $case.Var) -Value $case.Value
        $s = Start-Server ("unsafe-" + [guid]::NewGuid().ToString("N").Substring(0, 6))
        $exited = $s.Process.WaitForExit(40000)
        if (-not $exited) { Stop-Server $s }
        $text = (Get-Content $s.Out -Raw -ErrorAction SilentlyContinue) + (Get-Content $s.Err -Raw -ErrorAction SilentlyContinue)
        $listening = [bool](Get-NetTCPConnection -LocalPort $HttpsPort -State Listen -ErrorAction SilentlyContinue)
        Add-Result "refuses to start: $($case.Name)" ($exited -and $s.Process.ExitCode -ne 0 -and -not $listening -and $text.Contains($case.Expect)) "exited=$exited code=$($s.Process.ExitCode) listening=$listening"
    }

    # ---------------------------------------------------------------- 5) the real server, relaxed rate limits
    Write-Step "5. Starting the production-mode server (HTTPS)"
    Set-ServerEnvironment $true
    $serverA = Start-Server "server-main"
    $serverProcess = $serverA
    $ready = Wait-ForServer $serverA.Process "https://localhost:$HttpsPort/api/v1/health"
    if (-not $ready) { throw "The server did not become healthy. Log: $($serverA.Out) / $($serverA.Err)" }
    Add-Result "server is up on https://localhost:$HttpsPort and healthy (database reachable)" $true

    $env:E2E_BASE_URL = "https://localhost:$HttpsPort"
    $env:E2E_HTTP_URL = "http://localhost:$HttpPort"
    $env:E2E_ADMIN_USER = $adminUser
    $env:E2E_ADMIN_PASSWORD = $adminPassword

    function Invoke-Playwright([string]$project) {
        $arguments = @("playwright", "test", "--project=$project")
        if ($Spec -ne "") { $arguments += $Spec }
        if ($Grep -ne "") { $arguments += @("--grep", $Grep) }
        # Windows PowerShell 5.1 would treat any text npx/node writes to stderr (even a harmless warning) as an error.
        $previous = $ErrorActionPreference
        $ErrorActionPreference = "Continue"
        Push-Location $e2eFolder
        try { & npx @arguments 2>&1 | Tee-Object -FilePath (Join-Path $work "playwright-$project.log") | Out-Host; return [int]$LASTEXITCODE } finally { Pop-Location; $ErrorActionPreference = $previous }
    }

    $runRate = ($Spec -eq "" -or $Spec -like "*09*" -or $Spec -like "*rate*")
    $runMain = ($Spec -eq "" -or -not $runRate)

    if ($runMain) {
        Write-Step "6a. Browser tests (login limits raised so the suite is not throttled)"
        $code = Invoke-Playwright "main"
        Add-Result "browser tests (main project)" ($code -eq 0) "playwright exit code $code"
        $snapshotBefore = Get-ApiSnapshot   # what the API reports now; compared again after the backup has been restored
        Add-Result "API snapshot taken for the backup check (counts and report totals)" ($snapshotBefore.ExitCode -eq 0) $snapshotBefore.Output
    }

    # ---------------------------------------------------------------- 6) real default rate limits
    if ($runRate) {
        Write-Step "6b. Rate-limit test with the REAL default limits (server restarted)"
        Stop-Server $serverA
        Set-ServerEnvironment $false
        $serverB = Start-Server "server-ratelimit"
        $serverProcess = $serverB
        if (-not (Wait-ForServer $serverB.Process "https://localhost:$HttpsPort/api/v1/health")) { throw "The second server did not start. See $($serverB.Err)" }
        $code = Invoke-Playwright "rate-limit"
        Add-Result "rate-limit tests (default limits)" ($code -eq 0) "playwright exit code $code"
    }

    Stop-Server $serverProcess
    $serverProcess = $null

    # ---------------------------------------------------------------- 6c) backup -> restore -> same data
    if ($runMain -and $snapshotBefore -and $snapshotBefore.ExitCode -eq 0) {
        Write-Step "6c. Backup and restore (the real scripts), then the restored copy is started and compared"
        $backupFolder = Join-Path $work "backups"
        $backup = Invoke-Native "powershell.exe" @("-NoProfile", "-ExecutionPolicy", "Bypass", "-File", (Join-Path $root "backup-database.ps1"), "-Database", $e2eDatabase, "-Server", $SqlServer, "-BackupFolder", $backupFolder)
        $backupFile = Get-ChildItem $backupFolder -Filter "*.bak" -ErrorAction SilentlyContinue | Select-Object -First 1
        Add-Result "backup-database.ps1 makes a backup and verifies it (CHECKSUM + RESTORE VERIFYONLY)" (($backup.ExitCode -eq 0) -and $backupFile -and ($backup.Output -match "verified")) $backup.Output

        $restore = Invoke-Native "powershell.exe" @("-NoProfile", "-ExecutionPolicy", "Bypass", "-File", (Join-Path $root "restore-database.ps1"), "-BackupFile", $backupFile.FullName, "-Server", $SqlServer)
        $restoredName = "FurnitureBusiness_E2E_Restored"
        Add-Result "restore-database.ps1 restores into a NEW database ($restoredName) and leaves the original alone" (($restore.ExitCode -eq 0) -and ($restore.Output -match "Restore finished")) $restore.Output

        $original = Get-TableFingerprints $e2eDatabase
        $restored = Get-TableFingerprints $restoredName
        $different = @($original.Keys | Where-Object { $restored[$_] -ne $original[$_] })
        $missing = @($original.Keys | Where-Object { -not $restored.ContainsKey($_) })
        Add-Result "every one of the $($original.Count) tables has the same row count and row checksums after the restore" (($original.Count -gt 15) -and ($different.Count -eq 0) -and ($missing.Count -eq 0)) ("different: " + ($different -join ", ") + " missing: " + ($missing -join ", "))

        # start the real server on the RESTORED database: log in as the same admin and compare what the API reports
        $script:connectionString = "Server=$SqlServer;Database=$restoredName;Trusted_Connection=True;MultipleActiveResultSets=true;TrustServerCertificate=True"
        Set-ServerEnvironment $true
        $serverC = Start-Server "server-restored"
        $serverProcess = $serverC
        if (-not (Wait-ForServer $serverC.Process "https://localhost:$HttpsPort/api/v1/health")) { throw "The server did not start on the restored database. See $($serverC.Err)" }
        $snapshotAfter = Get-ApiSnapshot
        Add-Result "the restored database starts, the same admin can log in, and the API shows exactly the same data" (($snapshotAfter.ExitCode -eq 0) -and ($snapshotAfter.Output -eq $snapshotBefore.Output)) ("before: " + $snapshotBefore.Output + " | after: " + $snapshotAfter.Output)
        Stop-Server $serverC
        $serverProcess = $null
    }

    # ---------------------------------------------------------------- 7) server log checks
    Write-Step "7. Server log: no errors, no secrets"
    $logs = Get-ChildItem $work -Filter "server-*.log" | ForEach-Object { Get-Content $_.FullName -Raw }
    $logText = ($logs -join "`n")
    $errorLines = @($logText -split "`r?`n" | Where-Object { $_ -match "^(fail|crit):" -and $_ -notmatch "Database\.Connection\[20004\]" })
    $errorLines | Select-Object -First 8 | ForEach-Object { Write-Host "   $_" -ForegroundColor Yellow }
    Add-Result "server log has no fail:/crit: lines (cancelled-query noise excluded)" ($errorLines.Count -eq 0) "$($errorLines.Count) line(s)"
    $leaks = @()
    foreach ($secret in @($adminPassword, $script:jwtKey, $script:pfxPassword)) { if ($logText.Contains($secret)) { $leaks += "a secret value" } }
    if ($logText -match "eyJ[A-Za-z0-9_-]{10,}\.") { $leaks += "a JWT" }
    if ($logText -match "fb_refresh=[A-Za-z0-9]") { $leaks += "a refresh cookie" }
    Add-Result "server log contains no password, signing key, certificate password, JWT or refresh cookie" ($leaks.Count -eq 0) ($leaks -join ", ")
}
catch {
    Write-Host "`nERROR: $($_.Exception.Message)" -ForegroundColor Red
    $failed = $true
}
finally {
    Write-Step "Clean-up"
    try { Stop-Server $serverProcess } catch { }
    try { Remove-E2eDatabase; Write-Host "Throw-away database $e2eDatabase dropped." } catch { Write-Host "Could not drop ${e2eDatabase}: $($_.Exception.Message)" -ForegroundColor Yellow; $failed = $true }
    if ($cert) {
        try { Remove-Item "Cert:\CurrentUser\My\$($cert.Thumbprint)" -DeleteKey -Force; Write-Host "Temporary certificate removed from the certificate store." } catch { Write-Host "Could not remove the temporary certificate (thumbprint $($cert.Thumbprint)): $($_.Exception.Message)" -ForegroundColor Yellow }
    }
    foreach ($name in "E2E_BASE_URL", "E2E_HTTP_URL", "E2E_ADMIN_USER", "E2E_ADMIN_PASSWORD", "ASPNETCORE_ENVIRONMENT", "ASPNETCORE_URLS", "AllowedHosts", "ConnectionStrings__DefaultConnection", "Jwt__SigningKey", "Kestrel__Certificates__Default__Path", "Kestrel__Certificates__Default__Password", "RateLimiting__LoginPermitLimit", "RateLimiting__SensitivePermitLimit", "Seed__DevelopmentData") {
        Remove-Item ("Env:\" + $name) -ErrorAction SilentlyContinue
    }
    if (-not $failed -and (Test-Path $work) -and $work.StartsWith($env:TEMP)) {
        Remove-Item $work -Recurse -Force -ErrorAction SilentlyContinue
        Write-Host "Temporary files removed."
    }
    elseif ($failed) {
        Write-Host "Kept for inspection (server logs, release): $work" -ForegroundColor Yellow
    }
}

Write-Host ""
Write-Host "=============== END-TO-END SUMMARY ===============" -ForegroundColor Cyan
$results | ForEach-Object { if ($_.Ok) { Write-Host "PASS  $($_.Name)" -ForegroundColor Green } else { Write-Host "FAIL  $($_.Name)" -ForegroundColor Red } }
Write-Host "Report with screenshots/traces of any failure: e2e\playwright-report\index.html"
if ($failed) { Write-Host "RESULT: FAILED" -ForegroundColor Red; exit 1 }
Write-Host "RESULT: ALL PASSED" -ForegroundColor Green
exit 0
