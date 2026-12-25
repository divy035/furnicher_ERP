<#
  Builds a RELEASE: the folder you copy to the server. It contains
    - the API (Furniture.Api.dll ...) built in Release mode, and
    - the web app (React) in the "wwwroot" sub-folder, so ONE program serves both on ONE address.

  Run from any folder:      & "C:\Furnicher ERP\publish-release.ps1"
  Choose the folder:        & "C:\Furnicher ERP\publish-release.ps1" -OutputDir "D:\Releases\khata-2026-12-10"
  Replace an older release: add -Force  (only a folder that this script made earlier can be replaced)

  It does NOT touch any database and does NOT delete anything except (with -Force) an older release folder it made itself.
  After building, it CHECKS the release: no development settings, no secrets, the web app is inside.
  Deployment and rollback steps: docs/DEPLOYMENT.md
#>
param(
    [string]$OutputDir = (Join-Path $PSScriptRoot "release\furniture-khata"),
    [switch]$Force
)

$ErrorActionPreference = "Stop"
$root = $PSScriptRoot
$marker = "RELEASE_INFO.txt"

function Write-Step([string]$text) { Write-Host "`n== $text" -ForegroundColor Cyan }
function Find-Git {
    $found = Get-Command git -ErrorAction SilentlyContinue
    if ($found) { return $found.Source }
    $vs = Get-ChildItem "C:\Program Files\Microsoft Visual Studio" -Recurse -Filter git.exe -ErrorAction SilentlyContinue |
        Where-Object { $_.FullName -like "*\cmd\git.exe" } | Select-Object -First 1
    if ($vs) { return $vs.FullName }
    return $null
}

# ---- 0) the output folder: never overwrite something that is not an old release of ours -------------
$OutputDir = [System.IO.Path]::GetFullPath($OutputDir)
if (Test-Path $OutputDir) {
    $hasContent = @(Get-ChildItem $OutputDir -Force).Count -gt 0
    if ($hasContent) {
        if (-not $Force) {
            throw "The folder '$OutputDir' already exists and is not empty. Nothing was changed. Choose another -OutputDir, or add -Force to replace an older release."
        }
        if (-not (Test-Path (Join-Path $OutputDir $marker))) {
            throw "The folder '$OutputDir' is not a release folder made by this script (it has no $marker). It was NOT deleted. Choose another -OutputDir."
        }
        Write-Host "Replacing the older release in $OutputDir" -ForegroundColor Yellow
        Remove-Item $OutputDir -Recurse -Force
    }
}

# ---- 1) the web app ----------------------------------------------------------------------------------
Write-Step "1/4 Building the web app (frontend)"
Push-Location (Join-Path $root "frontend")
try {
    if (-not (Test-Path "node_modules")) {
        Write-Host "node_modules is missing; installing the exact locked versions (npm ci)..."
        npm ci
        if ($LASTEXITCODE -ne 0) { throw "npm ci failed." }
    }
    npm run build
    if ($LASTEXITCODE -ne 0) { throw "The web app build failed. Nothing was published." }
}
finally { Pop-Location }
$dist = Join-Path $root "frontend\dist"
if (-not (Test-Path (Join-Path $dist "index.html"))) { throw "frontend\dist\index.html is missing after the build." }

# ---- 2) the API --------------------------------------------------------------------------------------
Write-Step "2/4 Publishing the API (Release mode)"
dotnet publish (Join-Path $root "backend\Furniture.Api\Furniture.Api.csproj") -c Release -o $OutputDir --nologo -v quiet `
    -p:DebugType=none -p:DebugSymbols=false
if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed. Nothing was published." }

# ---- 3) put the web app inside, add the operations scripts ------------------------------------------------
Write-Step "3/4 Adding the web app (wwwroot) and the backup scripts"
$wwwroot = Join-Path $OutputDir "wwwroot"
New-Item -ItemType Directory -Force -Path $wwwroot | Out-Null
Copy-Item (Join-Path $dist "*") $wwwroot -Recurse -Force

$ops = Join-Path $OutputDir "ops"
New-Item -ItemType Directory -Force -Path $ops | Out-Null
foreach ($script in "backup-database.ps1", "restore-database.ps1") { Copy-Item (Join-Path $root $script) $ops }
Copy-Item (Join-Path $root "docs\DEPLOYMENT.md") $OutputDir -ErrorAction SilentlyContinue

# ---- 4) check the release ---------------------------------------------------------------------------------
Write-Step "4/4 Checking the release"
$problems = @()
if (-not (Test-Path (Join-Path $wwwroot "index.html"))) { $problems += "wwwroot\index.html is missing." }
if (@(Get-ChildItem (Join-Path $wwwroot "assets") -Filter *.js -ErrorAction SilentlyContinue).Count -eq 0) { $problems += "wwwroot\assets has no .js file." }
if (-not (Test-Path (Join-Path $OutputDir "Furniture.Api.dll"))) { $problems += "Furniture.Api.dll is missing." }
if (Test-Path (Join-Path $OutputDir "appsettings.Development.json")) { $problems += "appsettings.Development.json is inside the release (development settings must not ship)." }
if (@(Get-ChildItem $OutputDir -Recurse -Filter *.pdb -ErrorAction SilentlyContinue).Count -gt 0) { $problems += "Debug symbol files (.pdb) are inside the release." }
if (Test-Path (Join-Path $OutputDir "Properties\launchSettings.json")) { $problems += "launchSettings.json is inside the release." }

$settings = Get-Content (Join-Path $OutputDir "appsettings.json") -Raw | ConvertFrom-Json
if (-not ($settings.Jwt.SigningKey -like "SET_*")) { $problems += "appsettings.json contains a real Jwt signing key. Secrets must come from environment variables." }
if (-not ($settings.ConnectionStrings.DefaultConnection -like "SET_*")) { $problems += "appsettings.json contains a real connection string. It must come from an environment variable." }
foreach ($json in Get-ChildItem $OutputDir -Filter *.json -File) {
    $text = Get-Content $json.FullName -Raw
    if ($text -match "FurnitureBusiness_Dev|\(localdb\)|FurnitureHisabDb") { $problems += "$($json.Name) mentions a development database." }
}
foreach ($file in Get-ChildItem $wwwroot -Recurse -File -Include *.js,*.html,*.css) {
    if ((Get-Content $file.FullName -Raw) -match "localhost:7\d{3}|SET_VIA") { $problems += "wwwroot\$($file.Name) contains a development address or placeholder." }
}

if ($problems.Count -gt 0) {
    Write-Host "The release is NOT good:" -ForegroundColor Red
    $problems | ForEach-Object { Write-Host "  - $_" -ForegroundColor Red }
    throw "Release check failed. See the list above."
}

$git = Find-Git
$commit = "unknown (git not found)"
if ($git) {
    Push-Location $root
    try { $commit = (& $git rev-parse --short HEAD 2>$null); $dirty = (& $git status --porcelain 2>$null); if ($dirty) { $commit += " + uncommitted changes" } } catch { }
    finally { Pop-Location }
}
$fileCount = @(Get-ChildItem $OutputDir -Recurse -File).Count
$sizeMb = [math]::Round((Get-ChildItem $OutputDir -Recurse -File | Measure-Object Length -Sum).Sum / 1MB, 1)
@(
    "Furniture Khata release",
    "Built (UTC):  $((Get-Date).ToUniversalTime().ToString('yyyy-MM-dd HH:mm:ss'))",
    "Source commit: $commit",
    ".NET SDK:      $(dotnet --version)",
    "Files:         $fileCount ($sizeMb MB)",
    "",
    "Run it with:   dotnet Furniture.Api.dll   (settings come from environment variables; see DEPLOYMENT.md)"
) | Set-Content (Join-Path $OutputDir $marker) -Encoding UTF8

Write-Host ""
Write-Host "Release is ready and checked: $OutputDir" -ForegroundColor Green
Write-Host "  $fileCount files, $sizeMb MB, source commit: $commit"
Write-Host "Next: docs/DEPLOYMENT.md (database migrate, first admin, start the server)." -ForegroundColor Yellow
