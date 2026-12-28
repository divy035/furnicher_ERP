import { screen, waitFor, within } from '@testing-library/react'
import { describe, expect, it } from 'vitest'
import type { SearchResponse } from '../api/types'
import { installFakeApi, jsonResponse, queryOf, superAdminUser, type FakeCall } from '../test/fakeApi'
import { paged } from '../test/fixtures'
import { currentPath, renderApp, sessionHandlers } from '../test/renderApp'

const CUSTOMER_ID = '3f2b6c1e-8a44-4d57-9b0e-5c1d2a7e9f01'
const SALE_ID = 'a0000000-0000-4000-8000-000000000001'

function results(q: string, overrides: Partial<SearchResponse> = {}): SearchResponse {
  return {
    q,
    customers: [{ id: CUSTOMER_ID, code: 'C-0007', name: 'Ramesh Sharma', phone: '9876543210', isActive: true }],
    items: [
      { id: 'b0000000-0000-4000-8000-000000000001', code: 'SOFA-3', name: 'Sofa 3 seater', categoryName: 'Sofa', unit: 'pcs', sellingPrice: 25000, tracksStock: true, currentStock: 4, isActive: true },
    ],
    invoices: [{ id: SALE_ID, invoiceNumber: 'INV-000012', invoiceDate: '2026-12-20', customerName: 'Ramesh Sharma', status: 'Cancelled', grandTotal: 25000 }],
    receipts: [],
    quotations: [],
    ...overrides,
  }
}

function server(answer: (call: FakeCall) => SearchResponse = (call) => results(queryOf(call).get('q') ?? '')) {
  return installFakeApi({
    ...sessionHandlers(),
    'GET /api/v1/customers': () => jsonResponse(200, paged([])),
    'GET /api/v1/reports/outstanding': () => jsonResponse(200, { summary: { customerCount: 0, totalDue: 0, totalAdvance: 0, netBalance: 0 } }),
    'GET /api/v1/search': (call) => jsonResponse(200, answer(call)),
  })
}

const box = () => screen.getByRole('combobox', { name: 'Search everything' })

describe('the header search', () => {
  it('searches the whole business after a short pause and groups the results', async () => {
    const api = server()
    const user = renderApp(['/customers'])
    await screen.findByRole('heading', { level: 1, name: 'Customers / Khata' })

    await user.type(box(), 'sharma')

    await screen.findByRole('option', { name: /C-0007/ })
    const list = screen.getByRole('listbox', { name: 'Search results' })
    expect(within(list).getByRole('group', { name: 'Customers' })).toHaveTextContent('Ramesh Sharma')
    expect(within(list).getByRole('group', { name: 'Customers' })).toHaveTextContent('C-0007 · 9876543210')
    expect(within(list).getByRole('group', { name: 'Items' })).toHaveTextContent('Stock: 4 pcs')
    expect(within(list).getByRole('group', { name: 'Invoices' })).toHaveTextContent('INV-000012 · Ramesh Sharma')
    expect(within(list).getByRole('group', { name: 'Invoices' })).toHaveTextContent('Cancelled')
    expect(within(list).queryByRole('group', { name: 'Receipts' })).not.toBeInTheDocument()
    expect(box()).toHaveAttribute('aria-expanded', 'true')
    // Typing fast sends ONE request for the final text, not one per key.
    expect(api.calls.filter((call) => call.path.startsWith('/api/v1/search')).map((call) => queryOf(call).get('q'))).toEqual(['sharma'])
  })

  it('does not search for a single letter', async () => {
    const api = server()
    const user = renderApp(['/customers'])
    await screen.findByRole('heading', { level: 1, name: 'Customers / Khata' })

    await user.type(box(), 'a')

    expect(await screen.findByText('Type at least 2 letters or digits.')).toBeInTheDocument()
    await new Promise((resolve) => setTimeout(resolve, 400))
    expect(api.count('GET /api/v1/search')).toBe(0)
  })

  it('opens a result by click, then clears and closes the box', async () => {
    server()
    const user = renderApp(['/customers'])
    await screen.findByRole('heading', { level: 1, name: 'Customers / Khata' })

    await user.type(box(), 'sharma')
    await user.click(await screen.findByRole('option', { name: /INV-000012/ }))

    await waitFor(() => expect(currentPath()).toBe(`/sales/${SALE_ID}`))
    expect(box()).toHaveValue('')
    expect(screen.queryByRole('listbox')).not.toBeInTheDocument()
  })

  it('works with the keyboard: ↓ chooses, Enter opens; Escape closes', async () => {
    server()
    const user = renderApp(['/customers'])
    await screen.findByRole('heading', { level: 1, name: 'Customers / Khata' })

    await user.type(box(), 'sharma')
    await screen.findByRole('option', { name: /Sofa 3 seater/ })
    await user.keyboard('{ArrowDown}{ArrowDown}')
    const chosen = within(screen.getByRole('listbox')).getByRole('option', { selected: true })
    expect(chosen).toHaveTextContent('Sofa 3 seater')
    expect(box()).toHaveAttribute('aria-activedescendant', chosen.id)

    await user.keyboard('{Escape}')
    expect(screen.queryByRole('listbox')).not.toBeInTheDocument()

    await user.keyboard('{ArrowDown}{Enter}')
    await waitFor(() => expect(currentPath()).toBe(`/customers/${CUSTOMER_ID}`))
  })

  it('"/" jumps into the search box', async () => {
    server()
    const user = renderApp(['/customers'])
    await screen.findByRole('heading', { level: 1, name: 'Customers / Khata' })

    await user.keyboard('/')

    expect(box()).toHaveFocus()
    expect(box()).toHaveValue('')
  })

  it('offers the full list when there may be more than five', async () => {
    const five = Array.from({ length: 5 }, (_, i) => ({
      id: `3f2b6c1e-8a44-4d57-9b0e-5c1d2a7e9f1${i}`,
      code: `C-001${i}`,
      name: `Patel ${i}`,
      phone: '9876500000',
      isActive: true,
    }))
    server((call) => results(queryOf(call).get('q') ?? '', { customers: five, items: [], invoices: [] }))
    const user = renderApp(['/customers'])
    await screen.findByRole('heading', { level: 1, name: 'Customers / Khata' })

    await user.type(box(), 'patel')
    await user.click(await screen.findByRole('option', { name: 'All customers matching “patel”' }))

    await waitFor(() => expect(currentPath()).toBe('/customers?search=patel'))
  })

  it('says so when nothing is found', async () => {
    server((call) => results(queryOf(call).get('q') ?? '', { customers: [], items: [], invoices: [] }))
    const user = renderApp(['/customers'])
    await screen.findByRole('heading', { level: 1, name: 'Customers / Khata' })

    await user.type(box(), 'zzz')

    expect(await screen.findByText('Nothing found for “zzz”.')).toBeInTheDocument()
  })

  it('is not shown to the platform owner (no business data to search)', async () => {
    installFakeApi({ ...sessionHandlers(superAdminUser) })
    renderApp(['/platform'])
    await screen.findByRole('heading', { level: 1, name: 'Platform owner' })

    expect(screen.queryByRole('combobox')).not.toBeInTheDocument()
  })
})
