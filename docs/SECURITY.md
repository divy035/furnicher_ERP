# Security

This document tracks how each security requirement in the implementation plan is met.

| # | Requirement | Status |
|---|---|---|
| 1 | Identity password hashing | **Done (Phase 2):** ASP.NET Core Identity v3 hashes (PBKDF2-HMAC-SHA512 with a random salt). A test checks the stored hash. |
| 2 | Server-side validation | **Done (Phases 2–8):** FluentValidation runs on every request body and query (customers, items, sales, payments, reports, users). Identity password rules apply on top. Request bodies are limited to 1 MB. |
| 3 | Every business endpoint requires authentication/authorization | **Done and re-checked (Phase 8):** a fallback policy requires a logged-in Admin or Staff user on every endpoint unless it is explicitly marked anonymous. An automated review test lists **every endpoint in the app** and checks: only health, login, refresh and logout are anonymous; every other endpoint returns 401 without a token; Admin-only endpoints return 403 for Staff. New endpoints are covered automatically. |
| 4 | Public registration disabled; secure first-admin setup | **Done (Phase 2, extended for multi-tenancy):** there is no registration endpoint. The Super Admin is created only with `create-super-admin` (refused once one exists). A business's first Admin is created by the Super Admin or with `create-admin --tenant`, which refuses if that business already has an Admin. |
| 4b | Business data isolation (multi-tenancy) | **Done:** see "Multi-tenancy" below. Automated tests (`TenantTests`) check that one business cannot read, list, change or sell to another business's customer, cannot see its users, that numbering is per business, that a deactivated business's open sessions stop at once, and that the database refuses to move a row to another business. |
| 5 | Admin / Staff roles enforced on the backend | **Done (Phase 2):** `AdminOnly` and `StaffOrAdmin` policies. User management is Admin-only, and tests check that Staff gets 403. |
| 6 | HTTPS outside development | **Done (Phase 0):** HTTPS redirection and HSTS outside Development |
| 7 | Secrets out of source control | **Done:** the JWT signing key is in user-secrets (dev) or an environment variable (prod). The app refuses to start without a valid key. |
| 8 | CORS restricted to the real frontend origin | **Not needed by design (Phase 9):** the frontend and the API are one site. In development the Vite server forwards `/api` to the API, and in production one web server must do the same (Phase 12). Because the refresh cookie is `SameSite=Strict`, a different origin would not work anyway. So CORS stays **off**: the API sends no CORS headers and browsers on other sites cannot read its responses. |
| 9 | Rate limiting on login/sensitive endpoints | **Done (Phase 2, extended in Phase 8):** login is limited to 10 per minute per IP; refresh, logout, change-password, user creation, password reset and the **CSV report downloads** to 30 per minute per IP. 5 wrong passwords lock an account for 15 minutes. **Setting `AccountLockout`** (`Enabled`, `MaxFailedAttempts`, `LockoutMinutes`): ON in `appsettings.json` (production). `appsettings.Development.json` switches lockout OFF and raises the login limit to 1000/min, so a developer on their own computer is never blocked (wrong passwords are still refused and audited). Keep it ON on a real server. |
| 10 | Safe error responses | **Done and hardened (Phase 8):** every error is `application/problem+json` with a trace id and no internals (no stack trace, SQL, connection string or file path). Bad JSON, wrong content type, unknown route, wrong method and a body over 1 MB give a clean 400, 415, 404, 405 or 413, never a 500. Login failures return the same message for every reason. |
| 11 | Audit logs (never logging secrets) | **Done (Phases 2–8):** login success, failure, block and lockout; logout; token reuse; password change and reset; user changes; customer, item, stock, invoice and payment events (including cancellations and reversals); **CSV report downloads**. A test checks that no password or token appears in logs or audit records. |
| 12 | Parameterized database access via EF Core | **Done (Phase 1):** all data access goes through EF Core; no SQL is built from user input |
| 13 | Secure cookie settings / CSRF protection | **Done (Phase 2):** refresh cookie is `HttpOnly`, `Secure`, `SameSite=Strict`, `Path=/api/v1/auth`. Refresh and logout also require the header `X-CSRF: 1`. |
| 14 | Backup and restore instructions | **Done (Phase 8):** `backup-database.ps1` and `restore-database.ps1`, with instructions in [BACKUP.md](BACKUP.md). The backup is checksummed and verified; restore defaults to a separate copy and never overwrites the live database unless `-ReplaceExisting` is given. Tested on this machine (every table identical after restore). |
| 15 | Data retention / access / backup responsibilities | **Documented (Phase 8)** in [BACKUP.md](BACKUP.md) (who backs up, who checks a restore, who protects the files). Automatic scheduled and encrypted off-site backups: Phase 12. |

## How login works (Phase 2)

```text
1. POST /api/v1/auth/login {userName, password}
      → 200 { accessToken (JWT, 15 min), user }   + Set-Cookie: fb_refresh=<random> (HttpOnly, 7 days)
2. Every API call:  Authorization: Bearer <accessToken>
      → the server checks the signature, expiry, issuer and audience,
        AND that the user is still active and their security stamp is unchanged.
3. When the access token expires:  POST /api/v1/auth/refresh  (header X-CSRF: 1, cookie sent automatically)
      → new access token + NEW refresh cookie (the old one is revoked = rotation)
4. POST /api/v1/auth/logout (header X-CSRF: 1) → refresh token revoked, cookie cleared
```

**Design choices and trade-offs**

- **Access token in memory, refresh token in an HttpOnly cookie.** The frontend (Phase 9) should keep the access token in a JavaScript variable only, never in `localStorage`. JavaScript can't read the refresh cookie at all, so an XSS bug cannot steal the long-lived session. The cost is that a page reload needs one call to `/auth/refresh`.
- **Only refresh-token hashes are stored.** A copy of the database does not let anyone take over a session.
- **Rotation with reuse detection.** If an old refresh token is ever presented again, every session from that login is revoked and the event is audited. Two browser tabs that refresh at the same moment can trigger this, so the frontend must run one refresh at a time.
- **Immediate sign-out.** Deactivating a user, changing their role, or changing or resetting their password renews their security stamp. Every request checks the stamp, so existing access tokens stop working at once, not after 15 minutes. This costs one small database lookup per request, which is fine for a small business.
- **Same-site requirement.** `SameSite=Strict` means the frontend must be served from the same site as the API. In development, the Vite dev server will proxy `/api` to the backend (Phase 9). In production, serve both from one domain.
- **No account enumeration.** Unknown user, wrong password, locked account and deactivated account all return the same 401 message. Unknown user names also go through a dummy password check so response times match. Audit records do not store unknown attempted user names, because people sometimes type their password into the user name box.
- **Anonymous callers get 401 for unknown URLs, not 404.** The login-required fallback policy runs before routing, so strangers cannot discover which routes exist.

## Initial administrator

Run once on the machine that hosts the database (see [SETUP.md](SETUP.md)):

```powershell
dotnet run --project backend\Furniture.Api -- create-super-admin --username superadmin --full-name "Platform Owner"
dotnet run --project backend\Furniture.Api -- create-admin --tenant main --username owner --full-name "Shop Owner"
```

The password is typed at a hidden prompt. It is never passed as a command-line argument, because those are saved in shell history. `create-super-admin` is refused once a Super Admin exists; `create-admin` is refused once that business has an Admin. More users are created by a business's Admin through `POST /api/v1/users` (always inside that Admin's business).

## Multi-tenancy

- **Login:** `POST /api/v1/auth/login {tenantCode, userName, password}`. The business code is not a secret; it only says which business's user list to look in. An unknown code, an inactive business, a wrong business, a missing code (for a business user) and a wrong password all give **the same 401 message**, with the same dummy password check, so nobody can find out which businesses or users exist. An empty code is only accepted for the Super Admin.
- **Token:** the access token carries `tenant_id` and `tenant_code`. On every request the server checks that the business still exists and is active, and only then looks the user up — inside that business. A token forged without the right `tenant_id` cannot find its user. Deactivating a business revokes all its refresh tokens and rejects its access tokens at once.
- **Data:** EF Core global query filters on every business table plus the save interceptor (see [DATABASE.md](DATABASE.md) §1b). Raw SQL statements filter by `TenantId` explicitly.
- **Super Admin:** a separate role (`SuperAdmin`) with no business. They can only use `/api/v1/tenants` (list, create, rename, change code, activate/deactivate) and their own `/auth/me` and change-password; every business endpoint returns 403. Business Admins and Staff get 403 on `/api/v1/tenants`. The audit log records `Tenant.Created` and `Tenant.Updated`.
- **Tenant CRUD (2026-12-28):** also `DELETE /api/v1/tenants/{id}` (soft delete: switched off, users logged out, data kept, code reserved), `POST {id}/restore`, and `PUT {id}` can change the main Admin's user name, full name and password (a new password must pass the same strong-password rules and logs that Admin out everywhere). Responses never contain a password or hash. Audited as `Tenant.Deleted`, `Tenant.Restored`, `Tenant.LogoAdded/Replaced/Removed`.
- **Business logo:** uploaded only by the Super Admin (`PUT /api/v1/tenants/{id}/logo`, max 512 KB). The type is decided from the file's bytes (PNG/JPEG/WEBP signatures), never from the name or the sent content type. An SVG is accepted only when it has no script, event handler (`on…=`), `javascript:`, outside `href/src`, `<foreignObject>`, `<iframe>/<embed>/<object>`, DOCTYPE/ENTITY, `@import` or outside `url(...)`. Business users read only their own logo (`GET /api/v1/branding/logo`, business taken from the token). Logo answers carry `Content-Security-Policy: default-src 'none'; style-src 'unsafe-inline'; frame-ancestors 'none'; sandbox` and `nosniff`, so even an SVG opened directly cannot run anything. The app shows it from memory (`blob:` URL in an `<img>`, where scripts never run); the page CSP therefore allows `img-src 'self' data: blob:`.
- **415 before 403 avoided:** file-upload actions do not get MVC's automatic "multipart only" rule (`SuppressConsumesConstraintForFormFileParameters`), so a non-Super-Admin always gets 403 first; a request without a file gets 400.
- **Nothing in browser storage:** the business code can be pre-filled from the login link (`/login?business=om-interior`) instead of being remembered in `localStorage`.
- **Screen language (2026-12-28):** the only thing the app writes to browser storage is the chosen screen language, `localStorage["furniture-khata-language"] = "gu"` or `"hi"` (removed again for English). It is a display preference, not a secret: no token, password, business code or customer data. A stored value that is not exactly `gu`/`hi` is ignored. Translations are plain text rendered by React (never as HTML), and server error messages stay in English as sent.

## Phase 0–1 notes

- Swagger UI is enabled only in the `Development` environment.
- The health endpoint is anonymous by design and returns only an overall status: no business data and no failure details.
- `AllowedHosts` is `*` for development. In production the program refuses to start with `*` and the real host name must be set (done in Phase 12, see below).
- The dev database uses Windows authentication (`Trusted_Connection=True`), so there is no password in any file.
- The API refuses to open a database connection while the connection string is still the `SET_VIA_...` placeholder.
- Data integrity is enforced **in the database** (check constraints, unique and filtered indexes, foreign keys), not only in C# code.
- Hard deletes of business records and edits to ledger, stock and audit history are blocked by `AuditingSaveChangesInterceptor`. A database administrator running SQL directly can still bypass this; production database permissions are covered in Phase 12.
- Users are referenced by every record they create, so user accounts can only be deactivated, never deleted.

## Phase 8: API hardening

**Security headers** (added to every response, tested):

| Header | Value | Why |
|---|---|---|
| `X-Content-Type-Options` | `nosniff` | The browser must not guess a different file type |
| `X-Frame-Options` | `DENY` | The API cannot be shown inside a frame (clickjacking) |
| `Referrer-Policy` | `no-referrer` | URLs are not leaked to other sites |
| `Content-Security-Policy` (API paths) | `default-src 'none'; frame-ancestors 'none'` | An API response can never run a script, even if someone opens it in a browser |
| `Cache-Control` (API paths) | `no-store` | Customer and money data is not kept in the browser or proxy cache |
| `Server` | removed | Does not announce the web server |

The Swagger page (Development only) only gets the first three, because it needs its own scripts and styles.

**Limits:** a request body can be at most 1 MB (413 above that). Report date ranges are at most about 10 years. CSV downloads are limited to 20,000 rows.

**Reports and CSV downloads**

- Reports are read-only and use the same data as the khata, so they cannot show a different number from a customer's ledger.
- JSON reports are for Staff and Admin. **CSV downloads are Admin only**, rate-limited, and each one is written to the audit log (who, which report, which filters, how many rows).
- **Spreadsheet formula injection is blocked.** A customer name or note such as `=HYPERLINK(...)` would run as a formula when someone opens the CSV in Excel. Any text cell that starts with `=`, `+`, `-` or `@` (also after spaces or tabs) gets a leading `'`, so Excel shows it as text. Cells with commas, quotes or line breaks are quoted properly.

**Excel and PDF downloads**

- **Who may download what:**
  - One invoice, receipt or quotation: Staff and Admin (they can already open and print it).
  - Whole lists and reports: **Admin only**. The server refuses Staff with 403, and the screens do not show those buttons to Staff.
- **Same rules as the CSV downloads:**
  - rate-limited
  - at most 20,000 rows
  - limited to the user's own business (another business's id gives 404)
  - every list or report download is written to the audit log (format, filters, row count)
- **No formulas in Excel files.** Every text value is written as a text cell (number format "@"), so text such as `=HYPERLINK(...)` can never become a formula. A test checks this.
- **No caching.** Files are sent with `Cache-Control: no-store`. They are fetched with the login token (never a token in the URL) and saved by the browser.
- **Fixed format list.** Only `.xlsx` and `.pdf` match a route; any other ending is 404.
- **New packages:**
  - ClosedXML (MIT licence)
  - QuestPDF (Community licence; see [DEPLOYMENT.md](DEPLOYMENT.md) for its condition)

**Global search** (`GET /api/v1/search`)

- Staff and Admin only. Not shown to the Super Admin (the API refuses them with 403).
- It searches only the user's own business.
- At least 2 and at most 100 characters; wildcard characters are searched literally.
- At most 5 hits per kind; item hits never include the cost price.

**What the hardening tests check** (`Furniture.Tests/Hardening`): the endpoint authorization review above; garbage, tampered, expired, wrongly signed, wrong-issuer, wrong-audience, outdated-security-stamp and unsigned (`alg: none`) tokens all give 401, while a correctly built control token is accepted (so those refusals are for the right reason); security headers are present; error bodies leak nothing; hostile search text (`' OR 1=1 --`, `<script>`, very long text) is handled safely; a too-long field gives a 400 validation error.

**Known limits (honest list)**

- A database administrator can still change data with SQL directly. Phase 12 recommends a least-privilege database login in [DEPLOYMENT.md](DEPLOYMENT.md) (not yet tested on a real server).
- Backups are manual and not encrypted yet (still open after Phase 12; see [BACKUP.md](BACKUP.md)).
- CORS is not configured, because the frontend is served from the same origin (Phase 9 proxy, Phase 12 one-program release). If it is ever served from another origin, CORS must be added deliberately for that one origin.
- Package scans were done in Phase 12 (`dotnet list package --vulnerable --include-transitive`, `npm audit`: nothing found) and must be repeated before every release.

## Phase 9: frontend security

Checked in a real Microsoft Edge browser against the real API (see the Phase 9 notes in IMPLEMENTATION_PLAN.md):

- **Where the login lives:** the short-lived access token is a JavaScript variable only. Nothing about the login is written to `localStorage` or `sessionStorage` (checked in the browser and by unit tests); since 2026-12-28 the only stored item is the screen-language choice (see "Screen language" above). The refresh cookie is `HttpOnly; Secure; SameSite=Strict; Path=/api/v1/auth` (read back from the browser's cookie jar), and JavaScript cannot see it.
- **One refresh at a time.** The server revokes every session when an old refresh token is used twice. The client shares one refresh between all callers and takes a cross-tab lock (Web Locks). Verified: React's development double-render sends one refresh, and two tabs opened at the same instant both stay logged in.
- **Open redirect blocked.** After login the app only returns to a path inside itself. `//host`, `/\host`, `https://…`, `javascript:` and control characters fall back to Customers / Khata (unit tests).
- **No secrets in the browser code.** The only setting is the public `VITE_API_BASE_URL` (empty by default). The production build was searched for the real JWT signing key, connection strings, the proxy address and test passwords: none found.
- **The API is still the guard.** Protected routes only decide what the screen shows. Every request is checked by the API, and Admin/Staff roles are enforced there.
- **Safe error text.** Screens show the API's own message for known errors and a friendly fixed message otherwise. Raw server text such as an HTML error page or a stack trace is never displayed.
- **Dependencies:** `npm audit` reported 0 vulnerabilities at install time.

## Phase 11: items, invoices, receipts and reports screens

Checked in a real Microsoft Edge browser against the real API and a throwaway database (see the Phase 11 notes in IMPLEMENTATION_PLAN.md):

- **Hiding a button is not security.** Staff and Admin get the same menu; Admin-only buttons (cost price, Adjust stock, Deactivate, Cancel invoice, Reverse payment, Add adjustment, Reverse this entry, CSV download) are simply not shown to Staff. The server is the guard: with a real Staff token the API answered **403** to cancel, payment reverse, ledger adjustment, CSV download, stock adjustment, an item with a cost price, and item deactivation, and nothing changed afterwards. The server never sends a cost price to Staff (`null`).
- **CSV downloads use the login token, not the address.** A normal link cannot carry the `Authorization` header and the token must never be put in a URL (it would end up in logs and history), so the browser fetches the file with the token (`apiDownload`) and then saves it. A refused download (not Admin, too many rows, too many requests) shows the server's message.
- **Reasons are required and kept.** Cancelling an invoice, reversing a payment or a khata entry, adjusting stock and adding a ledger adjustment all need a reason of at least 5 characters; the server checks it too.
- **Cancelled client requests are not server errors.** When a browser leaves a page while a request is still running, SQL Server reports "Operation cancelled by user". `GlobalExceptionHandler` now recognises this (only when the client really disconnected, and only for cancellation/database exceptions), answers `499` and logs one `Information` line instead of an `Error` with a stack trace. Any other exception is still a logged `500`. The framework's own duplicate "unhandled exception" line (`Microsoft.AspNetCore.Diagnostics.ExceptionHandlerMiddleware`) is switched off in `appsettings.json`, because our handler already logs every real error once, with the trace id. Entity Framework still writes its own `Database.Connection` error line for a cancelled query; that line is harmless and left as it is.
- **Rate limit and page reloads.** Every full page load (or reload) makes one session refresh call, and refresh shares the "sensitive" limit (30 calls a minute per IP address) with reports, CSV downloads, logout and user management. If that limit is used up, a reload shows the login page until the minute is over (the refresh cookie stays valid, so a reload a minute later works; logging in again also works). Normal use is far below the limit; people sharing one address (a shop router, or a reverse proxy without forwarded-headers configuration) add up, which is one more reason for the forwarded-headers item below.

**Production hosting (done in Phase 12, see below):** the API program itself hosts the built files, with the protective headers, a page Content-Security-Policy of `default-src 'self'`, `/api` on the same address, and HTTPS (the refresh cookie is `Secure`).

## Phase 12: production readiness

Checked by the end-to-end tests in a real Microsoft Edge browser against a real **production-mode** server over HTTPS (throw-away certificate and database; see [../e2e/README.md](../e2e/README.md)):

- **One address, no CORS.** The API also serves the web app (`wwwroot`), so the browser only ever talks to its own site. CORS is switched off on purpose (a page from another address gets no permission, tested), and the `SameSite=Strict` refresh cookie works. If the app is ever hosted on another address than the API, CORS must be added deliberately for that one address.
- **HTTPS everywhere.** Plain HTTP is redirected to HTTPS (pages and API). HSTS is sent outside Development. The login cookie is `HttpOnly; Secure; SameSite=Strict; Path=/api/v1/auth` and the login response body has no refresh token.
- **Page Content-Security-Policy.** The web app is served with `default-src 'self'` (no inline script). The browser tests found no policy violation on any page. API responses keep `default-src 'none'`, `no-store` and the other Phase 8 headers; they are never the web page.
- **No development leftovers in production.** The program refuses to start in Production when the connection string or signing key is still a placeholder, when `AllowedHosts` is `*`, or when `Seed:DevelopmentData` is on. Swagger does not exist (404). `appsettings.Development.json`, `launchSettings.json` and debug files are not in the release; `publish-release.ps1` checks this. There are no sample users anywhere.
- **`AllowedHosts`** must be the real website name; a request for another name is refused (tested).
- **Secrets only from the environment.** Connection string, signing key and certificate password come from environment variables. The e2e log check searched a full run's server log for the admin password, signing key, certificate password, JWT and refresh cookie: none found. `migrate` and `create-admin` never print them.
- **Errors leak nothing.** Found and fixed by the e2e tests: a malformed JSON body used to produce a 400 message with internal .NET type names. It now says only that the JSON is invalid. All refusals are `problem+json` with a trace id and no stack trace, file path or framework name (tested).
- **Behind a reverse proxy** (optional, off by default): `ForwardedHeaders__Enabled=true` plus `ForwardedHeaders__KnownProxies__0=<proxy IP>`. Only headers from a known proxy are believed, so a visitor cannot choose their own IP and dodge the rate limit. Without it, everybody behind one proxy shares one IP address for the login limit. (Covered by unit tests; not run behind a real proxy.)
- **Expired login records** are deleted once a day (`Maintenance__RefreshTokenCleanup`, default on).
- **Rate limits** were tested with the real defaults on the real server: the 11th login in a minute gives 429 with `Retry-After`; sensitive calls are limited to 30 a minute; the rest of the site keeps working.
- **Dependencies:** `dotnet list package --vulnerable --include-transitive`: none; `npm audit` (frontend and e2e): 0 vulnerabilities (2026-12-09). Re-run both before every release.

**Still open (honest list):**

- A real certificate, real domain and HSTS with them are not tested yet. HSTS makes browsers refuse plain HTTP for your site name for a year, so check that HTTPS works before going live.
- Only SQL Server LocalDB was used. On a real SQL Server give the program's login only `db_datareader` and `db_datawriter` (and use an administrator account only for `migrate`); this is recommended in [DEPLOYMENT.md](DEPLOYMENT.md) but not tested. A database administrator can still change data with SQL directly; the app blocks this, the database itself does not.
- Backups are manual and not encrypted; see [BACKUP.md](BACKUP.md).
- A reload that meets the refresh rate limit (30 a minute per IP) still shows the login page (see Phase 11).
- Other browsers than Edge, printing and Excel were not checked.

## Open items

- The business owner must approve the workflows and accounting assumptions before real data is entered (list in [DEPLOYMENT.md](DEPLOYMENT.md), section 10).
