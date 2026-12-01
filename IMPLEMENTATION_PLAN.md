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
- [ ] Phase 3 — Customer management
- [ ] Phase 4 — Ledger engine
- [ ] Phase 5 — Items and stock
- [ ] Phase 6 — Sales and invoices
- [ ] Phase 7 — Payments and receipts
- [ ] Phase 8 — Reports and API hardening
- [ ] Phase 9 — Frontend foundation
- [ ] Phase 10 — Customer khata and ledger UI
- [ ] Phase 11 — Remaining UI
- [ ] Phase 12 — End-to-end and production readiness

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
