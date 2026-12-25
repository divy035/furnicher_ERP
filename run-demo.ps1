<#
  Starts a DEMO of the finished app and opens it in your browser: the API and the web app together, on ONE address,
  exactly as in production (HTTPS, production settings) - but on a separate demo database with sample data.

  Run (in your own PowerShell window):   & "C:\Furnicher ERP\run-demo.ps1"
  Stop it:                               press Ctrl+C in that window
  Wipe the demo data and start again:    & "C:\Furnicher ERP\run-demo.ps1" -Reset
  Rebuild the release first (after you changed code):  add -Rebuild
  Do not open the browser by itself:     add -NoBrowser

  Log in with   business code: main   user: demo     password: Demo@Khata2026     (an Admin; this is a DEMO password, not for real use)

  What it does:
    1. builds the release into release\demo with publish-release.ps1 (only if it is not there yet, or with -Rebuild);
    2. creates the database FurnitureBusiness_Demo with the real "migrate" command (it is KEPT between runs, so what you
       enter in the demo is still there next time; -Reset drops THAT database only, then makes a new one);
    3. creates the demo admin with the real "create-admin" command and fills sample data through the real API
       (demo\seed-demo.mjs: items, customers, invoices, receipts, one cancelled invoice, one reversed payment);
    4. starts the server in PRODUCTION mode over HTTPS, using the .NET development certificate that is already on
       this computer (a copy is made in a temporary folder and deleted at the end), with random secrets for this run;
    5. opens https://localhost:7443 in your default browser, and keeps running until you press Ctrl+C.

  It never touches FurnitureBusiness_Dev or any other database, never changes your environment variables (the settings
  are given to the server process only), and never saves a secret in the project.
#>
param(
    [switch]$Reset,
    [switch]$Rebuild,
    [switch]$NoBrowser,
    [string]$SqlServer = "(localdb)\MSSQLLocalDB",
    [int]$HttpsPort = 7443,
    [int]$HttpPort = 7480,
    [int]$ExitAfterSeconds = 0   # for automatic checks: start, check, stop after this many seconds (0 = run until Ctrl+C)
)

$ErrorActionPreference = "Stop"
$root = $PSScriptRoot
$demoDatabase = "FurnitureBusiness_Demo"     # the ONLY database this script ever creates or drops
$demoUser = "demo"
$demoPassword = "Demo@Khata2026"
$releaseDir = Join-Path $root "release\demo"
$work = Join-Path $env:TEMP ("furniture-demo-" + [guid]::NewGuid().ToString("N").Substring(0, 8))
$server = $null

function Write-Step([string]$text) { Write-Host "`n== $text" -ForegroundColor Cyan }
function New-Secret([int]$bytes) { $b = New-Object byte[] $bytes; [Security.Cryptography.RandomNumberGenerator]::Create().GetBytes($b); return ([Convert]::ToBase64String($b)) }

# Windows PowerShell 5.1 treats text a program writes to stderr as an error when $ErrorActionPreference is "Stop".
function Invoke-QuietNative([string]$file, [string[]]$arguments) {
    $previous = $ErrorActionPreference
    $ErrorActionPreference = "Continue"
    try { & $file @arguments *> $null; return [int]$LASTEXITCODE }
    finally { $ErrorActionPreference = $previous }
}

function Invoke-Sql([string]$database, [string]$sql) {
    $connection = New-Object System.Data.SqlClient.SqlConnection "Server=$SqlServer;Database=$database;Integrated Security=True;TrustServerCertificate=True"
    $connection.Open()
    try { $command = $connection.CreateCommand(); $command.CommandText = $sql; $command.CommandTimeout = 120; return $command.ExecuteScalar() }
    finally { $connection.Close() }
}
function Test-DemoDatabaseExists { return ([int](Invoke-Sql "master" "SELECT COUNT(*) FROM sys.databases WHERE name = N'$demoDatabase'")) -gt 0 }
function Remove-DemoDatabase {
    if ($demoDatabase -ne "FurnitureBusiness_Demo") { throw "Refusing to drop '$demoDatabase'." }
    if (Test-DemoDatabaseExists) {
        [void](Invoke-Sql "master" "ALTER DATABASE [$demoDatabase] SET SINGLE_USER WITH ROLLBACK IMMEDIATE")
        [void](Invoke-Sql "master" "DROP DATABASE [$demoDatabase]")
    }
}

# Settings go to the child process ONLY (never into this window's environment variables).
function New-ProcessInfo([string]$file, [string[]]$arguments, [string]$workingDirectory, [hashtable]$environment) {
    $psi = New-Object System.Diagnostics.ProcessStartInfo
    $psi.FileName = $file
    $psi.Arguments = (($arguments | ForEach-Object { if ($_ -match '\s') { '"' + $_ + '"' } else { $_ } }) -join ' ')
    $psi.WorkingDirectory = $workingDirectory
    $psi.UseShellExecute = $false
    foreach ($key in $environment.Keys) { $psi.EnvironmentVariables[$key] = [string]$environment[$key] }
    return $psi
}
function Invoke-Captured([System.Diagnostics.ProcessStartInfo]$psi, [string]$stdin = $null) {
    $psi.RedirectStandardOutput = $true
    $psi.RedirectStandardError = $true
    $psi.RedirectStandardInput = ($null -ne $stdin)
    $process = [System.Diagnostics.Process]::Start($psi)
    if ($null -ne $stdin) { $process.StandardInput.WriteLine($stdin); $process.StandardInput.Close() }
    $stdout = $process.StandardOutput.ReadToEnd()
    $stderr = $process.StandardError.ReadToEnd()
    $process.WaitForExit()
    return [pscustomobject]@{ ExitCode = $process.ExitCode; Output = (($stdout + "`n" + $stderr).Trim()) }
}

try {
    # ---- 0) tools and ports ------------------------------------------------------------------------------
    Write-Step "0/5 Checking this computer"
    foreach ($tool in "dotnet", "node", "npm") {
        if (-not (Get-Command $tool -ErrorAction SilentlyContinue)) { throw "'$tool' was not found. Install it first (see docs/SETUP.md)." }
    }
    if ((Invoke-QuietNative "dotnet" @("dev-certs", "https", "--check")) -ne 0) { throw "There is no .NET development certificate. Run:  dotnet dev-certs https --trust   (once), then start this script again." }
    foreach ($port in $HttpsPort, $HttpPort) {
        if (Get-NetTCPConnection -LocalPort $port -State Listen -ErrorAction SilentlyContinue) {
            throw "Port $port is already in use (an older demo still running?). Close that window, or choose other ports with -HttpsPort and -HttpPort."
        }
    }
    New-Item -ItemType Directory -Force -Path $work | Out-Null

    # ---- 1) the release ----------------------------------------------------------------------------------
    Write-Step "1/5 Release (API + web app in one folder)"
    if ($Rebuild -or -not (Test-Path (Join-Path $releaseDir "Furniture.Api.dll"))) {
        & (Join-Path $root "publish-release.ps1") -OutputDir $releaseDir -Force
    }
    else {
        Write-Host "Using the release in $releaseDir (add -Rebuild to build it again)."
    }

    # ---- 2) secrets and certificate for this run ---------------------------------------------------------------
    Write-Step "2/5 Temporary secrets and certificate (deleted when you stop)"
    $pfxPath = Join-Path $work "localhost.pfx"
    $pfxPassword = New-Secret 18
    $exportCode = Invoke-QuietNative "dotnet" @("dev-certs", "https", "-ep", $pfxPath, "-p", $pfxPassword)
    if ($exportCode -ne 0 -or -not (Test-Path $pfxPath)) { throw "Could not copy the development certificate." }
    $serverEnvironment = @{
        ASPNETCORE_ENVIRONMENT                   = "Production"
        ASPNETCORE_URLS                          = "https://localhost:$HttpsPort;http://localhost:$HttpPort"
        AllowedHosts                             = "localhost"
        ConnectionStrings__DefaultConnection     = "Server=$SqlServer;Database=$demoDatabase;Trusted_Connection=True;TrustServerCertificate=True"
        Jwt__SigningKey                          = (New-Secret 64)
        Kestrel__Certificates__Default__Path     = $pfxPath
        Kestrel__Certificates__Default__Password = $pfxPassword
    }
    Write-Host "Done."

    # ---- 3) the demo database ----------------------------------------------------------------------------------
    Write-Step "3/5 Demo database $demoDatabase"
    if ($Reset -and (Test-DemoDatabaseExists)) {
        Write-Host "-Reset: dropping the old demo database $demoDatabase (only that one)..." -ForegroundColor Yellow
        Remove-DemoDatabase
    }
    $migrate = Invoke-Captured (New-ProcessInfo "dotnet" @("Furniture.Api.dll", "migrate") $releaseDir $serverEnvironment)
    if ($migrate.ExitCode -ne 0) { Write-Host $migrate.Output; throw "migrate failed." }
    Write-Host ($migrate.Output -split "`n" | Select-Object -Last 2 | ForEach-Object { $_.Trim() }) -Separator "`n"

    $hasAdmin = ([int](Invoke-Sql $demoDatabase "SELECT COUNT(*) FROM AspNetUsers")) -gt 0
    if (-not $hasAdmin) {
        $create = Invoke-Captured (New-ProcessInfo "dotnet" @("Furniture.Api.dll", "create-admin", "--username", $demoUser, "--full-name", "Demo Owner") $releaseDir $serverEnvironment) $demoPassword
        if ($create.ExitCode -ne 0) { Write-Host $create.Output; throw "create-admin failed." }
        Write-Host ($create.Output -split "`n" | Select-Object -Last 1)
    }
    $needSeed = (([int](Invoke-Sql $demoDatabase "SELECT COUNT(*) FROM Customers")) -eq 0) -and (([int](Invoke-Sql $demoDatabase "SELECT COUNT(*) FROM Items")) -eq 0)

    # ---- 4) start the server -----------------------------------------------------------------------------------
    Write-Step "4/5 Starting the server (production mode, HTTPS)"
    $serverInfo = New-ProcessInfo "dotnet" @("Furniture.Api.dll") $releaseDir $serverEnvironment   # no redirection: its log appears in this window
    $server = [System.Diagnostics.Process]::Start($serverInfo)
    $healthUrl = "https://localhost:$HttpsPort/api/v1/health"
    $deadline = (Get-Date).AddSeconds(60)
    $healthy = $false
    while ((Get-Date) -lt $deadline) {
        if ($server.HasExited) { throw "The server stopped while starting (exit code $($server.ExitCode)). Read the red text above." }
        # curl.exe ships with Windows; -k only because this one health check does not need to trust the certificate.
        if ((& curl.exe -k -s -o NUL -w "%{http_code}" --max-time 3 $healthUrl 2>$null) -eq "200") { $healthy = $true; break }
        Start-Sleep -Milliseconds 500
    }
    if (-not $healthy) { throw "The server did not become healthy within 60 seconds." }
    Write-Host "Server is up and the database is healthy." -ForegroundColor Green

    if ($needSeed) {
        Write-Host "Filling the demo database with sample data (through the real API)..."
        $seedEnvironment = @{
            DEMO_BASE                   = "https://localhost:$HttpsPort"
            DEMO_USER                   = $demoUser
            DEMO_PASSWORD               = $demoPassword
            NODE_TLS_REJECT_UNAUTHORIZED = "0"      # only for this one local script talking to localhost
        }
        $seed = Invoke-Captured (New-ProcessInfo "node" @("--no-warnings", (Join-Path $root "demo\seed-demo.mjs")) $root $seedEnvironment)
        if ($seed.ExitCode -ne 0) { Write-Host $seed.Output; throw "Filling the sample data failed. Run again with -Reset." }
        Write-Host "Sample data ready: $(($seed.Output -split "`n" | Select-Object -Last 1))"
    }

    # ---- 5) open it --------------------------------------------------------------------------------------------
    Write-Step "5/5 Ready"
    $address = "https://localhost:$HttpsPort/"
    Write-Host ""
    Write-Host "  Open:      $address" -ForegroundColor Green
    Write-Host "  Log in:    business code  main   user  $demoUser     password  $demoPassword      (Admin; demo only)" -ForegroundColor Green
    Write-Host "  Stop:      press Ctrl+C in this window"
    Write-Host "  Database:  $demoDatabase (kept for next time; -Reset starts fresh)"
    Write-Host ""
    if (-not $NoBrowser) { Start-Process $address }

    $stopAt = if ($ExitAfterSeconds -gt 0) { (Get-Date).AddSeconds($ExitAfterSeconds) } else { $null }
    while (-not $server.HasExited) {
        if ($stopAt -and (Get-Date) -gt $stopAt) { break }
        Start-Sleep -Milliseconds 500      # short sleeps, so Ctrl+C works at once
    }
}
finally {
    if ($server -and -not $server.HasExited) {
        Stop-Process -Id $server.Id -Force -ErrorAction SilentlyContinue
        [void]$server.WaitForExit(15000)
    }
    if ((Test-Path $work) -and $work.StartsWith($env:TEMP)) { Remove-Item $work -Recurse -Force -ErrorAction SilentlyContinue }
    Write-Host "`nDemo stopped. The demo database was kept (use -Reset to wipe it)." -ForegroundColor Yellow
}
