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

Tenants ◄── every business table above + BusinessSettings, DocumentCounters, AspNetUsers (TenantId)
Stand-alone: AuditLogs (TenantId, no FK), BusinessSettings (one row per business), DocumentCounters (per business)
```

| Table | Purpose | Key rules |
|---|---|---|
| `Customers` | Khata accounts | `Code` unique (C-00001). Name and phone required. **No balance column.** Deactivated, never deleted. `RowVersion` blocks lost updates. |
| `LedgerEntries` | Every charge, receipt, reversal and adjustment | Exactly one of `Debit`/`Credit` > 0. Immutable. One opening balance per customer. One entry of each type per sale or payment. Each entry can be reversed only once. `EntryNumber` (identity) gives a stable order. |
| `Sales` | Invoice header | `InvoiceNumber` unique. Totals are ≥ 0 and set by the server. A cancelled invoice must have a time and a reason. `ClientRequestId` is unique, so a retried request cannot create a second invoice. `QuotationId` (nullable, FK to `Quotations`) is the quotation the invoice was made from. The unique filtered index `IX_Sales_QuotationId_Active` (`QuotationId IS NOT NULL AND Status = 'Active'`) allows only one active invoice per quotation; a cancelled one no longer counts. Migration `AddQuotationInvoiceLink`. |
| `SaleLines` | Invoice lines | Quantity > 0. Amounts ≥ 0. Tax % is 0–100. (`SaleId`, `LineNumber`) is unique. The item name is copied onto the line at the time of sale. `ItemName` is up to 300 characters (it was 200 before `AddQuotationInvoiceLink`), because a line made from a quotation carries the work description with its size. |
| `Payments` | Money received | `ReceiptNumber` unique. **Amount > 0.** A reversed payment must have a time and a reason. `ClientRequestId` is unique. |
| `Items` | Furniture products | `Code` (SKU) unique. Prices ≥ 0. `CurrentStock` is a running total that changes only together with a stock movement. |
| `ItemCategories` | Sofa, Bed, … | Name unique. |
| `StockMovements` | Every stock change (+ in / − out) | Quantity ≠ 0. Immutable. Each sale line moves stock only once per movement type. |
| `AuditLogs` | Who did what, and when | Immutable. Never stores secrets. No foreign key, so audit writes can never be blocked. |
| `Tenants` | The businesses on this installation (multi-tenancy) | `Code` unique (the login "business code", 3–30 characters `a-z 0-9 -`). Never physically deleted: `DELETE /api/v1/tenants/{id}` is a **soft delete** (`DeletedAtUtc`, `DeletedByUserId` set; check `CK_Tenants_Deleted_NotActive`: a deleted business is always inactive). Created by the Super Admin through the API (or `create-admin --tenant`). |
| `TenantLogos` | One logo per business (optional) | Key `TenantId` (FK to `Tenants`), `ContentType`, `Data` (bytes; check `CK_TenantLogos_Size`: 1 byte to 512 KB), `UpdatedAtUtc/By`. Replaced or removed by the Super Admin; changes are audited. Migration `AddTenantSoftDeleteAndLogo`. |
| `BusinessSettings` | Business profile and switches | The key is `TenantId`: exactly one row per business. Defaults: negative stock **off**, advance payments **on**, tax **off**. |
| `DocumentCounters` | Next number for customers, invoices, receipts, adjustments and quotations | Key (`TenantId`, `DocumentType`): every business numbers from 1 (C-00001, INV-000001 …). Updated in the same transaction as the record it numbers, so numbers have no gaps and are never duplicated. |
| `AspNet*` | Identity: users, roles, logins | `AspNetUsers` stores only password **hashes**, plus `FullName`, `IsActive` and lockout data. `AspNetRoles` is seeded with `Admin` and `Staff`. |
| `RefreshTokens` | Login sessions (Phase 2) | Stores only the SHA-256 **hash** of each refresh token, which is unique. `FamilyId` groups the rotated tokens from one login. Revoked tokens are kept so reuse can be detected. |

All primary keys are GUIDs, created by the app in sequential order so indexes stay fast. The exceptions are `BusinessSettings` (key `TenantId`) and `DocumentCounters` (key `TenantId` + document type). Foreign keys use `NO ACTION`, so a parent row can never be deleted while other rows point to it.

## 1b. Multi-tenancy (one database, a `TenantId` on every business row)

- Every business table (`Customers`, `LedgerEntries`, `Items`, `ItemCategories`, `StockMovements`, `Sales`, `SaleLines`, `Payments`, `Quotations`, `QuotationLines`, `BusinessSettings`, `DocumentCounters`) and `AspNetUsers` has a `TenantId` → `Tenants` (`NO ACTION`). The Super Admin is the only user with `TenantId = NULL`.
- **Reading:** an EF Core global query filter `TenantId = <business of the logged-in user>` is applied to every one of those tables, so a query can never return another business's rows. The business comes from the `tenant_id` claim in the access token, checked on every request (the business must still exist and be active).
- **Writing:** `AuditingSaveChangesInterceptor` stamps `TenantId` on new rows and refuses (exception) a row for another business, a change of `TenantId`, or a save without a business.
- **Raw SQL** (number counters, stock update) does not see query filters, so it adds `AND TenantId = @tenantId` itself.
- **Unique values are per business:** `IX_Customers_Code`, `IX_Items_Code`, `IX_ItemCategories_Name`, `IX_Sales_InvoiceNumber`, `IX_Payments_ReceiptNumber`, `IX_Quotations_QuotationNumber` and the user name index (`UserNameIndex` = `TenantId` + `NormalizedUserName`) all start with `TenantId`. Two businesses can both have C-00001 and a user called `owner`.
- **Upgrade:** migration `AddMultiTenancy` puts all data that existed before into one business with code `main` (fixed id `7e5a1c00-0000-4000-8000-000000000001`, named after the old business name). Its `Down()` is deliberately not supported: restore the backup taken before the upgrade instead.

## 2. Money and ledger rules

- **Type:** all money is `decimal(18,2)`. Quantities are `decimal(18,3)`, for example 12.375 sq ft. Tax % is `decimal(5,2)`. There are no `float`, `real` or `money` columns. An automated test checks this.
- **Currency:** INR (₹), 2 decimal places.
- **Rounding:** `Money.Round()` rounds half away from zero: ₹2.345 → ₹2.35. Line totals and tax are rounded per line, and the invoice total is the sum of the rounded lines. The service layer applies this from Phase 6.
- **Debit (charge)** increases what the customer owes. **Credit (receipt)** decreases it.
- **Balance = Σ Debit − Σ Credit** over all of the customer's ledger entries. The opening balance, reversals and adjustments are all ledger entries, so they are included automatically.
  - Balance > 0 → the customer owes the business (**due**).
  - Balance < 0 → the customer has paid in advance (**advance / credit**).
- **Running balance order:** `EntryDate`, then `EntryNumber`.
- **One implementation:** these rules live in `Furniture.Domain/Ledger/LedgerMath.cs`. Every screen and report uses them, and tests cover them.
- **Totals (charged / received):** entries that were reversed are left out, and so are the reversal entries. A reversal is always for the full amount, so the pair cancels exactly, and `totalCharged − totalReceived = balance` still holds.
- **Corrections:** an Admin adds an `Adjustment` (reference `ADJ-000001`, reason required), or reverses an opening balance or adjustment. The reversal is an equal, opposite entry with `ReversesEntryId` set and a reason. The unique index allows at most one reversal per entry. A sale is reversed with a `SaleCancellation` entry and a payment with a `PaymentReversal` entry (Phases 6–7).
- **Advance payments:** when `BusinessSettings.AllowAdvancePayments` is on (the default), a receipt larger than the amount due leaves a negative balance, shown as "Advance". When it is off, receipts that would go below ₹0 are rejected.
- **No stored balance:** the balance is never saved in a column, so nobody can edit it. It is always calculated from the ledger.
- **No deletes:** the app refuses to hard-delete any business record. Customers and items are deactivated. Sales are cancelled. Payments are reversed. Ledger entries, stock movements and audit logs cannot be edited after they are saved. `AuditingSaveChangesInterceptor` enforces this, and tests cover it.
- **Who and when:** `CreatedAtUtc`/`CreatedByUserId` and `UpdatedAtUtc`/`UpdatedByUserId` are filled in automatically on every save. The user id is null until login exists (Phase 2).
- **Opening balance:** recorded as one `OpeningBalance` ledger entry: a debit for existing dues, or a credit for an existing advance. The reference is `OB-<customer code>`. It can be added when the customer is created, or later through `POST /customers/{id}/opening-balance`, once per customer. The service checks this, and so does the unique index. The date can't be in the future or after the customer's first ledger entry. It cannot be edited; Phase 4 adds adjustment entries for corrections.
- **Customer codes:** `DocumentNumberGenerator` runs `UPDATE DocumentCounters SET NextNumber = NextNumber + 1 OUTPUT …` inside the same transaction as the insert. The counter row stays locked until commit, so concurrent saves wait their turn. A failed save rolls the number back, so there are no gaps.
- **Phone numbers** are stored in one format (`9876543210`, `01123456789` or `+442079460958`), so search and duplicate checks work however the number was typed.

- **Items and stock (Phase 5):**
  - `Items.CurrentStock` is a stored copy kept in step with the stock movements. It is changed only by one atomic SQL statement (`UPDATE … SET CurrentStock = CurrentStock + @q … WHERE CurrentStock + @q >= 0`), so simultaneous changes cannot lose an update or go below zero. Tests check that `CurrentStock = SUM(StockMovements.Quantity)` after every kind of change.
  - `Items.TracksStock` is `false` for services. The check constraint `CK_Items_Service_NoStock` stops a service from ever holding stock.
  - `IX_Items_Code` (unique) gives item-code uniqueness. `IX_ItemCategories_Name` (unique) gives category-name uniqueness. Both are also pre-checked so the user gets a friendly 409.
  - Movement types: `OpeningStock`, `StockIn`, `Adjustment` (Phase 5), `Sale`, `SaleCancellation` (Phase 6). Movements are never edited or deleted.
  - Cost price is stored in `Items.CostPrice` and is only ever sent to Admins.

- **Sales (Phase 6):**
  - `SaleService` saves the invoice, its lines, one ledger debit, the stock movements and the audit record in one transaction. `Sales.GrandTotal` always equals the `Sale` ledger entry's `Debit`, and a test checks this.
  - `UX_LedgerEntries_Sale_EntryType` allows one `Sale` entry and one `SaleCancellation` entry per invoice, so a charge or a cancellation cannot be posted twice.
  - `IX_Sales_ClientRequestId` (unique, only where it is not null) stops a retried request from creating a second invoice.
  - A cancellation is claimed with one conditional `UPDATE Sales … WHERE Status = 'Active'`, so only one of two simultaneous cancellations succeeds.
  - Invoice numbers come from the `INV-` counter inside the same transaction, so a failed sale leaves no gap.
  - Every sale stock movement points to its `SaleLineId`, and a cancellation puts back exactly what the sale took out.
  - Any stock change bumps the item's `RowVersion`. If someone edits an item while a sale for it is saved, the edit gets 409 and must reload.

- **Payments (Phase 7):**
  - `PaymentService` saves the payment, one ledger credit and the audit record in one transaction. `Payments.Amount` always equals the `Payment` ledger entry's `Credit`.
  - `UX_LedgerEntries_Payment_EntryType` allows one `Payment` entry and one `PaymentReversal` entry per payment, so a credit or a reversal cannot be posted twice.
  - `IX_Payments_ClientRequestId` (unique, only where it is not null) stops a retried request from recording a second payment.
  - The receipt number is taken first, which locks the `RCPT-` counter until the transaction ends. Payments are therefore recorded one at a time, which makes the advance-payment check (`LedgerPoster.EnsureReceiptAllowedAsync`) safe against two simultaneous receipts.
  - A reversal is claimed with one conditional `UPDATE Payments … WHERE Status = 'Active'`, so only one of two simultaneous reversals succeeds.
  - `CK_Payments_Amount_Positive` and `CK_Payments_Reversal_HasReason` still protect the data if application code has a bug.

- **Reports (Phase 8):** no new tables. Reports read `Customers`, `LedgerEntries`, `Sales` and `Payments` directly.
  - The outstanding balance is `Σ Debit − Σ Credit` over `LedgerEntries`, the same rule as the khata. Totals for the report are computed from the same query, so they cannot disagree with a customer's ledger.
  - Sales and receipts are grouped by invoice date / payment date. Active and cancelled (or reversed) documents are summed separately.
  - A CSV download is limited to 20,000 rows, and each download is written to `AuditLogs` (`Report.Exported`).
- **Stock in the test database:** every test that changes stock goes through `StockPoster`, so `Items.CurrentStock` always equals the sum of that item's `StockMovements`. (One low-level rule test used to insert a movement directly; it now sets the stock to match.)

### Decisions to confirm with the business

*Phase 6 was built using the defaults below (no tax, whole-khata payments, one continuous invoice series). Tell us if any of them should change.*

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
| A business: `Tenants` row + its `BusinessSettings` row + its `DocumentCounters` (C-, INV-, RCPT-, ADJ-, QT-) | `TenantSetup.AddTenant`, when the Super Admin creates a business or `create-admin --tenant` runs | Per business, created together. |
| Roles `Admin`, `Staff`, `SuperAdmin` | Migration (`HasData`) | All. Required configuration. |
| Super Admin | `create-super-admin` command (see SETUP.md) | Run by a person; never seeded automatically. |
| First administrator of a business | Super Admin through `POST /api/v1/tenants`, or `create-admin` command (see SETUP.md) | Run by a person; never seeded automatically. |
| 5 categories + 3 sample items (codes start with `DEV-`, zero stock), in the oldest business only | `DevelopmentDataSeeder` at startup | **Development only**, and only when `Seed:DevelopmentData` is `true` in `appsettings.Development.json` |

No customers, sales or payments are seeded. Those must go through the real workflows so the ledger stays correct.

Backup and restore: see [BACKUP.md](BACKUP.md) (`backup-database.ps1` and `restore-database.ps1`).
