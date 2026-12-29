# Deployment, upgrade and rollback

This is the checklist for putting the Furniture Khata on a real computer or server, for upgrading it, and for going back if an upgrade goes wrong.

**The idea in one line:** one program (`Furniture.Api.dll`) serves the API **and** the web app on **one HTTPS address**. There is no separate front-end server, no CORS, and nothing to join by hand.

> **Read this first.** The steps below were tested with a throw-away certificate and SQL Server LocalDB (see "What was tested" at the end). A real certificate, a real domain name and a real SQL Server have **not** been tested yet. Do the first real deployment with a spare copy of the data, and keep the business owner's approval of workflows and accounting assumptions (section 10) before real money data goes in.

---

## 1. What you need on the server

| Need | Notes |
|---|---|
| Windows 10/11 or Windows Server | The scripts are PowerShell 5.1. The program itself is .NET and can run elsewhere, but only Windows was tested. |
| **ASP.NET Core 8 Runtime** | Check: `dotnet --list-runtimes` shows `Microsoft.AspNetCore.App 8.x`. Download "ASP.NET Core Runtime 8" (or the Hosting Bundle if you use IIS). |
| **SQL Server Express / Standard** | Not LocalDB. LocalDB is for development only; the program warns at startup if it sees it. |
| A website name | For example `khata.myshop.in`, pointing to the server. |
| A **real HTTPS certificate** (`.pfx`) for that name | The login cookie is `Secure`, so the site only works over HTTPS. A self-signed certificate makes every browser show a warning. |
| Windows fonts **Arial** and **Nirmala UI** | Used in the PDF downloads (Nirmala UI shows Gujarati and Hindi names, Arial shows ₹). Normal Windows 10/11 and Windows Server with Desktop Experience have them. On a server without them, PDFs still download but some letters may be missing. |

**PDF library licence (QuestPDF): owner must confirm.** The PDF downloads use QuestPDF under its free *Community* licence. That licence is free only for a business (or individual) with **less than USD 1 million gross revenue per year**. A bigger business must buy a QuestPDF licence before going live. The Excel library (ClosedXML) is MIT and free for everyone.

## 2. Build the release (on the developer computer)

```powershell
& "C:\Furnicher ERP\publish-release.ps1" -OutputDir "D:\Releases\khata-2026-12-10"
```

This builds the web app, publishes the API in Release mode, puts the web app into the `wwwroot` sub-folder, adds the backup scripts in `ops\`, and then **checks** the result: no development settings, no `appsettings.Development.json`, no debug files, no secrets, no localhost address inside the web app, the web app is present. It never touches a database. With `-Force` it only replaces an older release folder that it made itself (it looks for `RELEASE_INFO.txt`).

Keep every release in its own dated folder. The old folders are your **rollback**.

## 3. Copy the release to the server

Copy the whole release folder to, for example, `D:\Khata\releases\2026-12-10\`. Do not edit files inside it: all settings come from environment variables (section 5), so the same folder can be copied again at any time.

## 4. Create the database and a database login (first time only)

1. In SQL Server create an empty database, for example `FurnitureBusiness`.
2. Create a login for the program and give it only what it needs. Recommended (not yet tested on a real server, see section 11):
   - Use **Windows authentication** for the account that runs the program (no password in any file), or a SQL login with a long random password.
   - For **normal running**: `db_datareader` and `db_datawriter` on that one database only.
   - For **`migrate`** (creating/changing tables): temporarily use an account that is `db_owner` on that database. Do this from your own admin account, not from the program's running account.
3. Never use `sa`, and never put the connection string into a file inside the release folder.

Example connection string (change server name and database):

```
Server=.\SQLEXPRESS;Database=FurnitureBusiness;Trusted_Connection=True;TrustServerCertificate=True
```

**Backups need two more things on a real SQL Server** (not needed with LocalDB, and not tested yet):

- The Windows account that runs `backup-database.ps1` must be allowed to back up that database (for example the `db_backupoperator` role, or sysadmin). The script signs in with Windows authentication.
- `BACKUP DATABASE` writes the file **from the SQL Server service**, so the backup folder must be writable by the SQL Server service account (for example `NT Service\MSSQL$SQLEXPRESS`), not only by you. Pass such a folder with `-BackupFolder`, for example `D:\Khata\backups`, and give that account "Modify" permission on it.

## 5. Settings (environment variables on the server)

`__` (two underscores) means a nested setting. Set them for the account that runs the program, or for the Windows service / scheduled task.

| Variable | Required | Value |
|---|---|---|
| `ASPNETCORE_ENVIRONMENT` | **yes** | `Production` |
| `ASPNETCORE_URLS` | **yes** | `https://*:443;http://*:80` (HTTP only redirects to HTTPS). Use other ports if 80/443 are taken, for example `https://*:7443;http://*:7480`. |
| `ConnectionStrings__DefaultConnection` | **yes** | The connection string from section 4 |
| `Jwt__SigningKey` | **yes** | A long random secret (at least 32 characters; 64 random bytes in Base64 is good). Create it once and keep it somewhere safe: if you change it, everybody is logged out. |
| `AllowedHosts` | **yes** | Your website name, for example `khata.myshop.in` (several names separated by `;`). `*` is refused. |
| `Kestrel__Certificates__Default__Path` | yes (unless a proxy does HTTPS) | Full path of the real `.pfx` file, stored outside the release folder |
| `Kestrel__Certificates__Default__Password` | yes (with the above) | The `.pfx` password |
| `ForwardedHeaders__Enabled` | only behind a reverse proxy | `true` |
| `ForwardedHeaders__KnownProxies__0` | only behind a reverse proxy | The proxy's IP address (loopback is always trusted). Without this, all users share one IP address for the login rate limit. |
| `Maintenance__RefreshTokenCleanup` | no | `true` by default: removes expired login records once a day. `false` switches it off. |

Generate a signing key (PowerShell, prints it once; copy it into the server's settings, do not save it in a file in the project):

```powershell
$bytes = New-Object byte[] 64
[System.Security.Cryptography.RandomNumberGenerator]::Create().GetBytes($bytes)
[Convert]::ToBase64String($bytes)
```

**The program refuses to start** (with a plain message saying what to fix) when, in Production: the connection string or signing key is still the `SET_...` placeholder, `AllowedHosts` is `*`, or `Seed__DevelopmentData` is on. It only warns for LocalDB and for Debug/Trace logging. There are **no development accounts**: no sample users, and sample items are only created in Development.

## 6. Create the database tables and the first administrator

Run from the release folder, with the environment variables from section 5 set:

```powershell
cd D:\Khata\releases\2026-12-10
dotnet Furniture.Api.dll migrate
dotnet Furniture.Api.dll create-super-admin --username superadmin --full-name "Platform Owner"
dotnet Furniture.Api.dll create-admin --tenant main --business-name "My Shop" --username owner --full-name "Shop Owner"
```

- `migrate` applies the database migrations. It is safe to run twice (the second time it says "already up to date"). It prints what it did and never prints the connection string.
- `create-super-admin` makes the platform owner, who logs in with an **empty** business code and creates more businesses through the API (`POST /api/v1/tenants`, see docs/SETUP.md "Manage businesses through the API"). Swagger is Development only, so in production call the API with a tool such as curl or Postman. It refuses when a Super Admin already exists. Skip it if this installation will only ever serve one business.
- `create-admin` makes the first Admin of one business (business code `--tenant`, default `main`; the business is created if needed). It refuses when that business already has an Admin. The Admin then creates the other users inside the app, and they all log in with that business code.
- Both ask for the password at a hidden prompt (twice).
- **Upgrading an installation from before multi-tenancy:** take a backup first. The `AddMultiTenancy` migration moves all existing data and users into business code `main`; tell the users to type `main` in the new "Business code" box.

## 7. Start the program

Simplest (tested): run it in a console to see that it works.

```powershell
cd D:\Khata\releases\2026-12-10
dotnet Furniture.Api.dll
```

Open `https://<your website name>/`: you should see the login page. `https://<your website name>/api/v1/health` should say `Healthy`.

To keep it running after you log out and after a restart, use one of these (**not tested yet**, see section 11):

- **Windows Task Scheduler**: a task "at startup", running `dotnet Furniture.Api.dll` in the release folder, as the program's account, with the environment variables set for that account.
- **A service wrapper** such as NSSM, with the same command and variables.
- **IIS** with the ASP.NET Core Hosting Bundle: the release already contains a `web.config` for it. IIS then provides HTTPS, so the `Kestrel__Certificates__...` settings are not needed there.

The firewall must allow the chosen ports. Do not open the SQL Server port to the internet.

## 8. Upgrade to a new version

1. **Backup first**: `& D:\Khata\releases\<current>\ops\backup-database.ps1 -Database FurnitureBusiness -Server ".\SQLEXPRESS"`. Check it says the backup was verified. Copy the `.bak` file to another drive.
2. Build the new release (section 2) and copy it to a **new** folder, for example `D:\Khata\releases\2027-01-15\`.
3. Stop the old program.
4. From the **new** folder, with the same environment variables: `dotnet Furniture.Api.dll migrate`.
5. Start the program from the new folder.
6. Check: the login page opens, `/api/v1/health` is `Healthy`, log in and open a customer khata, and compare **Total due** in Reports with what you wrote down before the upgrade.

## 9. Rollback (the upgrade went wrong)

Choose the case:

| Situation | What to do |
|---|---|
| New program is faulty, but **no `migrate` was needed** (no new migration) | Stop the program and start it from the previous release folder. Nothing else. |
| `migrate` **did** run (the database changed) and the new program is faulty | Stop the program. Restore the backup made in step 8.1 into a **new** database name first and look at it (`restore-database.ps1`, see [BACKUP.md](BACKUP.md)). If it is correct, point `ConnectionStrings__DefaultConnection` to the restored database, or replace the live database with `-ReplaceExisting` as described in BACKUP.md. Then start the **previous** release folder. |
| Data entered **after** the upgrade must not be lost | Do not restore yet. Ask the developer first: restoring the backup removes everything entered after it was made. |

Migrations are forward-only. Going back means going back to a backup, and anything entered after that backup has to be entered again. This is why step 8.1 (backup before every upgrade) is not optional.

## 10. Before real data goes in (owner approval)

The program is built on business choices that were **assumed** and must be confirmed by the owner (and the accountant) before live data is entered:

- No tax / GST is calculated (prices are plain amounts).
- A payment is applied to the customer's **whole khata**, not to one invoice.
- One continuous number series: `INV-000001` for invoices, `RCPT-000001` for receipts.
- The server accepts advance payments (a customer can be in credit).
- Cancel / reverse never deletes: it adds a reversal entry, and the history stays.
- Dates are the Indian business date.

Also decide: who gets Admin, who gets Staff, who takes the backup, and where the backup copies are kept.

## 11. What was tested, and what was not

**Tested (real production-mode server over HTTPS, throw-away certificate, throw-away LocalDB database):** `publish-release.ps1` and its checks; `migrate` (twice) and `create-admin`; refusal to start with `AllowedHosts=*`, sample data on, or placeholder secrets; HTTP to HTTPS redirect; web app and API on one address; strict page Content-Security-Policy; no CORS; no Swagger; login, lockout, sessions, permissions, validation, concurrency (25 simultaneous invoices/receipts, no duplicate numbers), phone/tablet/desktop layout; rate limits; backup, restore into a new database and comparison of every table; server log without errors or secrets. Run it again any time with `run-e2e.ps1` (see [../e2e/README.md](../e2e/README.md)).

**Not tested yet (be honest with yourself about these):**

- A real certificate, a real domain name, and HSTS with them. Once a browser has seen HSTS for your name, it will refuse plain HTTP for a year, so be sure HTTPS works before going live.
- A real SQL Server Express/Standard (only LocalDB was used) and the least-privilege database login from section 4.
- Running as a Windows service / scheduled task / IIS, and running behind a reverse proxy (`ForwardedHeaders`; the setting itself is unit-tested).
- Automatic backups and encrypted off-site copies (see [BACKUP.md](BACKUP.md)).
- Browsers other than Microsoft Edge, real printing of invoices/receipts, and opening the CSV files in real Excel.
- The owner's approval of the workflows and accounting assumptions (section 10).
