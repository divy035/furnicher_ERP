<#
  Creates the FIRST Super Admin (the platform owner, one time only).
  The Super Admin belongs to NO business: they log in with an EMPTY business code and can only
  create / rename / switch off businesses (tenants). They never see any business's customers or khata.
  Works from any folder:   & "C:\Furnicher ERP\create-super-admin.ps1" -UserName superadmin -FullName "Platform Owner"
  The password is typed at a hidden prompt — it is never written in this file or in shell history.
  Stop debugging in Visual Studio first (Shift+F5), otherwise the build can fail because files are locked.
#>
param(
    [string]$UserName = "superadmin",
    [string]$FullName = "Platform Owner"
)

# Always use the API project next to this script, no matter which folder the terminal is in.
$apiProject = Join-Path $PSScriptRoot "backend\Furniture.Api"

Write-Host "Creating Super Admin '$UserName' ($FullName)..." -ForegroundColor Cyan
Write-Host "Password rules: at least 10 characters, with a capital letter, a small letter and a number." -ForegroundColor Yellow

dotnet run --project $apiProject --launch-profile https -- create-super-admin --username $UserName --full-name $FullName
