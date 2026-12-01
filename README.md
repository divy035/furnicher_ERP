# Furniture Business Ledger & Mini-ERP

A simple, secure customer **khata / ledger** application for a furniture business,
with items, sales, payments and reports. After login the user lands directly on the
**Customers / Khata** screen — there is no dashboard.

> Status: **Phase 2 (Authentication and authorization) complete.** The database schema, login
> (JWT plus an HttpOnly refresh cookie), Admin/Staff roles, user management and audit logging
> are in place. There are no customer, sales or payment APIs yet, and there is no UI.
> See [IMPLEMENTATION_PLAN.md](IMPLEMENTATION_PLAN.md) for the full phase plan and progress
> checklist, and [docs/DATABASE.md](docs/DATABASE.md) for the database design.

## Technology

| Layer | Technology |
|---|---|
| API | .NET 8 ASP.NET Core Web API (C#) |
| Database | SQL Server (LocalDB for development) via Entity Framework Core 8 |
| Auth | ASP.NET Core Identity, JWT access tokens, rotating refresh token in an HttpOnly cookie |
| Tests | xUnit + WebApplicationFactory |
| Frontend | React + TypeScript + Vite — *from Phase 9* |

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
  docs/                          SETUP, API, DATABASE and SECURITY documentation
  .gitignore                     Keeps build output and secrets out of Git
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

- Swagger: https://localhost:7080/swagger
- Health: https://localhost:7080/api/v1/health
