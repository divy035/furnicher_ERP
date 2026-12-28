# Local development setup

## 1. Required tools

| Tool | Check command | Verified on this machine (Phase 0) |
|---|---|---|
| .NET SDK 8 or newer | `dotnet --list-sdks` | SDK 10.0.401 |
| .NET 8 runtime (ASP.NET Core 8) | `dotnet --list-runtimes` | 8.0.31 |
| SQL Server LocalDB | `sqllocaldb info` | MSSQLLocalDB |
| Node.js 22 or newer (frontend, Phase 9) | `node --version` | v26.13.1 (npm 11.20.0) |
| Git | `git --version` | **Not installed** — install from https://git-scm.com |

The projects target **net8.0**. A newer SDK (like 10.x) can build net8.0 projects; the
.NET 8 runtime must be installed to run them.

## 2. Build and test

From the `backend` folder:

```powershell
dotnet build FurnitureBusiness.sln   # restores NuGet packages and compiles all projects
dotnet test FurnitureBusiness.sln    # runs every xUnit test
```

## 3. Create the local database (once, and after every new migration)

From the `FurnitureBusiness` folder:

```powershell
dotnet tool restore                      # installs the pinned dotnet-ef tool (dotnet-tools.json)
$env:ASPNETCORE_ENVIRONMENT = "Development"
dotnet ef database update --project backend\Furniture.Infrastructure --startup-project backend\Furniture.Api
```

This creates `FurnitureBusiness_Dev` on LocalDB and applies all migrations. The first time the
API starts in Development, it adds a few sample categories and items. See [DATABASE.md](DATABASE.md).

> After adding a migration, run `database update` **without** `--no-build`, so the new
> migration is compiled first.
>
> If Visual Studio is debugging the API, its files are locked and a command-line build may fail
> with "file is locked by Furniture.Api". Stop debugging first (Shift+F5), or add `-c Release`
> to the `dotnet build`/`dotnet ef` commands.

## 3a. Set the JWT signing key (once per machine)

The API will not start without a secret key for signing login tokens. Generate a random key
and store it in **user secrets**. These are kept in your Windows profile, not in the project, so
they never go into Git:

```powershell
$bytes = New-Object byte[] 64
[System.Security.Cryptography.RandomNumberGenerator]::Create().GetBytes($bytes)
dotnet user-secrets set "Jwt:SigningKey" ([Convert]::ToBase64String($bytes)) --project backend\Furniture.Api
```

Check it is set (this shows the name only): `dotnet user-secrets list --project backend\Furniture.Api`.
In production, set the environment variable `Jwt__SigningKey` instead.

## 3b. Create the first users (once per database)

The app is **multi-tenant**: one installation serves several businesses. Each business has a short
**business code** (e.g. `main`, `om-interior`) that its users type on the login page, and sees
only its own customers, items, invoices, quotations, settings and users.

**The Super Admin (platform owner, one per installation).** Logs in with an EMPTY business code
and manages businesses **through the API only** (`/api/v1/tenants`, see "Manage businesses through the API"
below; there is no business screen in the app). Never sees any business data.

```powershell
dotnet run --project backend\Furniture.Api -- create-super-admin --username superadmin --full-name "Platform Owner"
# or: & ".\create-super-admin.ps1"
```

**The first Admin of a business.** Either the Super Admin creates the business through the API
(`POST /api/v1/tenants`, together with its first Admin), or from the command line:

```powershell
dotnet run --project backend\Furniture.Api -- create-admin --tenant main --business-name "My Shop" --username owner --full-name "Shop Owner"
# or: & ".\create-admin.ps1" -Tenant main -BusinessName "My Shop"
```

`--tenant` defaults to `main`; the business is created if that code does not exist yet. The command
refuses if that business already has an Admin.

### Manage businesses through the API (Swagger)

Open `https://localhost:7080/swagger` (Development only), then:

1. `POST /api/v1/auth/login` with `{ "userName": "superadmin", "password": "..." }` — **no** `tenantCode`.
   Copy `accessToken` from the answer.
2. Press **Authorize**, paste the token (Swagger adds `Bearer`).
3. `POST /api/v1/tenants` with `{ "code": "om-interior", "name": "OM INTERIOR", "adminUserName": "om",
   "adminFullName": "Om Prakash", "adminPassword": "<strong password>" }` → 201, the business and its first Admin.
4. `PUT /api/v1/tenants/{id}/logo` → choose the logo file (PNG, JPG, WEBP or SVG, at most 512 KB; an SVG with
   scripts or outside links is refused).
5. Log out of Authorize, then `POST /api/v1/auth/login` with `{ "tenantCode": "om-interior", "userName": "om",
   "password": "..." }` → the answer shows `user.tenant.hasLogo: true`; Authorize with this token and the business
   screens/endpoints work. In the app, the logo appears next to the business name in the header and on printed
   quotations, invoices and receipts.

Other endpoints (all Super Admin only): `GET /api/v1/tenants?includeDeleted=true`, `GET/PUT /api/v1/tenants/{id}`
(change code, name, active, and the main Admin's user name, full name or password — a changed password logs that
Admin out everywhere), `DELETE /api/v1/tenants/{id}` (**soft** delete: switched off and hidden, all data kept, its
users logged out, its code stays reserved), `POST /api/v1/tenants/{id}/restore`, `GET/DELETE /api/v1/tenants/{id}/logo`.
Every change is written to the audit log.

Both commands ask for the password at a hidden prompt, twice. It must be at least 10 characters with an
uppercase letter, a lowercase letter and a digit. After this, each business's Admin creates its other
users from the app or Swagger (`POST /api/v1/users`); those users belong to the same business.

**Forgot a password?** A business Admin can reset another user's password in the app (`POST /api/v1/users/{id}/reset-password`).
If nobody can (for example the only Admin forgot theirs), run on the server:

```powershell
& ".\reset-password.ps1" -UserName divym                      # user of business "main"
& ".\reset-password.ps1" -Tenant om-interior -UserName om    # user of another business
& ".\reset-password.ps1" -SuperAdmin -UserName superadmin    # the Super Admin
```

The new password is typed at a hidden prompt (twice). The same rules as the in-app reset apply (password policy,
lockout cleared, all open sessions of that user signed out, audit record `User.PasswordReset`). The script uses the
Release build, so it works while the API is running. (Command form: `reset-password --tenant <code> --username <name>`
or `reset-password --super-admin --username <name>`.)

**Upgrading a database that existed before multi-tenancy:** the `AddMultiTenancy` migration moves all
existing users and data into one business with the code **`main`** (named after the old business name).
Existing users log in with business code `main`. Take a backup first (`backup-database.ps1`).

## 4. Run the API

```powershell
dotnet run --project Furniture.Api --launch-profile https
```

- `--launch-profile https` uses the settings in `Furniture.Api/Properties/launchSettings.json`:
  URLs `https://localhost:7080` and `http://localhost:5080`, environment `Development`.
- Use `--launch-profile http` to run on HTTP only.
- Press `Ctrl+C` to stop.

Or in Visual Studio: open `backend/FurnitureBusiness.sln`, set **Furniture.Api** as the startup
project, choose the `https` profile and press F5.

If the browser warns about the HTTPS certificate, trust the development certificate once:

```powershell
dotnet dev-certs https --trust
```

## 5. Open Swagger

With the API running, open **https://localhost:7080/swagger** (or http://localhost:5080/swagger).
Swagger is only enabled in the `Development` environment.

To call protected endpoints from Swagger:

1. Open `POST /api/v1/auth/login` → **Try it out**, enter your user name and password → **Execute**.
2. Copy the `accessToken` value from the response.
3. Click **Authorize** (top right), paste the token, click **Authorize**, then **Close**.
4. Now `GET /api/v1/auth/me` and the `/api/v1/users` endpoints work. The token lasts 15 minutes;
   log in again when you get 401.

## 6. Health check

`GET /api/v1/health` checks the API and the database, and returns:

```json
{ "status": "Healthy", "checkedAtUtc": "2026-12-01T05:12:08.62Z" }
```

HTTP 200 = healthy. HTTP 503 = a check failed; for example, LocalDB is not available or the
database has not been created yet (run step 3).

## 6a. Backup and restore the database

```powershell
& "C:\Furnicher ERP\backup-database.ps1"                                                   # makes backups\FurnitureBusiness_Dev_<date>_<time>.bak and checks it
& "C:\Furnicher ERP\restore-database.ps1" -BackupFile "<path to the .bak file>"           # restores into a NEW database ..._Restored, live data untouched
```

Read [BACKUP.md](BACKUP.md) before replacing a live database. Copy backups to another drive or a cloud folder, and never commit them.

## 6b. Run the frontend (from Phase 9)

With the API running (step 4) and an Admin created (step 3b), in a second terminal:

```powershell
cd frontend
npm install        # first time only
npm run dev
```

Open **http://localhost:5173** (not `127.0.0.1`) in Edge, Chrome or Firefox and log in. The dev server forwards `/api` to `https://localhost:7080`, so the login cookie works and no CORS setup is needed. Details, commands and the folder map: [../frontend/README.md](../frontend/README.md).

```powershell
npm test           # frontend tests
npm run build      # production build into frontend\dist
```

## 6c. Run the end-to-end tests and build a release (Phase 12)

```powershell
& "C:\Furnicher ERP\run-e2e.ps1"           # real browser + real production-mode server + throw-away database; ends with RESULT: ALL PASSED
& "C:\Furnicher ERP\publish-release.ps1"   # builds release\furniture-khata (API + web app in one folder, checked)
```

To just **look at the finished app** with sample customers, invoices and receipts, run `& "C:\Furnicher ERP\run-demo.ps1"` in your own PowerShell window. It uses its own database `FurnitureBusiness_Demo` (kept between runs; `-Reset` wipes only that one), runs the release in production mode on `https://localhost:7443` with the .NET development certificate, opens the browser, and stops with Ctrl+C. Demo login: user `demo`, password `Demo@Khata2026` (demo only; never use this password for real data). It never touches `FurnitureBusiness_Dev`.

`run-e2e.ps1` never touches `FurnitureBusiness_Dev`; it creates and deletes its own databases (`FurnitureBusiness_E2E`, `FurnitureBusiness_E2E_Restored`). Details: [../e2e/README.md](../e2e/README.md). To put the release on a real server (settings, `migrate`, first admin, upgrade, rollback): [DEPLOYMENT.md](DEPLOYMENT.md).

## 7. Configuration and secrets

| File | Purpose | Contains secrets? |
|---|---|---|
| `appsettings.json` | Defaults for all environments | No — placeholder connection string only |
| `appsettings.Development.json` | Local overrides; LocalDB connection (Windows login, no password) | No |
| User secrets (`dotnet user-secrets`) | Local secrets such as JWT signing key (Phase 2) | Yes — stored outside the project folder |
| Environment variables | Production connection string and secrets | Yes — never committed |

Set a local secret (example, used from Phase 2):

```powershell
dotnet user-secrets set "Jwt:SigningKey" "<a long random value>" --project Furniture.Api
```

Production connection string (environment variable; `__` means a nested setting):

```powershell
$env:ConnectionStrings__DefaultConnection = "<production connection string>"
```

All production settings (environment, URLs, host name, signing key, certificate, optional proxy) are listed in [DEPLOYMENT.md](DEPLOYMENT.md), section 5. In Production the program refuses to start with unsafe values.
