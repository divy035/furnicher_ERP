<#
  Creates the FIRST administrator of ONE business (one time per business).
  Works from any folder:   & "C:\Furnicher ERP\create-admin.ps1"
  Another business:        & "C:\Furnicher ERP\create-admin.ps1" -Tenant om-interior -BusinessName "OM INTERIOR" -UserName om -FullName "Om Prakash"
  If the business code does not exist yet, the business is created. Usually the Super Admin creates
  businesses from the app instead (menu "Businesses"); this script is for the very first setup.
  The password is typed at a hidden prompt — it is never written in this file or in shell history.
  Stop debugging in Visual Studio first (Shift+F5), otherwise the build can fail because files are locked.
#>
param(
    [string]$UserName = "divym",
    [string]$FullName = "Divy Mevada",
    [string]$Tenant = "main",
    [string]$BusinessName = ""
)

# Always use the API project next to this script, no matter which folder the terminal is in.
$apiProject = Join-Path $PSScriptRoot "backend\Furniture.Api"

Write-Host "Creating admin '$UserName' ($FullName) for business code '$Tenant'..." -ForegroundColor Cyan
Write-Host "Password rules: at least 10 characters, with a capital letter, a small letter and a number." -ForegroundColor Yellow

$arguments = @("create-admin", "--tenant", $Tenant, "--username", $UserName, "--full-name", $FullName)
if ($BusinessName -ne "") { $arguments += @("--business-name", $BusinessName) }

dotnet run --project $apiProject --launch-profile https -- @arguments
