import { screen, waitFor, within } from '@testing-library/react'
import { describe, expect, it } from 'vitest'
import { installFakeApi, jsonResponse, queryOf } from '../test/fakeApi'
import { CUSTOMER_ID, SALE_ID, categoryRow, customer, paged, saleResponse, saleRow } from '../test/fixtures'
import { currentPath, findHeading, renderApp, sessionHandlers } from '../test/renderApp'

const SALES = 'GET /api/v1/sales'

const second = saleRow({ id: '5a000000-0000-4000-8000-000000000002', invoiceNumber: 'INV-000011', customerName: 'Ramesh Traders' })

function server() {
  return installFakeApi({
    ...sessionHandlers(),
    [SALES]: () => jsonResponse(200, paged([saleRow(), second])),
    [`GET /api/v1/sales/${SALE_ID}`]: () => jsonResponse(200, saleResponse()),
    [`GET /api/v1/customers/${CUSTOMER_ID}`]: () => jsonResponse(200, customer()),
    'GET /api/v1/customers': () => jsonResponse(200, paged([])),
    'GET /api/v1/reports/outstanding': () => jsonResponse(200, { summary: { customerCount: 0, totalDue: 0, totalAdvance: 0, netBalance: 0 } }),
    'GET /api/v1/items': () => jsonResponse(200, paged([])),
    'GET /api/v1/item-categories': () => jsonResponse(200, [categoryRow()]),
    'GET /api/v1/payments': () => jsonResponse(200, paged([])),
    'GET /api/v1/quotations': () => jsonResponse(200, paged([])),
  })
}

// Every list screen: its address, API path, search box and heading.
const lists = [
  { url: '/customers', api: 'GET /api/v1/customers', box: 'Search customers', heading: 'Customers / Khata' },
  { url: '/items', api: 'GET /api/v1/items', box: 'Search items', heading: 'Items & stock' },
  { url: '/sales', api: SALES, box: 'Search invoices', heading: 'Invoices' },
  { url: '/payments', api: 'GET /api/v1/payments', box: 'Search receipts', heading: 'Receipts' },
  { url: '/quotations', api: 'GET /api/v1/quotations', box: 'Search quotations', heading: 'Quotations' },
]

describe('List search bar', () => {
  it.each(lists)('$url: one plain search box (no "Search by" dropdown) that searches every field on the server', async ({ url, api: path, box, heading }) => {
    const api = server()
    const user = renderApp([`${url}?searchIn=Phone`]) // an old bookmarked address is ignored
    await findHeading(heading)

    expect(screen.queryByRole('combobox', { name: 'Search by' })).not.toBeInTheDocument()
    await user.type(screen.getByLabelText(box), 'abc')

    await waitFor(() => expect(queryOf(api.lastCall(path)).get('search')).toBe('abc'))
    expect(api.calls.some((call) => queryOf(call).has('searchIn'))).toBe(false)
  })
  it('shows the first matches under the box while typing, from the same answer as the list (no extra request)', async () => {
    const api = server()
    const user = renderApp(['/sales'])
    await screen.findByRole('table', { name: 'Invoices' })

    const box = screen.getByLabelText('Search invoices')
    await user.type(box, 'ram')

    const suggestions = await screen.findByRole('listbox', { name: 'Suggestions' })
    const options = within(suggestions).getAllByRole('option')
    expect(options).toHaveLength(2)
    expect(options[0]).toHaveTextContent('INV-000012 · Ramesh Kumar')
    expect(options[1]).toHaveTextContent('INV-000011 · Ramesh Traders')
    expect(box).toHaveAttribute('aria-expanded', 'true')
    expect(api.calls.filter((call) => call.path.startsWith('/api/v1/sales?') && queryOf(call).get('search') === 'ram')).toHaveLength(1)
  })

  it('↓ and Enter open the chosen match', async () => {
    server()
    const user = renderApp(['/sales'])
    await screen.findByRole('table', { name: 'Invoices' })

    const box = screen.getByLabelText('Search invoices')
    await user.type(box, 'ram')
    const suggestions = await screen.findByRole('listbox', { name: 'Suggestions' })

    await user.keyboard('{ArrowDown}')
    const first = within(suggestions).getAllByRole('option')[0]!
    expect(first).toHaveAttribute('aria-selected', 'true')
    expect(box).toHaveAttribute('aria-activedescendant', first.id)
    await user.keyboard('{Enter}')

    await findHeading('Invoice INV-000012')
    expect(currentPath()).toBe(`/sales/${SALE_ID}`)
  })

  it('a click on a match opens it', async () => {
    server()
    const user = renderApp(['/sales'])
    await screen.findByRole('table', { name: 'Invoices' })

    await user.type(screen.getByLabelText('Search invoices'), 'ram')
    await user.click(within(await screen.findByRole('listbox', { name: 'Suggestions' })).getAllByRole('option')[0]!)

    await findHeading('Invoice INV-000012')
  })

  it('Escape closes the suggestions and Enter alone does not open anything', async () => {
    server()
    const user = renderApp(['/sales'])
    await screen.findByRole('table', { name: 'Invoices' })

    const box = screen.getByLabelText('Search invoices')
    await user.type(box, 'ram')
    await screen.findByRole('listbox', { name: 'Suggestions' })

    await user.keyboard('{Escape}')
    expect(screen.queryByRole('listbox', { name: 'Suggestions' })).not.toBeInTheDocument()
    expect(box).toHaveAttribute('aria-expanded', 'false')

    await user.keyboard('{Enter}')
    expect(currentPath()).toMatch(/^\/sales\?/)
  })
})
