import { fireEvent, screen, waitFor, within } from '@testing-library/react'
import { chooseOption } from '../../test/dropdown'
import { describe, expect, it } from 'vitest'
import type { UserSummary } from '../../api/types'
import { installFakeApi, jsonResponse, problem, queryOf, type FakeHandler } from '../../test/fakeApi'
import { CUSTOMER_ID, SALE_ID, customer, paged, saleRow } from '../../test/fixtures'
import { currentPath, findHeading, renderApp, sessionHandlers } from '../../test/renderApp'

const SALES = 'GET /api/v1/sales'
const CUSTOMER = `GET /api/v1/customers/${CUSTOMER_ID}`

const cancelled = saleRow({ id: '5a000000-0000-4000-8000-000000000002', invoiceNumber: 'INV-000011', invoiceDate: '2026-12-01', status: 'Cancelled', lineCount: 3, grandTotal: 1234.5 })

function server(extra: Record<string, FakeHandler> = {}, user?: UserSummary) {
  return installFakeApi({
    ...sessionHandlers(user),
    [SALES]: () => jsonResponse(200, paged([saleRow(), cancelled])),
    [CUSTOMER]: () => jsonResponse(200, customer()),
    ...extra,
  })
}

describe('Invoices page', () => {
  it('lists the invoices with date, customer, number of items and total; a cancelled one is tagged, not hidden', async () => {
    server()
    renderApp(['/sales'])
    await findHeading('Invoices')

    const rows = within(await screen.findByRole('table', { name: 'Invoices' })).getAllByRole('row').slice(1)

    expect(rows).toHaveLength(2)
    expect(within(rows[0]!).getByRole('link', { name: 'INV-000012' })).toHaveAttribute('href', `/sales/${SALE_ID}`)
    expect(rows[0]).toHaveTextContent('05 Dec 2026')
    expect(within(rows[0]!).getByRole('link', { name: 'Ramesh Kumar' })).toHaveAttribute('href', `/customers/${CUSTOMER_ID}`)
    expect(rows[0]).toHaveTextContent('₹24,999.00')
    expect(rows[0]).not.toHaveTextContent('Cancelled')
    expect(rows[1]).toHaveTextContent('INV-000011')
    expect(rows[1]).toHaveTextContent('Cancelled')
    expect(rows[1]).toHaveTextContent('₹1,234.50')
  })

  it('asks the server for all invoices, newest first, in pages of 20', async () => {
    const api = server()
    renderApp(['/sales'])
    await screen.findByRole('table', { name: 'Invoices' })

    const query = queryOf(api.lastCall(SALES))
    expect(query.get('status')).toBe('All')
    expect(query.get('sortBy')).toBe('InvoiceDate')
    expect(query.get('sortDirection')).toBe('Desc')
    expect(query.get('page')).toBe('1')
    expect(query.get('pageSize')).toBe('20')
    expect(query.has('from')).toBe(false)
    expect(query.has('customerId')).toBe(false)
  })

  it('searches, filters by status and dates, and sorts through the server, keeping it all in the address', async () => {
    const api = server()
    const user = renderApp(['/sales'])
    await screen.findByRole('table', { name: 'Invoices' })

    await user.type(screen.getByLabelText('Search invoices'), 'INV-0000')
    await chooseOption(user, screen.getByLabelText('Show'), 'Cancelled')
    fireEvent.change(screen.getByLabelText('Invoice date from'), { target: { value: '2026-12-01' } })
    fireEvent.change(screen.getByLabelText('Invoice date to'), { target: { value: '2026-12-31' } })
    await chooseOption(user, screen.getByLabelText('Sort by'), 'total-high')

    await waitFor(() => {
      const query = queryOf(api.lastCall(SALES))
      expect(query.get('search')).toBe('INV-0000')
      expect(query.get('status')).toBe('Cancelled')
      expect(query.get('from')).toBe('2026-12-01')
      expect(query.get('to')).toBe('2026-12-31')
      expect(query.get('sortBy')).toBe('Total')
      expect(query.get('sortDirection')).toBe('Desc')
    })
    expect(currentPath()).toContain('status=Cancelled')
    expect(currentPath()).toContain('from=2026-12-01')
  })

  it('does not ask the server when the From date is after the To date', async () => {
    const api = server()
    renderApp(['/sales?from=2026-12-10&to=2026-12-01'])

    expect(await screen.findByText('The “from” date must be on or before the “to” date.')).toBeInTheDocument()
    expect(api.count(SALES)).toBe(0)
  })

  it('ignores nonsense in the address', async () => {
    const api = server()
    renderApp(['/sales?sort=constructor&status=Deleted&from=yesterday&customerId=abc&page=0'])
    await screen.findByRole('table', { name: 'Invoices' })

    const query = queryOf(api.lastCall(SALES))
    expect(query.get('sortBy')).toBe('InvoiceDate')
    expect(query.get('status')).toBe('All')
    expect(query.has('from')).toBe(false)
    expect(query.has('customerId')).toBe(false)
    expect(query.get('page')).toBe('1')
  })

  it('opened from a customer, lists only that customer and offers to show everyone again', async () => {
    const api = server()
    const user = renderApp([`/sales?customerId=${CUSTOMER_ID}`])
    await screen.findByRole('table', { name: 'Invoices' })

    expect(queryOf(api.lastCall(SALES)).get('customerId')).toBe(CUSTOMER_ID)
    expect(await screen.findByText(/Showing only invoices of/)).toHaveTextContent('Ramesh Kumar')

    await user.click(screen.getByRole('button', { name: 'Show everyone' }))

    await waitFor(() => expect(queryOf(api.lastCall(SALES)).has('customerId')).toBe(false))
    expect(screen.queryByText(/Showing only invoices of/)).not.toBeInTheDocument()
    expect(currentPath()).not.toContain('customerId') // removed from the address, not left empty
  })

  it('moves between pages', async () => {
    const api = server({
      [SALES]: (call) => jsonResponse(200, paged([saleRow()], { page: Number(queryOf(call).get('page')), totalCount: 41, totalPages: 3 })),
    })
    const user = renderApp(['/sales'])
    await screen.findByRole('table', { name: 'Invoices' })

    await user.click(screen.getByRole('button', { name: 'Next' }))

    await waitFor(() => expect(queryOf(api.lastCall(SALES)).get('page')).toBe('2'))
    expect(currentPath()).toContain('page=2')
  })

  it('says there are no invoices yet and starts a new invoice (choose the customer first)', async () => {
    server({ [SALES]: () => jsonResponse(200, paged([])) })
    renderApp(['/sales'])

    expect(await screen.findByRole('heading', { name: 'No invoices yet' })).toBeInTheDocument()
    expect(screen.getByRole('link', { name: 'Make the first invoice' })).toHaveAttribute('href', '/sales/new')
    expect(screen.getByRole('link', { name: '+ New invoice' })).toHaveAttribute('href', '/sales/new')
  })

  it('says nothing matches a filter and clears the filters but keeps the customer', async () => {
    server({ [SALES]: (call) => jsonResponse(200, paged(queryOf(call).get('status') === 'Cancelled' ? [] : [saleRow()])) })
    const user = renderApp([`/sales?customerId=${CUSTOMER_ID}&status=Cancelled`])

    expect(await screen.findByRole('heading', { name: 'No invoices match' })).toBeInTheDocument()
    await user.click(screen.getByRole('button', { name: 'Clear search and filters' }))

    expect(await screen.findByRole('table', { name: 'Invoices' })).toBeInTheDocument()
    expect(currentPath()).toBe(`/sales?customerId=${CUSTOMER_ID}`)
  })

  it('explains a load failure and loads again on "Try again"', async () => {
    let down = true
    server({ [SALES]: () => (down ? problem(500, 'Server error') : jsonResponse(200, paged([saleRow()]))) })
    const user = renderApp(['/sales'])

    expect(await screen.findByRole('alert')).toHaveTextContent('Could not load invoices.')

    down = false
    await user.click(screen.getByRole('button', { name: 'Try again' }))

    expect(await screen.findByRole('table', { name: 'Invoices' })).toBeInTheDocument()
  })
})
