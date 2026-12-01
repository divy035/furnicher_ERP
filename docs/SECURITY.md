# Security

This document tracks how each security requirement in the implementation plan is met.

| # | Requirement | Status |
|---|---|---|
| 1 | Identity password hashing | **Done (Phase 2):** ASP.NET Core Identity v3 hashes (PBKDF2-HMAC-SHA512 with a random salt). A test checks the stored hash. |
| 2 | Server-side validation | **Done for auth/users (Phase 2):** FluentValidation runs on every request body, and Identity password rules apply on top. Phases 3–8 add more validators. |
| 3 | Every business endpoint requires authentication/authorization | **Done (Phase 2):** a fallback policy requires a logged-in Admin or Staff user on every endpoint unless it is explicitly marked anonymous. A test checks that only health, login, refresh and logout are anonymous. |
| 4 | Public registration disabled; secure first-admin setup | **Done (Phase 2):** there is no registration endpoint. The first Admin is created with the `create-admin` command, which refuses to run if an Admin already exists. |
| 5 | Admin / Staff roles enforced on the backend | **Done (Phase 2):** `AdminOnly` and `StaffOrAdmin` policies. User management is Admin-only, and tests check that Staff gets 403. |
| 6 | HTTPS outside development | **Done (Phase 0):** HTTPS redirection and HSTS outside Development |
| 7 | Secrets out of source control | **Done:** the JWT signing key is in user-secrets (dev) or an environment variable (prod). The app refuses to start without a valid key. |
| 8 | CORS restricted to the real frontend origin | Phase 9 |
| 9 | Rate limiting on login/sensitive endpoints | **Done (Phase 2):** login is limited to 10 per minute per IP; refresh, logout, change-password, user creation and password reset to 30 per minute per IP. 5 wrong passwords lock an account for 15 minutes. |
| 10 | Safe error responses | **Done (Phase 0/2):** problem-details responses with a trace id and no internals. Login failures return the same message for every reason. |
| 11 | Audit logs (never logging secrets) | **Done for auth/users (Phase 2):** login success, failure, block and lockout; logout; token reuse; password change and reset; user created, updated, role changed, deactivated and activated. A test checks that no password or token appears in logs or audit records. Phases 3–7 add business events. |
| 12 | Parameterized database access via EF Core | **Done (Phase 1):** all data access goes through EF Core; no SQL is built from user input |
| 13 | Secure cookie settings / CSRF protection | **Done (Phase 2):** refresh cookie is `HttpOnly`, `Secure`, `SameSite=Strict`, `Path=/api/v1/auth`. Refresh and logout also require the header `X-CSRF: 1`. |
| 14 | Backup and restore instructions | Phase 8 |
| 15 | Data retention / access / backup responsibilities | Phase 8 / 12 |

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
dotnet run --project backend\Furniture.Api -- create-admin --username owner --full-name "Shop Owner"
```

The password is typed at a hidden prompt. It is never passed as a command-line argument, because those are saved in shell history. Running the command again is refused once an Admin exists. More users are created by an Admin through `POST /api/v1/users`.

## Phase 0–1 notes

- Swagger UI is enabled only in the `Development` environment.
- The health endpoint is anonymous by design and returns only an overall status: no business data and no failure details.
- `AllowedHosts` is `*` for development. It must be set to the real host name in production (Phase 12).
- The dev database uses Windows authentication (`Trusted_Connection=True`), so there is no password in any file.
- The API refuses to open a database connection while the connection string is still the `SET_VIA_...` placeholder.
- Data integrity is enforced **in the database** (check constraints, unique and filtered indexes, foreign keys), not only in C# code.
- Hard deletes of business records and edits to ledger, stock and audit history are blocked by `AuditingSaveChangesInterceptor`. A database administrator running SQL directly can still bypass this; production database permissions are covered in Phase 12.
- Users are referenced by every record they create, so user accounts can only be deactivated, never deleted.

## Open items for later phases

- Phase 9: CORS for the frontend origin (if it is not same-origin), and the frontend refresh flow (one refresh at a time).
- Phase 12: forwarded-headers configuration behind a reverse proxy (so rate limiting sees the real client IP), production secrets, restricted `AllowedHosts`, and a cleanup job for expired refresh tokens.
