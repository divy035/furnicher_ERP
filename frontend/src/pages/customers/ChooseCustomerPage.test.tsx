import { screen, waitFor, within } from '@testing-library/react'
import { describe, expect, it } from 'vitest'
import { installFakeApi, jsonResponse, problem, queryOf, type FakeHandler } from '../../test/fakeApi'
import { CUSTOMER_ID, customerRow, paged } from '../../test/fixtures'
import { currentPath, findHeading, renderApp, sessionHandlers } from '../../test/renderApp'

const CUSTOMERS = 'GET /api/v1/customers'
const ramesh = customerRow({ id: CUSTOMER_ID, name: 'Ramesh Kumar', code: 'C-00012' })
const sunita = customerRow({ id: '9a7d5e3c-1b2f-4c6d-8e0a-7f1b3d5c9e02', name: 'Sunita Devi', code: 'C-00013' })

function server(handler: FakeHandler = () => jsonResponse(200, paged([ramesh, sunita]))) {
  return installFakeApi({ ...sessionHandlers(), [CUSTOMERS]: handler })
}

describe('New invoice / New receipt: step 1, choose the customer', () => {
  it('lists the newest active customers first and shows that this is step 1 of 2', async () => {
    const api = server()
    renderApp(['/sales/new'])

    expect(await findHeading('New invoice')).toBeInTheDocument()
    expect(within(screen.getByRole('list', { name: 'Steps' })).getAllByRole('listitem')[0]).toHaveAttribute('aria-current', 'step')
    await screen.findByRole('table', { name: 'Customers to choose from' })

    const query = queryOf(api.lastCall(CUSTOMERS))
    expect(query.get('status')).toBe('Active') // the server refuses sales for inactive customers
    expect(query.get('sortBy')).toBe('CreatedAt')
    expect(screen.getByRole('link', { name: '← All invoices' })).toHaveAttribute('href', '/sales')
  })

  it('searches the server while typing, and "Choose" opens that customer\'s invoice form', async () => {
    const api = server((call) => jsonResponse(200, paged(queryOf(call).get('search') === 'ram' ? [ramesh] : [ramesh, sunita])))
    const user = renderApp(['/sales/new'])
    await screen.findByRole('link', { name: 'Make invoice for Sunita Devi' })

    await user.type(screen.getByLabelText('Find the customer'), 'ram')

    await waitFor(() => expect(screen.queryByRole('link', { name: 'Make invoice for Sunita Devi' })).not.toBeInTheDocument())
    expect(queryOf(api.lastCall(CUSTOMERS)).get('sortBy')).toBe('Name')
    await user.click(screen.getByRole('link', { name: 'Make invoice for Ramesh Kumar' }))

    await waitFor(() => expect(currentPath()).toBe(`/customers/${CUSTOMER_ID}/sale`))
  })

  it('for a new receipt, "Choose" opens the payment form', async () => {
    server()
    renderApp(['/payments/new'])

    expect(await findHeading('New receipt')).toBeInTheDocument()
    expect(await screen.findByRole('link', { name: 'Record payment for Ramesh Kumar' })).toHaveAttribute('href', `/customers/${CUSTOMER_ID}/payment`)
    expect(screen.getByRole('link', { name: '← All receipts' })).toHaveAttribute('href', '/payments')
  })

  it('offers to add a customer when nobody matches', async () => {
    server(() => jsonResponse(200, paged([])))
    const user = renderApp(['/sales/new'])
    await findHeading('New invoice')

    await user.type(screen.getByLabelText('Find the customer'), 'zzz')

    expect(await screen.findByText('No active customer matches “zzz”.')).toBeInTheDocument()
    expect(screen.getAllByRole('link', { name: '+ New customer' })[0]).toHaveAttribute('href', '/customers/new')
  })

  it('explains a load failure', async () => {
    server(() => problem(500, 'Server error'))
    renderApp(['/payments/new'])

    expect(await screen.findByRole('alert')).toHaveTextContent(/something went wrong on the server/i)
  })
})
