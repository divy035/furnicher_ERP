import { fireEvent, screen, waitFor, within } from '@testing-library/react'
import { describe, expect, it, vi } from 'vitest'
import type { PaymentResponse, UserSummary } from '../../api/types'
import { bodyOf, installFakeApi, jsonResponse, problem, type FakeHandler } from '../../test/fakeApi'
import { CUSTOMER_ID, PAYMENT_ID, balanceOf, paymentResponse } from '../../test/fixtures'
import { findHeading, renderApp, sessionHandlers, staffUser } from '../../test/renderApp'

const DETAIL = `GET /api/v1/payments/${PAYMENT_ID}`
const REVERSE = `POST /api/v1/payments/${PAYMENT_ID}/reverse`

const reversedPayment = (): PaymentResponse =>
  paymentResponse({
    status: 'Reversed',
    reversedAtUtc: '2026-12-06T06:00:00Z',
    reversedBy: 'boss',
    reversalReason: 'Cheque bounced at the bank',
    reversalDate: '2026-12-06',
    customerBalance: balanceOf(15000, 0),
  })

function server(extra: Record<string, FakeHandler> = {}, user?: UserSummary) {
  return installFakeApi({
    ...sessionHandlers(user),
    [DETAIL]: () => jsonResponse(200, paymentResponse()),
    ...extra,
  })
}

async function openReceipt(extra: Record<string, FakeHandler> = {}, user?: UserSummary) {
  const api = server(extra, user)
  const typist = renderApp([`/payments/${PAYMENT_ID}`])
  await findHeading('Receipt RCPT-000007')
  return { api, user: typist }
}

const typeReason = (value: string) => fireEvent.change(screen.getByLabelText('Reason'), { target: { value } })

describe('Receipt page', () => {
  it('shows the amount, how it was paid, the customer and what the customer owes now', async () => {
    await openReceipt({
      [DETAIL]: () => jsonResponse(200, paymentResponse({ mode: 'Cheque', referenceNumber: 'CHQ 884412', notes: 'Paid at the shop' })),
    })

    const summary = screen.getByLabelText('Receipt summary')
    expect(summary).toHaveTextContent('₹5,000.00')
    expect(summary).toHaveTextContent('Cheque')
    expect(summary).toHaveTextContent('₹10,000.00 Due')
    expect(screen.getByText('05 Dec 2026')).toBeInTheDocument()

    const details = screen.getByLabelText('Receipt details')
    expect(within(details).getByRole('link', { name: 'Ramesh Kumar' })).toHaveAttribute('href', `/customers/${CUSTOMER_ID}`)
    expect(details).toHaveTextContent('CHQ 884412')
    expect(details).toHaveTextContent('Paid at the shop')
    expect(details).toHaveTextContent('by owner')
  })

  it('writes an advance as an amount with the word Advance', async () => {
    await openReceipt({ [DETAIL]: () => jsonResponse(200, paymentResponse({ customerBalance: balanceOf(1000, 1500) })) })

    expect(screen.getByLabelText('Receipt summary')).toHaveTextContent('₹500.00 Advance')
  })

  it('shows a reversed receipt with the reason, who reversed it and when, and offers no reverse button', async () => {
    await openReceipt({ [DETAIL]: () => jsonResponse(200, reversedPayment()) })

    const box = screen.getByRole('group', { name: 'Reversal' })
    expect(box).toHaveTextContent('This payment was reversed.')
    expect(box).toHaveTextContent('Cheque bounced at the bank')
    expect(box).toHaveTextContent('06 Dec 2026')
    expect(box).toHaveTextContent('boss')
    expect(screen.getByText('Reversed')).toBeInTheDocument()
    expect(screen.queryByRole('button', { name: 'Reverse payment' })).not.toBeInTheDocument()
    expect(screen.getByLabelText('Receipt summary')).toHaveTextContent('₹5,000.00') // the amount stays on record
  })

  it('prints through the browser', async () => {
    const print = vi.spyOn(window, 'print').mockImplementation(() => undefined)
    const { user } = await openReceipt()

    await user.click(screen.getByRole('button', { name: 'Print' }))

    expect(print).toHaveBeenCalledTimes(1)
    print.mockRestore()
  })

  it('shows "Page not found" for an unknown receipt', async () => {
    server({ [DETAIL]: () => problem(404, 'Not found', 'Payment not found.') })
    renderApp([`/payments/${PAYMENT_ID}`])
    expect(await findHeading('Page not found')).toBeInTheDocument()
  })

  it('does not ask the server for an address that is not an id', async () => {
    const api = server()
    renderApp(['/payments/12345'])

    expect(await findHeading('Page not found')).toBeInTheDocument()
    expect(api.calls.some((call) => call.path.includes('12345'))).toBe(false)
  })
})

describe('Reverse payment', () => {
  it('Staff cannot reverse: no button, only a note', async () => {
    await openReceipt({}, staffUser)

    expect(screen.queryByRole('button', { name: 'Reverse payment' })).not.toBeInTheDocument()
    expect(screen.getByText('Only an Admin can reverse a payment.')).toBeInTheDocument()
  })

  it('an Admin must give a reason first; the server is not called without one', async () => {
    const { api, user } = await openReceipt()

    await user.click(screen.getByRole('button', { name: 'Reverse payment' }))
    expect(screen.getByRole('group', { name: 'Reverse receipt RCPT-000007?' })).toHaveTextContent('₹5,000.00 becomes due from the customer again')

    typeReason('no')
    await user.click(screen.getByRole('button', { name: 'Yes, reverse payment' }))

    expect(await screen.findByText('Write a reason of at least 5 characters, so the history makes sense later.')).toBeInTheDocument()
    expect(api.count(REVERSE)).toBe(0)
  })

  it('reverses with the reason, tells what happened and shows the receipt as reversed', async () => {
    let done = false
    const { api, user } = await openReceipt({
      [DETAIL]: () => jsonResponse(200, done ? reversedPayment() : paymentResponse()),
      [REVERSE]: () => {
        done = true
        return jsonResponse(200, reversedPayment())
      },
    })

    await user.click(screen.getByRole('button', { name: 'Reverse payment' }))
    typeReason('  Cheque bounced at the bank ')
    await user.click(screen.getByRole('button', { name: 'Yes, reverse payment' }))

    expect(await screen.findByText('Receipt RCPT-000007 reversed. ₹5,000.00 is due from the customer again.')).toBeInTheDocument()
    expect(bodyOf(api.lastCall(REVERSE))).toEqual({ reason: 'Cheque bounced at the bank' })
    expect(await screen.findByRole('group', { name: 'Reversal' })).toBeInTheDocument()
    expect(screen.queryByRole('button', { name: 'Reverse payment' })).not.toBeInTheDocument()
  })

  it('the Cancel button of the box closes it without calling the server', async () => {
    const { api, user } = await openReceipt()

    await user.click(screen.getByRole('button', { name: 'Reverse payment' }))
    await user.click(within(screen.getByRole('group', { name: 'Reverse receipt RCPT-000007?' })).getByRole('button', { name: 'Cancel' }))

    expect(screen.queryByRole('group', { name: 'Reverse receipt RCPT-000007?' })).not.toBeInTheDocument()
    expect(api.count(REVERSE)).toBe(0)
  })

  it('shows the server message inside the box and keeps the reason when the server refuses', async () => {
    const { user } = await openReceipt({ [REVERSE]: () => problem(403, 'Not allowed', 'You do not have permission to do this.') })

    await user.click(screen.getByRole('button', { name: 'Reverse payment' }))
    typeReason('Cheque bounced at the bank')
    await user.click(screen.getByRole('button', { name: 'Yes, reverse payment' }))

    expect(await screen.findByRole('alert')).toHaveTextContent('You do not have permission to do this.')
    expect(screen.getByLabelText('Reason')).toHaveValue('Cheque bounced at the bank')
  })

  it('when someone reversed it a moment ago, says so and shows the receipt as it is now', async () => {
    let already = false
    const { user } = await openReceipt({
      [DETAIL]: () => jsonResponse(200, already ? reversedPayment() : paymentResponse()),
      [REVERSE]: () => {
        already = true
        return problem(409, 'Conflict', 'Payment RCPT-000007 has already been reversed.')
      },
    })

    await user.click(screen.getByRole('button', { name: 'Reverse payment' }))
    typeReason('Cheque bounced at the bank')
    await user.click(screen.getByRole('button', { name: 'Yes, reverse payment' }))

    expect(await screen.findByText('Payment RCPT-000007 has already been reversed.')).toBeInTheDocument()
    expect(await screen.findByRole('group', { name: 'Reversal' })).toBeInTheDocument()
    await waitFor(() => expect(screen.queryByRole('group', { name: 'Reverse receipt RCPT-000007?' })).not.toBeInTheDocument())
  })

  it('sends one request even when the confirm button is pressed twice quickly', async () => {
    let release: () => void = () => undefined
    const gate = new Promise<void>((resolve) => {
      release = resolve
    })
    const { api, user } = await openReceipt({
      [REVERSE]: async () => {
        await gate
        return jsonResponse(200, reversedPayment())
      },
    })

    await user.click(screen.getByRole('button', { name: 'Reverse payment' }))
    typeReason('Cheque bounced at the bank')
    await user.dblClick(screen.getByRole('button', { name: 'Yes, reverse payment' }))

    expect(screen.getByRole('button', { name: 'Reversing…' })).toBeDisabled()
    release()
    await waitFor(() => expect(api.count(REVERSE)).toBe(1))
  })
})
