import { fireEvent, screen, waitFor } from '@testing-library/react'
import { chooseOption } from '../../test/dropdown'
import { describe, expect, it } from 'vitest'
import type { UserSummary } from '../../api/types'
import { todayInIndia } from '../../lib/dates'
import { bodyOf, installFakeApi, jsonResponse, problem, type FakeHandler } from '../../test/fakeApi'
import { CUSTOMER_ID, customer, ledgerEntry, ledgerResponse, twoEntries } from '../../test/fixtures'
import { currentPath, findHeading, renderApp, sessionHandlers, staffUser } from '../../test/renderApp'

const DETAIL = `GET /api/v1/customers/${CUSTOMER_ID}`
const LEDGER = `GET /api/v1/customers/${CUSTOMER_ID}/ledger`
const ADJUST = `POST /api/v1/customers/${CUSTOMER_ID}/ledger/adjustments`

const added = () => ledgerEntry({ entryType: 'Adjustment', referenceNumber: 'ADJ-000003', debit: 500, balance: 9500, balanceStatus: 'Due' })

function server(extra: Record<string, FakeHandler> = {}, user?: UserSummary, inactive = false) {
  return installFakeApi({
    ...sessionHandlers(user),
    [DETAIL]: () => jsonResponse(200, customer({ isActive: !inactive })),
    [LEDGER]: () => jsonResponse(200, ledgerResponse(twoEntries())),
    [ADJUST]: () => jsonResponse(201, added()),
    ...extra,
  })
}

async function openForm(extra: Record<string, FakeHandler> = {}) {
  const api = server(extra)
  const user = renderApp([`/customers/${CUSTOMER_ID}/adjustment`])
  await findHeading('Add adjustment for Ramesh Kumar')
  return { api, user }
}

const typeInto = (label: string | RegExp, value: string) => fireEvent.change(screen.getByLabelText(label), { target: { value } })
const saveButton = () => screen.getByRole('button', { name: /save adjustment|saving adjustment/i })

describe('Add adjustment', () => {
  it('sends the direction, amount, date and reason, then returns to the customer with the new balance', async () => {
    const { api, user } = await openForm()

    typeInto(/Amount/, '500')
    typeInto('Reason', '  Wrong old balance entered  ')
    await user.click(saveButton())

    await waitFor(() => expect(api.count(ADJUST)).toBe(1))
    expect(bodyOf(api.lastCall(ADJUST))).toEqual({ direction: 'IncreaseDue', amount: 500, entryDate: todayInIndia(), reason: 'Wrong old balance entered' })
    expect(await screen.findByText('Adjustment ADJ-000003 added. Balance now: ₹9,500.00 due.')).toBeInTheDocument()
    expect(currentPath()).toBe(`/customers/${CUSTOMER_ID}`)
  })

  it('can decrease the due, and writes a balance that turned into an advance with the word advance', async () => {
    const { api, user } = await openForm({
      [ADJUST]: () => jsonResponse(201, ledgerEntry({ entryType: 'Adjustment', referenceNumber: 'ADJ-000004', credit: 10000, balance: -1000, balanceStatus: 'Advance' })),
    })

    await chooseOption(user, screen.getByLabelText('What should change'), 'DecreaseDue')
    typeInto(/Amount/, '10000.50')
    typeInto('Reason', 'Goodwill write-off')
    await user.click(saveButton())

    await waitFor(() => expect(bodyOf(api.lastCall(ADJUST))).toMatchObject({ direction: 'DecreaseDue', amount: 10000.5 }))
    expect(await screen.findByText('Adjustment ADJ-000004 added. Balance now: ₹1,000.00 advance.')).toBeInTheDocument()
  })

  it('asks for an amount above 0 and a real reason before calling the server', async () => {
    const { api, user } = await openForm()

    typeInto(/Amount/, '0')
    typeInto('Reason', 'x')
    await user.click(saveButton())

    expect(await screen.findByText('Enter the amount above 0 with at most 2 decimals, like 500 or 500.50.')).toBeInTheDocument()
    expect(screen.getByText('Write a reason of at least 5 characters, so the khata makes sense later.')).toBeInTheDocument()
    expect(api.count(ADJUST)).toBe(0)
  })

  it('rejects an amount with three decimals', async () => {
    const { api, user } = await openForm()

    typeInto(/Amount/, '12.345')
    typeInto('Reason', 'Valid reason here')
    await user.click(saveButton())

    expect(await screen.findByText(/Enter the amount above 0/)).toBeInTheDocument()
    expect(api.count(ADJUST)).toBe(0)
  })

  it('shows what the server says and keeps the typed values', async () => {
    const { user } = await openForm({
      [ADJUST]: () => problem(400, 'Validation failed', 'One or more fields are invalid.', { errors: { amount: ['Amount cannot be more than ₹999,999,999.99.'] } }),
    })

    typeInto(/Amount/, '5000000000')
    typeInto('Reason', 'Valid reason here')
    await user.click(saveButton())

    expect(await screen.findByText('Amount cannot be more than ₹999,999,999.99.')).toBeInTheDocument()
    expect(screen.getByLabelText(/Amount/)).toHaveValue('5000000000')
    expect(screen.getByLabelText('Reason')).toHaveValue('Valid reason here')
  })

  it('on a lost connection warns not to add the adjustment twice', async () => {
    const { user } = await openForm({ [ADJUST]: () => Promise.reject(new TypeError('Failed to fetch')) })

    typeInto(/Amount/, '500')
    typeInto('Reason', 'Valid reason here')
    await user.click(saveButton())

    expect(await screen.findByRole('alert')).toHaveTextContent("look at the customer's khata before trying again")
    expect(screen.getByLabelText(/Amount/)).toHaveValue('500')
  })

  it('sends one request even when Save is pressed twice quickly', async () => {
    let release: () => void = () => undefined
    const gate = new Promise<void>((resolve) => {
      release = resolve
    })
    const { api, user } = await openForm({
      [ADJUST]: async () => {
        await gate
        return jsonResponse(201, added())
      },
    })

    typeInto(/Amount/, '500')
    typeInto('Reason', 'Valid reason here')
    await user.dblClick(saveButton())

    expect(saveButton()).toBeDisabled()
    release()
    await waitFor(() => expect(currentPath()).toBe(`/customers/${CUSTOMER_ID}`))
    expect(api.count(ADJUST)).toBe(1)
  })

  it('does not allow a date in the future (the box stops at today)', async () => {
    await openForm()

    expect(screen.getByLabelText('Date')).toHaveAttribute('data-max', todayInIndia())
  })
})

describe('Add adjustment is for Admins and active customers only', () => {
  it('tells Staff that only an Admin can do this, without asking the server for the customer', async () => {
    const api = server({}, staffUser)
    renderApp([`/customers/${CUSTOMER_ID}/adjustment`])

    expect(await findHeading('Only an Admin can add an adjustment')).toBeInTheDocument()
    expect(screen.queryByLabelText(/Amount/)).not.toBeInTheDocument()
    expect(api.calls.some((call) => call.path.startsWith(`/api/v1/customers/${CUSTOMER_ID}`) && call.method === 'GET')).toBe(false)
  })

  it('does not offer the form for an inactive customer', async () => {
    server({}, undefined, true)
    renderApp([`/customers/${CUSTOMER_ID}/adjustment`])

    expect(await screen.findByRole('heading', { name: 'Ramesh Kumar is inactive' })).toBeInTheDocument()
    expect(screen.queryByLabelText(/Amount/)).not.toBeInTheDocument()
  })

  it('shows "Page not found" for an address that is not an id', async () => {
    server()
    renderApp(['/customers/12345/adjustment'])

    expect(await findHeading('Page not found')).toBeInTheDocument()
  })
})
