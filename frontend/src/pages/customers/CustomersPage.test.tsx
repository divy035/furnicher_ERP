import { screen, waitFor, within } from '@testing-library/react'
import { chooseOption } from '../../test/dropdown'
import { describe, expect, it } from 'vitest'
import type { CustomerListItem, PagedResult } from '../../api/types'
import { installFakeApi, jsonResponse, problem, queryOf, type FakeHandler } from '../../test/fakeApi'
import { CUSTOMER_ID, OTHER_CUSTOMER_ID, customer, customerRow, ledgerResponse, paged, twoEntries } from '../../test/fixtures'
import { currentPath, findHeading, renderApp, sessionHandlers } from '../../test/renderApp'

const ramesh = customerRow()
const sunita = customerRow({ id: OTHER_CUSTOMER_ID, code: 'C-00013', name: 'Sunita Devi', phone: '99887 76655', totalCharged: 1000, totalReceived: 1500, balance: -500, balanceStatus: 'Advance' })
const anil = customerRow({ id: '5c5c5c5c-1111-4222-8333-444444444444', code: 'C-00014', name: 'Anil Sharma', phone: '90000 11111', totalCharged: 2000, totalReceived: 2000, balance: 0, balanceStatus: 'Settled' })

const report: FakeHandler = () => jsonResponse(200, { summary: { customerCount: 3, totalDue: 9000, totalAdvance: 500, netBalance: 8500 } })

function server(list: (query: URLSearchParams) => PagedResult<CustomerListItem> | Response = () => paged([ramesh, sunita, anil]), extra: Record<string, FakeHandler> = {}) {
  return installFakeApi({
    ...sessionHandlers(),
    'GET /api/v1/customers': (call) => {
      const result = list(queryOf(call))
      return result instanceof Response ? result : jsonResponse(200, result)
    },
    'GET /api/v1/reports/outstanding': report,
    ...extra,
  })
}

function rowOf(name: string): HTMLElement {
  const row = screen.getByRole('link', { name }).closest('tr')
  if (!row) {
    throw new Error(`No table row for ${name}`)
  }
  return row
}

describe('Customers / Khata list', () => {
  it('lists customers from the API with billed, received and a balance that says Due, Advance or Settled', async () => {
    server()
    renderApp(['/customers'])

    await screen.findByRole('link', { name: 'Ramesh Kumar' })

    const table = screen.getByRole('table', { name: 'Customers' })
    expect(within(table).getAllByRole('columnheader').map((h) => h.textContent)).toEqual(['Code', 'Customer', 'Phone', 'Total billed', 'Received', 'Balance'])

    const due = within(rowOf('Ramesh Kumar')).getAllByRole('cell').map((c) => c.textContent)
    expect(due).toEqual(['C-00012', 'Ramesh Kumar', '98765 43210', '₹15,000.00', '₹6,000.00', '₹9,000.00 Due'])

    // An advance is shown as a positive amount with the word Advance: never as a minus sign.
    const advance = within(rowOf('Sunita Devi')).getAllByRole('cell')[5]
    expect(advance).toHaveTextContent('₹500.00 Advance')
    expect(advance).not.toHaveTextContent('-')

    expect(within(rowOf('Anil Sharma')).getAllByRole('cell')[5]).toHaveTextContent('₹0.00 Settled')
  })

  it('links each name to that customer', async () => {
    server()
    renderApp(['/customers'])

    expect(await screen.findByRole('link', { name: 'Sunita Devi' })).toHaveAttribute('href', `/customers/${OTHER_CUSTOMER_ID}`)
  })

  it('shows the total due and the advance held, from the outstanding report', async () => {
    const api = server()
    renderApp(['/customers'])

    const strip = await screen.findByLabelText('Balance summary')

    expect(strip).toHaveTextContent('Total due from customers: ₹9,000.00')
    expect(strip).toHaveTextContent('Advance received: ₹500.00')
    const query = queryOf(api.lastCall('GET /api/v1/reports/outstanding'))
    expect(query.get('type')).toBe('All')
    expect(query.get('pageSize')).toBe('1')
  })

  it('still shows the list when the report cannot be loaded (just without the totals)', async () => {
    server(undefined, { 'GET /api/v1/reports/outstanding': () => problem(500, 'Server error') })
    renderApp(['/customers'])

    expect(await screen.findByRole('link', { name: 'Ramesh Kumar' })).toBeInTheDocument()
    expect(screen.queryByLabelText('Balance summary')).not.toBeInTheDocument()
    expect(screen.queryByRole('alert')).not.toBeInTheDocument()
  })

  it('asks for the first page of active customers, A to Z, 20 at a time', async () => {
    const api = server()
    renderApp(['/customers'])
    await screen.findByRole('link', { name: 'Ramesh Kumar' })

    const query = queryOf(api.lastCall('GET /api/v1/customers'))

    expect(Object.fromEntries(query)).toEqual({ status: 'Active', sortBy: 'Name', sortDirection: 'Asc', page: '1', pageSize: '20' })
    expect(api.lastCall('GET /api/v1/customers').headers.get('Authorization')).toBe('Bearer t1')
  })

  it('shows "Inactive" next to an inactive customer', async () => {
    server(() => paged([customerRow({ isActive: false })]))
    renderApp(['/customers?status=All'])

    expect(await within(await screen.findByRole('table')).findByText('Inactive')).toBeInTheDocument()
  })

  it('shows the customer list with a New customer button', async () => {
    server()
    renderApp(['/customers'])

    await findHeading('Customers / Khata')

    expect(screen.getByRole('link', { name: '+ New customer' })).toHaveAttribute('href', '/customers/new')
  })

  describe('search', () => {
    it('waits for a pause in typing, then asks the API once, and keeps the search in the address', async () => {
      const api = server((q) => paged(q.get('search') === 'ram' ? [ramesh] : [ramesh, sunita, anil]))
      const user = renderApp(['/customers'])
      await screen.findByRole('link', { name: 'Sunita Devi' })
      const before = api.count('GET /api/v1/customers')

      await user.type(screen.getByLabelText('Search customers'), 'ram')

      expect(api.count('GET /api/v1/customers')).toBe(before) // still waiting for the pause
      await waitFor(() => expect(api.count('GET /api/v1/customers')).toBe(before + 1))
      expect(queryOf(api.lastCall('GET /api/v1/customers')).get('search')).toBe('ram')
      expect(currentPath()).toBe('/customers?search=ram')
      await waitFor(() => expect(screen.queryByRole('link', { name: 'Sunita Devi' })).not.toBeInTheDocument())
      expect(screen.getByLabelText('Balance summary')).toHaveTextContent('Total due from matching customers')
    })

    it('trims the search text and ignores spaces only', async () => {
      const api = server()
      const user = renderApp(['/customers'])
      await screen.findByRole('link', { name: 'Ramesh Kumar' })
      const before = api.count('GET /api/v1/customers')

      await user.type(screen.getByLabelText('Search customers'), '   ')
      await new Promise((resolve) => setTimeout(resolve, 450))

      expect(api.count('GET /api/v1/customers')).toBe(before)
      expect(currentPath()).toBe('/customers')
    })

    it('starts again from page 1 when the search changes', async () => {
      const api = server((q) => paged([ramesh], { page: Number(q.get('page')), totalCount: 45, totalPages: 3 }))
      const user = renderApp(['/customers?page=3'])
      await screen.findByText('Page 3 of 3')

      await user.type(screen.getByLabelText('Search customers'), 'ra')

      await waitFor(() => expect(queryOf(api.lastCall('GET /api/v1/customers')).get('search')).toBe('ra'))
      expect(queryOf(api.lastCall('GET /api/v1/customers')).get('page')).toBe('1')
      expect(currentPath()).toBe('/customers?search=ra')
    })

    it('says nothing matches and offers to clear the search, which brings everything back', async () => {
      const api = server((q) => paged(q.get('search') ? [] : [ramesh, sunita]))
      const user = renderApp(['/customers?search=zzz'])

      expect(await screen.findByRole('heading', { level: 2, name: 'No customers match' })).toBeInTheDocument()
      expect(screen.getByLabelText('Search customers')).toHaveValue('zzz')

      await user.click(screen.getByRole('button', { name: 'Clear search and filters' }))

      expect(await screen.findByRole('link', { name: 'Ramesh Kumar' })).toBeInTheDocument()
      expect(screen.getByLabelText('Search customers')).toHaveValue('')
      expect(currentPath()).toBe('/customers')
      expect(queryOf(api.lastCall('GET /api/v1/customers')).has('search')).toBe(false)
    })
  })

  describe('filter and sort', () => {
    it('changes the status filter and the sort, each time starting from page 1', async () => {
      const api = server((q) => paged([ramesh], { page: Number(q.get('page')), totalCount: 45, totalPages: 3 }))
      const user = renderApp(['/customers?page=2'])
      await screen.findByText('Page 2 of 3')

      await chooseOption(user, screen.getByLabelText('Show'), 'All')
      await waitFor(() => expect(queryOf(api.lastCall('GET /api/v1/customers')).get('status')).toBe('All'))
      expect(queryOf(api.lastCall('GET /api/v1/customers')).get('page')).toBe('1')

      await chooseOption(user, screen.getByLabelText('Sort by'), 'Balance: highest first')
      await waitFor(() => expect(queryOf(api.lastCall('GET /api/v1/customers')).get('sortBy')).toBe('Balance'))
      expect(queryOf(api.lastCall('GET /api/v1/customers')).get('sortDirection')).toBe('Desc')
      expect(currentPath()).toBe('/customers?status=All&sort=balance')
    })

    it.each([
      ['Balance: lowest first', 'Balance', 'Asc'],
      ['Newest first', 'CreatedAt', 'Desc'],
      ['Customer code', 'Code', 'Asc'],
      ['Name (A to Z)', 'Name', 'Asc'],
    ])('sorts by "%s"', async (label, sortBy, direction) => {
      const api = server()
      const user = renderApp(['/customers?sort=balance'])
      await screen.findByRole('link', { name: 'Ramesh Kumar' })

      await chooseOption(user, screen.getByLabelText('Sort by'), label)

      await waitFor(() => expect(queryOf(api.lastCall('GET /api/v1/customers')).get('sortBy')).toBe(sortBy))
      expect(queryOf(api.lastCall('GET /api/v1/customers')).get('sortDirection')).toBe(direction)
    })

    it('reads search, status, sort and page back from the address', async () => {
      const api = server(() => paged([ramesh], { page: 2, totalCount: 45, totalPages: 3 }))
      renderApp(['/customers?search=ram&status=Inactive&sort=newest&page=2'])
      await screen.findByText('Page 2 of 3')

      expect(screen.getByLabelText('Search customers')).toHaveValue('ram')
      expect(screen.getByLabelText('Show')).toHaveAttribute('data-value', 'Inactive')
      expect(screen.getByLabelText('Sort by')).toHaveAttribute('data-value', 'newest')
      expect(Object.fromEntries(queryOf(api.lastCall('GET /api/v1/customers')))).toEqual({
        search: 'ram',
        status: 'Inactive',
        sortBy: 'CreatedAt',
        sortDirection: 'Desc',
        page: '2',
        pageSize: '20',
      })
    })

    it.each(['constructor', 'toString', '__proto__', 'hasOwnProperty'])('does not accept the inherited object name "%s" as a sort', async (rubbish) => {
      const api = server()
      renderApp([`/customers?sort=${rubbish}`])
      await screen.findByRole('link', { name: 'Ramesh Kumar' })

      const query = queryOf(api.lastCall('GET /api/v1/customers'))

      expect(query.get('sortBy')).toBe('Name')
      expect(query.get('sortDirection')).toBe('Asc')
      expect(screen.getByLabelText('Sort by')).toHaveAttribute('data-value', 'name')
    })

    it('falls back to safe defaults for rubbish in the address', async () => {
      const api = server()
      renderApp(['/customers?status=Hacked&sort=%3Bdrop&page=-3'])
      await screen.findByRole('link', { name: 'Ramesh Kumar' })

      expect(Object.fromEntries(queryOf(api.lastCall('GET /api/v1/customers')))).toEqual({
        status: 'Active',
        sortBy: 'Name',
        sortDirection: 'Asc',
        page: '1',
        pageSize: '20',
      })
    })
  })

  describe('pages', () => {
    const list = (q: URLSearchParams) =>
      Number(q.get('page')) === 2
        ? paged([sunita], { page: 2, totalCount: 21, totalPages: 2 })
        : paged([ramesh], { page: 1, totalCount: 21, totalPages: 2 })

    it('moves to the next and the previous page and keeps the page in the address', async () => {
      const api = server(list)
      const user = renderApp(['/customers'])
      await screen.findByText('Showing 1-1 of 21')
      const nav = screen.getByRole('navigation', { name: 'Customers pages' })
      expect(within(nav).getByRole('button', { name: 'Previous' })).toBeDisabled()

      await user.click(within(nav).getByRole('button', { name: 'Next' }))

      expect(await screen.findByRole('link', { name: 'Sunita Devi' })).toBeInTheDocument()
      expect(screen.getByText('Showing 21-21 of 21')).toBeInTheDocument()
      expect(screen.getByText('Page 2 of 2')).toBeInTheDocument()
      expect(currentPath()).toBe('/customers?page=2')
      expect(queryOf(api.lastCall('GET /api/v1/customers')).get('page')).toBe('2')
      expect(within(nav).getByRole('button', { name: 'Next' })).toBeDisabled()

      await user.click(within(nav).getByRole('button', { name: 'Previous' }))

      expect(await screen.findByRole('link', { name: 'Ramesh Kumar' })).toBeInTheDocument()
      expect(queryOf(api.lastCall('GET /api/v1/customers')).get('page')).toBe('1')
    })

    it('shows no page buttons when everything fits on one page', async () => {
      server()
      renderApp(['/customers'])
      await screen.findByRole('link', { name: 'Ramesh Kumar' })

      expect(screen.getByText('Showing 1-3 of 3')).toBeInTheDocument()
      expect(screen.queryByRole('button', { name: 'Next' })).not.toBeInTheDocument()
    })
  })

  describe('when there is nothing to show', () => {
    it('invites the user to add the first customer when there are no customers at all', async () => {
      server(() => paged([]))
      renderApp(['/customers'])

      expect(await screen.findByRole('heading', { level: 2, name: 'No customers yet' })).toBeInTheDocument()
      const links = screen.getAllByRole('link', { name: '+ New customer' })
      expect(links).toHaveLength(2) // the usual button in the header, and one in the empty state
      for (const link of links) {
        expect(link).toHaveAttribute('href', '/customers/new')
      }
      expect(screen.queryByRole('table')).not.toBeInTheDocument()
    })

    it('shows the reason and a Try again button when the list cannot be loaded', async () => {
      // A flag, not "the first call fails": React StrictMode sends every first request twice.
      let serverIsDown = true
      server(() => (serverIsDown ? problem(500, 'Server error', undefined) : paged([ramesh])))
      const user = renderApp(['/customers'])

      const alert = await screen.findByRole('alert')

      expect(alert).toHaveTextContent('Could not load customers.')
      expect(alert).toHaveTextContent(/something went wrong on the server/i)
      expect(alert).toHaveTextContent('Reference: trace-123')
      expect(screen.queryByRole('table')).not.toBeInTheDocument()

      serverIsDown = false
      await user.click(screen.getByRole('button', { name: 'Try again' }))

      expect(await screen.findByRole('link', { name: 'Ramesh Kumar' })).toBeInTheDocument()
      expect(screen.queryByRole('alert')).not.toBeInTheDocument()
    })

    it('says "Loading customers…" while waiting for the first answer', async () => {
      let release: () => void = () => undefined
      const gate = new Promise<void>((resolve) => {
        release = resolve
      })
      installFakeApi({
        ...sessionHandlers(),
        'GET /api/v1/customers': async () => {
          await gate
          return jsonResponse(200, paged([ramesh]))
        },
        'GET /api/v1/reports/outstanding': report,
      })
      renderApp(['/customers'])

      expect(await screen.findByText('Loading customers…')).toBeInTheDocument()
      expect(screen.queryByRole('table')).not.toBeInTheDocument()

      release()
      expect(await screen.findByRole('link', { name: 'Ramesh Kumar' })).toBeInTheDocument()
      expect(screen.queryByText('Loading customers…')).not.toBeInTheDocument()
    })
  })

  describe('navigation', () => {
    it('opens the new customer form from the button', async () => {
      server()
      const user = renderApp(['/customers'])

      await user.click(await screen.findByRole('link', { name: '+ New customer' }))

      expect(await findHeading('New customer')).toBeInTheDocument()
      expect(currentPath()).toBe('/customers/new')
    })

    it('opens a customer page when the name is clicked', async () => {
      server(undefined, {
        [`GET /api/v1/customers/${CUSTOMER_ID}`]: () => jsonResponse(200, customer()),
        [`GET /api/v1/customers/${CUSTOMER_ID}/ledger`]: () => jsonResponse(200, ledgerResponse(twoEntries())),
      })
      const user = renderApp(['/customers'])

      await user.click(await screen.findByRole('link', { name: 'Ramesh Kumar' }))

      expect(await findHeading('Ramesh Kumar')).toBeInTheDocument()
      expect(currentPath()).toBe(`/customers/${CUSTOMER_ID}`)
    })

    it('goes back to the customer list from a customer page with the "All customers" link', async () => {
      server(undefined, {
        [`GET /api/v1/customers/${CUSTOMER_ID}`]: () => jsonResponse(200, customer()),
        [`GET /api/v1/customers/${CUSTOMER_ID}/ledger`]: () => jsonResponse(200, ledgerResponse(twoEntries())),
      })
      const user = renderApp([`/customers/${CUSTOMER_ID}`])
      await findHeading('Ramesh Kumar')

      await user.click(screen.getByRole('link', { name: '← All customers' }))

      expect(await findHeading('Customers / Khata')).toBeInTheDocument()
      expect(currentPath()).toBe('/customers')
    })
  })
})
