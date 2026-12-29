# Furniture Khata: frontend

React + TypeScript + Vite. **Phase 9 (foundation):** login, logout, protected pages and an API client that refreshes the login silently. **Phase 10 (customer khata):** the customer list, customer page with the ledger, add/edit/deactivate customer, and the sale (invoice) and payment forms. **Phase 11 (the rest of the daily work):** items and stock, the invoice and receipt lists with cancel / reverse for Admin, khata adjustments, and three reports with CSV download. There is no dashboard on purpose: after login you land on Customers / Khata.

## Screens

| Address | Screen | Staff | Admin only |
|---|---|---|---|
| `/login` | Login | | |
| `/customers` | **Home.** Customer list: search, status filter, sort, pages, total due / advance, "+ New customer" | yes | |
| `/customers/new` | Add a customer (optionally with an opening balance) | yes | |
| `/customers/:id` | One customer: details, billed / received / balance, the khata (ledger) with filters, Add sale, Record payment, Edit, links to this customer's invoices and receipts | yes | Deactivate / Activate, **Add adjustment**, **Reverse this entry** (opening balance or adjustment) |
| `/customers/:id/edit` | Change a customer's details | yes | |
| `/customers/:id/sale` | New invoice (item search, quantity, price, discount, estimated total) | yes | |
| `/customers/:id/payment` | Record a payment (mode, date, reference) | yes | |
| `/customers/:id/adjustment` | Change the khata balance with a reason (increase or decrease the due) | no | yes |
| `/items` | Item list: search, category, active/inactive, in/out of stock, sort, pages; stock figure per item | yes (no cost price) | cost price column |
| `/items/new`, `/items/:id/edit` | Add / change an item (code and "counts stock" are fixed once saved) | yes | cost price box |
| `/items/:id` | One item: price, stock, **Receive stock**, stock history with filters | yes | cost price, **Adjust stock**, Deactivate / Activate |
| `/items/categories` | Categories with item counts; add a category | yes | Rename, Deactivate / Activate |
| `/sales` | Invoice list: search, status, dates, sort, pages (also per customer) | yes | |
| `/sales/:id` | One invoice: lines, totals, Print | yes | **Cancel invoice** (with a reason) |
| `/payments` | Receipt list: search, status, payment mode, dates, sort, pages (also per customer) | yes | |
| `/payments/:id` | One receipt: amount, mode, the customer's balance now, Print | yes | **Reverse payment** (with a reason) |
| `/quotations` | Quotation list: search (number or party), dates, sort, pages | yes | |
| `/quotations/new`, `/quotations/:id/edit` | Item, size in inches (L × W × D), nangs, rate → Sq. Ft. and amount worked out live; terms | yes | |
| `/quotations/:id` | The quotation on the business letterhead (QUOTATION bar, To/Date, table, Grand Total, amount in words, terms, signatory), Print / Save as PDF | yes | |
| `/reports/outstanding` | Who owes money (or paid in advance): kind, search, minimum amount, sort, pages, totals | yes | CSV, Excel and PDF download |
| `/reports/sales` | Sales per day or month for a period (cancelled invoices shown separately) | yes | CSV, Excel and PDF download |
| `/reports/receipts` | Money received per day or month, split by payment mode (reversed payments shown separately) | yes | CSV, Excel and PDF download |
| `/settings` | Business details printed on quotations (name, owner, mobile, tagline, address, GSTIN). Opened from the ⚙ menu → "Business details" (not in the sidebar). | view only | **Edit** |
| `/platform` | **Super Admin only** ("Platform"): explains that businesses are managed through the API (`/api/v1/tenants`, Swagger); the app has no business-management screen. Business users get "Page not found"; the Super Admin sees no business screens. | no | no |

**⚙ menu (top right, `src/components/SettingsMenu.tsx`).** Replaces the old Log out button. It opens a small
panel with **Business details** (business users only; links to `/settings`), **Language** (English / ગુજરાતી /
हिन्दी) and **Log out**. It closes with Escape (focus goes back to ⚙), a click outside, or after choosing Business
details. The sidebar no longer has a Settings link.

**Languages (`src/i18n/`).** Every screen text is written in English in the code and passed through
`t('English text', { name })` from `useT()`; `translations.ts` maps that English text to `[Gujarati, Hindi]`. A
text without a translation simply shows in English. Shared pieces (`TextField`/`SelectField` labels, hints,
options and errors, `Notice`/`FormError` text, `Loading`/`LoadError`, `Pagination`) translate by themselves, so
pages pass English. Table cells use `{...cell('Date')}` (`useCellLabel`): `data-label` stays English (CSS and tests
use it), `data-title` is the translated label the phone layout shows. The language can also be chosen on the login
page. The choice is saved as `localStorage["furniture-khata-language"]` (`gu`/`hi`; removed for English) — a
display preference only. **Stays in English:** error messages that come from the server, CSV files, dates, and
the amount in words. The **printed quotation** (`/quotations/:id`) is always English too (`lang="en"`); only the
buttons around it follow the chosen language.

**Search box (header, `src/components/GlobalSearch.tsx`).** It searches customers, items, invoices, receipts and
quotations at once (`GET /api/v1/search`), from 2 letters, after a short pause. Results are grouped (at most 5 per
kind, plus an "All … matching" row that opens the list screen with that search). Keys: `/` jumps to the box, ↑/↓
move, Enter opens, Escape closes. Not shown to the Super Admin.

**Excel / PDF buttons (`src/components/ExportButtons.tsx`).** "Download: Excel | PDF" on one invoice, receipt
and quotation (everyone), and on the invoice, receipt and quotation lists and the three reports (**Admin only**;
the server refuses Staff with 403). Lists and reports send the screen's current filters without paging. The
files are made by the server, always in English, with the letterhead; they are fetched with the token
(`apiDownload`) and saved by the browser.

**Branding (OM INTERIOR).** The theme uses the logo's colours (`src/index.css` `:root`: teal `#23807D`, light teal
`#3DB3AE`, slate `#2E3B3B`, grey `#5F6B6B`). `public/brand/om-interior-logo.svg` is the original logo file
(unchanged) and is shown on the login and platform pages; `public/brand/om-interior-mark.svg` (= `public/favicon.svg`)
is its round mark, used as the favicon and in the header. A **business's own logo** (added by the Super Admin
through the API) is fetched once after login from `GET /api/v1/branding/logo` with the access token, kept only in
memory as a `blob:` URL (`src/branding/TenantLogoProvider.tsx`), and shown next to the business name in the header,
on the printed quotation letterhead and on printed invoices and receipts.

Sales, payments and adjustments can only be added for **active** customers (the form is replaced by a short explanation otherwise).

## Run it (development)

You need Node.js 22 or newer (this machine has v26) and the API running (see [../docs/SETUP.md](../docs/SETUP.md)).

```powershell
# Terminal 1: the API (https://localhost:7080)
dotnet run --project backend\Furniture.Api --launch-profile https

# Terminal 2: the frontend (http://localhost:5173)
cd frontend
npm install        # first time only
npm run dev
```

Open **http://localhost:5173** and log in with the Admin you created (`create-admin`, see SETUP.md):
type the **business code** (e.g. `main`), user name and password. The Super Admin leaves the business code
empty. A business can bookmark `http://localhost:5173/login?business=main` so the code is filled in
automatically; nothing is stored in the browser.

> Use **http://localhost:5173**, not `127.0.0.1` and not the API's port. The browser must see the app and the API as one site (see "Why a proxy" below).
> Use Edge, Chrome or Firefox. Safari does not store the secure login cookie on plain `http://localhost`.

If your API runs on another address, tell the dev server (this is NOT put into the browser code):

```powershell
$env:API_PROXY_TARGET = "http://localhost:5080"; npm run dev
```

## Commands

| Command | What it does |
|---|---|
| `npm run dev` | Dev server with hot reload at http://localhost:5173 |
| `npm test` | Runs all tests once (Vitest + Testing Library, against a fake server) |
| `npm run typecheck` | TypeScript strict check, no output files |
| `npm run lint` | oxlint (silent = no problems; it exits with an error code if there are any) |
| `npm run build` | Typecheck + production build into `dist/` |
| `npm run preview` | Serves the `dist/` build at http://localhost:4173 (with the same `/api` proxy) to test the production build |

## Why a proxy (and no CORS)

The refresh-token cookie is `SameSite=Strict`, so the browser only sends it when the page and the API are the **same site**. In development Vite serves the pages and forwards every `/api/...` request to the .NET API (`vite.config.ts`). The browser only ever talks to `localhost:5173`, so no CORS setup is needed and the cookie works. In production, one web server must do the same: serve these files and forward `/api` to the API (Phase 12).

`secure: false` in the proxy accepts the .NET development certificate. It is development-only.

## How login works here

```text
page opens ──► POST /api/v1/auth/refresh (X-CSRF: 1, cookie sent by the browser)
                 ├─ 200 → access token kept IN MEMORY, user is logged in (a reload does not log you out)
                 └─ 401 → show the login page
login form ──► POST /api/v1/auth/login → token in memory, cookie set by the server (HttpOnly)
every call ──► Authorization: Bearer <token>
                 └─ 401 (token expired) → ONE shared refresh → retry once → still 401? back to the login page
log out    ──► POST /api/v1/auth/logout (X-CSRF: 1), token dropped, back to the login page
```

Rules the code follows (and tests check):

- **The access token is only a JavaScript variable.** Never `localStorage` or `sessionStorage`, so a script injected into the page cannot read a saved token. The refresh cookie is `HttpOnly`; JavaScript cannot see it at all.
- **Only one refresh runs at a time** (also across browser tabs, using Web Locks). The server rotates the refresh token on every refresh and treats a second use of the old one as theft, which logs the user out everywhere. React's development double-render and several requests failing together would otherwise cause exactly that.
- **"Go back to the page I wanted" only accepts paths inside this app** (`safeRedirect.ts`), so a crafted login link cannot send someone to another website.
- **Hiding a page is not security.** `ProtectedRoute` only decides what the screen shows. The API checks the token on every request and enforces Admin/Staff roles itself.
- Error messages come from the API's standard error format. A wrong password shows the server's message, which is the same for every failure reason.

## Settings and secrets

Normally you need **no `.env` file**. The only setting the app can read is `VITE_API_BASE_URL` (see `.env.example`), and it is empty by default. Anything starting with `VITE_` is copied into the code every visitor downloads, so **never put a secret there**. `.env` files are git-ignored. The build was checked: the output contains no signing key, connection string, proxy address or password.

## Folder map

```text
frontend/
  index.html, vite.config.ts, tsconfig*.json, .oxlintrc.json, .env.example
  src/
    main.tsx            starts React: StrictMode > Router > AuthProvider > App
    App.tsx             the routes (everything except /login is protected)
    config.ts           the one public setting (API base URL)
    api/
      apiClient.ts      apiRequest(): token header, 401 -> shared refresh -> retry; apiDownload() for CSV files; refreshSession()
      authApi.ts        login(), logout()
      tokenStore.ts     the in-memory access token
      ApiError.ts       turns the API's error format (or a network failure) into one error type
      types.ts          shapes of the API responses
    auth/
      AuthProvider.tsx  who is logged in; restores the session on page open
      authContext.ts, useAuth.ts
      ProtectedRoute.tsx, safeRedirect.ts
    components/         AppLayout (top bar, nav, user, log out), FullPageMessage,
                        BalanceAmount (amount + the word Due / Advance / Settled), FormFields (labelled boxes),
                        Feedback (success notice, load error, loading, form error, "Are you sure?" panel),
                        ReasonPanel ("Are you sure?" that also asks WHY), CsvDownload (Admin-only download button),
                        DateRange (from / to boxes), CustomerFilterNote ("Showing only ... of Ramesh Kumar"),
                        Pagination, ItemPicker (search-as-you-type item chooser), CustomerGate
    hooks/              useApiData (load + loading/error/retry), useDebouncedValue, useFlashNotice,
                        useListParams (search / filters / sort / page kept in the address, shared by every list)
    lib/                money (₹ format, strict number reading), dates (Indian "today", 08 Dec 2026),
                        saleMath (invoice-line estimate in whole paise), requestId (UUID for retry safety),
                        paymentModes (UPI, Bank transfer, ... with their labels), saveFile (hands a download to the browser)
    pages/              LoginPage, NotFoundPage
    pages/customers/    CustomersPage, CustomerDetailPage, LedgerSection, CustomerFormPage,
                        SaleFormPage, PaymentFormPage, AdjustmentFormPage
    pages/items/        ItemsPage, ItemFormPage, ItemDetailPage, StockForms (receive / adjust), StockHistory, CategoriesPage
    pages/sales/        SalesPage (invoice list), SaleDetailPage (invoice + cancel)
    pages/payments/     PaymentsPage (receipt list), PaymentDetailPage (receipt + reverse)
    pages/reports/      ReportsLayout (tabs), OutstandingReport, SalesReport, ReceiptsReport
    test/               test setup, the fake server (fakeApi), sample API answers (fixtures), renderApp
```

## How the customer screens behave

- **The server is the source of truth.** The screens never work out a balance. The customer list, the balance on a customer's page and every running balance in the khata are copied from the API's answers. After a sale or payment is saved, the page opens the customer again and reads the new figures from the server.
- **Due, Advance, Settled are words, not just colours.** `BalanceAmount` always writes the amount without a sign plus the word: `₹9,000.00 Due`, `₹500.00 Advance`, `₹0.00 Settled`. Colour is only a help.
- **Invoice totals on the form are an estimate.** The form shows `quantity × price − discount` (calculated in whole paise, rounding like the server) so staff see roughly what will be charged. The saved invoice from the server is what counts. No tax is added.
- **A retry can never save the same invoice or payment twice.** Each invoice/payment gets a random `clientRequestId`. If the request fails (for example the connection drops) and the user presses the button again **without changing anything**, the same id is sent and the server returns the original instead of creating a second one. Changing anything gives a new id. (Only the most recent attempt is remembered.)
- **Search, filter, sort and page live in the address** (`/customers?search=ram&status=All&sort=balance&page=2`), so the browser's Back button returns to the same list. Typing in the search box waits 300 ms after the last key. Unknown values in the address fall back to the defaults.
- **Every dropdown is `components/Dropdown.tsx`** (`SelectField` uses it). It is a button that opens a list with its own search box inside: typing narrows the choices, with "3 of 8", ↑/↓, Enter and Esc. It follows the ARIA select-only combobox pattern. In tests use `chooseOption` / `readOptions` from `test/dropdown.ts` (not `user.selectOptions`).
- **List search bar** (`components/ListSearch.tsx`):
  - One plain search box that searches every field. There is no "Search by" dropdown: the owner removed it on 2026-12-29. The API still accepts `searchIn`, but the screens never send it.
  - While typing, up to 5 matches show under the box. ↑/↓ move, Enter or a click opens one, Escape closes. They come from the same list answer, so there is no extra request.
  - The filters sit in one bar with the search.
- **Menu in work order:**
  - Dashboard.
  - Sales: 1 Quotations → 2 Invoices → 3 Receipts.
  - Masters: Customers, Items, Categories.
  - Reports.
  - "+ New invoice" and "+ New receipt" first ask which customer (`/sales/new`, `/payments/new`).
  - Every inner page has a "←" back link.
- **The ledger opens on the newest page** (the server sends oldest first, 100 per page), and you can step back with "Older entries".
- **Sensitive actions ask first.** Deactivate customer shows an in-page "Are you sure?" panel and the server's reason if it refuses (for example the balance is not ₹0). Deactivate and Activate are shown to Admins only; the API enforces this too.
- **Someone else changed the customer?** Saving sends the `rowVersion` that was loaded. If the server answers `stale_data`, the form offers "Load the latest version". A phone number that another customer already has (`duplicate_phone`) is shown next to the phone box with a "Save anyway" tick.
- **Forms keep what you typed** when the server says no, and show the server's field messages next to the boxes they are about.

## How the Phase 11 screens behave

- **Staff and Admin see the same menu; the buttons differ.** An Admin additionally sees cost prices, Adjust stock, Deactivate / Activate, Cancel invoice, Reverse payment, Add adjustment, Reverse this entry and the CSV downloads. Staff see a short note ("Only an Admin can cancel an invoice."). **Hiding a button is not security**: the server checks the role on every request (a Staff request for an Admin action gets 403), and the server never sends the cost price to Staff.
- **Nothing important is decided in the browser.** Stock, balances, invoice totals, report figures, "who may reverse this" (`canReverse`) and every business rule come from the API; the screens only show them and relay the server's refusal text. The few checks done before sending (an amount above 0, a reason of 5+ characters, "from" not after "to") only save a round trip; the server checks them again.
- **Cancel invoice, Reverse payment and Reverse ledger entry all ask for a reason** (`ReasonPanel`), explain what will happen ("the invoice stays on record as Cancelled; the khata gets an equal credit; stock goes back"), and nothing is deleted. If someone else already did it (`409`), the screen says so and shows the record as it is now.
- **Stock only changes through a recorded movement.** The item screen has no "stock" box: a new item gets an opening stock once, later changes are Receive stock (Staff and Admin) or Adjust stock with a reason (Admin). The stock history under the item lists every movement with the stock after it and links a sale's movement to its invoice. A service (an item that does not count stock) has no stock buttons and no history.
- **The khata links to the documents.** A sale row links to the invoice and a payment row to the receipt (the API sends `saleId` / `paymentId`); the customer page has "Invoices" and "Receipts" buttons that open the lists for that customer only.
- **Lists work like the customer list**: search (300 ms pause), filters, sort and page live in the address; unknown values fall back to the defaults; a "from" date after the "to" date is explained and not sent to the server.
- **Reports**: with no dates chosen the server uses "the 1st of this month until today" and the screen says which dates it used. Cancelled invoices and reversed payments are never counted as sales or receipts; they are shown on a separate line.
- **CSV download is Admin-only** (the server also limits it to 20,000 rows and writes each download to the audit log). A browser link cannot send the login token, so `apiDownload()` fetches the file with the token and `saveFile()` hands it to the browser; a refused download (too many rows, not allowed, too many requests) shows the server's message.
- **Print** (invoice and receipt pages) uses the browser's print dialog; navigation and buttons are hidden in the printout.
- **Phones and tablets.** Every list and report table becomes one labelled card per row at 640px and below (the khata already at 900px, because it is the widest table: six columns plus tags and links), so the price, the stock and the balance are never hidden off to the side. A table gets this by having the class `card-table` and a `data-label` on each cell; a cell with several parts (a tag, a link, a note) puts them in one `<div className="cell-value">`. Form fields are at least 44px tall with 16px text so phones do not zoom in.
- **A reload can show the login page** if the server's refresh limit (30 per minute per IP) is used up; waiting a minute and reloading restores the session. See `docs/SECURITY.md`.

Not included (not in the plan for this phase): a screen to manage staff accounts (users are still created with the `create-admin` command and the API), shop settings (name, address, invoice header), editing a saved invoice (an invoice cannot be edited by design: cancel it and make a new one), and deleting anything (nothing is ever deleted).

## Adding a screen later

1. Add a page in `src/pages/` and a `<Route>` inside the protected group in `src/App.tsx`.
2. Add a link in `src/components/AppLayout.tsx`.
3. Call the API with `apiRequest<T>('/api/v1/...')`. Do not call `fetch` directly (it would miss the token and the refresh logic).
4. Write screen texts in English inside `t('...')` (`const t = useT()`) and add their Gujarati and Hindi to `src/i18n/translations.ts` (before `// @@end`). A duplicate English key is a type error.
