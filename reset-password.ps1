<#
  Sets a NEW password for a user who forgot theirs (when no Admin can reset it from the app).
  Works from any folder:
    & "C:\Furnicher ERP\reset-password.ps1" -UserName divym                     # user of business "main"
    & "C:\Furnicher ERP\reset-password.ps1" -Tenant om-interior -UserName om   # user of another business
    & "C:\Furnicher ERP\reset-password.ps1" -SuperAdmin -UserName superadmin   # the platform Super Admin
  The new password is typed at a hidden prompt (twice) — it is never written in this file or in shell history.
  All open sessions of that user are signed out, and the reset is written to the audit log.
  Uses the Release build, so it also works while the API is running (Visual Studio / dotnet run use Debug).
#>
param(
    [Parameter(Mandatory = $true)][string]$UserName,
    [string]$Tenant = "main",
    [switch]$SuperAdmin
)

$apiProject = Join-Path $PSScriptRoot "backend\Furniture.Api"

$arguments = @("reset-password", "--username", $UserName)
if ($SuperAdmin) {
    $arguments += "--super-admin"
    Write-Host "Resetting the password of Super Admin '$UserName'..." -ForegroundColor Cyan
}
else {
    $arguments += @("--tenant", $Tenant)
    Write-Host "Resetting the password of '$UserName' in business '$Tenant'..." -ForegroundColor Cyan
}
Write-Host "Password rules: at least 10 characters, with a capital letter, a small letter and a number." -ForegroundColor Yellow

dotnet run --project $apiProject --configuration Release --launch-profile https -- @arguments
