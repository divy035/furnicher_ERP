import { fireEvent, screen, waitFor } from '@testing-library/react'
import { chooseOption, readOptions } from '../../test/dropdown'
import { describe, expect, it } from 'vitest'
import type { BalanceSummary, PaymentResponse } from '../../api/types'
import { isGuid } from '../../lib/requestId'
import { formatDate, todayInIndia } from '../../lib/dates'
import { bodyOf, installFakeApi, jsonResponse, problem, type FakeHandler } from '../../test/fakeApi'
import { CUSTOMER_ID, balanceOf, customer, ledgerResponse, paymentResponse, twoEntries } from '../../test/fixtures'
import { findHeading, renderApp, sessionHandlers, type User } from '../../test/renderApp'

const DETAIL = `GET /api/v1/customers/${CUSTOMER_ID}`
const LEDGER = `GET /api/v1/customers/${CUSTOMER_ID}/ledger`
const PAYMENTS = 'POST /api/v1/payments'

const receipt = (balance: BalanceSummary = balanceOf(15000, 11000), over: Partial<PaymentResponse> = {}): PaymentResponse =>
  paymentResponse({ paymentDate: todayInIndia(), customerBalance: balance, ...over })

function server(extra: Record<string, FakeHandler> = {}) {
  return installFakeApi({
    ...sessionHandlers(),
    [DETAIL]: () => jsonResponse(200, customer()),
    [LEDGER]: () => jsonResponse(200, ledgerResponse(twoEntries())),
    [PAYMENTS]: () => jsonResponse(201, receipt()),
    ...extra,
  })
}

async function openForm() {
  const user = renderApp([`/customers/${CUSTOMER_ID}/payment`])
  await findHeading('Record payment for Ramesh Kumar')
  return user
}

const saveButton = () => screen.getByRole('button', { name: /save payment|saving payment/i })
const amount = () => screen.getByLabelText('Amount received (₹)')

async function enterAmount(user: User, text: string) {
  await user.type(amount(), text)
}

describe('Record payment: the form', () => {
  it('shows which customer the payment is from, with the balance right now', async () => {
    server()
    await openForm()

    expect(screen.getByText(/C-00012 · 98765 43210/)).toHaveTextContent('Balance right now: ₹9,000.00 Due')
    expect(screen.getByLabelText('Payment mode')).toHaveAttribute('data-value', 'Cash')
    expect(screen.getByLabelText('Payment date')).toHaveValue(formatDate(todayInIndia()))
    expect(screen.getByLabelText('Payment date')).toHaveAttribute('data-max', todayInIndia())
    expect(screen.getByRole('link', { name: 'Cancel' })).toHaveAttribute('href', `/customers/${CUSTOMER_ID}`)
    expect(screen.getByRole('link', { name: '← Back to Ramesh Kumar' })).toBeInTheDocument()
  })

  it('offers every payment mode', async () => {
    server()
    const user = await openForm()

    const options = await readOptions(user, screen.getByLabelText('Payment mode'))

    expect(options).toEqual([
      ['Cash', 'Cash'],
      ['Upi', 'UPI'],
      ['BankTransfer', 'Bank transfer'],
      ['Cheque', 'Cheque'],
      ['Card', 'Card'],
      ['Other', 'Other'],
    ])
  })

  it('does not offer a form for an inactive customer', async () => {
    server({ [DETAIL]: () => jsonResponse(200, customer({ isActive: false })) })
    renderApp([`/customers/${CUSTOMER_ID}/payment`])

    expect(await findHeading('Ramesh Kumar is inactive')).toBeInTheDocument()
    expect(screen.queryByRole('button', { name: 'Save payment' })).not.toBeInTheDocument()
  })

  it('shows "Page not found" for an unknown customer and for an address that is not an id', async () => {
    server({ [DETAIL]: () => problem(404, 'Not found') })
    renderApp([`/customers/${CUSTOMER_ID}/payment`])
    expect(await findHeading('Page not found')).toBeInTheDocument()
  })

  it('shows "Page not found" for an address that is not an id, without asking the server', async () => {
    const api = server()
    renderApp(['/customers/xyz/payment'])

    expect(await findHeading('Page not found')).toBeInTheDocument()
    expect(api.calls.some((call) => call.path.includes('/xyz'))).toBe(false)
  })
})

describe('Record payment: the advance hint', () => {
  it('says nothing for an amount up to what is due', async () => {
    server()
    const user = await openForm()

    await enterAmount(user, '9000')

    expect(screen.queryByText(/advance credit/)).not.toBeInTheDocument()
  })

  it('explains that the extra above the due amount is kept as advance', async () => {
    server()
    const user = await openForm()

    await enterAmount(user, '12000')

    expect(screen.getByText(/More than the ₹9,000\.00 due\. The extra ₹3,000\.00 will be kept as advance credit/)).toBeInTheDocument()
    expect(amount()).toHaveAccessibleDescription(expect.stringContaining('advance credit'))
  })

  it('works out the extra to the paisa without floating point drift', async () => {
    server({ [DETAIL]: () => jsonResponse(200, customer({ balance: balanceOf(100.1, 0) })) })
    const user = await openForm()

    await enterAmount(user, '100.3')

    expect(screen.getByText(/The extra ₹0\.20 will be kept as advance credit/)).toBeInTheDocument()
  })

  it.each([
    ['settled', balanceOf(1500, 1500)],
    ['already in advance', balanceOf(1000, 1500)],
  ])('says nothing is due when the customer is %s', async (_name, balance) => {
    server({ [DETAIL]: () => jsonResponse(200, customer({ balance })) })
    const user = await openForm()

    await enterAmount(user, '500')

    expect(screen.getByText(/Nothing is due from this customer\. This payment will be kept as advance credit/)).toBeInTheDocument()
  })

  it('is only a hint: the payment can still be sent', async () => {
    const api = server()
    const user = await openForm()
    await enterAmount(user, '12000')

    await user.click(saveButton())

    await screen.findByText(/Receipt RCPT-000007/)
    expect(bodyOf(api.lastCall(PAYMENTS)).amount).toBe(12000)
  })
})

describe('Record payment: checking before sending', () => {
  it('refuses an empty amount and sends nothing', async () => {
    const api = server()
    const user = await openForm()

    await user.click(saveButton())

    expect(screen.getByText('Enter the amount received, like 5000 or 5000.50.')).toBeInTheDocument()
    expect(amount()).toHaveAttribute('aria-invalid', 'true')
    expect(api.count(PAYMENTS)).toBe(0)
  })

  it.each(['0', '0.00', 'abc', '5,000', '-100', '10.999', '₹500'])('refuses the amount "%s"', async (text) => {
    const api = server()
    const user = await openForm()
    await enterAmount(user, text)

    await user.click(saveButton())

    expect(screen.getByText('Enter the amount received, like 5000 or 5000.50.')).toBeInTheDocument()
    expect(api.count(PAYMENTS)).toBe(0)
  })

  it('clears the message when the amount is edited', async () => {
    server()
    const user = await openForm()
    await user.click(saveButton())

    await enterAmount(user, '5')

    expect(screen.queryByText('Enter the amount received, like 5000 or 5000.50.')).not.toBeInTheDocument()
  })

  it('needs a cheque number for a cheque, and no longer once another mode is chosen', async () => {
    const api = server()
    const user = await openForm()
    expect(screen.getByLabelText('Reference or transaction ID (optional)')).not.toHaveAttribute('aria-required')
    await enterAmount(user, '5000')

    await chooseOption(user, screen.getByLabelText('Payment mode'), 'Cheque')
    expect(screen.getByLabelText('Cheque number')).toHaveAttribute('aria-required', 'true')
    await user.click(saveButton())

    expect(screen.getByText('Enter the cheque number.')).toBeInTheDocument()
    expect(api.count(PAYMENTS)).toBe(0)

    await chooseOption(user, screen.getByLabelText('Payment mode'), 'Cash')

    expect(screen.queryByText('Enter the cheque number.')).not.toBeInTheDocument()
    expect(screen.getByLabelText('Reference or transaction ID (optional)')).toBeInTheDocument()
  })
})

describe('Record payment: saving', () => {
  it('sends exactly what was entered and then shows the receipt on the customer page', async () => {
    const api = server()
    const user = await openForm()
    await enterAmount(user, '5000')
    await chooseOption(user, screen.getByLabelText('Payment mode'), 'Upi')
    fireEvent.change(screen.getByLabelText('Payment date'), { target: { value: '2026-12-01' } })
    await user.type(screen.getByLabelText('Reference or transaction ID (optional)'), ' UTR12345 ')
    await user.type(screen.getByLabelText('Notes (optional)'), 'Part payment')

    await user.click(saveButton())

    expect(await screen.findByText('Receipt RCPT-000007: ₹5,000.00 received. ₹4,000.00 is still due.')).toBeInTheDocument()
    expect(await findHeading('Ramesh Kumar')).toBeInTheDocument()
    const body = bodyOf(api.lastCall(PAYMENTS))
    expect(isGuid(body.clientRequestId as string)).toBe(true)
    expect(body).toEqual({
      customerId: CUSTOMER_ID,
      amount: 5000,
      mode: 'Upi',
      paymentDate: '2026-12-01',
      referenceNumber: 'UTR12345',
      notes: 'Part payment',
      clientRequestId: body.clientRequestId,
    })
  })

  it('sends a cash payment with no reference or notes as null', async () => {
    const api = server()
    const user = await openForm()
    await enterAmount(user, '250.50')

    await user.click(saveButton())

    await screen.findByText(/Receipt RCPT-000007/)
    expect(bodyOf(api.lastCall(PAYMENTS))).toMatchObject({ amount: 250.5, mode: 'Cash', referenceNumber: null, notes: null, paymentDate: todayInIndia() })
  })

  it.each([
    ['still due', balanceOf(15000, 11000), '₹4,000.00 is still due.'],
    ['settled', balanceOf(15000, 15000), 'Nothing is due now.'],
    ['in advance', balanceOf(15000, 15500), '₹500.00 is held as advance.'],
  ])('tells the new balance in words when it is %s', async (_name, balance, sentence) => {
    server({ [PAYMENTS]: () => jsonResponse(201, receipt(balance)) })
    const user = await openForm()
    await enterAmount(user, '5000')

    await user.click(saveButton())

    const notice = await screen.findByText(/Receipt RCPT-000007/)
    expect(notice).toHaveTextContent(`Receipt RCPT-000007: ₹5,000.00 received. ${sentence}`)
    expect(notice.textContent).not.toMatch(/-\s*₹/) // an advance is words ("held as advance"), never a minus sign before the amount
  })

  it('shows the server message and keeps the form when the payment is refused', async () => {
    server({ [PAYMENTS]: () => problem(409, 'Conflict', 'Advance payments are not allowed for this customer.') })
    const user = await openForm()
    await enterAmount(user, '12000')

    await user.click(saveButton())

    expect(await screen.findByRole('alert')).toHaveTextContent('Advance payments are not allowed for this customer.')
    expect(amount()).toHaveValue('12000')
    expect(saveButton()).toBeEnabled()
  })

  it('shows a server message next to the box it is about, and removes it when the user edits', async () => {
    server({
      [PAYMENTS]: () => problem(400, 'Validation failed', 'One or more fields are not valid.', { errors: { amount: ['The amount is too large.'], referenceNumber: ['Reference is too long.'] } }),
    })
    const user = await openForm()
    await enterAmount(user, '5000')

    await user.click(saveButton())

    expect(await screen.findByRole('alert')).toHaveTextContent('One or more fields are not valid.')
    expect(amount()).toHaveAccessibleDescription('The amount is too large.')
    expect(screen.getByLabelText('Reference or transaction ID (optional)')).toHaveAccessibleDescription('Reference is too long.')

    await user.type(amount(), '0')

    expect(screen.queryByRole('alert')).not.toBeInTheDocument()
    expect(screen.queryByText('The amount is too large.')).not.toBeInTheDocument()
  })

  it('sends only one request when "Save payment" is double-clicked', async () => {
    let release: () => void = () => undefined
    const gate = new Promise<void>((resolve) => {
      release = resolve
    })
    const api = server({
      [PAYMENTS]: async () => {
        await gate
        return jsonResponse(201, receipt())
      },
    })
    const user = await openForm()
    await enterAmount(user, '5000')

    await user.dblClick(saveButton())

    expect(saveButton()).toBeDisabled()
    expect(saveButton()).toHaveTextContent('Saving payment…')
    expect(api.count(PAYMENTS)).toBe(1)

    release()
    await screen.findByText(/Receipt RCPT-000007/)
    expect(api.count(PAYMENTS)).toBe(1)
  })

  it('re-sends the SAME request id for the same payment after a failure, and a new id once anything changed', async () => {
    let attempt = 0
    const api = server({
      [PAYMENTS]: () => {
        attempt += 1
        if (attempt === 1) {
          return Promise.reject(new TypeError('Failed to fetch'))
        }
        return attempt === 2 ? problem(503, 'Service unavailable') : jsonResponse(201, receipt())
      },
    })
    const user = await openForm()
    await enterAmount(user, '5000')

    await user.click(saveButton()) // 1st try: the connection drops
    expect(await screen.findByRole('alert')).toHaveTextContent('It is safe to press “Save payment” again: the same payment is never recorded twice.')
    await user.click(saveButton()) // 2nd try, nothing changed
    await waitFor(() => expect(screen.getByRole('alert')).toHaveTextContent(/not reachable right now/))
    await user.type(amount(), '1') // now a different payment
    await user.click(saveButton())

    await screen.findByText(/Receipt RCPT-000007/)
    const ids = api.callsTo(PAYMENTS).map((call) => bodyOf(call).clientRequestId as string)
    expect(ids).toHaveLength(3)
    expect(ids.every(isGuid)).toBe(true)
    expect(ids[1]).toBe(ids[0])
    expect(ids[2]).not.toBe(ids[0])
  })
})
