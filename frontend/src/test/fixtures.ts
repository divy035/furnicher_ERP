import type {
  BalanceStatus,
  BalanceSummary,
  CustomerListItem,
  CustomerResponse,
  ItemCategory,
  ItemListItem,
  ItemResponse,
  LedgerEntry,
  LedgerResponse,
  PagedResult,
  PaymentListItem,
  PaymentResponse,
  SaleListItem,
  SaleResponse,
  StockHistoryResponse,
  StockMovement,
} from '../api/types'

// Ready-made API answers for the screen tests. Everything can be overridden per test.

export const CUSTOMER_ID = '3f2b6c1e-8a44-4d57-9b0e-5c1d2a7e9f01'
export const OTHER_CUSTOMER_ID = '9a7d5e3c-1b2f-4c6d-8e0a-7f1b3d5c9e02'

export function statusOf(balance: number): BalanceStatus {
  return balance > 0 ? 'Due' : balance < 0 ? 'Advance' : 'Settled'
}

export function balanceOf(charged: number, received: number): BalanceSummary {
  const balance = Math.round((charged - received) * 100) / 100
  return { totalCharged: charged, totalReceived: received, balance, status: statusOf(balance) }
}

export function paged<T>(items: T[], over: Partial<PagedResult<T>> = {}): PagedResult<T> {
  return { items, page: 1, pageSize: 20, totalCount: items.length, totalPages: 1, ...over }
}

/** One row of the customer list: billed 15,000, received 6,000, so 9,000 is due. */
export function customerRow(over: Partial<CustomerListItem> = {}): CustomerListItem {
  return {
    id: CUSTOMER_ID,
    code: 'C-00012',
    name: 'Ramesh Kumar',
    phone: '98765 43210',
    isActive: true,
    totalCharged: 15000,
    totalReceived: 6000,
    balance: 9000,
    balanceStatus: 'Due',
    ...over,
  }
}

/** One customer (the detail answer). 20:00 UTC on 4 March is already 5 March in India. */
export function customer(over: Partial<CustomerResponse> = {}): CustomerResponse {
  return {
    id: CUSTOMER_ID,
    code: 'C-00012',
    name: 'Ramesh Kumar',
    phone: '98765 43210',
    email: null,
    address: null,
    notes: null,
    isActive: true,
    balance: balanceOf(15000, 6000),
    openingBalance: null,
    createdAtUtc: '2026-03-04T20:00:00Z',
    updatedAtUtc: null,
    rowVersion: 'AAAAAAAAB1E=',
    ...over,
  }
}

let nextEntry = 1

export function ledgerEntry(over: Partial<LedgerEntry> = {}): LedgerEntry {
  const number = nextEntry++
  return {
    id: `e0000000-0000-4000-8000-${String(number).padStart(12, '0')}`,
    entryNumber: number,
    entryDate: '2026-11-20',
    entryType: 'Sale',
    referenceNumber: `INV-${String(number).padStart(6, '0')}`,
    description: `Invoice ${number}`,
    debit: 0,
    credit: 0,
    balance: 0,
    balanceStatus: 'Settled',
    reason: null,
    reversesEntryId: null,
    reversedByEntryId: null,
    canReverse: false,
    createdAtUtc: '2026-11-20T06:00:00Z',
    createdBy: 'owner',
    ...over,
  }
}

/** The usual two-entry khata: an invoice for 15,000, then a payment of 6,000. */
export function twoEntries(): LedgerEntry[] {
  return [
    ledgerEntry({ entryDate: '2026-11-20', entryType: 'Sale', referenceNumber: 'INV-000001', description: 'Invoice INV-000001', debit: 15000, balance: 15000, balanceStatus: 'Due' }),
    ledgerEntry({ entryDate: '2026-12-01', entryType: 'Payment', referenceNumber: 'RCPT-000001', description: 'Payment RCPT-000001 (Cash)', credit: 6000, balance: 9000, balanceStatus: 'Due' }),
  ]
}

export function ledgerResponse(entries: LedgerEntry[], over: Partial<LedgerResponse> = {}, pageOver: Partial<PagedResult<LedgerEntry>> = {}): LedgerResponse {
  const totalDebit = entries.reduce((sum, e) => sum + e.debit, 0)
  const totalCredit = entries.reduce((sum, e) => sum + e.credit, 0)
  const closing = entries.at(-1)?.balance ?? 0
  return {
    customer: { id: CUSTOMER_ID, code: 'C-00012', name: 'Ramesh Kumar', phone: '98765 43210', isActive: true },
    summary: balanceOf(15000, 6000),
    period: { from: null, to: null, broughtForward: 0, totalDebit, totalCredit, closingBalance: closing, closingStatus: statusOf(closing) },
    entries: paged(entries, { pageSize: 100, ...pageOver }),
    ...over,
  }
}

export const ITEM_ID = 'a1000000-0000-4000-8000-000000000001'
export const SALE_ID = '5a000000-0000-4000-8000-000000000001'
export const PAYMENT_ID = 'b0000000-0000-4000-8000-000000000001'
export const CATEGORY_ID = 'c0000000-0000-4000-8000-000000000001'

export function itemRow(over: Partial<ItemListItem> = {}): ItemListItem {
  return {
    id: ITEM_ID,
    code: 'SOFA-01',
    name: 'Teak Sofa',
    categoryId: null,
    categoryName: 'Sofas',
    unit: 'pcs',
    sellingPrice: 24999,
    costPrice: null,
    tracksStock: true,
    currentStock: 8,
    isActive: true,
    ...over,
  }
}

export function itemResponse(over: Partial<ItemResponse> = {}): ItemResponse {
  return {
    ...itemRow(),
    categoryId: CATEGORY_ID,
    description: null,
    createdAtUtc: '2026-03-04T20:00:00Z',
    updatedAtUtc: null,
    rowVersion: 'AAAAAAAAC1F=',
    ...over,
  }
}

let nextMovement = 1

export function stockMovement(over: Partial<StockMovement> = {}): StockMovement {
  const number = nextMovement++
  return {
    id: `f0000000-0000-4000-8000-${String(number).padStart(12, '0')}`,
    date: '2026-11-20',
    movementType: 'StockIn',
    quantity: 5,
    stockAfter: 5,
    reason: null,
    saleId: null,
    createdAtUtc: '2026-11-20T06:00:00Z',
    createdBy: 'owner',
    ...over,
  }
}

export function stockHistory(movements: StockMovement[], pageOver: Partial<PagedResult<StockMovement>> = {}): StockHistoryResponse {
  return {
    item: { id: ITEM_ID, code: 'SOFA-01', name: 'Teak Sofa', unit: 'pcs', tracksStock: true, currentStock: 8 },
    movements: paged(movements, { pageSize: 50, ...pageOver }),
  }
}

export function categoryRow(over: Partial<ItemCategory> = {}): ItemCategory {
  return { id: CATEGORY_ID, name: 'Sofas', isActive: true, itemCount: 3, ...over }
}

export function saleRow(over: Partial<SaleListItem> = {}): SaleListItem {
  return {
    id: SALE_ID,
    invoiceNumber: 'INV-000012',
    invoiceDate: '2026-12-05',
    customerId: CUSTOMER_ID,
    customerCode: 'C-00012',
    customerName: 'Ramesh Kumar',
    status: 'Active',
    lineCount: 1,
    grandTotal: 24999,
    ...over,
  }
}

/** One invoice (the detail answer): one Teak Sofa, no discount, no tax. */
export function saleResponse(over: Partial<SaleResponse> = {}): SaleResponse {
  return {
    id: SALE_ID,
    invoiceNumber: 'INV-000012',
    invoiceDate: '2026-12-05',
    customer: { id: CUSTOMER_ID, code: 'C-00012', name: 'Ramesh Kumar', phone: '98765 43210' },
    status: 'Active',
    lines: [
      {
        id: 'd0000000-0000-4000-8000-000000000001',
        lineNumber: 1,
        itemId: ITEM_ID,
        itemCode: 'SOFA-01',
        itemName: 'Teak Sofa',
        unit: 'pcs',
        quantity: 1,
        unitPrice: 24999,
        grossAmount: 24999,
        discountAmount: 0,
        lineTotal: 24999,
      },
    ],
    subTotal: 24999,
    discountTotal: 0,
    taxTotal: 0,
    grandTotal: 24999,
    notes: null,
    cancelledAtUtc: null,
    cancelledBy: null,
    cancellationReason: null,
    cancellationDate: null,
    createdAtUtc: '2026-12-05T06:00:00Z',
    createdBy: 'owner',
    quotation: null,
    ...over,
  }
}

export function paymentRow(over: Partial<PaymentListItem> = {}): PaymentListItem {
  return {
    id: PAYMENT_ID,
    receiptNumber: 'RCPT-000007',
    paymentDate: '2026-12-05',
    customerId: CUSTOMER_ID,
    customerCode: 'C-00012',
    customerName: 'Ramesh Kumar',
    amount: 5000,
    mode: 'Upi',
    referenceNumber: null,
    status: 'Active',
    ...over,
  }
}

/** One receipt (the detail answer): 5,000 by UPI; 10,000 is still due on the khata. */
export function paymentResponse(over: Partial<PaymentResponse> = {}): PaymentResponse {
  return {
    id: PAYMENT_ID,
    receiptNumber: 'RCPT-000007',
    paymentDate: '2026-12-05',
    customer: { id: CUSTOMER_ID, code: 'C-00012', name: 'Ramesh Kumar', phone: '98765 43210' },
    amount: 5000,
    mode: 'Upi',
    referenceNumber: null,
    notes: null,
    status: 'Active',
    reversedAtUtc: null,
    reversedBy: null,
    reversalReason: null,
    reversalDate: null,
    customerBalance: balanceOf(15000, 5000),
    createdAtUtc: '2026-12-05T06:00:00Z',
    createdBy: 'owner',
    ...over,
  }
}
