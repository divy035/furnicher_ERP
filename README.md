# Furniture Business Ledger & Mini-ERP

A simple, secure customer **khata / ledger** application for a furniture business,
with items, sales, payments and reports. After login the user lands directly on the
**Customers / Khata** screen — there is no dashboard.

> Status: **Phase 12 (end-to-end testing and production readiness) — technical work complete.** The
> backend (Phases 0–8) and every daily frontend screen (Phases 9–11) are finished and tested: login with
> Admin/Staff roles, customers and the khata ledger, items and stock, sales invoices, payments and
> receipts, reports with CSV export, API hardening, and database backup/restore scripts, for phone,
> tablet and desktop. Phase 12 added a **one-program release** (the API also serves the web app on one
> HTTPS address), production safety checks, deployment and rollback instructions, and a real-browser
> end-to-end test run. **Before real data goes in:** the owner must approve the business assumptions,
> and the first real deployment (certificate, domain, real SQL Server) still has to be done and checked —
> see [docs/DEPLOYMENT.md](docs/DEPLOYMENT.md).
> See [IMPLEMENTATION_PLAN.md](IMPLEMENTATION_PLAN.md) for the full phase plan and progress
> checklist, and [docs/DATABASE.md](docs/DATABASE.md) for the database design.

## Technology

| Layer | Technology |
|---|---|
| API | .NET 8 ASP.NET Core Web API (C#) |
| Database | SQL Server (LocalDB for development) via Entity Framework Core 8 |
| Auth | ASP.NET Core Identity, JWT access tokens, rotating refresh token in an HttpOnly cookie |
| Tests | xUnit + WebApplicationFactory |
| Frontend | React + TypeScript + Vite (`frontend/`, see [frontend/README.md](frontend/README.md)) |

## Folder structure

```text
FurnitureBusiness/
  backend/
    FurnitureBusiness.sln        Groups all backend projects; build/test everything at once
    Directory.Build.props        Settings shared by every project (net8.0, nullable checks)
    Furniture.Api/               The web API you run: Program.cs, controllers, middleware
    Furniture.Application/       Business workflows, DTOs, validators, interfaces
    Furniture.Domain/            Business entities and enums (no database/web code)
    Furniture.Infrastructure/    EF Core database, Identity storage, migrations
    Furniture.Tests/             Automated xUnit tests
  frontend/                      React + TypeScript + Vite app (login, customers, khata ledger, sale and payment forms)
  e2e/                           End-to-end tests (real browser, real production-mode server; see e2e/README.md)
  docs/                          SETUP, API, DATABASE, SECURITY, BACKUP and DEPLOYMENT documentation
  demo/                          Sample-data script used by run-demo.ps1 (no secrets)
  run-demo.ps1                   One command: demo database + production-mode server + browser
  publish-release.ps1            Builds the release folder to copy to the server (API + web app, checked)
  run-e2e.ps1                    Runs all end-to-end tests on a throw-away database and cleans up
  backup-database.ps1            Makes and verifies a database backup (see docs/BACKUP.md)
  restore-database.ps1           Restores a backup into a NEW database by default
  .gitignore                     Keeps build output, backups and secrets out of Git
  dotnet-tools.json              Pins the dotnet-ef migration tool version (run: dotnet tool restore)
  README.md                      This file
  IMPLEMENTATION_PLAN.md         Master plan and progress checklist
```

Dependency direction (each arrow means "is allowed to use"):

```text
Api ──► Application ──► Domain
 │            ▲
 └──► Infrastructure
```

Domain knows nothing about databases or the web, so business rules stay easy to test.

## Quick start

See [docs/SETUP.md](docs/SETUP.md) for full steps.

```powershell
dotnet tool restore
$env:ASPNETCORE_ENVIRONMENT = "Development"
dotnet ef database update --project backend\Furniture.Infrastructure --startup-project backend\Furniture.Api
# once per machine: JWT signing key in user-secrets (see docs/SETUP.md §3a)
# once per database: the platform Super Admin (logs in with an EMPTY business code)
dotnet run --project backend\Furniture.Api -- create-super-admin --username superadmin --full-name "Platform Owner"
# and/or the first Admin of business "main" (logs in with business code "main")
dotnet run --project backend\Furniture.Api -- create-admin --tenant main --username owner --full-name "Shop Owner"
dotnet test backend\FurnitureBusiness.sln
dotnet run --project backend\Furniture.Api --launch-profile https
```

Then, in a second terminal, the frontend:

```powershell
cd frontend
npm install     # first time only
npm run dev     # open http://localhost:5173 and log in
```

- App: http://localhost:5173 (use this address, not 127.0.0.1)
- Swagger: https://localhost:7080/swagger
- Health: https://localhost:7080/api/v1/health
- Backup the database: `& "C:\Furnicher ERP\backup-database.ps1"` (see [docs/BACKUP.md](docs/BACKUP.md))
- **See the finished app in your browser (one command):** `& "C:\Furnicher ERP\run-demo.ps1"`. It builds the release, makes a separate demo database with sample data, starts the server in production mode over HTTPS on one address and opens `https://localhost:7443`. Log in with user `demo`, password `Demo@Khata2026`. Stop with Ctrl+C. `-Reset` wipes the demo data and starts again.
- Run all end-to-end tests: `& "C:\Furnicher ERP\run-e2e.ps1"` (see [e2e/README.md](e2e/README.md))
- Build the release for a server: `& "C:\Furnicher ERP\publish-release.ps1"`, then follow [docs/DEPLOYMENT.md](docs/DEPLOYMENT.md)

**Frontend and backend together:** while developing they are two programs (Vite on 5173 forwards `/api` to the API). In production there is only one: the release folder holds the API and the web app, and one HTTPS address serves both.
