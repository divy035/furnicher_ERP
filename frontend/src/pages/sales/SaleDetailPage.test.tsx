import { fireEvent, screen, waitFor, within } from '@testing-library/react'
import { describe, expect, it, vi } from 'vitest'
import type { SaleResponse, UserSummary } from '../../api/types'
import { bodyOf, installFakeApi, jsonResponse, problem, type FakeHandler } from '../../test/fakeApi'
import { CUSTOMER_ID, ITEM_ID, SALE_ID, saleResponse } from '../../test/fixtures'
import { currentPath, findHeading, renderApp, sessionHandlers, staffUser } from '../../test/renderApp'

const DETAIL = `GET /api/v1/sales/${SALE_ID}`
const CANCEL = `POST /api/v1/sales/${SALE_ID}/cancel`

const cancelledSale = (): SaleResponse =>
  saleResponse({
    status: 'Cancelled',
    cancelledAtUtc: '2026-12-06T06:00:00Z',
    cancelledBy: 'boss',
    cancellationReason: 'Customer returned the sofa',
    cancellationDate: '2026-12-06',
  })

function server(extra: Record<string, FakeHandler> = {}, user?: UserSummary) {
  return installFakeApi({
    ...sessionHandlers(user),
    [DETAIL]: () => jsonResponse(200, saleResponse()),
    ...extra,
  })
}

async function openInvoice(extra: Record<string, FakeHandler> = {}, user?: UserSummary) {
  const api = server(extra, user)
  const typist = renderApp([`/sales/${SALE_ID}`])
  await findHeading('Invoice INV-000012')
  return { api, user: typist }
}

const typeReason = (value: string) => fireEvent.change(screen.getByLabelText('Reason'), { target: { value } })

describe('Invoice page', () => {
  it('shows the customer, every line with its quantity, price and amount, and the total', async () => {
    const twoLines = saleResponse({
      lines: [
        ...saleResponse().lines,
        { id: 'd0000000-0000-4000-8000-000000000002', lineNumber: 2, itemId: ITEM_ID, itemCode: 'SVC-01', itemName: 'Home Delivery', unit: 'job', quantity: 1.5, unitPrice: 500, grossAmount: 750, discountAmount: 50, lineTotal: 700 },
      ],
      subTotal: 25749,
      discountTotal: 50,
      grandTotal: 25699,
      notes: 'Deliver after 5 pm',
    })
    await openInvoice({ [DETAIL]: () => jsonResponse(200, twoLines) })

    expect(screen.getByText('05 Dec 2026')).toBeInTheDocument()
    const details = screen.getByLabelText('Invoice details')
    expect(within(details).getByRole('link', { name: 'Ramesh Kumar' })).toHaveAttribute('href', `/customers/${CUSTOMER_ID}`)
    expect(details).toHaveTextContent('C-00012 · 98765 43210')
    expect(details).toHaveTextContent('Deliver after 5 pm')
    expect(details).toHaveTextContent('by owner')

    const rows = within(screen.getByRole('table', { name: 'Items on the invoice' })).getAllByRole('row').slice(1)
    expect(rows).toHaveLength(2)
    expect(rows[0]).toHaveTextContent('Teak Sofa')
    expect(rows[0]).toHaveTextContent('1 pcs')
    expect(rows[0]).toHaveTextContent('₹24,999.00')
    expect(rows[1]).toHaveTextContent('Home Delivery')
    expect(rows[1]).toHaveTextContent('1.5 job')
    expect(rows[1]).toHaveTextContent('₹50.00')
    expect(rows[1]).toHaveTextContent('₹700.00')

    const totals = screen.getByLabelText('Invoice totals')
    expect(totals).toHaveTextContent('Sub-total₹25,749.00')
    expect(totals).toHaveTextContent('Discount− ₹50.00')
    expect(totals).toHaveTextContent('Total₹25,699.00')
    expect(totals).not.toHaveTextContent('Tax')
  })

  it('leaves out the discount and tax lines when there are none', async () => {
    await openInvoice()

    const totals = screen.getByLabelText('Invoice totals')
    expect(totals).toHaveTextContent('Total₹24,999.00')
    expect(totals).not.toHaveTextContent('Discount')
    expect(totals).not.toHaveTextContent('Tax')
  })

  it('shows a cancelled invoice with the reason, who cancelled it and when, and offers no cancel button', async () => {
    await openInvoice({ [DETAIL]: () => jsonResponse(200, cancelledSale()) })

    const box = screen.getByRole('group', { name: 'Cancellation' })
    expect(box).toHaveTextContent('This invoice was cancelled.')
    expect(box).toHaveTextContent('Customer returned the sofa')
    expect(box).toHaveTextContent('06 Dec 2026')
    expect(box).toHaveTextContent('boss')
    expect(screen.getByText('Cancelled')).toBeInTheDocument()
    expect(screen.queryByRole('button', { name: 'Cancel invoice' })).not.toBeInTheDocument()
    expect(screen.getByLabelText('Invoice totals')).toHaveTextContent('₹24,999.00') // the amounts stay on record
  })

  it('prints through the browser', async () => {
    const print = vi.spyOn(window, 'print').mockImplementation(() => undefined)
    const { user } = await openInvoice()

    await user.click(screen.getByRole('button', { name: 'Print' }))

    expect(print).toHaveBeenCalledTimes(1)
    print.mockRestore()
  })

  it('shows "Page not found" for an unknown invoice, and does not ask the server for an address that is not an id', async () => {
    server({ [DETAIL]: () => problem(404, 'Not found', 'Invoice not found.') })
    renderApp([`/sales/${SALE_ID}`])
    expect(await findHeading('Page not found')).toBeInTheDocument()
  })

  it('does not ask the server for an address that is not an id', async () => {
    const api = server()
    renderApp(['/sales/12345'])

    expect(await findHeading('Page not found')).toBeInTheDocument()
    expect(api.calls.some((call) => call.path.includes('12345'))).toBe(false)
  })

  it('explains a load failure and loads again on "Try again"', async () => {
    let down = true
    server({ [DETAIL]: () => (down ? problem(500, 'Server error') : jsonResponse(200, saleResponse())) })
    const user = renderApp([`/sales/${SALE_ID}`])

    expect(await screen.findByRole('alert')).toHaveTextContent('Could not load this invoice.')

    down = false
    await user.click(screen.getByRole('button', { name: 'Try again' }))

    expect(await findHeading('Invoice INV-000012')).toBeInTheDocument()
    expect(currentPath()).toBe(`/sales/${SALE_ID}`)
  })
})

describe('Cancel invoice', () => {
  it('Staff cannot cancel: no button, only a note', async () => {
    await openInvoice({}, staffUser)

    expect(screen.queryByRole('button', { name: 'Cancel invoice' })).not.toBeInTheDocument()
    expect(screen.getByText('Only an Admin can cancel an invoice.')).toBeInTheDocument()
  })

  it('an Admin must give a reason first; the server is not called without one', async () => {
    const { api, user } = await openInvoice()

    await user.click(screen.getByRole('button', { name: 'Cancel invoice' }))
    expect(screen.getByRole('group', { name: 'Cancel invoice INV-000012?' })).toHaveTextContent('credit of ₹24,999.00')

    typeReason('oops')
    await user.click(screen.getByRole('button', { name: 'Yes, cancel invoice' }))

    expect(await screen.findByText('Write a reason of at least 5 characters, so the history makes sense later.')).toBeInTheDocument()
    expect(api.count(CANCEL)).toBe(0)
  })

  it('cancels with the reason, tells what happened and shows the invoice as cancelled', async () => {
    let done = false
    const { api, user } = await openInvoice({
      [DETAIL]: () => jsonResponse(200, done ? cancelledSale() : saleResponse()),
      [CANCEL]: () => {
        done = true
        return jsonResponse(200, cancelledSale())
      },
    })

    await user.click(screen.getByRole('button', { name: 'Cancel invoice' }))
    typeReason('  Customer returned the sofa  ')
    await user.click(screen.getByRole('button', { name: 'Yes, cancel invoice' }))

    expect(await screen.findByText(/Invoice INV-000012 cancelled\. The customer's khata was credited and the stock was put back\./)).toBeInTheDocument()
    expect(bodyOf(api.lastCall(CANCEL))).toEqual({ reason: 'Customer returned the sofa' })
    expect(await screen.findByRole('group', { name: 'Cancellation' })).toBeInTheDocument()
    expect(screen.queryByRole('button', { name: 'Cancel invoice' })).not.toBeInTheDocument()
  })

  it('the Cancel button of the box closes it without calling the server, and the typed reason is gone next time', async () => {
    const { api, user } = await openInvoice()

    await user.click(screen.getByRole('button', { name: 'Cancel invoice' }))
    typeReason('Typed but not sent')
    await user.click(within(screen.getByRole('group', { name: 'Cancel invoice INV-000012?' })).getByRole('button', { name: 'Cancel' }))

    expect(screen.queryByRole('group', { name: 'Cancel invoice INV-000012?' })).not.toBeInTheDocument()
    await user.click(screen.getByRole('button', { name: 'Cancel invoice' }))
    expect(screen.getByLabelText('Reason')).toHaveValue('')
    expect(api.count(CANCEL)).toBe(0)
  })

  it('shows the server message inside the box and keeps the reason when the server refuses', async () => {
    const { user } = await openInvoice({ [CANCEL]: () => problem(403, 'Not allowed', 'You do not have permission to do this.') })

    await user.click(screen.getByRole('button', { name: 'Cancel invoice' }))
    typeReason('Customer returned the sofa')
    await user.click(screen.getByRole('button', { name: 'Yes, cancel invoice' }))

    expect(await screen.findByRole('alert')).toHaveTextContent('You do not have permission to do this.')
    expect(screen.getByLabelText('Reason')).toHaveValue('Customer returned the sofa')
  })

  it('shows a problem with the reason under the reason box', async () => {
    const { user } = await openInvoice({
      [CANCEL]: () => problem(400, 'Validation failed', 'One or more fields are invalid.', { errors: { reason: ['Reason must be 5-400 characters, explaining why.'] } }),
    })

    await user.click(screen.getByRole('button', { name: 'Cancel invoice' }))
    typeReason('Valid looking reason')
    await user.click(screen.getByRole('button', { name: 'Yes, cancel invoice' }))

    expect(await screen.findByText('Reason must be 5-400 characters, explaining why.')).toBeInTheDocument()
  })

  it('when someone cancelled it a moment ago, says so and shows the invoice as it is now', async () => {
    let already = false
    const { user } = await openInvoice({
      [DETAIL]: () => jsonResponse(200, already ? cancelledSale() : saleResponse()),
      [CANCEL]: () => {
        already = true
        return problem(409, 'Conflict', 'Invoice INV-000012 is already cancelled.')
      },
    })

    await user.click(screen.getByRole('button', { name: 'Cancel invoice' }))
    typeReason('Customer returned the sofa')
    await user.click(screen.getByRole('button', { name: 'Yes, cancel invoice' }))

    expect(await screen.findByText('Invoice INV-000012 is already cancelled.')).toBeInTheDocument()
    expect(await screen.findByRole('group', { name: 'Cancellation' })).toBeInTheDocument()
    expect(screen.queryByRole('group', { name: 'Cancel invoice INV-000012?' })).not.toBeInTheDocument()
  })

  it('sends one request even when the confirm button is pressed twice quickly', async () => {
    let release: () => void = () => undefined
    const gate = new Promise<void>((resolve) => {
      release = resolve
    })
    const { api, user } = await openInvoice({
      [CANCEL]: async () => {
        await gate
        return jsonResponse(200, cancelledSale())
      },
    })

    await user.click(screen.getByRole('button', { name: 'Cancel invoice' }))
    typeReason('Customer returned the sofa')
    await user.dblClick(screen.getByRole('button', { name: 'Yes, cancel invoice' }))

    expect(screen.getByRole('button', { name: 'Cancelling…' })).toBeDisabled()
    release()
    await waitFor(() => expect(api.count(CANCEL)).toBe(1))
  })
})
