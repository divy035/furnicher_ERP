# Database

- **Engine:** SQL Server. Development uses LocalDB: `(localdb)\MSSQLLocalDB`, database `FurnitureBusiness_Dev`.
- **Tests** use a separate database, `FurnitureBusiness_Test`. The tests drop and rebuild it on every run. They never touch the dev database.
- **Access:** Entity Framework Core 8. Every query is parameterized, and no SQL is built by joining strings.
- **Schema changes:** only through EF Core migrations, kept in `backend/Furniture.Infrastructure/Data/Migrations/`.

## 1. Tables and relationships

```text
                    ┌──────────────┐
                    │  AspNetUsers │  (ASP.NET Core Identity; users are never deleted)
                    └──────┬───────┘
          CreatedBy / UpdatedBy / CancelledBy / ReversedBy (on every business table)

┌──────────────┐ 1      * ┌───────────────┐ *      0..1 ┌──────────┐
│  Customers   ├─────────►│ LedgerEntries │◄────────────┤  Sales   │
│ (no balance) │          │ (source of    │◄──────┐     └────┬─────┘
└──────┬───────┘          │  truth for    │       │          │ 1
       │ 1                │  balances)    │──┐    │          │ *
       │                  └───────────────┘  │    │     ┌────▼──────┐ *    1 ┌─────────┐
       │ *                 ReversesEntryId ──┘    │     │ SaleLines ├───────►│  Items  │
┌──────▼───────┐                                  │     └────┬──────┘        └──┬───┬──┘
│   Payments   ├──────────────────────────────────┘          │ 0..1             │   │ *
└──────────────┘ 0..1                                        │            *     │ ┌─▼──────────────┐
                                              ┌──────────────▼───┐◄─────────────┘ │ ItemCategories │
                                              │  StockMovements  │                └────────────────┘
                                              └──────────────────┘

Stand-alone: AuditLogs, BusinessSettings (exactly one row), DocumentCounters
```

| Table | Purpose | Key rules |
|---|---|---|
| `Customers` | Khata accounts | `Code` unique (C-00001). Name and phone required. **No balance column.** Deactivated, never deleted. `RowVersion` blocks lost updates. |
| `LedgerEntries` | Every charge, receipt, reversal and adjustment | Exactly one of `Debit`/`Credit` > 0. Immutable. One opening balance per customer. One entry of each type per sale or payment. Each entry can be reversed only once. `EntryNumber` (identity) gives a stable order. |
| `Sales` | Invoice header | `InvoiceNumber` unique. Totals are ≥ 0 and set by the server. A cancelled invoice must have a time and a reason. `ClientRequestId` is unique, so a retried request cannot create a second invoice. |
| `SaleLines` | Invoice lines | Quantity > 0. Amounts ≥ 0. Tax % is 0–100. (`SaleId`, `LineNumber`) is unique. The item name is copied onto the line at the time of sale. |
| `Payments` | Money received | `ReceiptNumber` unique. **Amount > 0.** A reversed payment must have a time and a reason. `ClientRequestId` is unique. |
| `Items` | Furniture products | `Code` (SKU) unique. Prices ≥ 0. `CurrentStock` is a running total that changes only together with a stock movement. |
| `ItemCategories` | Sofa, Bed, … | Name unique. |
| `StockMovements` | Every stock change (+ in / − out) | Quantity ≠ 0. Immutable. Each sale line moves stock only once per movement type. |
| `AuditLogs` | Who did what, and when | Immutable. Never stores secrets. No foreign key, so audit writes can never be blocked. |
| `BusinessSettings` | Business profile and switches | A check constraint allows only one row (`Id = 1`). Defaults: negative stock **off**, advance payments **on**, tax **off**. |
| `DocumentCounters` | Next number for customers, invoices and receipts | Starts at 1. Updated in the same transaction as the record it numbers, so numbers have no gaps and are never duplicated. |
| `AspNet*` | Identity: users, roles, logins | `AspNetUsers` stores only password **hashes**, plus `FullName`, `IsActive` and lockout data. `AspNetRoles` is seeded with `Admin` and `Staff`. |
| `RefreshTokens` | Login sessions (Phase 2) | Stores only the SHA-256 **hash** of each refresh token, which is unique. `FamilyId` groups the rotated tokens from one login. Revoked tokens are kept so reuse can be detected. |

All primary keys are GUIDs, created by the app in sequential order so indexes stay fast. The exceptions are `BusinessSettings` (fixed `Id = 1`) and `DocumentCounters` (the key is the document type). Foreign keys use `NO ACTION`, so a parent row can never be deleted while other rows point to it.

## 2. Money and ledger rules

- **Type:** all money is `decimal(18,2)`. Quantities are `decimal(18,3)`, for example 12.375 sq ft. Tax % is `decimal(5,2)`. There are no `float`, `real` or `money` columns. An automated test checks this.
- **Currency:** INR (₹), 2 decimal places.
- **Rounding:** `Money.Round()` rounds half away from zero: ₹2.345 → ₹2.35. Line totals and tax are rounded per line, and the invoice total is the sum of the rounded lines. The service layer applies this from Phase 6.
- **Debit (charge)** increases what the customer owes. **Credit (receipt)** decreases it.
- **Balance = Σ Debit − Σ Credit** over all of the customer's ledger entries. The opening balance, reversals and adjustments are all ledger entries, so they are included automatically.
  - Balance > 0 → the customer owes the business (**due**).
  - Balance < 0 → the customer has paid in advance (**advance / credit**).
- **Running balance order:** `EntryDate`, then `EntryNumber`.
- **No stored balance:** the balance is never saved in a column, so nobody can edit it. It is always calculated from the ledger.
- **No deletes:** the app refuses to hard-delete any business record. Customers and items are deactivated. Sales are cancelled. Payments are reversed. Ledger entries, stock movements and audit logs cannot be edited after they are saved. `AuditingSaveChangesInterceptor` enforces this, and tests cover it.
- **Who and when:** `CreatedAtUtc`/`CreatedByUserId` and `UpdatedAtUtc`/`UpdatedByUserId` are filled in automatically on every save. The user id is null until login exists (Phase 2).
- **Opening balance:** recorded as one `OpeningBalance` ledger entry: a debit for existing dues, or a credit for an existing advance. The workflow comes in Phase 3.

### Decisions to confirm with the business

1. **Payments apply to the customer's whole khata, not to specific invoices.** This is the Khatabook style, and it is what Phase 7 will build. Invoice-level "paid / partially paid" status would need payment allocation; tell us if you need it.
2. **Tax/GST is off.** `SaleLines` has tax fields, but no tax rate is assumed. These need confirming before Phase 6.
3. **Invoice numbers run in one continuous series** (INV-000001 …). If you need numbering to restart each financial year (for example INV/2026-27/0001), tell us before Phase 6.

## 3. Setup and verification

Run from the `FurnitureBusiness` folder. `dotnet tool restore` installs the pinned `dotnet-ef` 8.0.11 tool listed in `dotnet-tools.json`.

```powershell
dotnet tool restore
$env:ASPNETCORE_ENVIRONMENT = "Development"

# Create/update the local database to the latest migration
dotnet ef database update --project backend\Furniture.Infrastructure --startup-project backend\Furniture.Api

# List migrations and whether they are applied
dotnet ef migrations list --project backend\Furniture.Infrastructure --startup-project backend\Furniture.Api
```

To add a migration after changing entities or configurations:

```powershell
dotnet ef migrations add <DescriptiveName> --project backend\Furniture.Infrastructure --startup-project backend\Furniture.Api --output-dir Data\Migrations
```

Review the generated file before applying it. Never edit or delete a migration that has already been applied to a shared or production database.

**Verify:**

1. `GET /api/v1/health` returns `Healthy`. It now checks that the database can be reached.
2. `dotnet test backend\FurnitureBusiness.sln` runs the database rule tests on a clean test database.
3. Optional: in SSMS, connect to `(localdb)\MSSQLLocalDB` and open `FurnitureBusiness_Dev`.

## 4. Seed data

| Data | Where | Environments |
|---|---|---|
| `BusinessSettings` row (Id 1, "My Furniture Business", INR) | Migration (`HasData`) | All. Required configuration. Rename it from Settings later. |
| `DocumentCounters` (C-, INV-, RCPT-) | Migration (`HasData`) | All. Required configuration. |
| Roles `Admin`, `Staff` | Migration (`HasData`, migration `AddAuthentication`) | All. Required configuration. |
| First administrator | `create-admin` command (see SETUP.md) | Run by a person; never seeded automatically. |
| 5 categories + 3 sample items (codes start with `DEV-`, zero stock) | `DevelopmentDataSeeder` at startup | **Development only**, and only when `Seed:DevelopmentData` is `true` in `appsettings.Development.json` |

No customers, sales or payments are seeded. Those must go through the real workflows so the ledger stays correct.

Backup and restore instructions are added in Phase 8.
