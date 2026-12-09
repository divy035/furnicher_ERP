import { fireEvent, screen, waitFor, within } from '@testing-library/react'
import { describe, expect, it } from 'vitest'
import type { LedgerResponse } from '../../api/types'
import { installFakeApi, jsonResponse, problem, queryOf, type FakeHandler } from '../../test/fakeApi'
import { CUSTOMER_ID, customer, ledgerEntry, ledgerResponse, twoEntries } from '../../test/fixtures'
import { findHeading, renderApp, sessionHandlers } from '../../test/renderApp'

const LEDGER = `GET /api/v1/customers/${CUSTOMER_ID}/ledger`

function server(ledger: (query: URLSearchParams) => LedgerResponse | Response = () => ledgerResponse(twoEntries()), extra: Record<string, FakeHandler> = {}) {
  return installFakeApi({
    ...sessionHandlers(),
    [`GET /api/v1/customers/${CUSTOMER_ID}`]: () => jsonResponse(200, customer()),
    [LEDGER]: (call) => {
      const result = ledger(queryOf(call))
      return result instanceof Response ? result : jsonResponse(200, result)
    },
    ...extra,
  })
}

const table = () => screen.getByRole('table', { name: 'Ledger entries with running balance' })
const cellsOf = (row: HTMLElement) => within(row).getAllByRole('cell').map((cell) => cell.textContent)

function rowWithText(text: string): HTMLElement {
  const row = within(table()).getByText(text).closest('tr')
  if (!row) {
    throw new Error(`No row contains ${text}`)
  }
  return row
}

async function openLedger(entries?: Parameters<typeof renderApp>[0]) {
  const user = renderApp(entries ?? [`/customers/${CUSTOMER_ID}`])
  await findHeading('Ramesh Kumar')
  return user
}

describe('Khata (ledger)', () => {
  it('asks for the newest entries first-in-view: page 1, 100 entries, no filters', async () => {
    const api = server()
    await openLedger()
    await screen.findByRole('table', { name: 'Ledger entries with running balance' })

    expect(Object.fromEntries(queryOf(api.lastCall(LEDGER)))).toEqual({ page: '1', pageSize: '100' })
  })

  it('shows every entry with debit, credit and the running balance after it', async () => {
    server()
    await openLedger()
    await screen.findByRole('table', { name: 'Ledger entries with running balance' })

    expect(within(table()).getAllByRole('columnheader').map((h) => h.textContent)).toEqual([
      'Date',
      'Reference',
      'Description',
      'Charged (Debit)',
      'Received (Credit)',
      'Balance',
    ])
    expect(cellsOf(rowWithText('INV-000001'))).toEqual(['20 Nov 2026', 'INV-000001', 'Invoice INV-000001 Sale', '₹15,000.00', '', '₹15,000.00 Due'])
    expect(cellsOf(rowWithText('RCPT-000001'))).toEqual(['01 Dec 2026', 'RCPT-000001', 'Payment RCPT-000001 (Cash) Payment', '', '₹6,000.00', '₹9,000.00 Due'])
  })

  it('shows the totals and the balance now at the bottom', async () => {
    server()
    await openLedger()
    await screen.findByRole('table', { name: 'Ledger entries with running balance' })

    const totals = within(table()).getByRole('row', { name: /Totals for the entries shown/ })
    expect(totals).toHaveTextContent('₹15,000.00')
    expect(totals).toHaveTextContent('₹6,000.00')
    expect(within(table()).getByRole('row', { name: /Balance now/ })).toHaveTextContent('₹9,000.00 Due')
  })

  it('writes an advance as an amount with the word Advance, never as a minus sign', async () => {
    server(() =>
      ledgerResponse([
        ledgerEntry({ entryType: 'Sale', referenceNumber: 'INV-000009', description: 'Invoice INV-000009', debit: 1000, balance: 1000, balanceStatus: 'Due' }),
        ledgerEntry({ entryType: 'Payment', referenceNumber: 'RCPT-000009', description: 'Payment', credit: 1500, balance: -500, balanceStatus: 'Advance' }),
      ]),
    )
    await openLedger()
    await screen.findByRole('table', { name: 'Ledger entries with running balance' })

    const balance = within(rowWithText('RCPT-000009')).getAllByRole('cell')[5]
    expect(balance).toHaveTextContent('₹500.00 Advance')
    expect(balance).not.toHaveTextContent('-')
    expect(within(table()).getByRole('row', { name: /Balance now/ })).toHaveTextContent('₹500.00 Advance')
  })

  it('shows a settled balance as Settled', async () => {
    server(() =>
      ledgerResponse([
        ledgerEntry({ entryType: 'Sale', referenceNumber: 'INV-000010', description: 'Invoice', debit: 500, balance: 500, balanceStatus: 'Due' }),
        ledgerEntry({ entryType: 'Payment', referenceNumber: 'RCPT-000010', description: 'Payment', credit: 500, balance: 0, balanceStatus: 'Settled' }),
      ]),
    )
    await openLedger()
    await screen.findByRole('table', { name: 'Ledger entries with running balance' })

    expect(within(rowWithText('RCPT-000010')).getAllByRole('cell')[5]).toHaveTextContent('₹0.00 Settled')
  })

  it('marks a reversed entry and the entry that reverses it, with the reason', async () => {
    const sale = ledgerEntry({ entryType: 'Sale', referenceNumber: 'INV-000007', description: 'Invoice INV-000007', debit: 5000, balance: 5000, balanceStatus: 'Due', reversedByEntryId: 'r-1' })
    const cancel = ledgerEntry({
      entryType: 'SaleCancellation',
      referenceNumber: 'INV-000007',
      description: 'Cancelled INV-000007',
      credit: 5000,
      balance: 0,
      balanceStatus: 'Settled',
      reversesEntryId: sale.id,
      reason: 'Wrong item delivered',
    })
    server(() => ledgerResponse([sale, cancel]))
    await openLedger()
    await screen.findByRole('table', { name: 'Ledger entries with running balance' })

    const saleRow = rowWithText('Invoice INV-000007')
    expect(within(saleRow).getByText('Reversed')).toBeInTheDocument()
    expect(within(saleRow).queryByText('Reversal')).not.toBeInTheDocument()
    const cancelRow = rowWithText('Cancelled INV-000007')
    expect(within(cancelRow).getByText('Sale cancelled')).toBeInTheDocument()
    expect(within(cancelRow).getByText('Reversal')).toBeInTheDocument()
    expect(within(cancelRow).getByText('Reason: Wrong item delivered')).toBeInTheDocument()
  })

  describe('when there are no entries', () => {
    it('says how to start the khata', async () => {
      server(() => ledgerResponse([]))
      await openLedger()

      expect(await screen.findByText('No entries yet. Add a sale or record a payment to start this khata.')).toBeInTheDocument()
      expect(screen.queryByRole('table', { name: 'Ledger entries with running balance' })).not.toBeInTheDocument()
    })

    it('says nothing matches when filters are on', async () => {
      server((q) => (q.has('types') ? ledgerResponse([]) : ledgerResponse(twoEntries())))
      const user = await openLedger()
      await screen.findByRole('table', { name: 'Ledger entries with running balance' })

      await user.click(screen.getByRole('checkbox', { name: 'Adjustments' }))

      expect(await screen.findByText('No entries match these filters.')).toBeInTheDocument()
    })
  })

  describe('filters', () => {
    it('limits the entries to a date range, and shows the balance brought forward from before it', async () => {
      const api = server((q) => {
        const from = q.get('from')
        const to = q.get('to')
        const response = ledgerResponse([twoEntries()[1]!])
        response.period = { ...response.period, from, to, broughtForward: 15000 }
        return response
      })
      await openLedger()
      await screen.findByRole('table', { name: 'Ledger entries with running balance' })
      expect(within(table()).queryByText('Brought forward')).not.toBeInTheDocument() // no start date, so nothing is "brought forward"

      fireEvent.change(screen.getByLabelText('From date'), { target: { value: '2026-12-01' } })
      fireEvent.change(screen.getByLabelText('To date'), { target: { value: '2026-12-31' } })

      await waitFor(() => expect(queryOf(api.lastCall(LEDGER)).get('to')).toBe('2026-12-31'))
      expect(queryOf(api.lastCall(LEDGER)).get('from')).toBe('2026-12-01')
      const brought = await screen.findByText('Brought forward')
      expect(cellsOf(brought.closest('tr') as HTMLElement)).toEqual(['01 Dec 2026', '', 'Brought forward', '', '', '₹15,000.00 Due'])
      expect(within(table()).getByRole('row', { name: /Balance at the end of 31 Dec 2026/ })).toBeInTheDocument()
    })

    it('limits the entries to the chosen kinds, sending each kind as a repeated "types" value', async () => {
      const api = server()
      const user = await openLedger()
      await screen.findByRole('table', { name: 'Ledger entries with running balance' })
      const group = screen.getByRole('group', { name: 'Show only' })
      expect(within(group).getAllByRole('checkbox').map((c) => (c as HTMLInputElement).labels?.[0]?.textContent)).toEqual([
        'Sales',
        'Payments',
        'Opening balance',
        'Adjustments',
        'Cancelled sales',
        'Reversed payments',
      ])

      await user.click(within(group).getByRole('checkbox', { name: 'Sales' }))
      await user.click(within(group).getByRole('checkbox', { name: 'Payments' }))

      await waitFor(() => expect(queryOf(api.lastCall(LEDGER)).getAll('types')).toEqual(['Sale', 'Payment']))

      await user.click(within(group).getByRole('checkbox', { name: 'Sales' }))

      await waitFor(() => expect(queryOf(api.lastCall(LEDGER)).getAll('types')).toEqual(['Payment']))
    })

    it('sends the kind names the API understands for every checkbox', async () => {
      const api = server()
      const user = await openLedger()
      await screen.findByRole('table', { name: 'Ledger entries with running balance' })
      const group = screen.getByRole('group', { name: 'Show only' })

      for (const box of within(group).getAllByRole('checkbox')) {
        await user.click(box)
      }

      await waitFor(() => expect(queryOf(api.lastCall(LEDGER)).getAll('types')).toHaveLength(6))
      expect(queryOf(api.lastCall(LEDGER)).getAll('types')).toEqual(['Sale', 'Payment', 'OpeningBalance', 'Adjustment', 'SaleCancellation', 'PaymentReversal'])
    })

    it('shows "Clear filters" only while a filter is on, and clearing restores everything', async () => {
      const api = server()
      const user = await openLedger()
      await screen.findByRole('table', { name: 'Ledger entries with running balance' })
      expect(screen.queryByRole('button', { name: 'Clear filters' })).not.toBeInTheDocument()

      fireEvent.change(screen.getByLabelText('From date'), { target: { value: '2026-12-01' } })
      await user.click(screen.getByRole('checkbox', { name: 'Payments' }))
      await user.click(await screen.findByRole('button', { name: 'Clear filters' }))

      expect(screen.getByLabelText('From date')).toHaveValue('')
      expect(screen.getByRole('checkbox', { name: 'Payments' })).not.toBeChecked()
      expect(screen.queryByRole('button', { name: 'Clear filters' })).not.toBeInTheDocument()
      await waitFor(() => expect(Object.fromEntries(queryOf(api.lastCall(LEDGER)))).toEqual({ page: '1', pageSize: '100' }))
    })

    it('refuses a "From" date after the "To" date and does not ask the server for it', async () => {
      const api = server()
      await openLedger()
      await screen.findByRole('table', { name: 'Ledger entries with running balance' })

      fireEvent.change(screen.getByLabelText('From date'), { target: { value: '2026-12-10' } })
      fireEvent.change(screen.getByLabelText('To date'), { target: { value: '2026-12-01' } })

      expect(await screen.findByRole('alert')).toHaveTextContent(/“From” date must be on or before the “To” date/)
      expect(api.callsTo(LEDGER).some((call) => queryOf(call).get('from') === '2026-12-10' && queryOf(call).get('to') === '2026-12-01')).toBe(false)

      fireEvent.change(screen.getByLabelText('To date'), { target: { value: '2026-12-20' } })

      await waitFor(() => expect(screen.queryByRole('alert')).not.toBeInTheDocument())
      await waitFor(() => expect(queryOf(api.lastCall(LEDGER)).get('to')).toBe('2026-12-20'))
    })
  })

  describe('many entries', () => {
    const byPage = (q: URLSearchParams) => {
      const page = Number(q.get('page'))
      return ledgerResponse([ledgerEntry({ referenceNumber: `INV-P${page}`, description: `Entry on page ${page}`, debit: 100, balance: 100, balanceStatus: 'Due' })], {}, { page, totalCount: 201, totalPages: 3 })
    }

    it('opens the NEWEST page, not the oldest', async () => {
      const api = server(byPage)
      await openLedger()

      expect(await screen.findByText('Entry on page 3')).toBeInTheDocument()
      expect(screen.queryByText('Entry on page 1')).not.toBeInTheDocument()
      expect(screen.getByText('Page 3 of 3')).toBeInTheDocument()
      expect(screen.getByText('Entries 201-201 of 201')).toBeInTheDocument()
      expect(queryOf(api.lastCall(LEDGER)).get('page')).toBe('3')
    })

    it('moves to older and newer entries', async () => {
      const api = server(byPage)
      const user = await openLedger()
      await screen.findByText('Entry on page 3')
      // The page buttons are looked up again each time: while a page loads they are replaced by "Loading the khata…".
      const nav = () => screen.getByRole('navigation', { name: 'Ledger pages' })
      expect(within(nav()).getByRole('button', { name: 'Newer entries' })).toBeDisabled()

      await user.click(within(nav()).getByRole('button', { name: 'Older entries' }))

      expect(await screen.findByText('Entry on page 2')).toBeInTheDocument()
      expect(queryOf(api.lastCall(LEDGER)).get('page')).toBe('2')
      expect(screen.getByText('Entries 101-101 of 201')).toBeInTheDocument()

      await user.click(within(nav()).getByRole('button', { name: 'Newer entries' }))

      expect(await screen.findByText('Entry on page 3')).toBeInTheDocument()
    })

    it('goes back to the newest page of the new result when a filter changes', async () => {
      const api = server(byPage)
      const user = await openLedger()
      await screen.findByText('Entry on page 3')
      await user.click(within(screen.getByRole('navigation', { name: 'Ledger pages' })).getByRole('button', { name: 'Older entries' }))
      await screen.findByText('Entry on page 2')

      await user.click(screen.getByRole('checkbox', { name: 'Sales' }))

      await waitFor(() => expect(queryOf(api.lastCall(LEDGER)).getAll('types')).toEqual(['Sale']))
      expect(await screen.findByText('Entry on page 3')).toBeInTheDocument()
      expect(queryOf(api.lastCall(LEDGER)).get('page')).toBe('3')
    })
  })

  describe('loading and errors', () => {
    it('says "Loading the khata…" while waiting', async () => {
      let release: () => void = () => undefined
      const gate = new Promise<void>((resolve) => {
        release = resolve
      })
      server(undefined, {
        [LEDGER]: async () => {
          await gate
          return jsonResponse(200, ledgerResponse(twoEntries()))
        },
      })
      await openLedger()

      expect(await screen.findByText('Loading the khata…')).toBeInTheDocument()

      release()
      expect(await screen.findByRole('table', { name: 'Ledger entries with running balance' })).toBeInTheDocument()
      expect(screen.queryByText('Loading the khata…')).not.toBeInTheDocument()
    })

    it('explains a failure, keeps the customer details visible, and loads again on "Try again"', async () => {
      let down = true
      server(() => (down ? problem(500, 'Server error') : ledgerResponse(twoEntries())))
      const user = await openLedger()

      const alert = await screen.findByRole('alert')
      expect(alert).toHaveTextContent('Could not load the khata.')
      expect(screen.getByRole('heading', { level: 1, name: 'Ramesh Kumar' })).toBeInTheDocument()

      down = false
      await user.click(within(alert).getByRole('button', { name: 'Try again' }))

      expect(await screen.findByRole('table', { name: 'Ledger entries with running balance' })).toBeInTheDocument()
      expect(screen.queryByRole('alert')).not.toBeInTheDocument()
    })
  })
})
