// Shapes of the API responses the screens use. They mirror the C# DTOs (JSON uses camelCase, enums are text).

/** The business (tenant) a user belongs to. */
export interface TenantSummary {
  id: string
  code: string
  name: string
  /** true when the platform owner has added this business's logo (fetch it from /api/v1/branding/logo). */
  hasLogo?: boolean
}

export interface UserSummary {
  id: string
  userName: string
  fullName: string
  /** "Admin" or "Staff" — or "SuperAdmin" for the platform owner, who has no business. */
  roles: string[]
  /** The user's business; null/absent only for the Super Admin. */
  tenant?: TenantSummary | null
}

export interface LoginResponse {
  accessToken: string
  accessTokenExpiresAtUtc: string
  user: UserSummary
}

export interface PagedResult<T> {
  items: T[]
  page: number
  pageSize: number
  totalCount: number
  totalPages: number
}

// ------------------------------------------------------------------ customers and the khata

/** Settled = exactly ₹0, Due = the customer owes us, Advance = the customer paid in advance. */
export type BalanceStatus = 'Settled' | 'Due' | 'Advance'

export interface CustomerListItem {
  id: string
  code: string
  name: string
  phone: string
  isActive: boolean
  totalCharged: number
  totalReceived: number
  /** Signed: positive = due, negative = advance. Show the absolute value next to the status word. */
  balance: number
  balanceStatus: BalanceStatus
}

export interface BalanceSummary {
  totalCharged: number
  totalReceived: number
  balance: number
  status: BalanceStatus
}

export interface OpeningBalanceInfo {
  ledgerEntryId: string
  referenceNumber: string | null
  type: 'Due' | 'Advance'
  amount: number
  asOfDate: string
  description: string
  recordedAtUtc: string
  isReversed: boolean
}

export interface CustomerResponse {
  id: string
  code: string
  name: string
  phone: string
  email: string | null
  address: string | null
  notes: string | null
  isActive: boolean
  balance: BalanceSummary
  openingBalance: OpeningBalanceInfo | null
  createdAtUtc: string
  updatedAtUtc: string | null
  rowVersion: string
}

export interface OutstandingSummary {
  customerCount: number
  totalDue: number
  totalAdvance: number
  netBalance: number
}

export interface OutstandingRow {
  customerId: string
  code: string
  name: string
  phone: string
  isActive: boolean
  /** Signed: positive = due, negative = advance. */
  balance: number
  status: BalanceStatus
  /** The same figure without its sign. */
  amount: number
  lastSaleDate: string | null
  lastPaymentDate: string | null
}

export interface OutstandingReportResponse {
  summary: OutstandingSummary
  customers: PagedResult<OutstandingRow>
}

export type LedgerEntryType =
  | 'OpeningBalance'
  | 'Sale'
  | 'Payment'
  | 'SaleCancellation'
  | 'PaymentReversal'
  | 'Adjustment'

export interface LedgerEntry {
  id: string
  entryNumber: number
  entryDate: string
  entryType: LedgerEntryType
  referenceNumber: string | null
  description: string
  debit: number
  credit: number
  /** The customer's TRUE balance right after this entry (signed). */
  balance: number
  balanceStatus: BalanceStatus
  reason: string | null
  reversesEntryId: string | null
  reversedByEntryId: string | null
  canReverse: boolean
  createdAtUtc: string
  createdBy: string | null
  /** The invoice this row belongs to (the sale row and its cancellation row). */
  saleId?: string | null
  /** The receipt this row belongs to (the payment row and its reversal row). */
  paymentId?: string | null
}

export interface LedgerPeriod {
  from: string | null
  to: string | null
  broughtForward: number
  totalDebit: number
  totalCredit: number
  closingBalance: number
  closingStatus: BalanceStatus
}

export interface LedgerResponse {
  customer: { id: string; code: string; name: string; phone: string; isActive: boolean }
  summary: BalanceSummary
  period: LedgerPeriod
  entries: PagedResult<LedgerEntry>
}

// ------------------------------------------------------------------ items and stock

export interface ItemListItem {
  id: string
  code: string
  name: string
  categoryId: string | null
  categoryName: string | null
  unit: string
  sellingPrice: number
  /** Only Admin gets the cost price; for Staff it is always null. */
  costPrice: number | null
  /** false = a service (delivery, repair): it never holds stock. */
  tracksStock: boolean
  currentStock: number
  isActive: boolean
}

export interface ItemResponse extends ItemListItem {
  description: string | null
  createdAtUtc: string
  updatedAtUtc: string | null
  rowVersion: string
}

export interface ItemCategory {
  id: string
  name: string
  isActive: boolean
  itemCount: number
}

export type StockMovementType = 'OpeningStock' | 'StockIn' | 'Sale' | 'SaleCancellation' | 'Adjustment'

export interface StockMovement {
  id: string
  date: string
  movementType: StockMovementType
  /** Signed: + came in, − went out. */
  quantity: number
  stockAfter: number
  reason: string | null
  saleId: string | null
  createdAtUtc: string
  createdBy: string | null
}

export interface StockHistoryResponse {
  item: { id: string; code: string; name: string; unit: string; tracksStock: boolean; currentStock: number }
  movements: PagedResult<StockMovement>
}

export interface StockChangeResponse {
  itemId: string
  itemCode: string
  itemName: string
  unit: string
  movementId: string
  movementType: StockMovementType
  date: string
  quantityChange: number
  currentStock: number
}

// ------------------------------------------------------------------ sales (invoices)

export type SaleStatus = 'Active' | 'Cancelled'

export interface SaleListItem {
  id: string
  invoiceNumber: string
  invoiceDate: string
  customerId: string
  customerCode: string
  customerName: string
  status: SaleStatus
  lineCount: number
  grandTotal: number
}

export interface SaleLine {
  id: string
  lineNumber: number
  itemId: string
  itemCode: string
  itemName: string
  unit: string
  quantity: number
  unitPrice: number
  grossAmount: number
  discountAmount: number
  lineTotal: number
}

export interface SaleResponse {
  id: string
  invoiceNumber: string
  invoiceDate: string
  customer: { id: string; code: string; name: string; phone: string }
  status: SaleStatus
  lines: SaleLine[]
  subTotal: number
  discountTotal: number
  taxTotal: number
  grandTotal: number
  notes: string | null
  cancelledAtUtc: string | null
  cancelledBy: string | null
  cancellationReason: string | null
  cancellationDate: string | null
  createdAtUtc: string
  createdBy: string | null
  /** The quotation this invoice was made from, if any. */
  quotation: { id: string; quotationNumber: string } | null
}

// ------------------------------------------------------------------ payments (receipts)

export type PaymentMode = 'Cash' | 'BankTransfer' | 'Upi' | 'Cheque' | 'Card' | 'Other'
export type PaymentStatus = 'Active' | 'Reversed'

export interface PaymentListItem {
  id: string
  receiptNumber: string
  paymentDate: string
  customerId: string
  customerCode: string
  customerName: string
  amount: number
  mode: PaymentMode
  referenceNumber: string | null
  status: PaymentStatus
}

export interface PaymentResponse {
  id: string
  receiptNumber: string
  paymentDate: string
  customer: { id: string; code: string; name: string; phone: string }
  amount: number
  mode: PaymentMode
  referenceNumber: string | null
  notes: string | null
  status: PaymentStatus
  reversedAtUtc: string | null
  reversedBy: string | null
  reversalReason: string | null
  reversalDate: string | null
  /** The customer's khata balance right now (not at the time of the payment). */
  customerBalance: BalanceSummary
  createdAtUtc: string
  createdBy: string | null
}

// ------------------------------------------------------------------ reports

export type ReportGroupBy = 'Day' | 'Month'

export interface SalesReportRow {
  period: string
  label: string
  invoiceCount: number
  subTotal: number
  discountTotal: number
  grandTotal: number
}

export interface SalesReportResponse {
  from: string
  to: string
  groupBy: ReportGroupBy
  summary: {
    invoiceCount: number
    subTotal: number
    discountTotal: number
    grandTotal: number
    cancelledInvoiceCount: number
    cancelledTotal: number
  }
  rows: SalesReportRow[]
}

export interface ReceiptsReportRow {
  period: string
  label: string
  paymentCount: number
  amount: number
}

export interface ReceiptsReportResponse {
  from: string
  to: string
  groupBy: ReportGroupBy
  summary: {
    paymentCount: number
    totalReceived: number
    reversedPaymentCount: number
    reversedTotal: number
    byMode: Array<{ mode: PaymentMode; paymentCount: number; amount: number }>
  }
  rows: ReceiptsReportRow[]
}

// ------------------------------------------------------------------ quotations and business details

export interface QuotationListItem {
  id: string
  quotationNumber: string
  quotationDate: string
  toName: string
  toAddress: string | null
  lineCount: number
  grandTotal: number
  /** The active invoice made from it, or null. */
  invoiceNumber: string | null
}

export interface QuotationLineResponse {
  lineNumber: number
  description: string
  lengthInch: number
  widthInch: number
  /** null = flat work: Sq. Ft. is L × W ÷ 144. */
  depthInch: number | null
  nangs: number
  sqFt: number
  rate: number
  amount: number
}

export interface QuotationResponse {
  id: string
  quotationNumber: string
  quotationDate: string
  toName: string
  toAddress: string | null
  toPhone: string | null
  lines: QuotationLineResponse[]
  grandTotal: number
  terms: string | null
  createdAtUtc: string
  createdBy: string | null
  updatedAtUtc: string | null
  updatedBy: string | null
  /** The active invoice made from it. While set, the quotation cannot be edited. */
  invoice: { id: string; invoiceNumber: string } | null
}

/** POST /api/v1/quotations/{id}/invoice */
export interface ConvertQuotationRequest {
  customerId: string
  itemId: string
  invoiceDate: string | null
}

export interface BusinessProfile {
  businessName: string
  ownerName: string | null
  tagline: string | null
  phone: string | null
  email: string | null
  address: string | null
  gstNumber: string | null
  updatedAtUtc: string | null
}

// ------------------------------------------------------------------ header search (GET /api/v1/search?q=)

export interface SearchResponse {
  q: string
  customers: Array<{ id: string; code: string; name: string; phone: string; isActive: boolean }>
  /** No cost price: Staff use the search too. */
  items: Array<{
    id: string
    code: string
    name: string
    categoryName: string | null
    unit: string
    sellingPrice: number
    tracksStock: boolean
    currentStock: number
    isActive: boolean
  }>
  invoices: Array<{ id: string; invoiceNumber: string; invoiceDate: string; customerName: string; status: SaleStatus; grandTotal: number }>
  receipts: Array<{ id: string; receiptNumber: string; paymentDate: string; customerName: string; status: PaymentStatus; amount: number }>
  quotations: Array<{ id: string; quotationNumber: string; quotationDate: string; toName: string; grandTotal: number }>
}

