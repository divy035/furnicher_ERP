# Furniture Business Ledger & Mini-ERP

## Project specification and phase-wise implementation plan

**Purpose:** Build a simple, secure furniture-business application inspired by the clarity of
Tally and Khatabook. It should feel like a customer khata/ledger first — not a dashboard-heavy ERP.

**Working rule:** Implement one phase at a time. Do not skip ahead. Complete the phase, run its
checks, update this document's progress checklist, explain what changed, and wait for approval
before starting the next phase.

---

## 1. Product vision

After login, the user should land directly on the **Customers / Khata** screen.

The first screen should make it immediately clear:

- Which customers exist.
- Customer name, phone number and unique customer code/ID.
- Total amount charged/sold to the customer.
- Total amount received.
- Remaining balance (amount still receivable).
- Whether the customer has an outstanding balance or advance credit.

A clear **+ New Customer** action should be visible on the side or near the customer list.
Selecting a customer opens that customer's ledger, with dated entries, descriptions,
debit/credit amounts and a running balance.

The app must also support adding furniture products/items and recording sales and payments so
customer balances are calculated from actual transactions — not manually edited totals.

### Do not build

- No dashboard or analytics landing page.
- No unnecessary charts, decorative cards or complicated navigation.
- No public sign-up that allows strangers to create accounts in the business database.
- No hard-coded credentials, secrets or production connection strings.
- No fake/demo data in production.

---

## 2. Technology stack (use consistently)

Use this stack unless a genuine compatibility issue is found. If a change is necessary, explain
the reason and ask before changing it.

### Backend

- .NET 8 ASP.NET Core Web API
- C#
- Entity Framework Core 8
- SQL Server
- ASP.NET Core Identity for password hashing and account management
- JWT access tokens for API authentication, with a secure refresh-token approach if refresh
  tokens are implemented
- FluentValidation or equivalent server-side validation
- Swagger / OpenAPI for development API testing
- xUnit for automated tests

### Database

- SQL Server LocalDB for local development on Windows.
- Keep database configuration in `appsettings.Development.json` or user secrets; never commit
  passwords or production secrets.
- Use EF Core migrations. Do not manually recreate or delete migrations to fix errors without
  first diagnosing the cause.
- Production must use a properly configured SQL Server instance and secure connection string
  supplied through environment variables or a secret manager.

### Frontend (build only in the final frontend phases)

- React + TypeScript + Vite
- Simple, responsive CSS (use a small component library only if it makes the UI clearer).
- React Router for navigation.
- A single centralized API client for backend requests.
- Do not store passwords or sensitive data in browser storage.
- Prefer secure, HttpOnly, SameSite cookies for refresh-token handling where the chosen
  architecture supports it. Keep access-token handling short-lived and document the security
  trade-offs.

### Development environment

- Visual Studio / VS Code
- Git
- SQL Server Management Studio (SSMS), optional for inspecting the database

---

## 3. Main navigation and screens

Keep the navigation compact. Suggested left sidebar:

1. **Customers / Khata** — default page after login.
2. **Items** — furniture products and services.
3. **Sales** — sales invoices / customer charges.
4. **Payments** — money received from customers.
5. **Reports** — simple customer outstanding and transaction reports.
6. **Settings** — business profile and user management.

No dashboard route should be the default. The Customers / Khata page is the home page.

### Customers / Khata page

- Search by customer name, phone or customer code.
- Show a compact table/list: customer code, name, phone, total billed, total received, balance.
- Make positive outstanding balances easy to identify.
- Show advance/credit balances separately and clearly.
- Add Customer button.
- Pagination for large customer lists.
- Empty state with a clear Add Customer action.

### Customer details / ledger page

- Customer profile: name, phone, address, optional email and notes.
- Ledger entries in date order.
- Each entry should show date, reference number, description, debit, credit and running balance.
- Filters by date range and transaction type.
- Add sale/charge and record payment actions.
- Show opening balance only if it is deliberately entered during customer setup, with an
  auditable opening-balance transaction.
- Never allow users to silently overwrite a calculated balance.

### Items page

- Add/edit furniture items.
- Fields: item code/SKU, item name, category, description, unit, selling price, optional cost
  price, stock quantity and active/inactive status.
- Validate price and quantity; do not allow negative stock unless a documented business setting
  explicitly permits it.
- Keep stock movements traceable.

### Sales page

- Create a sale for a customer.
- Add one or more furniture items, quantity, unit price, discount and tax fields where applicable.
- Calculate line totals and invoice total on the server.
- Save an invoice number, date, customer, line items and payment status.
- A sale increases the customer's amount due.
- Do not assume a tax rate or GST rule. Make tax configurable and confirm business requirements
  before enabling tax calculations.

### Payments page

- Record money received from a customer.
- Fields: customer, date, amount, payment mode (cash/bank/UPI/other), reference number and notes.
- A payment reduces the outstanding balance.
- Support partial payments.
- Prevent zero or negative payment amounts.
- Keep an immutable transaction history; corrections should use a reversal/adjustment entry with
  a reason, not destructive edits.

### Reports page

- Customer-wise outstanding balances.
- Date-wise sales and receipts.
- Export to CSV only after access control and data filtering are implemented.
- Reports must use the same ledger calculation rules as customer screens.

---

## 4. Data and accounting rules

These rules are essential. Implement and test them in the backend before building the UI.

### Ledger convention

For this application:

- **Debit / Charge:** amount billed to the customer; increases the amount receivable.
- **Credit / Receipt:** amount received from the customer; decreases the amount receivable.
- **Balance = opening balance + total charges − total receipts**, with reversals/adjustments
  included according to their signed effect.
- A positive balance means the customer still owes the business.
- A negative balance means the customer has paid in advance / has a credit balance.

Use `decimal` for all monetary values. Never use `float` or `double` for money. Store currency
consistently (default INR / ₹) and round according to a documented currency rule.

### Data integrity

- Save a sale and its sale lines and corresponding ledger entry in one database transaction.
- Save a payment and its ledger entry in one database transaction.
- Do not calculate authoritative balances in the browser.
- Avoid duplicate ledger entries when an API request is retried. Use unique invoice/payment
  references and idempotency protection where appropriate.
- Do not hard-delete financial transactions. Use reversal/adjustment records with audit
  information.
- Record created/updated timestamps and the user who performed each action.
- Use database constraints and indexes for important unique fields.

### Initial customer balances

If the business already has customer dues when it starts using the app, provide a controlled
opening-balance workflow. Record the opening balance as a dated, traceable ledger entry. Do not
simply type a balance into a calculated field.

---

## 5. Security requirements (must not be skipped)

1. Use ASP.NET Core Identity's password hashing. Never store plain-text passwords.
2. Validate all input on the server, even if the frontend also validates it.
3. Protect every business-data endpoint with authentication and authorization.
4. Public registration must be disabled by default. The first administrator should be created
   through a documented, secure setup/seed process. Admins may create additional users.
5. Use roles such as `Admin` and `Staff`; enforce permissions on the backend, not only by hiding
   frontend buttons.
6. Use HTTPS outside local development.
7. Keep secrets and production connection strings out of source control.
8. Configure CORS only for the actual frontend origin; do not use unrestricted origins with
   credentials.
9. Add rate limiting to login and other sensitive endpoints.
10. Use safe error responses. Do not return stack traces, passwords, tokens or database details
    to clients.
11. Add audit logs for important actions: login events, customer changes, sales, payments,
    reversals and user/role changes. Never log passwords, tokens or other secrets.
12. Use parameterized database access through EF Core; do not concatenate user input into SQL.
13. Use secure cookie settings if cookies are used: HttpOnly, Secure in production and an
    appropriate SameSite policy. Protect state-changing cookie-authenticated requests against CSRF.
14. Add database backup and restore instructions before production use.
15. Document data retention, access and backup responsibilities for the business owner.

This is a small-business application, not a certified accounting or tax product. Confirm local
accounting/GST requirements with the business before using it for statutory records.

---

## 6. Suggested backend structure

Use a clean, understandable structure. Avoid unnecessary enterprise complexity.

```text
FurnitureBusiness/
  backend/
    Furniture.Api/
      Controllers/
      Middleware/
      Extensions/
      Program.cs
      appsettings.json
      appsettings.Development.json
    Furniture.Application/
      DTOs/
      Interfaces/
      Services/
      Validators/
    Furniture.Domain/
      Entities/
      Enums/
    Furniture.Infrastructure/
      Data/
      Identity/
      Repositories/
      Migrations/
    Furniture.Tests/
  frontend/                 # create in frontend phase, not now
  docs/
    API.md
    DATABASE.md
    SECURITY.md
    SETUP.md
  .gitignore
  README.md
  IMPLEMENTATION_PLAN.md
```

If a simpler structure is more appropriate for a small project, Claude may simplify it — but must
explain the structure and keep API, domain/business rules, persistence and tests logically
separated.

### Initial entities (refine during backend design)

- `ApplicationUser`
- `Customer`
- `Item`
- `Sale`
- `SaleLine`
- `Payment`
- `LedgerEntry`
- `StockMovement`
- `AuditLog`
- `BusinessSettings`

Use primary keys (GUID or identity IDs consistently), created timestamps, and appropriate foreign
keys. Add a unique human-readable customer code separately from the database primary key.

---

## 7. Phase-wise implementation plan

### Phase 0 — Project foundation and repository

**Goal:** Create the project skeleton only; do not build UI.

Tasks:

- Confirm .NET SDK, Node.js and SQL Server LocalDB availability.
- Create the root folder and solution.
- Create backend projects and references.
- Add `.gitignore`, README and this implementation plan.
- Add environment-specific configuration templates with placeholders only.
- Configure logging and basic dependency injection.
- Add a health-check endpoint.
- Build the solution and run the API.
- Confirm Swagger opens.
- Do not create frontend screens yet.

**Acceptance checks**

- `dotnet build` succeeds.
- API starts locally.
- Health endpoint returns healthy.
- Swagger loads.
- No secrets are committed.

**Phase 0 completion notes (2026-12-01)**

- Tools: .NET SDK 10.0.401 (builds `net8.0`), .NET 8.0.31 runtime, Node.js v26.13.1,
  LocalDB `MSSQLLocalDB` available. **Git is not installed** — `.gitignore` is in place, but the
  repository has not been initialised.
- `dotnet build`: succeeded, 0 warnings, 0 errors.
- `dotnet test`: 3/3 passed (health returns Healthy, Swagger JSON loads, unknown route returns
  404 problem details).
- API started on `http://localhost:5080` (Development); `GET /api/v1/health` → 200
  `{"status":"Healthy"}`; `/swagger/index.html` and `/swagger/v1/swagger.json` → 200.
- Secret scan: only placeholders; LocalDB uses Windows login (no password).
- The health endpoint is `/api/v1/health` (versioned, visible in Swagger).
- The earlier `hisab/` folder next to this project was left untouched.

### Phase 1 — Database and domain model

**Goal:** Design the database correctly before writing business workflows.

Tasks:

- Define entities, relationships, indexes and constraints.
- Configure EF Core DbContext.
- Configure SQL Server LocalDB connection for development.
- Create the initial migration and apply it.
- Add a database setup/verification instruction.
- Add seed data only for development and never for production.
- Document the entity relationship design and money/ledger rules.

**Acceptance checks**

- Migration applies successfully to a clean local database.
- Tables and foreign keys are correct.
- Unique customer code and invoice/payment references are enforced.
- Money fields use decimal types.
- No balance is stored as an independently editable source of truth.

**Phase 1 completion notes (2026-12-01)**

- Entities: Customer, LedgerEntry, Item, ItemCategory, StockMovement, Sale, SaleLine, Payment,
  AuditLog, BusinessSettings, DocumentCounter, plus ApplicationUser (Identity, GUID keys).
- Migration `InitialCreate` was applied to `FurnitureBusiness_Dev` (18 tables). The tests rebuild
  `FurnitureBusiness_Test` from scratch on every run.
- Enforced in the database: unique customer code, item code, invoice number and receipt number;
  unique `ClientRequestId` (idempotency); debit-XOR-credit ledger rows; one opening balance per
  customer; one ledger entry of each type per sale or payment; payment amount > 0; a reason
  required for cancellation and reversal; a single settings row; foreign keys with no cascade
  delete.
- Money is `decimal(18,2)`, quantities `decimal(18,3)`, tax % `decimal(5,2)`. There are no
  float or money columns and no balance column. Tests check both.
- No hard deletes of business records and no edits to ledger, stock or audit history
  (`AuditingSaveChangesInterceptor`). Created and updated stamps are filled in automatically.
- Development-only seed: 5 categories and 3 `DEV-` items. Required settings and counters come
  from the migration.
- Tests: 34/34 passing.
- Documented in `docs/DATABASE.md`, including three business decisions to confirm before Phases
  6–7: invoice-level payment allocation, tax/GST, and invoice numbering per financial year.
- Note: migrations live in `Furniture.Infrastructure/Data/Migrations` (next to the DbContext)
  instead of a top-level `Migrations/` folder.

### Phase 2 — Authentication and authorization

**Goal:** Secure the API before exposing business data.

Tasks:

- Configure ASP.NET Core Identity.
- Implement login and logout.
- Implement secure initial-admin setup.
- Disable public registration by default.
- Add Admin and Staff roles and backend authorization policies.
- Implement token/cookie strategy and refresh flow if required.
- Add login rate limiting and safe validation/errors.
- Add authentication tests.

**Acceptance checks**

- Passwords are hashed.
- Anonymous users cannot access protected endpoints.
- Invalid credentials are rejected safely.
- Public registration is unavailable by default.
- Role restrictions are tested.
- No secrets or tokens appear in logs.

**Phase 2 completion notes (2026-12-01)**

- Identity: PBKDF2 password hashes. Password rules are 10+ characters with upper, lower,
  digit and 4 distinct characters. Lockout is 15 minutes after 5 wrong passwords. Users are
  deactivated, never deleted.
- Tokens: JWT access token (15 min, HS256, key from user-secrets or an environment variable;
  the app refuses to start without one). The refresh token (7 days) is sent only as a
  `HttpOnly; Secure; SameSite=Strict; Path=/api/v1/auth` cookie and stored only as a SHA-256
  hash. It rotates on every refresh; reuse revokes the whole session family. Refresh and logout
  also require the `X-CSRF: 1` header.
- Every request re-checks that the user is active and that the security stamp is unchanged, so
  deactivation, role change and password change/reset sign the user out immediately.
- Authorization: the fallback policy requires login everywhere. `AdminOnly` and `StaffOrAdmin`
  policies. Only health, login, refresh and logout are anonymous (a test enumerates every
  endpoint). Anonymous requests to unknown URLs get 401.
- No public registration. The first Admin is created with the `create-admin` command, which
  reads the password from a hidden prompt and refuses to run if an Admin exists. Verified on
  a temporary database.
- Admin-only user management: list, get, create, update/role, deactivate, activate and reset
  password. You cannot deactivate yourself or deactivate/demote the last active Admin.
- Rate limiting: login 10/min per IP, sensitive endpoints 30/min per IP, 429 with problem details.
- Audit: login success/failure/blocked/lockout, logout, token reuse, password change/reset,
  user created/updated/role changed/deactivated/activated.
- Migration `AddAuthentication`: `RefreshTokens` table, Admin/Staff roles, `FullName` max 100.
- Tests: 75/75 passing, including role restrictions, token rotation/reuse, lockout, rate limit,
  and "no passwords or tokens in logs or audit records".

### Phase 3 — Customer management

**Goal:** Build customer APIs.

Tasks:

- Create, list, search, view, update and deactivate customers.
- Generate unique customer codes on the server.
- Validate phone, name and optional fields.
- Add pagination and sorting.
- Add customer opening-balance workflow as a ledger entry.
- Add audit logging.

**Acceptance checks**

- Duplicate/invalid data is handled safely.
- Customer code is unique under concurrent requests.
- Deactivated customers remain in historical transactions.
- Opening balance appears in the ledger and is auditable.

**Phase 3 completion notes (2026-12-02)**

- Endpoints under `/api/v1/customers`: list/search/filter/sort/page, get, create, update,
  opening balance, deactivate, activate. There is no delete endpoint (DELETE returns 405).
- Permissions: Staff and Admin can list, view, create, edit and record an opening balance.
  **Admin only** can deactivate or activate.
- Customer code `C-00001` comes from `DocumentNumberGenerator`: a single `UPDATE … OUTPUT` on
  `DocumentCounters` inside the save transaction. Tested with 25 concurrent requests: all codes
  unique, consecutive, no gaps. The generator is reusable for invoices and receipts in Phases 6–7.
- Validation: name 2–200 characters with at least one letter; phone normalised to one stored
  format (Indian mobile, landline with STD code, or `+` international); valid email; address
  ≤ 500 and notes ≤ 1000 characters; control characters rejected. A duplicate phone returns 409
  naming the existing customer, unless `allowDuplicatePhone` is true.
- Opening balance: one dated `OpeningBalance` ledger entry (debit = Due, credit = Advance) with
  reference `OB-<code>`. Allowed on create or later, at most once (service check plus the
  existing unique index, tested with concurrent requests). Amount > 0, at most 2 decimals,
  ≤ ₹99,99,99,999.99. The date can't be in the future (IST) or after the customer's first
  ledger entry.
- Edits use optimistic concurrency (`rowVersion`): a stale edit returns 409 instead of
  overwriting someone else's change.
- Deactivation needs a balance of ₹0, so dues can't be hidden. Deactivated customers keep all
  ledger history and appear under `status=Inactive`.
- Audit: `Customer.Created`, `Customer.Updated` (lists the changed fields),
  `Customer.OpeningBalanceRecorded`, `Customer.Deactivated` and `Customer.Activated`, each saved
  in the same transaction as the change.
- API-wide changes: enums are sent as text (`"Due"`, `"Advance"`). The implicit MVC
  "required" rule is switched off so FluentValidation is the single source of field errors,
  with camelCase keys.
- No schema change and no migration (`has-pending-model-changes`: none).
- Totals in Phase 3 are plain sums: totalCharged = Σ debit, totalReceived = Σ credit. Phase 4
  refines how reversals are labelled. The balance itself is already final.
- Tests: 143/143 passing (68 new).

### Phase 4 — Ledger engine

**Goal:** Implement and test the core customer khata calculations.

Tasks:

- Define ledger entry types and signed balance rules.
- Implement customer ledger query with running balance.
- Implement summary totals: total charges, receipts and outstanding/advance balance.
- Implement date and type filters.
- Implement reversal/adjustment workflow with mandatory reason.
- Ensure ledger entries are not directly editable or deletable through normal APIs.

**Acceptance checks**

- Opening balance ₹1,000 + charge ₹500 − receipt ₹300 = ₹1,200 due.
- A receipt larger than the due amount creates a clearly displayed advance credit if business
  policy allows it.
- Running balances remain correct across dates.
- Reversals restore the correct balance.
- Automated tests cover edge cases and rounding.

**Phase 4 completion notes (2026-12-08)**

- The ledger rules live in one place, `Furniture.Domain/Ledger/LedgerMath.cs`:
  - Signed amount = Debit − Credit. Balance = Σ signed. Order is EntryDate, then EntryNumber.
  - Totals leave out reversed entries and their reversals. They cancel exactly, because a
    reversal is always for the full amount. So totalCharged − totalReceived still equals the
    balance.
  - The customer list (SQL), customer details, khata and balance endpoints all use this same
    rule. A test checks that they agree.
- Endpoints:
  - `GET /customers/{id}/ledger` (Staff/Admin): entries with running balance. Filters: `from`,
    `to`, `types`; paging. It also returns broughtForward, period debit/credit totals, the
    closing balance and the whole-account summary. When a type filter hides rows, the running
    balance stays the true balance.
  - `GET /customers/{id}/balance?asOf=` (Staff/Admin).
  - `POST /customers/{id}/ledger/adjustments` (**Admin**): `IncreaseDue` / `DecreaseDue`,
    mandatory reason, reference `ADJ-000001`.
  - `POST /customers/{id}/ledger/{entryId}/reverse` (**Admin**): mandatory reason. Adds an equal,
    opposite entry and leaves the original untouched. Only opening balances and adjustments can
    be reversed here; sales and payments get reversed through their own workflows (Phases 6–7).
    A reversal can't be reversed, can't be dated before the original, and happens only once.
    A concurrency test checks that last rule, which the unique index also enforces.
- Inactive customers' ledgers can't be changed. Ledger entries have no PUT or DELETE endpoint,
  and the database interceptor still blocks edits.
- Advance policy: `LedgerPoster.EnsureReceiptAllowedAsync` enforces
  `BusinessSettings.AllowAdvancePayments` (on by default). Phase 7 payments will call it.
  A receipt larger than the amount due shows as a negative balance with status `Advance`.
- Migration `AddLedgerAdjustmentCounter` adds the `ADJ-` counter row. It is applied to the dev
  database.
- Customer details now show `openingBalance.isReversed`. Correcting a wrong opening balance
  means either reversing it or adding an adjustment.
- Tests: 188/188 passing (45 new: ledger maths, ordering, decimal precision, filters, paging,
  adjustments, reversals, policy, permissions, immutability).

### Phase 5 — Furniture items and stock

**Goal:** Implement product/item management.

Tasks:

- Create item/category APIs.
- Add SKU/item code uniqueness.
- Add price, unit and stock validation.
- Add stock movement records.
- Define stock adjustment permissions and audit trail.

**Acceptance checks**

- Duplicate item codes are rejected.
- Invalid/negative quantities are rejected according to configured policy.
- Stock changes have traceable movement records.

**Phase 5 completion notes (2026-12-08)**

- Endpoints: `/api/v1/items` (list with search/filter/sort/paging, get, create, edit, deactivate,
  activate, stock receive, stock adjust, stock movements) and `/api/v1/item-categories`. See
  `docs/API.md`.
- Item code (SKU) is cleaned up (trimmed, capitals, spaces become `-`), must be unique (a
  friendly 409, plus the unique index `IX_Items_Code` for simultaneous requests), and can't be
  changed later.
- Stock is never typed into an item. It changes only through stock movements, all in one
  transaction with an audit record:
  - `OpeningStock` is created with the item.
  - `StockIn` is a receive, open to Staff or Admin.
  - `Adjustment` is Admin only, with a mandatory reason.
  - `StockPoster` applies each change as one atomic `UPDATE … WHERE CurrentStock + @q >= 0`, so
    stock can't go below zero (unless `AllowNegativeStock` is on) even with simultaneous
    requests. Tests check that `CurrentStock = SUM(movements)`.
- New column `Items.TracksStock` (false for services such as delivery) plus the check constraint
  `CK_Items_Service_NoStock`. Migration `AddItemTracksStock` is applied to the dev database. The
  3 existing sample items are marked as stock items.
- Cost price is Admin only. It is hidden (null) for Staff, and Staff trying to set it get 403.
  This needed `ICurrentUser.IsAdmin` and a `ForbiddenException` (403).
- Items and categories are never deleted, only deactivated (Admin). Edits use `rowVersion`
  (409 on conflict).
- Quantities keep 3 decimals (for example 12.375 sq ft). Prices keep 2.
- Tests: 289/289 passing (101 new: item rules, items/categories API, stock API, concurrency).
  Also fixed a flaky customer test: its search token could contain 3 or more digits, which the
  search treats as a phone number.
- Not done yet, by design: selling stock (Phase 6 adds `Sale` and `SaleCancellation` movements).

### Phase 6 — Sales and invoices

**Goal:** Record furniture sales and automatically update customer ledger and stock.

Tasks:

- Create sales invoice and line-item APIs.
- Calculate totals on the server.
- Support discounts and configurable tax fields only after requirements are confirmed.
- Create invoice numbers safely.
- Save sale, lines, ledger charge and stock movements atomically.
- Support invoice retrieval and cancellation through reversal — not hard deletion.

**Acceptance checks**

- A sale increases customer dues exactly once.
- Stock reduces exactly once.
- Failed sales do not leave partial records.
- Duplicate/retried requests do not create duplicate invoices or ledger entries.
- Totals are calculated and validated by the backend.

**Phase 6 completion notes (2026-12-08)**

- Endpoints: `GET /sales`, `GET /sales/{id}`, `POST /sales` (Staff or Admin) and
  `POST /sales/{id}/cancel` (Admin). There is no PUT or DELETE. See `docs/API.md`.
- Business defaults used, because they were not answered: no tax (`TaxTotal = 0`), payments go to the
  whole khata (Phase 7), one continuous `INV-000001` series. Change these before Phase 7 if needed.
- `Furniture.Domain/Sales/SaleMath.cs` holds the invoice maths: the line amount is
  `round(quantity × unitPrice)`, the line total is that minus the discount, and the invoice total is
  the sum of the line totals. The server ignores any total sent by the client.
- `SaleService.CreateAsync` saves the invoice, its lines, one `Sale` ledger debit, one `Sale` stock
  movement per stock item and the audit record in ONE transaction. Services (`TracksStock = false`)
  are charged but have no stock movement. Any failure, for example not enough stock on the last line,
  leaves nothing behind, and the invoice number goes back to the counter.
- Retries: `clientRequestId` (optional GUID) plus the unique index `IX_Sales_ClientRequestId`. A
  repeated or simultaneous request returns the original invoice (200), and reusing an id for a
  different invoice returns 409.
- Stock is locked in item-id order, so two invoices touching the same items cannot deadlock. The
  invoice counter also makes simultaneous creations take turns.
- Cancel (Admin, reason required): one conditional `UPDATE … WHERE Status = 'Active'` claims the
  cancellation, so only one of two simultaneous cancels wins (the other gets 409). Then it adds a
  `SaleCancellation` ledger credit through `LedgerPoster.CreateReversal` and puts back exactly the
  stock the sale took, using `SaleCancellation` movements. Nothing is deleted. A customer must be
  active to create or cancel an invoice.
- Prices can be changed per line and discounts are a rupee amount per line. Both are open to
  Staff, and the audit log records any price that differs from the list price.
- Validation error keys for nested fields are now camelCase on every part of the path
  (`lines[0].unitPrice`); `ValidationFilter` used to lowercase only the first letter.
- Known behaviour: a sale changes an item's stock, which changes its `rowVersion`. An item edit made
  from a form opened before the sale gets 409 and needs a reload.
- No migration was needed: the schema from Phase 1 already had the sale tables and indexes.
- Tests: 341/341 passing (52 new: invoice maths, totals, rounding, stock and ledger effects,
  rollback, retries, concurrency, cancel, permissions, listing). Run twice with the same result.

### Phase 7 — Payments and receipts

**Goal:** Record customer payments.

Tasks:

- Create payment API with date, amount, mode, reference and notes.
- Support partial payments.
- Add receipt number generation.
- Save payment and ledger receipt atomically.
- Add reversal/adjustment with reason and audit trail.

**Acceptance checks**

- A payment reduces the due balance exactly once.
- Invalid amounts are rejected.
- Partial payments work.
- Reversed payments restore the correct due amount.
- Payment history is retained.

**Phase 7 completion notes (2026-12-08)**

- Endpoints: `GET /payments`, `GET /payments/{id}`, `POST /payments` (Staff or Admin) and
  `POST /payments/{id}/reverse` (Admin). There is no PUT or DELETE. See `docs/API.md`.
- A payment is applied to the customer's whole khata (the default chosen for Phase 6 and 7). Part
  payments work: the amount is whatever was received.
- `PaymentService.CreateAsync` saves the payment, one `Payment` ledger credit and the audit record in
  ONE transaction. Receipt numbers (`RCPT-000001`) come from the same transaction, so a failed save
  leaves no gap.
- Fields: amount (above ₹0, at most 2 decimals, at most ₹99,99,99,999.99), mode (Cash, BankTransfer,
  Upi, Cheque, Card, Other), date (default today, not in the future), reference (needed for Cheque) and
  notes. The receipt response includes the customer's balance right now.
- Advance policy: `LedgerPoster.EnsureReceiptAllowedAsync`, written in Phase 4, is now used. When "Allow
  advance payments" is off, a payment above the amount due is rejected. The receipt number is taken
  first, which locks the counter, so two simultaneous payments cannot together overpay. A test checks
  this.
- Retries: `clientRequestId` plus the unique index `IX_Payments_ClientRequestId`. A repeated or
  simultaneous request returns the original payment (200). Reusing an id for a different payment
  returns 409.
- Reverse (Admin, reason required): one conditional `UPDATE … WHERE Status = 'Active'` claims the
  reversal, so only one of two simultaneous reversals wins. Then it adds a `PaymentReversal` ledger
  debit through `LedgerPoster.CreateReversal`. The payment stays in the list as `Reversed`, with the
  reason, who and when. A customer must be active to record or reverse a payment.
- Added a Swagger check to the tests: the OpenAPI document must list customers, items, categories,
  sales and payments. I also started the real API in Development against the dev database, and
  `/api/v1/health` and `/swagger/v1/swagger.json` returned 200 with no errors in the log.
- No migration was needed: the schema from Phase 1 already had the payment tables and indexes.
- Tests: 384/384 passing (43 new for payments, plus the Swagger check). Run twice with the same
  result. `dotnet ef migrations has-pending-model-changes` reports none. Debug and Release builds have
  0 warnings and 0 errors.

### Phase 8 — Reports and API hardening

**Goal:** Complete backend features and verify them before frontend work.

Tasks:

- Outstanding customer report.
- Date-wise sales and receipt reports.
- CSV export with authorization and safe output handling.
- Add pagination, filtering, validation and consistent API response/error format.
- Add integration tests for the full customer → sale → payment flow.
- Review authorization on every endpoint.
- Write API, database, security and backup documentation.

**Acceptance checks**

- All critical tests pass.
- Reports match ledger totals.
- Unauthorized access is rejected.
- No endpoint exposes another business's data if multi-business support is added.
- Backup/restore procedure is documented and tested on a development database.

**Phase 8 completion notes (2026-12-08)**

- **Reports** (`/api/v1/reports`, see `docs/API.md`): `outstanding` (who owes, advances, totals for all
  matching customers), `sales` and `receipts` (per day or month, with cancelled/reversed documents
  counted separately, plus a split by payment mode). JSON reports: Staff or Admin.
- **CSV downloads** (`outstanding.csv`, `sales.csv`, `receipts.csv`): **Admin only**, rate-limited,
  capped at 20,000 rows, written to the audit log (`Report.Exported`), UTF-8 with BOM so Excel shows ₹
  and Hindi names correctly. Spreadsheet formula injection is blocked (`CsvWriter`).
- **Reports match the ledger:** tests create customers, invoices, payments, a cancellation and a
  reversal, then check that the report totals equal the customer ledger balances exactly.
- **Hardening:** security headers on every response (`SecurityHeadersMiddleware`), `Server` header
  removed, 1 MB request-body limit, every error is `application/problem+json`
  (`ProblemContentTypeFilter`). Bugs found and fixed while testing: a body over 1 MB returned
  **500** instead of **413** (`GlobalExceptionHandler` now maps Kestrel's `BadHttpRequestException`);
  validation error content type was `application/json`; nested validation keys were not camelCase.
- **Authorization review:** an automated test walks **every endpoint in the app** (not a hand-written
  list): only health, login, refresh and logout are anonymous; every other endpoint gives 401 without
  a token; Admin-only endpoints give 403 for Staff and all others let Staff in. A new endpoint is
  covered automatically. Token attacks tested: garbage, tampered, expired, wrong key, wrong
  issuer/audience, outdated security stamp and `alg: none`, plus a control token that must be accepted.
- **Full customer → sale → payment → report flow** test (`ReportApiTests`): a customer with an opening
  due gets an invoice (with a discount) and two part payments (bank transfer and cash); the khata, the
  outstanding report, the sales report, the receipts report and the item's stock all agree. Cancelled
  invoices and reversed payments are covered by the sales and receipts report tests.
- **Backup / restore:** `backup-database.ps1` (`BACKUP … WITH CHECKSUM`, then `RESTORE VERIFYONLY`) and
  `restore-database.ps1` (restores into a NEW `_Restored` database by default; replacing needs
  `-ReplaceExisting`; names are validated). Run on the dev database and on the test database (many
  invoices, payments and reversals): every table had identical row counts and checksums after restore,
  and the ledger balance sum was equal. Refusal of an existing name and of an invalid name was also
  tested. Copies were dropped afterwards. See `docs/BACKUP.md`.
- One investigation: the restore check showed 1 item whose `CurrentStock` differed from its movements in
  the **test** database. Cause: a low-level database test inserted a movement directly instead of using
  `StockPoster`. Not an application bug (dev database had 0 differences). The test now sets the stock to
  match, and after a full run 0 of 95 items differ.
- Assumptions used (tell us if any should change): JSON reports are visible to Staff; CSV is Admin only;
  days without activity are not listed; the export cap is 20,000 rows; report date ranges are at most
  about 10 years; "No endpoint exposes another business's data" does not apply because the system is
  single-business.
- Not done on purpose (Phase 12): automatic scheduled and encrypted backups, package vulnerability
  scan, production database permissions.
- No migration was needed. `dotnet ef migrations has-pending-model-changes` reports none.
- Tests: 469/469 passing (85 new for Phase 8), run twice with the same result. Debug and Release builds
  have 0 warnings and 0 errors. The real API was started with Kestrel: security headers present, no
  `Server` header, 2 MB body → 413 `application/problem+json`, anonymous `/customers` → 401.

### Phase 9 — Frontend foundation (start only after backend approval)

**Goal:** Create the React app and connect authentication.

Tasks:

- Create React + TypeScript + Vite app.
- Add routing, layout, API client and environment configuration.
- Build login page.
- Connect login/logout and protected routes.
- Keep the UI responsive and simple.
- Do not build a dashboard.

**Acceptance checks**

- Frontend starts locally.
- Login uses the real backend.
- Protected pages redirect unauthenticated users.
- No secrets are embedded in frontend environment variables.

**Phase 9 completion notes (2026-12-08)**

- **Created `frontend/`** (React 19, TypeScript 7 strict, Vite 8, React Router 7, Vitest, oxlint; 105
  packages, `npm audit`: 0 vulnerabilities). See `frontend/README.md` for commands, the folder map and
  how login works.
- **Screens:** login page, protected app frame (top bar, navigation, user name and role, Log out),
  Customers / Khata **placeholder** (it calls the real API once to show "Connected. The server has N
  customers"; the real list is Phase 10), and a "Page not found" page. **No dashboard.** `/` opens
  Customers / Khata. Unknown URLs go to the login page when logged out (same as the API's 401 for unknown
  URLs). Responsive, 44px touch targets, labelled fields, visible keyboard focus.
- **Auth client:** the access token lives in memory only; the refresh cookie is HttpOnly. The page restores
  the session silently on open and on reload. A 401 triggers ONE shared refresh (also across tabs via Web
  Locks), then one retry; if that fails the user goes back to the login page. Network or 429/5xx problems
  during a refresh do NOT log the user out. The post-login "go back" target is restricted to in-app paths.
- **Dev setup:** Vite proxies `/api` to `https://localhost:7080` (override with `API_PROXY_TARGET`), so the
  app and API are one site for the `SameSite=Strict` cookie and **no CORS is needed** (the API still has
  none). `.env.example` documents the single public setting; `.env*` files are git-ignored.
- **Tests:** 68 frontend tests in 4 files, all passing (API client, auth API, redirect safety, and the whole
  app inside React StrictMode against a fake server: redirects, login errors, double-click, logout, session
  expiry). Mutation check: I deliberately broke five things (shared refresh, redirect check,
  protected route, token saved in localStorage, missing X-CSRF) and each made tests fail, then I restored
  them. `npm run typecheck`, `npm run lint` and `npm run build` pass.
- **Real browser check (Microsoft Edge, real API, throwaway database; 28 checks, scripted):** unauthenticated
  `/customers` redirects to `/login`; wrong password shows the server message and clears the password;
  keyboard-only login works; real data is returned; nothing in localStorage/sessionStorage; refresh cookie
  verified as HttpOnly, Secure, SameSite=Strict, Path=/api/v1/auth and unreadable from JavaScript; reload
  keeps the session with exactly one refresh; a simulated expired token is repaired by refresh + retry;
  **two tabs opened at the same moment both stay logged in**; unknown URL; phone width (375px) has no
  sideways scroll; logout clears the cookie and `/customers` is protected again; no unexpected console
  errors. Run against the dev server (28/28) and the production build via `vite preview` (28/28 in 5 runs).
  **One production-build run failed once** (a 30-second wait for the "Page not found" heading
  timed out); it did not reproduce in the 5 runs after it, and the audit log and proxy logs showed nothing
  (no token-reuse, no proxy error), so the cause is unknown (a cold start of the freshly started preview
  server is the most likely). Treat it as an open observation, not a proven fix.
- **No secrets in the browser code:** the production build was searched for the real JWT signing key,
  connection strings, proxy addresses and test passwords: none present.
- **Not verified:** Firefox and Safari (Edge and Chrome share an engine; Safari is known not to store a
  `Secure` cookie on plain `http://localhost`). The browser script is not in the repo (Phase 12 adds proper
  end-to-end tests). Production hosting of the built files (same-site proxy, HTTPS, CSP) is Phase 12.
- The throwaway database (`FurnitureBusiness_Phase9Smoke`) and the three servers started for the browser
  check were removed/stopped afterwards. The dev database was not used by the frontend check.

### Phase 10 — Frontend customer khata and ledger

**Goal:** Build the main user experience.

Tasks:

- Make Customers / Khata the first screen after login.
- Add customer list, search, balance summary and New Customer action.
- Add customer detail and ledger screen.
- Add sale and payment forms that call backend APIs.
- Display loading, empty, validation and error states.
- Make outstanding and advance balances easy to distinguish.

**Acceptance checks**

- Customer list shows real API data.
- Add/edit/deactivate customer works.
- Ledger and running balances match backend.
- Sale/payment updates are reflected after successful API response.
- No dashboard appears.

**Phase 10 completion notes (2026-12-08)**

- **Screens (all under `frontend/src/pages/customers/`):** customer list (`/customers`, the home page) with
  search, Active/Inactive/All filter, sort, pages, a "total due / advance received" strip and "+ New customer";
  customer page (`/customers/:id`) with billed / received / balance, details, Add sale, Record payment, Edit,
  Admin-only Deactivate/Activate (in-page "Are you sure?" panel) and the **khata (ledger)** with date and
  kind filters, brought-forward row, totals and paging (opens on the newest page); add / edit customer
  (optional opening balance on add); invoice form (item search-as-you-type, quantity, price, discount,
  estimated total); payment form (mode, date, cheque number, advance hint). **No dashboard.**
- **Balances are never worked out in the browser.** The list, the customer page and every running balance
  come from the API. `Due`, `Advance` and `Settled` are written as WORDS next to a sign-less amount
  (`₹9,000.00 Due`), colour is only a help. The invoice total on the form is labelled an estimate (whole
  paise, same rounding as the server); the saved invoice from the server is what is shown afterwards.
- **Safety behaviours:** an invoice/payment gets a random `clientRequestId`; the same id is re-sent only for
  an identical retry, so a dropped connection can never create two invoices or receipts. Buttons are
  disabled while saving (double click sends one request). Forms keep what was typed when the server says no
  and show the server's field messages next to the boxes. Search/filter/sort/page live in the address.
  Unknown values in the address fall back to defaults.
- **Small backend change:** problem details can carry an optional machine-readable `code`
  (`duplicate_phone`, `stale_data`) so the screen reacts to "phone already used" (tick "Save anyway") and
  "changed by someone else" ("Load the latest version") without reading message text. Documented in
  `docs/API.md`; tests added. No migration.
- **Tests:** frontend **303/303** in 15 files (was 68 in 4): money/date/estimate/request-id logic, the API
  error `code`, and every Phase 10 screen against a fake server inside StrictMode (validation, exact request
  payloads, success messages, duplicate phone, stale data, Admin vs Staff, ledger filters and paging,
  request-id reuse, double click, loading/empty/error states). Backend **470/470** (Debug and Release builds:
  0 warnings, 0 errors). `npm run typecheck`, `npm run lint` (0 warnings) and `npm run build` pass.
  **Mutation check:** I broke 13 behaviours on purpose (new request id on every try, cheque number not
  required, ledger not jumping to the newest page, the Due/Advance word removed, opening balance always
  sent, notice not removed from history, sort accepting inherited names, deactivate shown to Staff, Enter
  not cancelled in the item box, duplicate-phone confirmation not sent, blank discount sent as null, a stale
  price message left behind). 12 were caught at once; **one survived** (the Enter key
  in the item box, because the box disappears when an item is chosen) so I wrote a more direct test, which
  now fails when the line is removed. All files were restored afterwards.
- **Bugs found and fixed while building/checking this phase:**
  1. `?sort=constructor` (or `toString`, `__proto__`) in the address was accepted as a sort because of the
     JavaScript `in` operator, and the API would have received `sortBy=undefined`; now only the five real
     options are accepted (4 regression tests).
  2. After pressing "Create invoice" with nothing chosen and then choosing an item, the old "Enter the price"
     message stayed even though the price had been filled in (found on a screenshot); choosing an item now
     clears it, and a discount message clears when quantity or price change (2 new tests).
  3. On a phone the khata table was cut off at the right, so the **Balance** column was not visible without
     scrolling inside the box; at 640px and below the ledger is now one card per entry (like the customer
     list), and on a desktop the date and reference no longer wrap.
  4. `useApiData` now ignores an answer for a request that was already cancelled.
- **Real browser check (Microsoft Edge, real API, throwaway database `FurnitureBusiness_Phase10Smoke`,
  64 scripted checks, final run 64/64 on a freshly created database):** empty list; add customer with an
  opening balance; search by name and by phone digits; sale (keyboard item choice, estimate ₹49,498.00 equals
  the server total) and cheque/UPI payment; **every running balance, debit, credit and the footer on screen
  equal the API's ledger**; "Payments" filter keeps the true running balance; brought-forward row; an advance
  payment shows `₹500.00 Advance` with no minus sign; edit; the real **"changed by someone else"** answer →
  "Load the latest version"; the real **duplicate phone** answer → "Save anyway"; deactivate refused for a
  customer who owes money (server reason shown inside the question), allowed at ₹0, inactive customers
  hidden from the default list and shown under "All"; no sale/payment form for an inactive customer; Staff
  sees no Deactivate button and the API itself answers 403; phone width (375px): no sideways scroll on five
  screens, cards for the list and the khata, every button/input at least 40px tall; nothing in
  localStorage/sessionStorage; no console errors. I also looked at the screenshots, which is how bugs 2 and 3
  were found. The first two runs failed 3 and 1 checks because of mistakes in my script (text in capitals
  from CSS, Playwright matching "Deactivate" for "Activate", checking too early); no failure was a
  product bug after the fixes above. The throwaway database and both servers were removed/stopped afterwards;
  `FurnitureBusiness_Dev` was never used.
- **Not verified / limits:** Firefox and Safari (only Edge was driven). The browser script is not in the repo
  (Phase 12 adds end-to-end tests). The "newest page first" ledger behaviour for more than 100 entries is
  tested against a fake server only (the real API's paging is covered by backend tests); the real-browser
  ledger had 3 entries. Only the most recent attempt's request id is remembered (if someone changes an
  invoice and then changes it back after an unclear failure, it gets a new id). After "Yes, deactivate" the
  old state shows for a split second until the page reloads. **Two tests failed once in about 13 full frontend
  runs** (each took 24 s while the machine seemed stalled; 6 consecutive full reruns passed); I treat it as
  machine load, not proven. The full backend suite took 24 minutes this time (it passed).
- **Not in this phase (Phase 11):** invoice cancel, payment reverse and manual ledger adjustment screens,
  Items/stock screens, reports and CSV download. The backend already supports them.
- **Business defaults still unconfirmed by the owner:** no tax/GST on invoices; a payment applies to the
  customer's whole khata (not to one invoice); one continuous number series (`INV-000001`, `RCPT-000001`);
  the server currently **accepts an advance payment** (more than is due) and shows it as Advance.

### Phase 11 — Items, sales, payments, reports UI

**Goal:** Finish the remaining screens.

Tasks:

- Build Items and stock screens.
- Build Sales/invoice screens.
- Build Payments/receipts screens.
- Build simple reports and CSV download.
- Add role-aware navigation and actions.
- Test mobile, tablet and desktop layouts.

**Acceptance checks**

- All screens use real backend APIs.
- No important business rule exists only in frontend code.
- Staff/admin permissions are respected.
- Forms are usable on smaller screens.

#### Phase 11 completion notes (2026-12-09)

- **Screens (frontend):** Items (`/items`, add/edit, item page with stock history, Receive stock, Admin Adjust
  stock and Deactivate/Activate, `/items/categories`); Invoices (`/sales` list and `/sales/:id` with lines,
  totals, Print and Admin **Cancel invoice**); Receipts (`/payments` list and `/payments/:id` with Print and
  Admin **Reverse payment**); khata additions (Admin **Add adjustment**, Admin **Reverse this entry**, links
  from every khata row to its invoice/receipt, "Invoices"/"Receipts" buttons per customer); Reports
  (`/reports/outstanding`, `/reports/sales`, `/reports/receipts`) with Admin-only **CSV download**. The menu is
  Customers / Khata, Items, Invoices, Receipts, Reports (no dashboard). Details: `frontend/README.md`.
- **No business rule only in the browser:** stock, totals, balances, report figures and "may this be reversed"
  (`canReverse`) all come from the API; the browser only pre-checks obvious input mistakes (amount above 0,
  reason of 5+ characters, "from" not after "to") and the server checks them again. Staff/Admin: Admin-only
  buttons are hidden for Staff, and the real API answers **403** to every one of those actions (checked).
- **Backend changes (small, with tests):**
  1. The ledger entry now carries `saleId` / `paymentId` (also on cancellation and reversal rows) so the khata
     can link to the document (`docs/API.md`; asserted in the sale and payment API tests).
  2. `GlobalExceptionHandler`: a request the browser abandoned (SQL Server says "Operation cancelled by user")
     was logged as an unhandled server error with a stack trace; it is now an `Information` line and answer
     499, only when the client really left and only for cancellation/database exceptions (4 new tests; any
     other exception is still a logged 500). The framework's duplicate error line for the same exception is
     switched off in `appsettings.json` (`ExceptionHandlerMiddleware`: `None`), which also removes an error
     line for every ordinary "409 already cancelled". Entity Framework still logs its own
     `Database.Connection` error for a cancelled query (left as it is).
  3. A flaky test (`ItemApiTests`, a random name containing "800" made a text search for the cost price fail)
     now checks the JSON property instead. It was not caused by this phase.
- **Tests:** frontend **501/501** in 28 files (was 303 in 15); backend **474/474** (Debug), Release build
  0 warnings / 0 errors; `npm run typecheck`, `npm run lint` (0 warnings) and `npm run build` pass.
  **Mutation check:** I broke 29 frontend behaviours on purpose (reason length and trimming, Admin-only
  buttons shown to Staff, 409 "already cancelled/reversed" not handled, cost price shown to Staff, item
  history not refreshed, service sending an opening stock, stale item version, missing row version, CSV shown
  to Staff / asking for JSON / unsafe file name, wrong date range still sent, khata links and Reverse button,
  adjustment of ₹0, list state in the address, minimum amount). **All 29 were caught.** Three more (the Items
  card class and the two report titles) and three for the new backend handler were also caught. The CSS-only
  fixes (stock-history tag, 900px khata) are covered by the browser layout script, not by a unit test. Every
  file was restored afterwards (searched for leftovers).
- **Real browser check (Microsoft Edge, real API, throwaway database `FurnitureBusiness_Phase11Smoke`):**
  script 1 (99 checks, run 3 of 3 on a freshly created database; runs 1 and 2 failed 5 and 1 checks, all
  mistakes in my script: ordering of the stock history, clicking before the page had loaded, expecting an
  advance customer in the "who owes" list, wrong label names, and the rate limit below): new item with
  cost price, duplicate code refused, category added, receive stock and Admin stock adjustment with the
  history (screen row count equals the API), "changed by someone else" then "Load the latest version",
  deactivate/activate, two invoices (one item, one service) and a UPI payment with stock and every khata
  running balance equal to the API, invoice and receipt pages and lists equal to the API, **cancel invoice**
  (stock back, customer ₹17,500.00 Advance), second cancel = 409, **reverse payment**, second reverse = 409,
  ledger adjustment and reversing that entry, the three reports equal to the API (cancelled invoice and
  reversed payment shown separately, not counted), **three real CSV downloads** (file name from the server,
  UTF-8 BOM, rows equal to the filter), "from after to" sends no request, Staff user: Admin buttons absent
  and **7 Admin calls answered 403** with nothing changed, no cost price for Staff, logout, nothing in
  localStorage/sessionStorage, no console errors. Script 2 (layout, 22 checks): 17 pages (including a
  cancelled invoice and a reversed receipt) at **375px phone, 768px tablet and 1280px desktop**: each page
  really opened, no sideways scrolling of the page or inside any table, every form field inside the screen
  and aligned, phone inputs use 16px text, buttons at least 36px tall, no console errors. I looked at the
  screenshots.
- **Bugs found and fixed while checking this phase:**
  1. After a 409 "already cancelled/reversed" the explanation vanished at once (the panel closed when the
     status reloaded); now the message stays as a notice (found by a unit test).
  2. **My first layout check was wrong:** pages loaded in a loop used up the 30-per-minute refresh limit and the
     later "pages" were the login page, so they passed trivially. A screenshot of 11 KB gave it away. The script
     now opens pages without reloading and proves each page is the intended one.
  3. Items list on a phone was a sideways-scrolling table that hid price and stock; now one card per item.
     A test fails if the card class is removed.
  4. Stock-history cards had an oversized grey tag; the tag, link and note are now one block.
  5. **Tablet (768px): the khata hid its Balance column** (a Phase 10 weakness: cards started at 640px).
     The khata now becomes cards at 900px and below (the customer list stays a table until 640px).
  6. Receipts report: the "by payment mode" and "day by day" tables had no titles; added.
- **Not verified / limits:** only Edge was driven (not Firefox or Safari); phone and tablet are Edge at that
  viewport size, not a real phone; **printing** (the Print button, hidden menu and buttons) was not looked at
  in a print preview; CSV files were checked as files (BOM, header, rows) but **not opened in Excel**; the
  browser scripts are not in the repo (Phase 12 adds end-to-end tests). The cancel/reverse date is not chosen
  by the user (the server uses today). Receive stock, stock adjustment and ledger adjustment have no
  duplicate-request key (a network error shows a warning to look before retrying; the invoice and payment
  forms are protected by `clientRequestId`). The "minimum amount" filter of the outstanding report is not kept
  in the address. A full-page screenshot of the sales report on a phone showed its "Group by" box about 16px
  wider than its neighbours although the measured boxes are equal; I could not reproduce it in a normal
  screenshot. **A page reload while the refresh limit (30 per minute per IP) is used up shows the login page**
  (reload a minute later restores the session); see `docs/SECURITY.md`. A screen to manage staff accounts
  is **not part of the plan** (users are still created with the `create-admin` command and the API); there is
  also no shop-settings screen and nothing can be deleted.
- **Business defaults still unconfirmed by the owner:** no tax/GST on invoices; a payment applies to the
  customer's whole khata (not to one invoice); one continuous number series (`INV-000001`, `RCPT-000001`);
  the server **accepts an advance payment** (more than is due) and shows it as Advance.

### Phase 12 — End-to-end testing and production readiness

**Goal:** Prepare for real business use.

Tasks:

- Test the full flow with a dedicated test database.
- Test authentication, permissions, validation and error handling.
- Test concurrent invoice/payment number generation.
- Test backup and restore.
- Configure production database, HTTPS, CORS, secrets and hosting.
- Add deployment and rollback instructions.
- Remove development seed accounts and debug settings.

**Acceptance checks**

- End-to-end tests pass.
- Production configuration contains no development credentials.
- HTTPS and restricted CORS are enabled.
- Backup restore has been verified.
- Business owner approves workflows and accounting assumptions before live data is entered.

#### Phase 12 completion notes (2026-12-09)

**Status: the technical work is done and tested; the last acceptance check (owner approval) is a human step and is
still OPEN.** No real business data should be entered until the owner has approved the workflows and
accounting assumptions listed at the end of these notes.

- **One program, one address.** In production `Furniture.Api` serves the API **and** the built web app from
  `wwwroot` (`Hosting/FrontendHosting.cs`: unknown non-API page addresses return `index.html` so deep links
  and reloads work; hashed asset files are cached for a year; unknown files are 404, never the web page).
  This is the answer to "can frontend and backend be joined": yes. It also keeps the `SameSite=Strict`
  refresh cookie working and means **no CORS is needed at all**. The plan said "restricted CORS": CORS is
  switched off completely, which is stricter (checked: a page from another address gets no CORS permission).
  In development nothing changes: the Vite server forwards `/api` to the API.
- **Production safety (`Hosting/ProductionConfigurationValidator.cs`, plus the existing key checks):** in
  Production the program **refuses to start** (plain message, says what to set) if the connection string or
  Jwt key is still a placeholder, `AllowedHosts` is `*`, or `Seed:DevelopmentData` is on; it warns for LocalDB
  and Debug/Trace logging. HTTPS redirection and HSTS are on outside Development; Swagger only in Development;
  a strict page Content-Security-Policy (`default-src 'self'`, no inline script) covers the web app while the
  API keeps `default-src 'none'`. `appsettings.Development.json`, `launchSettings.json` and debug files are
  **not** in the published release (checked by `publish-release.ps1`). There are no development accounts
  anywhere: users are only ever created by `create-admin` / the Admin; sample items exist only in Development.
- **New commands/jobs:** `dotnet Furniture.Api.dll migrate` (applies migrations, safe to repeat, prints no
  secrets); opt-in reverse-proxy support (`ForwardedHeaders__Enabled`, `__KnownProxies__n`, off by default,
  never trusts all proxies); a daily job that deletes long-expired refresh tokens
  (`Maintenance__RefreshTokenCleanup`, default on).
- **Scripts:** `publish-release.ps1` (builds API + web app into one folder and checks the result, never
  touches a database); `run-e2e.ps1` (the whole end-to-end run, cleans up after itself).
- **Demo you can look at:** `run-demo.ps1` (with `demo/seed-demo.mjs`) starts the release in production mode over
  HTTPS on `https://localhost:7443` against its own database `FurnitureBusiness_Demo` with sample data (5 customers,
  6 items, 6 invoices, 5 receipts, one cancelled invoice, one reversed payment; total due ₹96,800.00, advance
  ₹6,400.00) and opens the browser. The database is kept between runs; `-Reset` drops only that one. Tested twice
  (existing database, and `-Reset` with seeding): the server was healthy, the numbers matched a hand calculation,
  Edge screenshots of the customer list, a khata with a reversal, invoices and reports showed no console errors,
  `FurnitureBusiness_Dev` was untouched, no temp files or environment variables were left behind. The demo admin
  password is a demo-only value written in the script; it is never used by `publish-release.ps1`, `run-e2e.ps1`
  or a real deployment.
- **Docs:** new `docs/DEPLOYMENT.md` (server needs, settings table, migrate/create-admin, start, **upgrade and
  rollback**, owner-approval list, tested/not-tested list) and `e2e/README.md`; `SETUP.md`, `SECURITY.md`,
  `BACKUP.md` and `README.md` updated.
- **End-to-end tests (`e2e/`, Playwright driving Microsoft Edge):** a real production-mode server over HTTPS
  with a throw-away certificate and the throw-away database `FurnitureBusiness_E2E`. **66 browser tests**
  (63 in the main run: production surface 12, auth and permissions 14, the whole shop flow through the
  screens 8, validation and errors 11, concurrency 9, layout on phone/tablet/desktop 9; plus 3 rate-limit
  tests with the real default limits) **and 22 PASS lines in the run summary** (release check, `migrate` twice,
  `create-admin`, refusal to start with each of 4 unsafe settings, health, backup, restore, a row-count and
  checksum comparison of **all 20 tables**, the restored copy started and compared through the API, server
  log free of errors and secrets): `RESULT: ALL PASSED` (final run 2026-12-09).
- **Concurrency (real server):** 25 invoices and 25 receipts created at the same moment got 25 different,
  gap-free numbers; invoices and receipts racing on one customer kept the running balance exact; 10 identical
  requests created exactly one record; 12 buyers for 5 pieces produced exactly 5 sales and stock 0; double
  cancel / double reverse: one wins (200), one is refused (409).
- **Backend/frontend suites:** backend **552/552** (was 474; +78: production settings, hosting, maintenance,
  JSON error text), Release build 0 warnings / 0 errors, `dotnet list package --vulnerable
  --include-transitive`: none; frontend **501/501**, `typecheck`, `lint` and `build` clean, `npm audit`: 0
  vulnerabilities (frontend and e2e). **Mutation checks** (I broke the code on purpose and the tests
  failed as they should): 7 production-hosting behaviours, the JSON error text, and the document-number
  generation under concurrency.
- **A real bug found by the e2e tests and fixed:** a request with malformed JSON got a 400 whose message
  contained internal .NET type names (information leak). The server now says only "invalid JSON"
  (`AllowInputFormatterExceptionMessages = false`; 11 new backend tests).
- **Log noise muted:** handled duplicate-key races (idempotent retries) wrote `fail:` lines from Entity
  Framework's own `Database.Command`/`Database.Update` loggers although the request succeeded correctly. Those
  two categories are now off in `appsettings.json`; every real failure is still logged once by our exception
  handler with a trace id (the e2e log check proves the log has no `fail:`/`crit:` lines after a full run).
- **Test expectations I had to correct (program was right, my first assumption was wrong):** unknown customer
  or item in a sale/payment is a 400 field error, not a 404; the lockout reply is identical to a normal wrong
  password; an Admin cannot deactivate themselves (separate from the "last admin" rule); refresh without the
  `X-CSRF` header is 400.
- **How to run:** `& "C:\Furnicher ERP\run-e2e.ps1"` (all), `-Spec 03` (one file), `-Grep "words"`;
  `& "C:\Furnicher ERP\publish-release.ps1"` (release folder). Deploy/rollback: `docs/DEPLOYMENT.md`.
- **Not verified (honest list):** a **real HTTPS certificate, real domain name and HSTS** with them (HSTS makes
  browsers refuse plain HTTP for a year, so check HTTPS first); **real SQL Server Express/Standard** (only
  LocalDB was used) and the least-privilege database login described in DEPLOYMENT.md; running as a
  **Windows service / scheduled task / IIS**, and behind a **reverse proxy** (the setting is unit-tested,
  not run); **automatic and encrypted backups** are not set up (backups are still the manual, verified scripts);
  browsers other than **Edge**, **real printing** and **Excel** opening the CSV files; the frontend still shows
  the login page when a reload meets the rate limit (30 refresh calls a minute per IP; from Phase 11); database
  administrators can still change data with SQL directly (the app blocks it, the database does not). Separate
  from the code: `launchSettings.json` (a development file, not published) contains a real person's name and
  user name in its `create-admin` profile; change it if the repository will be shared.
- **Still needs the owner (do not enter live data before this):** approval of the business defaults that
  were assumed, not confirmed: **no tax/GST**; **a payment applies to the customer's whole khata** (not one
  invoice); **one continuous number series** (`INV-000001`, `RCPT-000001`); the server **accepts advance
  payments**; cancel/reverse adds a reversal entry and deletes nothing; dates are the Indian business date.
  Also decide who is Admin and who is Staff, who takes backups, and where copies are kept.

---

## 8. API conventions

Use versioned, predictable endpoints. Example route shapes:

```text
POST   /api/v1/auth/login
POST   /api/v1/auth/logout
GET    /api/v1/customers
POST   /api/v1/customers
GET    /api/v1/customers/{id}
PUT    /api/v1/customers/{id}
POST   /api/v1/customers/{id}/opening-balance
GET    /api/v1/customers/{id}/ledger
GET    /api/v1/customers/{id}/balance
GET    /api/v1/items
POST   /api/v1/items
PUT    /api/v1/items/{id}
POST   /api/v1/sales
GET    /api/v1/sales/{id}
POST   /api/v1/sales/{id}/cancel
POST   /api/v1/payments
POST   /api/v1/payments/{id}/reverse
GET    /api/v1/reports/outstanding
GET    /api/v1/reports/sales
GET    /api/v1/reports/receipts
```

These are proposed routes, not a reason to create incomplete endpoints. Document request/response
DTOs, status codes and authorization requirements in Swagger.

---

## 9. UI direction

- Clean, minimal, business-like interface.
- Light background, readable dark text and one restrained accent color.
- Compact tables with clear spacing.
- Use ₹ consistently.
- Show customer name and phone prominently.
- Show due amount clearly; do not rely on color alone.
- Use confirmation for sensitive actions such as reversing a payment or cancelling an invoice.
- Avoid excessive animations, charts, gradients and dashboard cards.
- Include responsive layouts and accessible labels.
- Use clear English labels; keep wording easy for non-technical staff.

---

## 10. Progress checklist

Update this checklist as each phase is completed:

- [x] Phase 0 — Foundation *(completed 2026-12-01; see Phase 0 completion notes)*
- [x] Phase 1 — Database and domain model *(completed 2026-12-01; see Phase 1 completion notes)*
- [x] Phase 2 — Authentication and authorization *(completed 2026-12-01; see Phase 2 completion notes)*
- [x] Phase 3 — Customer management *(completed 2026-12-02; see Phase 3 completion notes)*
- [x] Phase 4 — Ledger engine *(completed 2026-12-08; see Phase 4 completion notes)*
- [x] Phase 5 — Items and stock *(completed 2026-12-08; see Phase 5 completion notes)*
- [x] Phase 6 — Sales and invoices *(completed 2026-12-08; see Phase 6 completion notes)*
- [x] Phase 7 — Payments and receipts *(completed 2026-12-08; see Phase 7 completion notes)*
- [x] Phase 8 — Reports and API hardening *(completed 2026-12-08; see Phase 8 completion notes)*
- [x] Phase 9 — Frontend foundation *(completed 2026-12-08; see Phase 9 completion notes)*
- [x] Phase 10 — Customer khata and ledger UI *(completed 2026-12-08; see Phase 10 completion notes)*
- [x] Phase 11 — Items, sales, payments, reports UI *(completed 2026-12-09; see Phase 11 completion notes)*
- [x] Phase 12 — End-to-end and production readiness *(technical work and tests completed 2026-12-09; see Phase 12 completion notes. **Still open: the business owner's approval of workflows and accounting assumptions, and the first real deployment (certificate, domain, real SQL Server). Do not enter live data before that.**)*
- [x] Extra — Quotations + business details *(added 2026-12-17 on request; see notes below)*
- [x] Extra — Multi-tenancy (businesses, Super Admin, business code login) *(added 2026-12-17 on request; see notes below)*

### Extra feature — Quotations (added 2026-12-17)

Requested by the business, modelled on their own "OM INTERIOR" quotation PDF.

- **Formula (server: `Furniture.Domain/Quotations/QuotationMath.cs`; live preview: `frontend/src/lib/quotationMath.ts`):**
  Sq. Ft. = L × W × D ÷ 1728 × Nangs (with depth) or L × W ÷ 144 × Nangs (without depth), rounded to 2 decimals;
  Amount = rounded Sq. Ft. × Rate, rounded to the whole rupee (half away from zero); Grand total = Σ Amount.
  Checked against the PDF: 54,545 + 1,09,081 + 62,475 + 9,426 = 2,35,527.
- Numbers QT-000001… (gap-free counter). A quotation never touches the khata or stock, so it can be edited (PUT replaces the lines); it cannot be deleted. Create/edit are audited.
- `GET/PUT /api/v1/settings/business` — business name, owner, mobile, tagline, address, email, GSTIN printed at the top. Everyone can read; only Admin can change.
- Migration `AddQuotationsAndBusinessProfile` (additive only).
- **Assumptions to confirm with the owner:** amount rounded to the whole rupee per line (as in the PDF); quotation date cannot be in the future; sizes up to 2 decimals; a quotation is not converted to an invoice automatically.

### Extra feature — Multi-tenancy (added 2026-12-17)

Requested: "create a business (tenant), then log in to it". Choices made by the user: **one database with a
`TenantId` column**, businesses created from a **Super Admin screen**, login with **business code + user name +
password**, existing data moved into the **first business**.

- **Model:** new `Tenants` table (Code, Name, IsActive). Every business table, `BusinessSettings` (now one row per
  business, key `TenantId`), `DocumentCounters` (key `TenantId` + type, so every business starts at C-00001) and
  `AspNetUsers` carry `TenantId`. Unique codes/numbers/user names are unique **per business**.
- **Isolation:** EF Core global query filters + `AuditingSaveChangesInterceptor` (stamps/guards `TenantId`) + explicit
  `TenantId` in the two raw SQL statements. Access token carries `tenant_id`/`tenant_code`; every request checks the
  business is still active, then finds the user inside it. See docs/DATABASE.md §1b and docs/SECURITY.md "Multi-tenancy".
- **Super Admin:** new role `SuperAdmin`, no business. Created only by `create-super-admin` (once). Uses
  `GET/POST /api/v1/tenants`, `GET/PUT /api/v1/tenants/{id}` (create a business together with its first Admin in
  one transaction; rename; change code; deactivate/activate). Sees no business data (403).
- **Frontend:** "Business code" box on the login page (pre-filled from `/login?business=<code>`, nothing stored in the
  browser); business name in the header; Super Admin menu "Businesses" (`/platform/tenants`) — replaced on
  2026-12-28 by API-only management (see the next section).
- **Migration `AddMultiTenancy`** (hand-checked): moves existing data/users into business `main`; `Down()` not supported
  (restore the backup instead). Applied to `FurnitureBusiness_Dev` on 2026-12-17 after a verified backup.
- **Assumptions to confirm:** one Super Admin per installation; the Super Admin cannot open a business's data (no
  "log in as"); business code is 3–30 characters `a-z 0-9 -` and can be changed (its users must then type the new
  code); a deactivated business is never deleted; sample DEV items are seeded only into the oldest business.

### Extra feature — Tenant CRUD API, logo and OM INTERIOR theme (added 2026-12-28)

Requested: manage businesses **through the API** (create → log in → token → Authorize), not a screen in the app;
add a business logo that shows next to the business name after login; the whole app themed on the OM INTERIOR logo.
Choices made by the user: Super Admin token; **soft delete** with restore; remove the frontend "Businesses" screen;
update can change everything including the main Admin's user name, full name and password.

- **API (Super Admin only):** `GET /api/v1/tenants?includeDeleted`, `GET/POST`, `PUT {id}` (code, name, active,
  admin user name/full name/password in one transaction; a new password revokes that Admin's sessions),
  `DELETE {id}` (soft: switched off, `DeletedAtUtc/By` set, users logged out, data and code kept), `POST {id}/restore`,
  `PUT/GET/DELETE {id}/logo` (multipart field `file`; PNG/JPEG/WEBP by magic bytes, or a safe SVG; max 512 KB).
  Responses include the main Admin (never a password) and `hasLogo`. All audited.
- **Business users:** `GET /api/v1/branding/logo` returns their own business's logo (sandboxed CSP, nosniff);
  `user.tenant.hasLogo` in the login/refresh answer.
- **Migration `AddTenantSoftDeleteAndLogo`** (additive only: 2 columns on `Tenants`, table `TenantLogos`, 2 check
  constraints). Applied to `FurnitureBusiness_Dev` on 2026-12-28 after a verified backup.
- **Frontend:** Businesses screen removed (Super Admin sees a "Platform" page pointing to the API); OM INTERIOR
  colours, logo on the login page, mark as favicon/header icon; business logo next to the business name in the
  header and on printed quotations, invoices and receipts. Page CSP now allows `img-src blob:` for that logo.
- **Checks run:** backend 600/600, frontend 523/523 + typecheck + lint + build, live API check (Super Admin login →
  list → bad create refused → logo upload → business login shows `hasLogo` → branding logo served → business Admin
  refused on `/tenants` → logo removed again).
- **Assumptions to confirm:** a deleted business's code stays reserved (restore it instead of re-creating); SVG
  logos may not contain scripts, event handlers, outside links or `<foreignObject>`; logo max 512 KB; the app name
  text stays "Furniture Khata" next to the OM INTERIOR mark.

### Extra feature — ⚙ settings menu and three languages (added 2026-12-28)

Requested: remove "Settings" from the sidebar; where Log out was, put a ⚙ icon that opens Log out and the language
(English, Gujarati, Hindi). Choices made by the user: Business details move into the ⚙ menu; the **whole app** is
translated (server messages stay English).

- **⚙ menu** (`SettingsMenu.tsx`): Business details (business users only) → `/settings`, Language radio group,
  Log out. Escape / outside click closes it. The sidebar Settings link is gone; `/settings` itself is unchanged.
- **Languages** (`src/i18n/`): English text is the key, `translations.ts` holds `[Gujarati, Hindi]`; missing →
  English. Every page, form, table, report, the quotation print sheet, invoice/receipt prints and the login page
  (which has its own language switch). Saved only as `localStorage["furniture-khata-language"]` (`gu`/`hi`);
  `<html lang>` follows the choice. No backend change.
- **Stays English:** server error messages, CSV files, dates, amount in words, the default quotation terms text
  (it is saved data, not a screen text).
- **Checks run:** frontend 530/530 (new tests: ⚙ menu open/close/Escape, Business details link, Gujarati/Hindi
  switch and memory, bad stored value ignored, no Business details for the Super Admin, login-page language) +
  typecheck + lint + build. The e2e logout step was updated to open the ⚙ menu first but the e2e suite was **not**
  re-run.
- **Assumptions to confirm:** Gujarati/Hindi wording (written by Claude; a native speaker should read through the
  main screens); printed quotations/invoices also follow the chosen language.

### Extra feature — English quotation print, header search, Excel/PDF downloads (added 2026-12-28)

Requested: "quotation print hamesha English mein rakho", Excel and PDF files for invoices and quotations, and a
search box in the header that finds anything in the ERP. Choices made by the user: add new packages (ClosedXML +
QuestPDF); downloads on one invoice/quotation, the invoice and quotation lists, the reports and receipts.

- **Quotation print** is always English, whatever the screen language (the buttons around it still translate).
- **Search:** `GET /api/v1/search?q=` (Staff/Admin; 2–100 chars; at most 5 hits per kind; no cost price; own
  business only) and the header search box (`GlobalSearch.tsx`, keyboard `/`, ↑/↓, Enter, Escape). Not shown to
  the Super Admin.
- **Excel/PDF:** `…/export.xlsx|pdf` for one invoice, receipt or quotation (Staff/Admin), for the three lists and
  `reports/outstanding|sales|receipts.xlsx|pdf` (Admin only, same filters as the screen, max 20,000 rows,
  audited, rate-limited). Always English with the letterhead and logo. Excel text is never a formula.
  Buttons: `ExportButtons.tsx`.
- **Checks run:** backend 630/630 (new: 10 search, 20 export, and the hardening test now fills `{format}` with
  `xlsx`), frontend 546/546 (new: search 8, downloads 7, English quotation print 1) + typecheck + lint + build.
  The invoice, quotation and invoice-list PDFs were opened and looked at. The e2e suite was **not** run.
- **Owner must confirm:** QuestPDF Community licence is free only below USD 1M revenue per year
  (see [docs/DEPLOYMENT.md](docs/DEPLOYMENT.md)); the server needs the Arial and Nirmala UI fonts for PDFs.

### Extra feature — ERP-style screens, in work order (added 2026-12-29)

Requested: screens "jese actual erp me hota hey", in work order, with back buttons, and a dropdown plus search on
every list. Choices made by the user: Sales flow groups in the menu, a Dashboard, all three search-bar parts, and
Quotation → Invoice conversion.

- **Step 1 (done):**
  - Menu in work order: Dashboard · Sales (1 Quotations → 2 Invoices → 3 Receipts) · Masters · Reports.
  - Dashboard (`/dashboard`, the home page after login): today's and this month's figures, dues, out-of-stock
    items, and the latest invoices, quotations and dues.
  - "Choose the customer" step for a new invoice or receipt (`/sales/new`, `/payments/new`).
  - "←" back links on every inner page.
- **Step 2 (done):**
  - `searchIn` on the 5 list APIs and their exports (see [docs/API.md](docs/API.md)).
  - `ListSearch.tsx`: one search box with suggestions while typing, and the filters in one bar. A "Search by"
    dropdown was built and then removed at the owner's request; the API's `searchIn` stays but is unused by the UI.
  - Every dropdown is `Dropdown.tsx`, with a search box inside the list.
  - Fixed a real race in `useListParams`: a filter changed in the same moment as the paused search used to wipe
    the search.
- **Checks run:**
  - Backend 643/643 (new: ScreenCallsTests 2, SearchInTests).
  - Frontend 567/567 (two full runs), plus typecheck, lint and build.
  - Live health 200.
  - The e2e suite was **not** run.
- **Step 3 (done):** Quotation → Invoice. The owner chose "same lines, same total".
  - `POST /api/v1/quotations/{id}/invoice` `{ customerId, itemId, invoiceDate? }`. Each line becomes 1 × its amount,
    with the size in the line text, billed as a work item that keeps no stock.
  - One transaction: invoice + khata debit + audit (`Sale.Created`, `Quotation.Invoiced`).
  - One active invoice per quotation, by the filtered unique index. An invoiced quotation cannot be edited (409
    `already_invoiced`) until its invoice is cancelled. An edit made meanwhile → 409 `stale_data`.
  - `GET /items?stock=NotTracked` lists the work items.
  - Migration `AddQuotationInvoiceLink`: `Sales.QuotationId` (nullable) + FK + index, and `SaleLines.ItemName`
    200 → 300. It only adds; applied to `FurnitureBusiness_Dev` on 2026-12-29 with the owner's OK.
  - UI:
    - "Make invoice →" on the quotation page opens `/quotations/:id/invoice`: choose the customer (the party's
      phone is searched first, or "+ Add as new customer" pre-filled), choose the work item (or create "Furniture
      work" in one click), set the date, see a preview of the lines, then save.
    - The invoice shows "From quotation QT-…", and the list tags "Invoiced INV-…".
  - Checks:
    - Backend 650/650 (new: QuotationInvoiceTests 8).
    - Frontend 581/581 (new: 10) + typecheck + lint + build.
    - Not checked live in the browser against the real backend: the owner's F5 server must be restarted to load
      the new code.

---

## 11. Instructions for Claude

- Read this entire file before making changes.
- Treat it as the source of truth for scope, architecture and acceptance criteria.
- Start with **Phase 0 only**.
- Inspect the existing folder/repository before creating files. Do not overwrite existing work
  without asking.
- Work in the user's VS Code workspace. Create actual files and code — not just snippets in chat.
- Before running commands, state what they do. Do not run destructive commands.
- Do not silently change the technology stack.
- Do not build frontend pages before Phase 9.
- Do not claim a phase is complete unless its acceptance checks have actually been run.
- If a command fails, inspect the exact error and fix the root cause; do not randomly delete
  files, migrations or databases.
- Keep `README.md`, `docs/` and this plan updated.
- At the end of each phase, report: files created/changed, commands run, test/build results, any
  remaining issues, and the exact next phase.
- Stop after each phase and wait for the user's approval.
