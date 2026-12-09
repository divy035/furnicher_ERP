<#
  Creates the FIRST administrator account (one time only).
  Works from any folder:   & "C:\Furnicher ERP\create-admin.ps1"
  The password is typed at a hidden prompt — it is never written in this file or in shell history.
  Stop debugging in Visual Studio first (Shift+F5), otherwise the build can fail because files are locked.
#>
param(
    [string]$UserName = "divym",
    [string]$FullName = "Divy Mevada"
)

# Always use the API project next to this script, no matter which folder the terminal is in.
$apiProject = Join-Path $PSScriptRoot "backend\Furniture.Api"

Write-Host "Creating admin '$UserName' ($FullName)..." -ForegroundColor Cyan
Write-Host "Password rules: at least 10 characters, with a capital letter, a small letter and a number." -ForegroundColor Yellow

dotnet run --project $apiProject --launch-profile https -- create-admin --username $UserName --full-name $FullName
