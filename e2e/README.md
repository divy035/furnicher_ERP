# End-to-end tests (Phase 12)

A real browser (Microsoft Edge, driven by Playwright) uses the finished program the way a shop user would, against a real **production-mode** server over HTTPS and a **throw-away** database. This is different from the unit/integration tests in `backend\Furniture.Tests` and `frontend\src`, which test small pieces.

## Run everything

```powershell
& "C:\Furnicher ERP\run-e2e.ps1"
```

It takes a few minutes. It never asks you anything and it cleans up after itself (even when a test fails). The last line is `RESULT: ALL PASSED` or a list of what failed.

Useful options:

```powershell
& "C:\Furnicher ERP\run-e2e.ps1" -Spec 03                              # only tests\03-*.spec.ts
& "C:\Furnicher ERP\run-e2e.ps1" -Grep "concurrent"                    # only tests with these words in the title
& "C:\Furnicher ERP\run-e2e.ps1" -ReuseRelease "D:\path\to\release"    # skip the build, use a release you already made
```

**What the script does for you:** builds a release (`publish-release.ps1`), creates the database `FurnitureBusiness_E2E` with the real `migrate` command, creates the first admin with the real `create-admin` command (random password, never shown or saved), checks that the server **refuses to start** with unsafe settings, starts the server in Production mode on `https://localhost:7443` with a throw-away self-signed certificate, runs the tests, takes a backup and restores it into `FurnitureBusiness_E2E_Restored`, checks the server log, then stops the server and drops both databases.

It only ever creates or drops `FurnitureBusiness_E2E` and `FurnitureBusiness_E2E_Restored`. It never touches `FurnitureBusiness_Dev` or any other database. The certificate and passwords exist only in a temporary folder and in environment variables of that one run.

**Needs:** Node.js, Microsoft Edge, .NET SDK and SQL Server LocalDB. The first time, the script installs the test tools itself (`npm ci` inside `e2e\`, exact locked versions). Ports 7443 and 7480 must be free.

## What is checked

| File | What it proves |
|---|---|
| `01-production-surface` | HTTP goes to HTTPS; the web app opens without login and with a strict Content-Security-Policy (no violation in the browser); asset caching; deep links; API answers are never cached and never the web page; health is Healthy; the refresh cookie is `HttpOnly; Secure; SameSite=Strict`; nothing sensitive in browser storage; no CORS permission; no Swagger; safe errors (no stack trace, no file paths); a wrong website name is refused |
| `02-auth-and-permissions` | One plain message for wrong password/unknown user; lockout after 5 failures; login, reload, logout; a used refresh cookie cannot be reused; tampered/unsigned/garbage tokens refused; password change and deactivation end the session at once; nobody can lock the business out; Staff do not see Admin buttons **and** the server answers 403 to every Admin-only call; weak passwords refused |
| `03-business-flow` | The whole shop story through the screens: category, stock item, service item, customer with an old balance, two invoices and a UPI payment (balance and stock exact), the khata on screen equals the API row by row, cancel/reverse/adjust without deleting anything, ledger has no edit/delete, reports and CSV equal the API, India business dates |
| `04-validation-and-errors` | Every refusal is a clean 4xx `problem+json` that leaks nothing (also for malformed JSON); field names and sentences; double click / retry safe (`clientRequestId`); edit conflict gives 409; inactive customer/item refused; wrong content type and oversized body; SQL/HTML text treated as text; empty forms refused on screen; selling more than the stock; friendly screens for unknown pages and records |
| `05-concurrency` | 25 invoices and 25 receipts created at the same moment get 25 different, gap-free numbers; invoices and receipts racing on one customer keep the running balance consistent; 10 identical requests create exactly one record; 12 buyers for 5 pieces: exactly 5 succeed and stock never goes negative; double cancel / double reverse: one wins, one is refused |
| `06-layout-and-devices` | Phone (375 px), tablet (768 px) and desktop (1280 px): no sideways scrolling (also on the quotation screens), buttons large enough to tap, the ERP-style menu (Dashboard, Sales flow, Masters, Reports) reachable |
| `07-quotation-invoice` | A quotation typed in on the screen (₹58,145 worked out by hand), then **Make invoice**: a new customer filled in from the quotation, billed as a no-stock work item; same lines and total, into the khata, no stock moved; the invoiced quotation cannot be edited or invoiced twice (409 `already_invoiced`); cancelling the invoice frees it |

The app's dropdowns are not `<select>` elements, so tests pick a choice with `choose(page, label, option)` from `tests/support.ts` (not `selectOption`), and the invoice form's item picker with `pickItem(...)`. After login a business user lands on the **Dashboard**.
| `09-rate-limit` | Run with the real default limits: the 11th login in a minute gives 429 with `Retry-After` and an explanation; sensitive calls limited to 30 a minute; the rest of the site keeps working |
| Backup / restore (in `run-e2e.ps1`) | Backup verified (`CHECKSUM`, `RESTORE VERIFYONLY`); restored into a new database; every table has the same row count and row checksums; the restored database starts, the admin logs in, and the API shows the same data |
| Server log (in `run-e2e.ps1`) | No `fail:`/`crit:` lines; no password, signing key, certificate password, JWT or refresh cookie in the log |

(Numbers 07 and 08 are intentionally unused. The rate-limit file is `09` because it needs the server restarted with different settings.)

## Why some limits are raised and one project is separate

Almost every test logs in, so the normal limits (10 logins/min, 30 sensitive calls/min per address) would block the test run itself. The main run therefore starts the server with very high limits; **only** that run does. The `rate-limit` project then restarts the server with the real defaults to prove the limits work. Production never has the raised limits: they are only environment variables set by this script.

## If a test fails

- Read the message. The tests describe what a shop owner would expect, so the failure text says what went wrong in plain words.
- `e2e\test-results\` (ignored by Git) holds screenshots, videos and traces of failed tests. Open a trace with `npx playwright show-trace <trace.zip>` inside `e2e\`.
- Run only that file with `-Spec`, so you do not wait for everything.
- Do not "fix" a test by making it weaker. First decide: is the program wrong, or was the test's expectation wrong? Phase 12 found one real program bug this way (malformed JSON error messages leaked internal type names; fixed and covered by backend tests).

## Things these tests cannot show

They run on one computer with a throw-away certificate and LocalDB. They do not prove a real certificate/domain, real SQL Server, other browsers, real printing, Excel, or how the program behaves under many days of real use. See [../docs/DEPLOYMENT.md](../docs/DEPLOYMENT.md), section 11.
