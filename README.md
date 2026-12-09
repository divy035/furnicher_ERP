# Furniture Business Ledger & Mini-ERP

A simple, secure customer **khata / ledger** application for a furniture business,
with items, sales, payments and reports. After login the user lands directly on the
**Customers / Khata** screen — there is no dashboard.

> Status: **Phase 11 (Items, sales, payments and reports UI) complete.** The backend (Phases 0–8) is
> finished and tested: login with Admin/Staff roles, customers and the khata ledger, items and stock,
> sales invoices, payments and receipts, reports with CSV export, API hardening, and database
> backup/restore scripts. The frontend now has every daily screen: Customers / Khata (list, ledger,
> sale and payment forms), Items and stock, Invoices and Receipts (with Admin cancel / reverse),
> khata adjustments, and the Outstanding, Sales and Receipts reports with Admin-only CSV download,
> for phone, tablet and desktop. Phase 12 (end-to-end tests and production readiness) is next.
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
  docs/                          SETUP, API, DATABASE, SECURITY and BACKUP documentation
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
# once per database: create the first admin
dotnet run --project backend\Furniture.Api -- create-admin --username owner --full-name "Shop Owner"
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
