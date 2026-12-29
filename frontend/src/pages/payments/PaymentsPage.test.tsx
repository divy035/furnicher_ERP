import { fireEvent, screen, waitFor, within } from '@testing-library/react'
import { chooseOption } from '../../test/dropdown'
import { describe, expect, it } from 'vitest'
import { installFakeApi, jsonResponse, problem, queryOf, type FakeHandler } from '../../test/fakeApi'
import { CUSTOMER_ID, PAYMENT_ID, customer, paged, paymentRow } from '../../test/fixtures'
import { currentPath, findHeading, renderApp, sessionHandlers } from '../../test/renderApp'

const PAYMENTS = 'GET /api/v1/payments'
const CUSTOMER = `GET /api/v1/customers/${CUSTOMER_ID}`

const reversed = paymentRow({
  id: 'b0000000-0000-4000-8000-000000000002',
  receiptNumber: 'RCPT-000006',
  paymentDate: '2026-12-02',
  amount: 1500.5,
  mode: 'Cheque',
  referenceNumber: 'CHQ 884412',
  status: 'Reversed',
})

function server(extra: Record<string, FakeHandler> = {}) {
  return installFakeApi({
    ...sessionHandlers(),
    [PAYMENTS]: () => jsonResponse(200, paged([paymentRow(), reversed])),
    [CUSTOMER]: () => jsonResponse(200, customer()),
    ...extra,
  })
}

describe('Receipts page', () => {
  it('lists the receipts with date, customer, how it was paid and the amount; a reversed one is tagged, not hidden', async () => {
    server()
    renderApp(['/payments'])
    await findHeading('Receipts')

    const rows = within(await screen.findByRole('table', { name: 'Receipts' })).getAllByRole('row').slice(1)

    expect(rows).toHaveLength(2)
    expect(within(rows[0]!).getByRole('link', { name: 'RCPT-000007' })).toHaveAttribute('href', `/payments/${PAYMENT_ID}`)
    expect(rows[0]).toHaveTextContent('05 Dec 2026')
    expect(within(rows[0]!).getByRole('link', { name: 'Ramesh Kumar' })).toHaveAttribute('href', `/customers/${CUSTOMER_ID}`)
    expect(rows[0]).toHaveTextContent('UPI')
    expect(rows[0]).toHaveTextContent('₹5,000.00')
    expect(rows[0]).not.toHaveTextContent('Reversed')
    expect(rows[1]).toHaveTextContent('RCPT-000006')
    expect(rows[1]).toHaveTextContent('Reversed')
    expect(rows[1]).toHaveTextContent('Cheque')
    expect(rows[1]).toHaveTextContent('CHQ 884412')
    expect(rows[1]).toHaveTextContent('₹1,500.50')
  })

  it('asks the server for all receipts, newest first, in pages of 20', async () => {
    const api = server()
    renderApp(['/payments'])
    await screen.findByRole('table', { name: 'Receipts' })

    const query = queryOf(api.lastCall(PAYMENTS))
    expect(query.get('status')).toBe('All')
    expect(query.get('sortBy')).toBe('PaymentDate')
    expect(query.get('sortDirection')).toBe('Desc')
    expect(query.get('pageSize')).toBe('20')
    expect(query.has('mode')).toBe(false)
  })

  it('searches, filters by status, mode and dates, and sorts through the server, keeping it all in the address', async () => {
    const api = server()
    const user = renderApp(['/payments'])
    await screen.findByRole('table', { name: 'Receipts' })

    await user.type(screen.getByLabelText('Search receipts'), 'CHQ')
    await chooseOption(user, screen.getByLabelText('Show'), 'Reversed')
    await chooseOption(user, screen.getByLabelText('Payment mode'), 'Cheque')
    fireEvent.change(screen.getByLabelText('Payment date from'), { target: { value: '2026-12-01' } })
    fireEvent.change(screen.getByLabelText('Payment date to'), { target: { value: '2026-12-31' } })
    await chooseOption(user, screen.getByLabelText('Sort by'), 'amount-high')

    await waitFor(() => {
      const query = queryOf(api.lastCall(PAYMENTS))
      expect(query.get('search')).toBe('CHQ')
      expect(query.get('status')).toBe('Reversed')
      expect(query.get('mode')).toBe('Cheque')
      expect(query.get('from')).toBe('2026-12-01')
      expect(query.get('to')).toBe('2026-12-31')
      expect(query.get('sortBy')).toBe('Amount')
      expect(query.get('sortDirection')).toBe('Desc')
    })
    expect(currentPath()).toContain('mode=Cheque')
  })

  it('does not ask the server when the From date is after the To date', async () => {
    const api = server()
    renderApp(['/payments?from=2026-12-10&to=2026-12-01'])

    expect(await screen.findByText('The “from” date must be on or before the “to” date.')).toBeInTheDocument()
    expect(api.count(PAYMENTS)).toBe(0)
  })

  it('ignores nonsense in the address', async () => {
    const api = server()
    renderApp(['/payments?sort=toString&status=Gone&mode=Barter&customerId=abc'])
    await screen.findByRole('table', { name: 'Receipts' })

    const query = queryOf(api.lastCall(PAYMENTS))
    expect(query.get('sortBy')).toBe('PaymentDate')
    expect(query.get('status')).toBe('All')
    expect(query.has('mode')).toBe(false)
    expect(query.has('customerId')).toBe(false)
  })

  it('opened from a customer, lists only that customer and offers to show everyone again', async () => {
    const api = server()
    const user = renderApp([`/payments?customerId=${CUSTOMER_ID}`])
    await screen.findByRole('table', { name: 'Receipts' })

    expect(queryOf(api.lastCall(PAYMENTS)).get('customerId')).toBe(CUSTOMER_ID)
    expect(await screen.findByText(/Showing only receipts of/)).toHaveTextContent('Ramesh Kumar')

    await user.click(screen.getByRole('button', { name: 'Show everyone' }))

    await waitFor(() => expect(queryOf(api.lastCall(PAYMENTS)).has('customerId')).toBe(false))
  })

  it('moves between pages', async () => {
    const api = server({
      [PAYMENTS]: (call) => jsonResponse(200, paged([paymentRow()], { page: Number(queryOf(call).get('page')), totalCount: 41, totalPages: 3 })),
    })
    const user = renderApp(['/payments'])
    await screen.findByRole('table', { name: 'Receipts' })

    await user.click(screen.getByRole('button', { name: 'Next' }))

    await waitFor(() => expect(queryOf(api.lastCall(PAYMENTS)).get('page')).toBe('2'))
  })

  it('says there are no receipts yet and starts a new receipt (choose the customer first)', async () => {
    server({ [PAYMENTS]: () => jsonResponse(200, paged([])) })
    renderApp(['/payments'])
    expect(await screen.findByRole('heading', { name: 'No receipts yet' })).toBeInTheDocument()
    expect(screen.getByRole('link', { name: 'Record the first payment' })).toHaveAttribute('href', '/payments/new')
    expect(screen.getByRole('link', { name: '+ New receipt' })).toHaveAttribute('href', '/payments/new')
  })

  it('says nothing matches a filter and clears the filters but keeps the customer', async () => {
    server({ [PAYMENTS]: (call) => jsonResponse(200, paged(queryOf(call).get('mode') === 'Card' ? [] : [paymentRow()])) })
    const user = renderApp([`/payments?customerId=${CUSTOMER_ID}&mode=Card`])

    expect(await screen.findByRole('heading', { name: 'No receipts match' })).toBeInTheDocument()
    await user.click(screen.getByRole('button', { name: 'Clear search and filters' }))

    expect(await screen.findByRole('table', { name: 'Receipts' })).toBeInTheDocument()
    expect(currentPath()).toBe(`/payments?customerId=${CUSTOMER_ID}`)
  })

  it('explains a load failure and loads again on "Try again"', async () => {
    let down = true
    server({ [PAYMENTS]: () => (down ? problem(500, 'Server error') : jsonResponse(200, paged([paymentRow()]))) })
    const user = renderApp(['/payments'])

    expect(await screen.findByRole('alert')).toHaveTextContent('Could not load receipts.')

    down = false
    await user.click(screen.getByRole('button', { name: 'Try again' }))

    expect(await screen.findByRole('table', { name: 'Receipts' })).toBeInTheDocument()
  })
})
