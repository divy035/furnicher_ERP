# API reference

Base path: `/api/v1`. Interactive documentation: `/swagger` (Development only).

## Authentication

1. `POST /api/v1/auth/login` with `{ "userName": "...", "password": "..." }`.
2. Send the returned `accessToken` on every request: `Authorization: Bearer <accessToken>`.
   In Swagger: click **Authorize** and paste the token.
3. The access token lasts 15 minutes. Call `POST /api/v1/auth/refresh` with the header `X-CSRF: 1` to get a new one. The refresh cookie is sent by the browser automatically.

Every endpoint requires login **unless marked Anonymous** below. Anonymous calls to any other URL, including ones that don't exist, get `401`.

## Error format

Every error response uses the standard **problem details** format (`Content-Type: application/problem+json`):

```json
{
  "type": "https://tools.ietf.org/html/rfc9110#section-15.5.1",
  "title": "One or more validation errors occurred.",
  "status": 400,
  "errors": { "password": ["Password must contain a digit (0-9)."] },
  "traceId": "0HN..."
}
```

| Status | Meaning |
|---|---|
| 400 | Invalid input (`errors` lists each field) or a business rule was broken |
| 401 | Not logged in, token expired or invalid, or login failed |
| 403 | Logged in, but your role is not allowed to do this |
| 404 | Record not found |
| 409 | Conflict, e.g. user name already taken |
| 429 | Too many requests; wait a minute (`Retry-After` header) |
| 500 | Unexpected error. Give the `traceId` to the administrator. |

Stack traces, SQL and other internal details are never returned.

**`code` (optional).** A few 409 conflicts also carry a short machine-readable `code`, so a screen can react without reading the message text (the `detail` wording may change; the `code` will not):

```json
{ "title": "Conflict", "status": 409, "detail": "Another customer already uses this phone number.", "code": "duplicate_phone", "traceId": "0HN..." }
```

| `code` | Status | Where | Meaning and what the client does |
|---|---|---|---|
| `duplicate_phone` | 409 | `POST /customers`, `PUT /customers/{id}` | Another customer already has this phone number. Ask the user; to save anyway, send the same request with `allowDuplicatePhone: true`. |
| `stale_data` | 409 | `PUT /customers/{id}`, `PUT /items/{id}` | The record was changed by someone else since it was loaded (`rowVersion` is out of date). Load the record again and let the user redo the change. |

Every other error has no `code`.

## Endpoints

### Health

| Method | Route | Access | Description |
|---|---|---|---|
| GET | `/api/v1/health` | Anonymous | API and database health. 200 Healthy / 503 Unhealthy. Only the overall status is returned. |

### Auth (`/api/v1/auth`)

| Method | Route | Access | Body | Success | Notes |
|---|---|---|---|---|---|
| POST | `/login` | Anonymous, 10/min per IP | `LoginRequest { userName, password }` | 200 `LoginResponse { accessToken, accessTokenExpiresAtUtc, user }` + refresh cookie | 401 with the same message for every failure. 5 wrong passwords lock the account for 15 min. |
| POST | `/refresh` | Anonymous + refresh cookie, header `X-CSRF: 1` | – | 200 `LoginResponse` + new cookie | 401 → log in again. 400 if the header is missing. |
| POST | `/logout` | Anonymous, header `X-CSRF: 1` | – | 204 | Revokes the refresh token and clears the cookie |
| GET | `/me` | Staff or Admin | – | 200 `UserSummary { id, userName, fullName, roles }` | |
| POST | `/change-password` | Staff or Admin | `{ currentPassword, newPassword }` | 204 | Signs out all of your sessions |

There is **no** registration endpoint.

### Users (`/api/v1/users`) — Admin only

| Method | Route | Body | Success | Errors |
|---|---|---|---|---|
| GET | `/` | – | 200 `UserResponse[]` | |
| GET | `/{id}` | – | 200 `UserResponse` | 404 |
| POST | `/` | `{ userName, fullName, email?, password, role }` (role: `Admin` or `Staff`) | 201 `UserResponse` | 400, 409 duplicate user name |
| PUT | `/{id}` | `{ fullName, email?, role }` | 200 `UserResponse` | 400 (e.g. demoting the last Admin), 404 |
| POST | `/{id}/deactivate` | – | 200 `UserResponse` | 400 (yourself or the last active Admin), 404 |
| POST | `/{id}/activate` | – | 200 `UserResponse` | 404 |
| POST | `/{id}/reset-password` | `{ newPassword }` | 204 | 400 weak password, 404 |

`UserResponse = { id, userName, fullName, email, role, isActive, isLockedOut, createdAtUtc }`. It never includes a password hash.

Password rules: 10–128 characters, at least one uppercase letter, one lowercase letter, one digit, and 4 different characters.

### Customers (`/api/v1/customers`)

Staff or Admin, except where it says **Admin**. Enum values are sent and received as text, for example `"Due"`.

| Method | Route | Body / query | Success | Errors |
|---|---|---|---|---|
| GET | `/` | Query: `search`, `status` (`Active` default, `Inactive`, `All`), `sortBy` (`Name` default, `Code`, `CreatedAt`, `Balance`), `sortDirection` (`Asc`/`Desc`), `page` (1+), `pageSize` (1–100, default 20) | 200 `PagedResult<CustomerListItem>` | 400 invalid parameter |
| GET | `/{id}` | – | 200 `CustomerResponse` | 404 |
| POST | `/` | `{ name, phone, email?, address?, notes?, openingBalance?, allowDuplicatePhone? }` | 201 `CustomerResponse` | 400, 409 phone already used |
| PUT | `/{id}` | `{ name, phone, email?, address?, notes?, rowVersion, allowDuplicatePhone? }` | 200 `CustomerResponse` | 400, 404, 409 changed by someone else / phone used |
| POST | `/{id}/opening-balance` | `OpeningBalanceRequest` | 201 `CustomerResponse` | 400 (invalid, inactive customer, dated after first transaction), 404, 409 already recorded |
| POST | `/{id}/deactivate` | – (**Admin**) | 200 `CustomerResponse` | 400 balance is not ₹0, 404 |
| POST | `/{id}/activate` | – (**Admin**) | 200 `CustomerResponse` | 404 |

There is no DELETE. Customers are deactivated, never deleted.

- `search` matches part of the name, the code or the phone. Spaces in a phone number are ignored, and so is case.
- **`searchIn` (all five lists: customers, items, sales, payments, quotations).** It narrows `search` to one field. It is optional, defaults to `All` (every field above), and is ignored when `search` is empty. An unknown value returns 400.
  - Customers: `All`, `Name`, `Code`, `Phone`.
  - Items: `All`, `Name`, `Code`, `Category`.
  - Sales and payments: `All`, `Number`, `CustomerName`, `CustomerCode`, `Phone`. For payments, `Number` also matches the cheque/UPI reference.
  - Quotations: `All`, `Number`, `Party`, `Address`.
  - A phone search with no digits matches nothing.
  - The list Excel/PDF exports take the same `searchIn`, and the Excel file notes it, e.g. `Search: "ram" (in Customer name)`.
- `OpeningBalanceRequest = { amount, type: "Due" | "Advance", asOfDate: "yyyy-MM-dd", note? }`.
  - `amount` is greater than 0, has at most 2 decimals, and is at most ₹99,99,99,999.99.
  - `asOfDate` can't be in the future (Indian time).
  - Each customer can have one opening balance, saved as ledger entry `OB-<code>`.
- `CustomerListItem = { id, code, name, phone, isActive, totalCharged, totalReceived, balance, balanceStatus }`.
- `CustomerResponse = { id, code, name, phone, email, address, notes, isActive, balance: { totalCharged, totalReceived, balance, status }, openingBalance, createdAtUtc, updatedAtUtc, rowVersion }`.
- `balance > 0` with status `Due` means the customer owes money. `balance < 0` with status `Advance` means they paid in advance. `Settled` means ₹0.
- `PagedResult = { items, page, pageSize, totalCount, totalPages }`.
- `rowVersion`: send back the value from the last GET when updating. If someone else saved in between, you get 409; reload and try again.
- Phone formats accepted: `98765 43210`, `+91 98765 43210`, `011 2345 6789`, `+44 20 7946 0958`. They are stored without spaces, for example `9876543210`.
- `totalCharged` and `totalReceived` leave out entries that were reversed, and the reversal entries themselves. `balance` always equals `totalCharged − totalReceived`.

### Customer khata / ledger (`/api/v1/customers/{customerId}`)

| Method | Route | Access | Body / query | Success | Errors |
|---|---|---|---|---|---|
| GET | `/ledger` | Staff or Admin | Query: `from`, `to` (yyyy-MM-dd), `types` (repeat it), `page`, `pageSize` (1–500, default 100) | 200 `CustomerLedgerResponse` | 400, 404 |
| GET | `/balance` | Staff or Admin | Query: `asOf` (optional) | 200 `{ customerId, code, asOf, summary }` | 404 |
| POST | `/ledger/adjustments` | **Admin** | `{ direction: "IncreaseDue" or "DecreaseDue", amount, entryDate, reason }` | 201 `LedgerEntryResponse` (reference `ADJ-000001`) | 400 (invalid, inactive customer), 404 |
| POST | `/ledger/{entryId}/reverse` | **Admin** | `{ reason, reversalDate? }` | 201 `LedgerEntryResponse` (the reversal entry) | 400 (no reason, sale/payment entry, reversal entry, date before original, inactive customer), 404, 409 already reversed |

Ledger entries are never edited or deleted, and there is no PUT or DELETE for them. To correct a mistake, add an adjustment, or reverse the entry and enter it again correctly. Both need a reason, and both are written to the audit log.

- `CustomerLedgerResponse = { customer, summary, period, entries }`.
  - `period = { from, to, broughtForward, totalDebit, totalCredit, closingBalance, closingStatus }`.
  - `broughtForward` is the balance before `from`.
  - `totalDebit` and `totalCredit` add up the rows shown, after the type filter.
- `LedgerEntryResponse = { id, entryNumber, entryDate, entryType, referenceNumber, description, debit, credit, balance, balanceStatus, reason, reversesEntryId, reversedByEntryId, canReverse, createdAtUtc, createdBy, saleId, paymentId }`.
  - `balance` is the customer's true balance right after that entry, even when some rows are filtered out.
  - `saleId` / `paymentId` (added in Phase 11) are the invoice / receipt the row belongs to, or `null`. A sale or payment row points to its own invoice or receipt, and so do the cancellation and reversal rows, so a screen can link every such row to `GET /api/v1/sales/{id}` or `GET /api/v1/payments/{id}`. Opening balances and adjustments have neither.
- Entry types:
  - `OpeningBalance`
  - `Sale` (debit)
  - `Payment` (credit)
  - `SaleCancellation` (credit)
  - `PaymentReversal` (debit)
  - `Adjustment` (debit or credit)
- Order: by `entryDate`, then `entryNumber`.
- Reversals:
  - Only opening balances and adjustments can be reversed from the ledger. Sales are reversed by cancelling the invoice, and payments by reversing the payment (Phases 6–7).
  - A reversal entry cannot itself be reversed.

### Items (`/api/v1/items`)

| Method | Route | Access | Body / query | Success | Errors |
|---|---|---|---|---|---|
| GET | `/` | Staff or Admin | Query: `search` (code, name, category), `categoryId`, `status` (Active default, Inactive, All), `stock` (All, InStock, OutOfStock, NotTracked = only items that keep no stock), `sortBy` (Name, Code, Price, Stock), `sortDirection`, `page`, `pageSize` (1–100, default 20) | 200 `PagedResult<ItemListItem>` | 400 |
| GET | `/{id}` | Staff or Admin | | 200 `ItemResponse` | 404 |
| POST | `/` | Staff or Admin | `{ code, name, categoryId?, description?, unit, sellingPrice, costPrice?, tracksStock, openingStock }` | 201 `ItemResponse` | 400, 403 (Staff set a cost price), 409 (code already used) |
| PUT | `/{id}` | Staff or Admin | `{ name, categoryId?, description?, unit, sellingPrice, costPrice?, rowVersion }` | 200 `ItemResponse` | 400, 403, 404, 409 |
| POST | `/{id}/deactivate`, `/{id}/activate` | **Admin** | | 200 `ItemResponse` | 404 |
| POST | `/{id}/stock/receive` | Staff or Admin | `{ quantity, date?, note? }` | 201 `StockChangeResponse` | 400, 404 |
| POST | `/{id}/stock/adjust` | **Admin** | `{ direction: "Increase" or "Decrease", quantity, date?, reason }` | 201 `StockChangeResponse` | 400 (reason, service item, not enough stock), 404 |
| GET | `/{id}/stock/movements` | Staff or Admin | Query: `from`, `to`, `types` (repeat it), `page`, `pageSize` (1–500) | 200 `StockHistoryResponse` | 400, 404 |

- The item `code` (SKU) is cleaned up (trimmed, capitals, spaces become `-`) and must be unique. It cannot be changed later.
- `unit` is lower-cased, for example `pcs`, `sq ft`, `kg`. `sellingPrice` must be above 0. Prices have 2 decimals; quantities have up to 3.
- **Stock is never typed into an item.** `currentStock` changes only through stock movements: `OpeningStock` (when the item is created), `StockIn` (receive), `Adjustment` (Admin, reason required). Phase 6 sales will add `Sale` movements.
- `tracksStock: false` is for services such as delivery or assembly. They can never hold stock.
- Stock cannot go below zero unless "Allow negative stock" is switched on in Settings. Two people changing the same stock at once is safe.
- **Cost price is Admin only.** For Staff, `costPrice` is `null` in every response, and trying to set it returns 403. A Staff edit leaves the existing cost price unchanged.
- Items are never deleted. Admins deactivate them; the history stays.
- `StockHistoryResponse = { item, movements }`. Each movement has `quantity` (+ in, − out) and `stockAfter`, the true stock after it.

### Sales / invoices (`/api/v1/sales`)

| Method | Route | Access | Body / query | Success | Errors |
|---|---|---|---|---|---|
| GET | `/` | Staff or Admin | Query: `search` (invoice number, customer name, code or phone), `customerId`, `status` (All default, Active, Cancelled), `from`, `to` (invoice date), `sortBy` (InvoiceDate, InvoiceNumber, Total, Customer), `sortDirection` (Desc default), `page`, `pageSize` (1–100, default 20) | 200 `PagedResult<SaleListItem>` | 400 |
| GET | `/{id}` | Staff or Admin | | 200 `SaleResponse` | 404 |
| POST | `/` | Staff or Admin | `{ customerId, invoiceDate?, lines: [{ itemId, quantity, unitPrice?, discountAmount }], notes?, clientRequestId? }` | 201 `SaleResponse`, or 200 with the original invoice when `clientRequestId` was already used | 400, 409 (same `clientRequestId` for a different invoice) |
| POST | `/{id}/cancel` | **Admin** | `{ reason, cancellationDate? }` | 200 `SaleResponse` | 400, 404, 409 (already cancelled) |

There is no PUT or DELETE. To fix a wrong invoice, cancel it and create a new one.

- **The server calculates every total.** Totals sent by the client are ignored.
  - Line amount = `round(quantity × unitPrice)`, rounded half away from zero to paise.
  - Line total = amount − `discountAmount`.
  - Invoice total = the sum of the line totals. Tax is 0 (off).
  - `unitPrice` is optional and defaults to the item's selling price. Any price change from the list price is written to the audit log.
  - The invoice total must be above ₹0. An invoice can have at most 50 lines, and the total cannot be more than ₹99,99,99,999.99.
- **One transaction.** Creating an invoice saves these together, or none of them:
  - the invoice and its lines;
  - one `Sale` ledger debit for the customer;
  - one `Sale` stock movement for each stock item (services have none);
  - the audit record.

  If any line cannot be filled (for example not enough stock), nothing is saved and the invoice number is not used up.
- **Invoice numbers** are `INV-000001`, `INV-000002`, … with no gaps and no duplicates.
- **Retries are safe.** Send a new GUID as `clientRequestId` with each invoice. If the same request arrives again, even at the same moment, you get the original invoice back (HTTP 200) and nothing new is created. The database enforces this with a unique index.
- **Cancelling** (Admin, reason required):
  - marks the invoice `Cancelled` and keeps it;
  - adds an equal and opposite `SaleCancellation` ledger credit, and puts the stock back with `SaleCancellation` movements;
  - each of these happens once only, even if two admins click at the same moment (the second gets 409).

  A customer must be active to create or cancel an invoice.
- `SaleResponse = { id, invoiceNumber, invoiceDate, customer, status, lines, subTotal, discountTotal, taxTotal, grandTotal, notes, cancelledAtUtc, cancelledBy, cancellationReason, cancellationDate, createdAtUtc, createdBy }`.
- Each line has the item name and unit copied at the time of sale, so renaming an item later does not change old invoices.
- Validation errors for lines are keyed like `lines[0].quantity` and `lines[1].discountAmount`.

### Payments (`/api/v1/payments`)

| Method | Route | Access | Body / query | Success | Errors |
|---|---|---|---|---|---|
| GET | `/` | Staff or Admin | Query: `search` (receipt number, reference, customer name, code or phone), `customerId`, `status` (All default, Active, Reversed), `mode`, `from`, `to` (payment date), `sortBy` (PaymentDate, ReceiptNumber, Amount, Customer), `sortDirection` (Desc default), `page`, `pageSize` (1–100, default 20) | 200 `PagedResult<PaymentListItem>` | 400 |
| GET | `/{id}` | Staff or Admin | | 200 `PaymentResponse` | 404 |
| POST | `/` | Staff or Admin | `{ customerId, amount, mode, paymentDate?, referenceNumber?, notes?, clientRequestId? }` | 201 `PaymentResponse`, or 200 with the original payment when `clientRequestId` was already used | 400, 409 (same `clientRequestId` for a different payment) |
| POST | `/{id}/reverse` | **Admin** | `{ reason, reversalDate? }` | 200 `PaymentResponse` | 400, 404, 409 (already reversed) |

There is no PUT or DELETE. To fix a wrong payment, reverse it and record the correct one.

- `mode`: `Cash`, `BankTransfer`, `Upi`, `Cheque`, `Card` or `Other`. For `Cheque`, `referenceNumber` (the cheque number) is required.
- **A payment is applied to the customer's whole khata**, not to one invoice. A part payment is fine: enter the amount actually received.
- **One transaction.** Recording a payment saves the payment, one `Payment` ledger credit and the audit record together, or none of them. Receipt numbers are `RCPT-000001`, `RCPT-000002`, …, with no gaps and no duplicates.
- **Advance payments:** when "Allow advance payments" is on in Settings (the default), a payment larger than the amount due is accepted and the extra shows as an advance (negative balance, status `Advance`). When it is off, such a payment is rejected with 400. Payments are recorded one at a time, so two simultaneous receipts cannot together overpay.
- **Retries are safe.** Send a new GUID as `clientRequestId` with each payment. If the same request arrives again, even at the same moment, you get the original payment back (HTTP 200) and nothing new is recorded. The database enforces this with a unique index.
- **Reversing** (Admin, reason required):
  - marks the payment `Reversed` and keeps it in the list;
  - adds an equal and opposite `PaymentReversal` ledger debit, so the due amount comes back;
  - happens once only, even if two admins click at the same moment (the second gets 409).

  A customer must be active to record or reverse a payment.
- `PaymentResponse = { id, receiptNumber, paymentDate, customer, amount, mode, referenceNumber, notes, status, reversedAtUtc, reversedBy, reversalReason, reversalDate, customerBalance, createdAtUtc, createdBy }`.
  - `customerBalance` is the customer's balance right now (`{ totalCharged, totalReceived, balance, status }`), so a receipt can show what is still due.
- A payment entry cannot be reversed from the ledger endpoint. Use `POST /payments/{id}/reverse`, so the receipt is marked reversed too.

### Reports (`/api/v1/reports`)

Read-only. Every figure is calculated from the same data as the khata, so a report can never disagree with a customer's ledger.

| Method | Route | Access | Query | Success | Errors |
|---|---|---|---|---|---|
| GET | `/outstanding` | Staff or Admin | `type` (`Due` default, `Advance`, `All`), `search` (name, code or phone), `minAmount`, `sortBy` (`Balance` default, `Name`, `Code`, `LastPayment`), `sortDirection` (`Desc` default), `page`, `pageSize` (1–100, default 20) | 200 `OutstandingReportResponse` | 400 |
| GET | `/sales` | Staff or Admin | `from`, `to` (invoice dates, `yyyy-MM-dd`), `groupBy` (`Day` default, `Month`), `customerId` | 200 `SalesReportResponse` | 400 |
| GET | `/receipts` | Staff or Admin | `from`, `to` (payment dates), `groupBy` (`Day`, `Month`), `customerId`, `mode` | 200 `ReceiptsReportResponse` | 400 |
| GET | `/outstanding.csv` | **Admin** | same filters as `/outstanding`, no paging | 200 CSV file | 400 (more than 20,000 rows), 403 |
| GET | `/sales.csv` | **Admin** | same as `/sales` (one row per invoice) | 200 CSV file | 400, 403 |
| GET | `/receipts.csv` | **Admin** | same as `/receipts` (one row per payment) | 200 CSV file | 400, 403 |

- **Outstanding:** `{ summary: { customerCount, totalDue, totalAdvance, netBalance }, customers: PagedResult<{ customerId, code, name, phone, isActive, balance, status, amount, lastSaleDate, lastPaymentDate }> }`.
  - `balance` is signed (positive = the customer owes, negative = advance); `amount` is the same number without the sign, to show next to `status`.
  - The `summary` covers **every** customer that matches the filters, not only the current page.
- **Sales:** `{ from, to, groupBy, summary: { invoiceCount, subTotal, discountTotal, grandTotal, cancelledInvoiceCount, cancelledTotal }, rows: [{ period, label, invoiceCount, subTotal, discountTotal, grandTotal }] }`. Only active invoices are in the totals; cancelled invoices are counted separately.
- **Receipts:** `{ from, to, groupBy, summary: { paymentCount, totalReceived, reversedPaymentCount, reversedTotal, byMode: [{ mode, paymentCount, amount }] }, rows: [{ period, label, paymentCount, amount }] }`. Only active payments are in the totals; reversed payments are counted separately.
- **Dates:** default range is the 1st of the current month until today (India time). `from` must not be after `to`, and the range is at most 3,660 days (about 10 years). Days with no activity are not listed. With `groupBy=Month`, `period` is the 1st of the month and `label` looks like `2026-04`.
- **CSV files** open directly in Excel (UTF-8 with a byte-order mark, so ₹ and Hindi names show correctly). Money has 2 decimal places. A text cell that starts with `=`, `+`, `-` or `@` gets a leading `'`, so a customer named `=cmd|...` cannot run a formula when the file is opened in Excel.
  - CSV downloads are **Admin only**, rate-limited like other sensitive endpoints (30 per minute per IP), capped at 20,000 rows, and each download is written to the audit log (`Report.Exported`: who downloaded it, which report, the filters used and the row count; the file itself is not stored).

### Quotation → invoice

| Method | Route | Access | Body | Success | Errors |
|---|---|---|---|---|---|
| POST | `/api/v1/quotations/{id}/invoice` | Staff or Admin | `{ customerId, itemId, invoiceDate? }` | 201 `SaleResponse` (Location `/api/v1/sales/{id}`) | 400, 404, 409 |

- **What it does:**
  - **Same lines, same total.** Each quotation line becomes one invoice line: quantity 1, price = the line's amount. The line text is the description with its size, e.g. `Glass Division — 14.5×39 in, 8 nangs, 31.42 sq.ft @ ₹300.00`.
  - Every line uses `itemId`. This must be an **active item that keeps no stock**, such as "Furniture work"; list them with `GET /items?stock=NotTracked`. So stock never changes.
  - In one transaction it saves the invoice (`notes`: `From quotation QT-… dated dd-MM-yyyy.`, `quotation: { id, quotationNumber }`), the customer's khata debit, and the audit records `Sale.Created` and `Quotation.Invoiced`.
- **Rules:**
  - A quotation has at most **one active invoice**, enforced by the unique filtered index `IX_Sales_QuotationId_Active`. Even two clicks at the same moment make one invoice.
  - While it has one, `POST …/invoice` and `PUT /quotations/{id}` answer **409** with `code: "already_invoiced"`.
  - Once that invoice is cancelled, the quotation can be edited and invoiced again.
  - If the quotation is edited while the invoice is being made, nothing is saved: **409** with `code: "stale_data"`.
- **Errors:**
  - **400:** missing `customerId`/`itemId`; an unknown or inactive customer; an item that is unknown, inactive or keeps stock; a date in the future.
  - **404:** the quotation is not found.
- **Read side:**
  - `QuotationResponse.invoice` is `{ id, invoiceNumber }` or null.
  - `QuotationListItem.invoiceNumber` is the invoice number or null.
  - `SaleResponse.quotation` is `{ id, quotationNumber }` or null.

### Excel and PDF downloads

The ending of the route picks the format: `.xlsx` (Excel) or `.pdf`. Any other ending (for example `.csv` on a document, `.docx`, `.exe`) does not match a route and returns 404. Files are **always in English** and carry the business letterhead (name, owner, mobile, address and logo from Business details). The answer is a file attachment with `Cache-Control: no-store`. All routes are rate-limited like the CSV downloads (30 per minute per IP).

| Method | Route | Access | Query | Success | Errors |
|---|---|---|---|---|---|
| GET | `/api/v1/sales/{id}/export.{xlsx\|pdf}` | Staff or Admin | – | 200 file (one invoice) | 404 |
| GET | `/api/v1/payments/{id}/export.{xlsx\|pdf}` | Staff or Admin | – | 200 file (one receipt) | 404 |
| GET | `/api/v1/quotations/{id}/export.{xlsx\|pdf}` | Staff or Admin | – | 200 file (one quotation) | 404 |
| GET | `/api/v1/sales/export.{xlsx\|pdf}` | **Admin** | same filters as `GET /sales`, no paging | 200 file (every matching invoice) | 400 (bad filter, more than 20,000 rows), 403 |
| GET | `/api/v1/payments/export.{xlsx\|pdf}` | **Admin** | same filters as `GET /payments`, no paging | 200 file | 400, 403 |
| GET | `/api/v1/quotations/export.{xlsx\|pdf}` | **Admin** | same filters as `GET /quotations`, no paging | 200 file | 400, 403 |
| GET | `/api/v1/reports/outstanding.{xlsx\|pdf}` | **Admin** | same as `/reports/outstanding.csv` | 200 file | 400, 403 |
| GET | `/api/v1/reports/sales.{xlsx\|pdf}` | **Admin** | same as `/reports/sales` | 200 file (the report as shown, per day or month) | 400, 403 |
| GET | `/api/v1/reports/receipts.{xlsx\|pdf}` | **Admin** | same as `/reports/receipts` | 200 file | 400, 403 |

- **One document** (invoice, receipt, quotation): the same information as the printed page. A cancelled invoice or reversed receipt carries a clear CANCELLED / REVERSED banner with the reason. A receipt ends with the customer's balance today. A quotation uses whole rupees, like the printed quotation.
- **Excel:** numbers and dates are real Excel numbers and dates (they can be added up). Every text value is stored as a text cell, never as a formula, so a name such as `=HYPERLINK(...)` shows as text.
- **Whole lists and reports** are written to the audit log (`Report.Exported`, with the format, the filters and the row count; the file itself is not stored).
- Another business's id gives 404, as everywhere else.

### Search (`/api/v1/search`)

| Method | Route | Access | Query | Success | Errors |
|---|---|---|---|---|---|
| GET | `/api/v1/search` | Staff or Admin | `q` (2–100 characters) | 200 `SearchResponse` | 400 (too short, too long, invalid characters) |

- `SearchResponse = { q, customers, items, invoices, receipts, quotations }`. Each list has at most 5 hits. An exact code or number comes first, then names that start with the text, then the rest.
- Matching is the same as the list screens (customer name, code or phone; item code or name; invoice, receipt and quotation numbers and customer names). `%` and `_` are searched as plain characters.
- Item hits never contain the cost price. Only the user's own business is searched.

### Item categories (`/api/v1/item-categories`)

| Method | Route | Access | Body / query | Success | Errors |
|---|---|---|---|---|---|
| GET | `/` | Staff or Admin | Query: `status` (Active default, Inactive, All) | 200 list of `{ id, name, isActive, itemCount }` | |
| POST | `/` | Staff or Admin | `{ name }` | 201 `CategoryResponse` | 400, 409 (name exists, capitals ignored) |
| PUT | `/{id}` | **Admin** | `{ name }` | 200 | 400, 404, 409 |
| POST | `/{id}/deactivate`, `/{id}/activate` | **Admin** | | 200 | 404 |

A deactivated category keeps its existing items, but new items cannot use it.
