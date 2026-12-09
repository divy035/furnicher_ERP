import { fireEvent, screen, waitFor, within } from '@testing-library/react'
import { describe, expect, it } from 'vitest'
import type { LedgerEntry, UserSummary } from '../../api/types'
import { bodyOf, installFakeApi, jsonResponse, problem, type FakeHandler } from '../../test/fakeApi'
import { CUSTOMER_ID, PAYMENT_ID, SALE_ID, customer, ledgerEntry, ledgerResponse } from '../../test/fixtures'
import { findHeading, renderApp, sessionHandlers, staffUser } from '../../test/renderApp'

const DETAIL = `GET /api/v1/customers/${CUSTOMER_ID}`
const LEDGER = `GET /api/v1/customers/${CUSTOMER_ID}/ledger`

const sale = ledgerEntry({ entryDate: '2026-11-20', entryType: 'Sale', referenceNumber: 'INV-000001', description: 'Invoice INV-000001', debit: 15000, balance: 15000, balanceStatus: 'Due', saleId: SALE_ID })
const payment = ledgerEntry({ entryDate: '2026-12-01', entryType: 'Payment', referenceNumber: 'RCPT-000001', description: 'Payment RCPT-000001 (Cash)', credit: 6000, balance: 9000, balanceStatus: 'Due', paymentId: PAYMENT_ID })
const adjustment = ledgerEntry({ entryDate: '2026-12-02', entryType: 'Adjustment', referenceNumber: 'ADJ-000001', description: 'Adjustment: wrong old balance', debit: 500, balance: 9500, balanceStatus: 'Due', reason: 'Wrong old balance', canReverse: true })
const opening = ledgerEntry({ entryDate: '2026-11-01', entryType: 'OpeningBalance', referenceNumber: 'OPEN-000001', description: 'Opening balance', debit: 100, balance: 100, balanceStatus: 'Due', canReverse: true })
const reversedAdjustment = ledgerEntry({ entryDate: '2026-12-03', entryType: 'Adjustment', referenceNumber: 'ADJ-000002', description: 'Adjustment', debit: 50, balance: 9550, balanceStatus: 'Due', reversedByEntryId: 'e0000000-0000-4000-8000-0000000000ff', canReverse: false })

const entries: LedgerEntry[] = [opening, sale, payment, adjustment, reversedAdjustment]

function server(extra: Record<string, FakeHandler> = {}, user?: UserSummary, inactive = false) {
  return installFakeApi({
    ...sessionHandlers(user),
    [DETAIL]: () => jsonResponse(200, customer({ isActive: !inactive })),
    [LEDGER]: () => jsonResponse(200, ledgerResponse(entries)),
    ...extra,
  })
}

const table = () => screen.getByRole('table', { name: 'Ledger entries with running balance' })

function rowWithText(text: string): HTMLElement {
  const row = within(table()).getByText(text).closest('tr')
  if (!row) {
    throw new Error(`No row contains ${text}`)
  }
  return row
}

async function openCustomer(extra: Record<string, FakeHandler> = {}, user?: UserSummary, inactive = false) {
  const api = server(extra, user, inactive)
  const typist = renderApp([`/customers/${CUSTOMER_ID}`])
  await findHeading('Ramesh Kumar')
  await screen.findByRole('table', { name: 'Ledger entries with running balance' })
  return { api, user: typist }
}

const typeReason = (value: string) => fireEvent.change(screen.getByLabelText('Reason'), { target: { value } })

describe('Khata: links to the invoice and receipt', () => {
  it('links a sale row to its invoice and a payment row to its receipt; rows without one stay plain text', async () => {
    await openCustomer()

    expect(within(rowWithText('INV-000001')).getByRole('link', { name: 'INV-000001' })).toHaveAttribute('href', `/sales/${SALE_ID}`)
    expect(within(rowWithText('RCPT-000001')).getByRole('link', { name: 'RCPT-000001' })).toHaveAttribute('href', `/payments/${PAYMENT_ID}`)
    expect(within(table()).queryByRole('link', { name: 'ADJ-000001' })).not.toBeInTheDocument()
    expect(within(table()).queryByRole('link', { name: 'OPEN-000001' })).not.toBeInTheDocument()
  })
})

describe('Customer page: records and adjustment links', () => {
  it('links to this customer\'s invoices and receipts', async () => {
    await openCustomer()

    const links = screen.getByRole('navigation', { name: "This customer's records" })
    expect(within(links).getByRole('link', { name: 'Invoices' })).toHaveAttribute('href', `/sales?customerId=${CUSTOMER_ID}`)
    expect(within(links).getByRole('link', { name: 'Receipts' })).toHaveAttribute('href', `/payments?customerId=${CUSTOMER_ID}`)
  })

  it('offers "Add adjustment" to an Admin only', async () => {
    await openCustomer()
    expect(screen.getByRole('link', { name: 'Add adjustment' })).toHaveAttribute('href', `/customers/${CUSTOMER_ID}/adjustment`)
  })

  it('does not offer "Add adjustment" to Staff', async () => {
    await openCustomer({}, staffUser)
    expect(screen.queryByRole('link', { name: 'Add adjustment' })).not.toBeInTheDocument()
  })

  it('does not offer "Add adjustment" for an inactive customer', async () => {
    await openCustomer({}, undefined, true)
    expect(screen.queryByRole('link', { name: 'Add adjustment' })).not.toBeInTheDocument()
  })
})

describe('Khata: reverse an opening balance or an adjustment (Admin)', () => {
  it('offers "Reverse this entry" only on entries the server says can be reversed', async () => {
    await openCustomer()

    expect(within(rowWithText('ADJ-000001')).getByRole('button', { name: 'Reverse this entry' })).toBeInTheDocument()
    expect(within(rowWithText('OPEN-000001')).getByRole('button', { name: 'Reverse this entry' })).toBeInTheDocument()
    expect(within(rowWithText('INV-000001')).queryByRole('button', { name: 'Reverse this entry' })).not.toBeInTheDocument()
    expect(within(rowWithText('RCPT-000001')).queryByRole('button', { name: 'Reverse this entry' })).not.toBeInTheDocument()
    expect(within(rowWithText('ADJ-000002')).queryByRole('button', { name: 'Reverse this entry' })).not.toBeInTheDocument()
    expect(screen.getAllByRole('button', { name: 'Reverse this entry' })).toHaveLength(2)
  })

  it('never shows the button to Staff, even for an entry that can be reversed', async () => {
    await openCustomer({}, staffUser)

    expect(screen.queryByRole('button', { name: 'Reverse this entry' })).not.toBeInTheDocument()
  })

  it('needs a reason, sends it, refreshes the khata and the balance, and tells what happened', async () => {
    let reversed = false
    const { api, user } = await openCustomer({
      [`POST /api/v1/customers/${CUSTOMER_ID}/ledger/${adjustment.id}/reverse`]: () => {
        reversed = true
        return jsonResponse(200, ledgerEntry({ entryType: 'Adjustment', referenceNumber: 'ADJ-000001', credit: 500 }))
      },
      [LEDGER]: () => jsonResponse(200, ledgerResponse(reversed ? [...entries.slice(0, 3), { ...adjustment, canReverse: false, reversedByEntryId: 'x' }] : entries)),
    })
    const detailCallsBefore = api.count(DETAIL)

    await user.click(within(rowWithText('ADJ-000001')).getByRole('button', { name: 'Reverse this entry' }))
    expect(screen.getByRole('group', { name: 'Reverse ADJ-000001?' })).toBeInTheDocument()

    typeReason('abc')
    await user.click(screen.getByRole('button', { name: 'Yes, reverse entry' }))
    expect(await screen.findByText('Write a reason of at least 5 characters, so the history makes sense later.')).toBeInTheDocument()
    expect(api.count(`POST /api/v1/customers/${CUSTOMER_ID}/ledger/${adjustment.id}/reverse`)).toBe(0)

    typeReason('  Entered by mistake  ')
    await user.click(screen.getByRole('button', { name: 'Yes, reverse entry' }))

    expect(await screen.findByText(/ADJ-000001 reversed\./)).toBeInTheDocument()
    expect(bodyOf(api.lastCall(`POST /api/v1/customers/${CUSTOMER_ID}/ledger/${adjustment.id}/reverse`))).toEqual({ reason: 'Entered by mistake' })
    await waitFor(() => expect(screen.queryByRole('group', { name: 'Reverse ADJ-000001?' })).not.toBeInTheDocument())
    await waitFor(() => expect(within(rowWithText('ADJ-000001')).queryByRole('button', { name: 'Reverse this entry' })).not.toBeInTheDocument())
    expect(api.count(DETAIL)).toBeGreaterThan(detailCallsBefore) // the balance at the top was loaded again
  })

  it('only one entry is open for reversing at a time, and Cancel closes it without calling the server', async () => {
    const { api, user } = await openCustomer()

    await user.click(within(rowWithText('ADJ-000001')).getByRole('button', { name: 'Reverse this entry' }))
    await user.click(within(rowWithText('OPEN-000001')).getByRole('button', { name: 'Reverse this entry' }))

    expect(screen.getAllByRole('group', { name: /^Reverse / })).toHaveLength(1)
    expect(screen.getByRole('group', { name: 'Reverse OPEN-000001?' })).toBeInTheDocument()

    await user.click(within(screen.getByRole('group', { name: 'Reverse OPEN-000001?' })).getByRole('button', { name: 'Cancel' }))

    expect(screen.queryByRole('group', { name: /^Reverse / })).not.toBeInTheDocument()
    expect(api.calls.some((call) => call.method === 'POST' && call.path.includes('/reverse'))).toBe(false)
  })

  it('shows the server message inside the box and keeps the reason when the server refuses', async () => {
    const { user } = await openCustomer({
      [`POST /api/v1/customers/${CUSTOMER_ID}/ledger/${adjustment.id}/reverse`]: () => problem(403, 'Not allowed', 'You do not have permission to do this.'),
    })

    await user.click(within(rowWithText('ADJ-000001')).getByRole('button', { name: 'Reverse this entry' }))
    typeReason('Entered by mistake')
    await user.click(screen.getByRole('button', { name: 'Yes, reverse entry' }))

    expect(await screen.findByRole('alert')).toHaveTextContent('You do not have permission to do this.')
    expect(screen.getByLabelText('Reason')).toHaveValue('Entered by mistake')
  })

  it('when the entry was reversed a moment ago, shows the message and loads the khata again', async () => {
    let already = false
    const { api, user } = await openCustomer({
      [`POST /api/v1/customers/${CUSTOMER_ID}/ledger/${adjustment.id}/reverse`]: () => {
        already = true
        return problem(409, 'Conflict', 'Entry ADJ-000001 has already been reversed.')
      },
      [LEDGER]: () => jsonResponse(200, ledgerResponse(already ? [...entries.slice(0, 3), { ...adjustment, canReverse: false, reversedByEntryId: 'x' }] : entries)),
    })
    const ledgerCallsBefore = api.count(LEDGER)

    await user.click(within(rowWithText('ADJ-000001')).getByRole('button', { name: 'Reverse this entry' }))
    typeReason('Entered by mistake')
    await user.click(screen.getByRole('button', { name: 'Yes, reverse entry' }))

    expect(await screen.findByRole('alert')).toHaveTextContent('Entry ADJ-000001 has already been reversed.')
    await waitFor(() => expect(api.count(LEDGER)).toBeGreaterThan(ledgerCallsBefore))
    await waitFor(() => expect(within(rowWithText('ADJ-000001')).getByText('Reversed')).toBeInTheDocument())
  })
})
