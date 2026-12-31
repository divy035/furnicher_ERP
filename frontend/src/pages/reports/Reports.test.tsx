import { fireEvent, screen, waitFor, within } from '@testing-library/react'
import { chooseOption } from '../../test/dropdown'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import type { OutstandingReportResponse, OutstandingRow, ReceiptsReportResponse, SalesReportResponse, UserSummary } from '../../api/types'
import { installFakeApi, jsonResponse, problem, queryOf, type FakeHandler } from '../../test/fakeApi'
import { CUSTOMER_ID, customer, paged } from '../../test/fixtures'
import { currentPath, findHeading, renderApp, sessionHandlers, staffUser } from '../../test/renderApp'

const OUTSTANDING = 'GET /api/v1/reports/outstanding'
const SALES = 'GET /api/v1/reports/sales'
const RECEIPTS = 'GET /api/v1/reports/receipts'
const OUTSTANDING_CSV = 'GET /api/v1/reports/outstanding.csv'
const SALES_CSV = 'GET /api/v1/reports/sales.csv'
const RECEIPTS_CSV = 'GET /api/v1/reports/receipts.csv'

const row = (over: Partial<OutstandingRow> = {}): OutstandingRow => ({
  customerId: CUSTOMER_ID,
  code: 'C-00012',
  name: 'Ramesh Kumar',
  phone: '98765 43210',
  isActive: true,
  balance: 9000,
  status: 'Due',
  amount: 9000,
  lastSaleDate: '2026-11-20',
  lastPaymentDate: '2026-12-01',
  ...over,
})

const outstanding = (rows: OutstandingRow[], over: Partial<OutstandingReportResponse> = {}, pageOver = {}): OutstandingReportResponse => ({
  summary: { customerCount: rows.length, totalDue: 9000, totalAdvance: 500, netBalance: 8500 },
  customers: paged(rows, { pageSize: 25, ...pageOver }),
  ...over,
})

const salesReport = (over: Partial<SalesReportResponse> = {}): SalesReportResponse => ({
  from: '2026-12-01',
  to: '2026-12-09',
  groupBy: 'Day',
  summary: { invoiceCount: 3, subTotal: 52000, discountTotal: 2000, grandTotal: 50000, cancelledInvoiceCount: 1, cancelledTotal: 1234.5 },
  rows: [
    { period: '2026-12-02', label: '2026-12-02', invoiceCount: 2, subTotal: 30000, discountTotal: 1000, grandTotal: 29000 },
    { period: '2026-12-05', label: '2026-12-05', invoiceCount: 1, subTotal: 22000, discountTotal: 1000, grandTotal: 21000 },
  ],
  ...over,
})

const receiptsReport = (over: Partial<ReceiptsReportResponse> = {}): ReceiptsReportResponse => ({
  from: '2026-12-01',
  to: '2026-12-09',
  groupBy: 'Day',
  summary: {
    paymentCount: 3,
    totalReceived: 12500,
    reversedPaymentCount: 1,
    reversedTotal: 700,
    byMode: [
      { mode: 'Upi', paymentCount: 2, amount: 10000 },
      { mode: 'BankTransfer', paymentCount: 1, amount: 2500 },
    ],
  },
  rows: [
    { period: '2026-12-02', label: '2026-12-02', paymentCount: 2, amount: 7500 },
    { period: '2026-12-05', label: '2026-12-05', paymentCount: 1, amount: 5000 },
  ],
  ...over,
})

const csvFile = (name: string) =>
  new Response('﻿a,b\r\n1,2\r\n', {
    status: 200,
    headers: { 'Content-Type': 'text/csv; charset=utf-8', 'Content-Disposition': `attachment; filename=${name}` },
  })

function server(extra: Record<string, FakeHandler> = {}, user?: UserSummary) {
  return installFakeApi({
    ...sessionHandlers(user),
    [OUTSTANDING]: () => jsonResponse(200, outstanding([row(), row({ customerId: 'c2', code: 'C-00013', name: 'Sita Devi', balance: -500, status: 'Advance', amount: 500, lastPaymentDate: null })])),
    [SALES]: () => jsonResponse(200, salesReport()),
    [RECEIPTS]: () => jsonResponse(200, receiptsReport()),
    [`GET /api/v1/customers/${CUSTOMER_ID}`]: () => jsonResponse(200, customer()),
    ...extra,
  })
}

// Saving a downloaded file: the browser's "download" is replaced by a recorder.
const downloads: Array<{ href: string; download: string }> = []
const createObjectURL = vi.fn(() => 'blob:fake-url')
const revokeObjectURL = vi.fn()

beforeEach(() => {
  downloads.length = 0
  Object.defineProperty(URL, 'createObjectURL', { value: createObjectURL, configurable: true, writable: true })
  Object.defineProperty(URL, 'revokeObjectURL', { value: revokeObjectURL, configurable: true, writable: true })
  vi.spyOn(HTMLAnchorElement.prototype, 'click').mockImplementation(function (this: HTMLAnchorElement) {
    downloads.push({ href: this.href, download: this.download })
  })
})

afterEach(() => {
  vi.restoreAllMocks()
  createObjectURL.mockClear()
  Reflect.deleteProperty(URL, 'createObjectURL')
  Reflect.deleteProperty(URL, 'revokeObjectURL')
})

describe('Reports frame', () => {
  it('opens on "who owes" and offers the three reports as tabs', async () => {
    server()
    renderApp(['/reports'])

    expect(await findHeading('Reports')).toBeInTheDocument()
    await screen.findByRole('table', { name: 'Customers and their balances' })
    expect(currentPath()).toBe('/reports/outstanding')

    const tabs = screen.getByRole('navigation', { name: 'Report type' })
    expect(within(tabs).getByRole('link', { name: 'Who owes (outstanding)' })).toHaveAttribute('href', '/reports/outstanding')
    expect(within(tabs).getByRole('link', { name: 'Sales report' })).toHaveAttribute('href', '/reports/sales')
    expect(within(tabs).getByRole('link', { name: 'Receipts report' })).toHaveAttribute('href', '/reports/receipts')
  })

  it('switches between the reports', async () => {
    server()
    const user = renderApp(['/reports/outstanding'])
    await screen.findByRole('table', { name: 'Customers and their balances' })

    await user.click(screen.getByRole('link', { name: 'Sales report' }))
    expect(await screen.findByRole('heading', { name: 'Sales report' })).toBeInTheDocument()

    await user.click(screen.getByRole('link', { name: 'Receipts report' }))
    expect(await screen.findByRole('heading', { name: 'Receipts report' })).toBeInTheDocument()
  })
})

describe('Outstanding report (who owes)', () => {
  it('shows the totals and every customer with a balance word, and the last payment (or that there is none)', async () => {
    server()
    renderApp(['/reports/outstanding'])

    const summary = await screen.findByLabelText('Outstanding summary')
    expect(summary).toHaveTextContent('Customers in this report2')
    expect(summary).toHaveTextContent('Total due from customers₹9,000.00')
    expect(summary).toHaveTextContent('Advance held for customers₹500.00')
    expect(summary).toHaveTextContent('Net (due minus advance)₹8,500.00')

    const rows = within(screen.getByRole('table', { name: 'Customers and their balances' })).getAllByRole('row').slice(1)
    expect(within(rows[0]!).getByRole('link', { name: 'Ramesh Kumar' })).toHaveAttribute('href', `/customers/${CUSTOMER_ID}`)
    expect(rows[0]).toHaveTextContent('₹9,000.00 Due')
    expect(rows[0]).toHaveTextContent('20 Nov 2026')
    expect(rows[0]).toHaveTextContent('01 Dec 2026')
    expect(rows[1]).toHaveTextContent('₹500.00 Advance')
    expect(rows[1]).toHaveTextContent('No payment yet')
  })

  it('asks for customers who owe, biggest balance first, 25 to a page', async () => {
    const api = server()
    renderApp(['/reports/outstanding'])
    await screen.findByRole('table', { name: 'Customers and their balances' })

    const query = queryOf(api.lastCall(OUTSTANDING))
    expect(query.get('type')).toBe('Due')
    expect(query.get('sortBy')).toBe('Balance')
    expect(query.get('sortDirection')).toBe('Desc')
    expect(query.get('page')).toBe('1')
    expect(query.get('pageSize')).toBe('25')
    expect(query.has('minAmount')).toBe(false)
  })

  it('filters by kind, search, minimum amount and sort through the server', async () => {
    const api = server()
    const user = renderApp(['/reports/outstanding'])
    await screen.findByRole('table', { name: 'Customers and their balances' })

    await chooseOption(user, screen.getByLabelText('Show'), 'All')
    await user.type(screen.getByLabelText('Search customers'), 'ramesh')
    await user.type(screen.getByLabelText('Balance of at least (₹)'), '5000')
    await chooseOption(user, screen.getByLabelText('Sort by'), 'name')

    await waitFor(() => {
      const query = queryOf(api.lastCall(OUTSTANDING))
      expect(query.get('type')).toBe('All')
      expect(query.get('search')).toBe('ramesh')
      expect(query.get('minAmount')).toBe('5000')
      expect(query.get('sortBy')).toBe('Name')
      expect(query.get('sortDirection')).toBe('Asc')
    })
    expect(currentPath()).toContain('type=All')
  })

  it('does not send a minimum amount that is not a number, and says so', async () => {
    const api = server()
    renderApp(['/reports/outstanding'])
    await screen.findByRole('table', { name: 'Customers and their balances' })

    fireEvent.change(screen.getByLabelText('Balance of at least (₹)'), { target: { value: '5k' } })

    expect(await screen.findByText('Enter an amount like 5000 or 5000.50.')).toBeInTheDocument()
    await new Promise((resolve) => setTimeout(resolve, 600))
    expect(api.calls.some((call) => call.path.includes('minAmount'))).toBe(false)
  })

  it('moves between pages', async () => {
    const api = server({
      [OUTSTANDING]: (call) => jsonResponse(200, outstanding([row()], {}, { page: Number(queryOf(call).get('page')), totalCount: 60, totalPages: 3 })),
    })
    const user = renderApp(['/reports/outstanding'])
    await screen.findByRole('table', { name: 'Customers and their balances' })

    await user.click(screen.getByRole('button', { name: 'Next' }))

    await waitFor(() => expect(queryOf(api.lastCall(OUTSTANDING)).get('page')).toBe('2'))
    expect(currentPath()).toContain('page=2')
  })

  it('ignores nonsense in the address', async () => {
    const api = server()
    renderApp(['/reports/outstanding?type=Everyone&sort=constructor&page=zero'])
    await screen.findByRole('table', { name: 'Customers and their balances' })

    const query = queryOf(api.lastCall(OUTSTANDING))
    expect(query.get('type')).toBe('Due')
    expect(query.get('sortBy')).toBe('Balance')
    expect(query.get('page')).toBe('1')
  })

  it('says when nobody matches', async () => {
    server({ [OUTSTANDING]: () => jsonResponse(200, outstanding([], { summary: { customerCount: 0, totalDue: 0, totalAdvance: 0, netBalance: 0 } })) })
    renderApp(['/reports/outstanding'])

    expect(await screen.findByText('No customers match this report.')).toBeInTheDocument()
  })

  it('explains a load failure and loads again on "Try again"', async () => {
    let down = true
    server({ [OUTSTANDING]: () => (down ? problem(500, 'Server error') : jsonResponse(200, outstanding([row()]))) })
    const user = renderApp(['/reports/outstanding'])

    expect(await screen.findByRole('alert')).toHaveTextContent('Could not load the report.')

    down = false
    await user.click(screen.getByRole('button', { name: 'Try again' }))

    expect(await screen.findByRole('table', { name: 'Customers and their balances' })).toBeInTheDocument()
  })
})

describe('CSV download (Admin only)', () => {
  it('Staff see a note instead of a download button on every report', async () => {
    server({}, staffUser)
    const user = renderApp(['/reports/outstanding'])
    await screen.findByRole('table', { name: 'Customers and their balances' })
    expect(screen.getByText('Only an Admin can download CSV files.')).toBeInTheDocument()
    expect(screen.queryByRole('button', { name: /Download CSV/ })).not.toBeInTheDocument()

    await user.click(screen.getByRole('link', { name: 'Sales report' }))
    await screen.findByRole('heading', { name: 'Sales report' })
    expect(screen.getByText('Only an Admin can download CSV files.')).toBeInTheDocument()
    expect(screen.queryByRole('button', { name: /Download CSV/ })).not.toBeInTheDocument()

    await user.click(screen.getByRole('link', { name: 'Receipts report' }))
    await screen.findByRole('heading', { name: 'Receipts report' })
    expect(screen.queryByRole('button', { name: /Download CSV/ })).not.toBeInTheDocument()
  })

  it('an Admin downloads the outstanding report with the same filters (no page), named as the server suggests', async () => {
    const api = server({ [OUTSTANDING_CSV]: () => csvFile('outstanding-2026-12-09.csv') })
    const user = renderApp(['/reports/outstanding?type=All&sort=name&page=2'])
    await screen.findByRole('table', { name: 'Customers and their balances' })

    await user.click(screen.getByRole('button', { name: 'Download CSV (all matching customers)' }))

    await waitFor(() => expect(downloads).toHaveLength(1))
    expect(downloads[0]).toEqual({ href: 'blob:fake-url', download: 'outstanding-2026-12-09.csv' })
    const call = api.lastCall(OUTSTANDING_CSV)
    const query = queryOf(call)
    expect(query.get('type')).toBe('All')
    expect(query.get('sortBy')).toBe('Name')
    expect(query.has('page')).toBe(false)
    expect(query.has('pageSize')).toBe(false)
    expect(call.headers.get('Authorization')).toMatch(/^Bearer /) // sent with the token, not as a plain link
    expect(call.headers.get('Accept')).toBe('text/csv, application/problem+json')
  })

  it('shows the server message when the download is refused (too many rows), and nothing is saved', async () => {
    server({ [OUTSTANDING_CSV]: () => problem(400, 'Too many rows', 'The report has 25,000 rows; the limit is 20,000. Choose a shorter period.') })
    const user = renderApp(['/reports/outstanding'])
    await screen.findByRole('table', { name: 'Customers and their balances' })

    await user.click(screen.getByRole('button', { name: /Download CSV/ }))

    expect(await screen.findByRole('alert')).toHaveTextContent('the limit is 20,000')
    expect(downloads).toHaveLength(0)
  })

  it('shows "not allowed" when the server answers 403', async () => {
    server({ [OUTSTANDING_CSV]: () => problem(403, 'Not allowed', 'You do not have permission to do this.') })
    const user = renderApp(['/reports/outstanding'])
    await screen.findByRole('table', { name: 'Customers and their balances' })

    await user.click(screen.getByRole('button', { name: /Download CSV/ }))

    expect(await screen.findByRole('alert')).toHaveTextContent('You do not have permission to do this.')
  })

  it('is busy while the file is prepared, so a double click downloads once', async () => {
    let release: () => void = () => undefined
    const gate = new Promise<void>((resolve) => {
      release = resolve
    })
    const api = server({
      [OUTSTANDING_CSV]: async () => {
        await gate
        return csvFile('outstanding.csv')
      },
    })
    const user = renderApp(['/reports/outstanding'])
    await screen.findByRole('table', { name: 'Customers and their balances' })

    await user.dblClick(screen.getByRole('button', { name: /Download CSV/ }))

    expect(screen.getByRole('button', { name: 'Preparing file…' })).toBeDisabled()
    release()
    await waitFor(() => expect(downloads).toHaveLength(1))
    expect(api.count(OUTSTANDING_CSV)).toBe(1)
  })
})

describe('Sales report', () => {
  it('shows this month so far by default, the real range the server used, the totals and each day', async () => {
    const api = server()
    renderApp(['/reports/sales'])

    expect(await screen.findByText('Invoices dated 01 Dec 2026 to 09 Dec 2026')).toBeInTheDocument()
    expect(screen.getByText('No dates chosen: showing this month so far.')).toBeInTheDocument()
    expect(queryOf(api.lastCall(SALES)).get('groupBy')).toBe('Day')
    expect(queryOf(api.lastCall(SALES)).has('from')).toBe(false)

    const summary = screen.getByLabelText('Sales summary')
    expect(summary).toHaveTextContent('Invoices3')
    expect(summary).toHaveTextContent('Sub-total₹52,000.00')
    expect(summary).toHaveTextContent('Discount given₹2,000.00')
    expect(summary).toHaveTextContent('Total sales₹50,000.00')
    expect(screen.getByText(/Not counted above: 1 cancelled invoice worth ₹1,234\.50\./)).toBeInTheDocument()

    const rows = within(screen.getByRole('table', { name: 'Sales by day' })).getAllByRole('row').slice(1)
    expect(rows).toHaveLength(2)
    expect(rows[0]).toHaveTextContent('02 Dec 2026')
    expect(rows[0]).toHaveTextContent('₹29,000.00')
  })

  it('hides the cancelled line when nothing was cancelled', async () => {
    server({ [SALES]: () => jsonResponse(200, salesReport({ summary: { invoiceCount: 3, subTotal: 100, discountTotal: 0, grandTotal: 100, cancelledInvoiceCount: 0, cancelledTotal: 0 } })) })
    renderApp(['/reports/sales'])

    await screen.findByLabelText('Sales summary')
    expect(screen.queryByText(/Not counted above/)).not.toBeInTheDocument()
  })

  it('sends the dates and the grouping to the server and keeps them in the address', async () => {
    const api = server()
    const user = renderApp(['/reports/sales'])
    await screen.findByLabelText('Sales summary')

    fireEvent.change(screen.getByLabelText('Invoice date from'), { target: { value: '2026-11-01' } })
    fireEvent.change(screen.getByLabelText('Invoice date to'), { target: { value: '2026-12-31' } })
    await chooseOption(user, screen.getByLabelText('Group by'), 'Month')

    await waitFor(() => {
      const query = queryOf(api.lastCall(SALES))
      expect(query.get('from')).toBe('2026-11-01')
      expect(query.get('to')).toBe('2026-12-31')
      expect(query.get('groupBy')).toBe('Month')
    })
    expect(currentPath()).toContain('groupBy=Month')
    expect(await screen.findByRole('table', { name: 'Sales by month' })).toBeInTheDocument()
  })

  it('shows the month as "Dec 2026", not the server label "2026-12"', async () => {
    server({
      [SALES]: () =>
        jsonResponse(
          200,
          salesReport({
            groupBy: 'Month',
            rows: [
              { period: '2026-11-01', label: '2026-11', invoiceCount: 1, subTotal: 1000, discountTotal: 0, grandTotal: 1000 },
              { period: '2026-12-01', label: '2026-12', invoiceCount: 2, subTotal: 2000, discountTotal: 0, grandTotal: 2000 },
            ],
          }),
        ),
    })
    renderApp(['/reports/sales?from=2026-11-01&to=2026-12-31&groupBy=Month'])

    const table = await screen.findByRole('table', { name: 'Sales by month' })
    const rows = within(table).getAllByRole('row').slice(1)
    expect(rows[0]).toHaveTextContent('Nov 2026')
    expect(rows[1]).toHaveTextContent('Dec 2026')
    expect(table).not.toHaveTextContent('2026-12')
  })

  it('does not ask the server when the From date is after the To date', async () => {
    const api = server()
    renderApp(['/reports/sales?from=2026-12-10&to=2026-12-01'])

    expect(await screen.findByText('The “from” date must be on or before the “to” date.')).toBeInTheDocument()
    expect(api.count(SALES)).toBe(0)
    expect(screen.queryByRole('button', { name: /Download CSV/ })).not.toBeInTheDocument()
  })

  it('opened for one customer, filters by that customer and can show everyone again', async () => {
    const api = server()
    const user = renderApp([`/reports/sales?customerId=${CUSTOMER_ID}`])
    await screen.findByLabelText('Sales summary')

    expect(queryOf(api.lastCall(SALES)).get('customerId')).toBe(CUSTOMER_ID)
    expect(await screen.findByText(/Showing only sales of/)).toHaveTextContent('Ramesh Kumar')

    await user.click(screen.getByRole('button', { name: 'Show everyone' }))

    await waitFor(() => expect(queryOf(api.lastCall(SALES)).has('customerId')).toBe(false))
  })

  it('says when there are no sales in the period', async () => {
    server({ [SALES]: () => jsonResponse(200, salesReport({ rows: [], summary: { invoiceCount: 0, subTotal: 0, discountTotal: 0, grandTotal: 0, cancelledInvoiceCount: 0, cancelledTotal: 0 } })) })
    renderApp(['/reports/sales'])

    expect(await screen.findByText('No sales in this period.')).toBeInTheDocument()
  })

  it('an Admin downloads every invoice of the chosen period', async () => {
    const api = server({ [SALES_CSV]: () => csvFile('sales-2026-11-01-to-2026-12-31.csv') })
    const user = renderApp(['/reports/sales?from=2026-11-01&to=2026-12-31&groupBy=Month'])
    await screen.findByLabelText('Sales summary')

    await user.click(screen.getByRole('button', { name: 'Download CSV (every invoice in this period)' }))

    await waitFor(() => expect(downloads).toHaveLength(1))
    expect(downloads[0]?.download).toBe('sales-2026-11-01-to-2026-12-31.csv')
    const query = queryOf(api.lastCall(SALES_CSV))
    expect(query.get('from')).toBe('2026-11-01')
    expect(query.get('to')).toBe('2026-12-31')
  })

  it('explains a load failure and loads again on "Try again"', async () => {
    let down = true
    server({ [SALES]: () => (down ? problem(500, 'Server error') : jsonResponse(200, salesReport())) })
    const user = renderApp(['/reports/sales'])

    expect(await screen.findByRole('alert')).toHaveTextContent('Could not load the report.')

    down = false
    await user.click(screen.getByRole('button', { name: 'Try again' }))

    expect(await screen.findByLabelText('Sales summary')).toBeInTheDocument()
  })
})

describe('Receipts report', () => {
  it('shows the range the server used, the total received, the split by payment mode and each day', async () => {
    const api = server()
    renderApp(['/reports/receipts'])

    expect(await screen.findByText('Payments dated 01 Dec 2026 to 09 Dec 2026')).toBeInTheDocument()
    expect(queryOf(api.lastCall(RECEIPTS)).has('mode')).toBe(false)

    const summary = screen.getByLabelText('Receipts summary')
    expect(summary).toHaveTextContent('Payments3')
    expect(summary).toHaveTextContent('Total received₹12,500.00')
    expect(screen.getByText(/Not counted above: 1 reversed payment worth ₹700\.00\./)).toBeInTheDocument()

    const modes = within(screen.getByRole('table', { name: 'Received money by payment mode' })).getAllByRole('row').slice(1)
    expect(modes[0]).toHaveTextContent('UPI')
    expect(modes[0]).toHaveTextContent('₹10,000.00')
    expect(modes[1]).toHaveTextContent('Bank transfer')
    expect(modes[1]).toHaveTextContent('₹2,500.00')

    const days = within(screen.getByRole('table', { name: 'Receipts by day' })).getAllByRole('row').slice(1)
    expect(days[0]).toHaveTextContent('02 Dec 2026')
    expect(days[0]).toHaveTextContent('₹7,500.00')
  })

  it('titles the two tables, so the split by payment mode is not mistaken for the day-by-day list', async () => {
    server()
    renderApp(['/reports/receipts'])
    await screen.findByLabelText('Receipts summary')

    expect(screen.getByRole('heading', { level: 3, name: 'By payment mode' })).toBeInTheDocument()
    expect(screen.getByRole('heading', { level: 3, name: 'Day by day' })).toBeInTheDocument()
  })

  it('sends the dates, the payment mode and the grouping to the server', async () => {
    const api = server()
    const user = renderApp(['/reports/receipts'])
    await screen.findByLabelText('Receipts summary')

    fireEvent.change(screen.getByLabelText('Payment date from'), { target: { value: '2026-11-01' } })
    await chooseOption(user, screen.getByLabelText('Payment mode'), 'Upi')
    await chooseOption(user, screen.getByLabelText('Group by'), 'Month')

    await waitFor(() => {
      const query = queryOf(api.lastCall(RECEIPTS))
      expect(query.get('from')).toBe('2026-11-01')
      expect(query.get('mode')).toBe('Upi')
      expect(query.get('groupBy')).toBe('Month')
    })
  })

  it('does not ask the server when the From date is after the To date', async () => {
    const api = server()
    renderApp(['/reports/receipts?from=2026-12-10&to=2026-12-01'])

    expect(await screen.findByText('The “from” date must be on or before the “to” date.')).toBeInTheDocument()
    expect(api.count(RECEIPTS)).toBe(0)
  })

  it('says when there are no payments in the period', async () => {
    server({ [RECEIPTS]: () => jsonResponse(200, receiptsReport({ rows: [], summary: { paymentCount: 0, totalReceived: 0, reversedPaymentCount: 0, reversedTotal: 0, byMode: [] } })) })
    renderApp(['/reports/receipts'])

    expect(await screen.findByText('No payments in this period.')).toBeInTheDocument()
    expect(screen.queryByRole('table', { name: 'Received money by payment mode' })).not.toBeInTheDocument()
  })

  it('an Admin downloads every payment of the chosen period with the chosen mode', async () => {
    const api = server({ [RECEIPTS_CSV]: () => csvFile('receipts-2026-12.csv') })
    const user = renderApp(['/reports/receipts?mode=Cash'])
    await screen.findByLabelText('Receipts summary')

    await user.click(screen.getByRole('button', { name: 'Download CSV (every payment in this period)' }))

    await waitFor(() => expect(downloads).toHaveLength(1))
    expect(downloads[0]?.download).toBe('receipts-2026-12.csv')
    expect(queryOf(api.lastCall(RECEIPTS_CSV)).get('mode')).toBe('Cash')
  })
})
