import { screen, waitFor, within } from '@testing-library/react'
import { describe, expect, it } from 'vitest'
import type { UserSummary } from '../../api/types'
import { installFakeApi, jsonResponse, problem, type FakeHandler } from '../../test/fakeApi'
import { CUSTOMER_ID, balanceOf, customer, ledgerResponse, twoEntries } from '../../test/fixtures'
import { currentPath, currentState, findHeading, renderApp, sessionHandlers, staffUser } from '../../test/renderApp'

const DETAIL = `GET /api/v1/customers/${CUSTOMER_ID}`
const LEDGER = `GET /api/v1/customers/${CUSTOMER_ID}/ledger`
const DEACTIVATE = `POST /api/v1/customers/${CUSTOMER_ID}/deactivate`
const ACTIVATE = `POST /api/v1/customers/${CUSTOMER_ID}/activate`

function server(extra: Record<string, FakeHandler> = {}, user?: UserSummary) {
  return installFakeApi({
    ...sessionHandlers(user),
    [DETAIL]: () => jsonResponse(200, customer()),
    [LEDGER]: () => jsonResponse(200, ledgerResponse(twoEntries())),
    ...extra,
  })
}

describe('Customer page', () => {
  it('shows the customer, what was billed and received, and a balance with its word', async () => {
    server()
    renderApp([`/customers/${CUSTOMER_ID}`])

    expect(await findHeading('Ramesh Kumar')).toBeInTheDocument()
    expect(screen.getByText(/C-00012 · 98765 43210/)).toBeInTheDocument()

    const summary = screen.getByLabelText('Balance summary')
    expect(within(summary).getByText('Total billed').nextElementSibling).toHaveTextContent('₹15,000.00')
    expect(within(summary).getByText('Total received').nextElementSibling).toHaveTextContent('₹6,000.00')
    expect(within(summary).getByText('Balance').nextElementSibling).toHaveTextContent('₹9,000.00 Due')
  })

  it('writes an advance as a positive amount with the word Advance, and a zero balance as Settled', async () => {
    server({ [DETAIL]: () => jsonResponse(200, customer({ balance: balanceOf(1000, 1500) })) })
    renderApp([`/customers/${CUSTOMER_ID}`])

    await findHeading('Ramesh Kumar')

    const balance = within(screen.getByLabelText('Balance summary')).getByText('Balance').nextElementSibling
    expect(balance).toHaveTextContent('₹500.00 Advance')
    expect(balance).not.toHaveTextContent('-')
  })

  it('writes a zero balance as Settled', async () => {
    server({ [DETAIL]: () => jsonResponse(200, customer({ balance: balanceOf(1500, 1500) })) })
    renderApp([`/customers/${CUSTOMER_ID}`])

    await findHeading('Ramesh Kumar')

    expect(within(screen.getByLabelText('Balance summary')).getByText('Balance').nextElementSibling).toHaveTextContent('₹0.00 Settled')
  })

  it('shows address, email and notes only when they exist, and the date the customer was added in Indian time', async () => {
    server({ [DETAIL]: () => jsonResponse(200, customer({ address: 'Shop 4\nMain Road', email: 'r@example.com' })) })
    renderApp([`/customers/${CUSTOMER_ID}`])
    await findHeading('Ramesh Kumar')

    const details = screen.getByLabelText('Customer details')

    expect(within(details).getByText('Address')).toBeInTheDocument()
    expect(details).toHaveTextContent('Shop 4')
    expect(within(details).getByText('Email')).toBeInTheDocument()
    expect(within(details).queryByText('Notes')).not.toBeInTheDocument()
    expect(details).toHaveTextContent('Customer since05 Mar 2026') // 20:00 UTC on 4 March is already 5 March in India
  })

  it('offers the three things staff do most: add a sale, record a payment, edit details', async () => {
    server()
    renderApp([`/customers/${CUSTOMER_ID}`])
    await findHeading('Ramesh Kumar')

    expect(screen.getByRole('link', { name: '+ Add sale' })).toHaveAttribute('href', `/customers/${CUSTOMER_ID}/sale`)
    expect(screen.getByRole('link', { name: '+ Record payment' })).toHaveAttribute('href', `/customers/${CUSTOMER_ID}/payment`)
    expect(screen.getByRole('link', { name: 'Edit details' })).toHaveAttribute('href', `/customers/${CUSTOMER_ID}/edit`)
    expect(screen.getByRole('link', { name: '← All customers' })).toHaveAttribute('href', '/customers')
  })

  it('shows "Page not found" for a customer that does not exist, and for an address that is not an id', async () => {
    server({ [DETAIL]: () => problem(404, 'Not found', 'Customer not found.') })
    renderApp([`/customers/${CUSTOMER_ID}`])

    expect(await findHeading('Page not found')).toBeInTheDocument()
  })

  it('shows "Page not found" for an address that is not an id, without asking the server', async () => {
    const api = server()
    renderApp(['/customers/12345'])

    expect(await findHeading('Page not found')).toBeInTheDocument()
    expect(api.calls.some((call) => call.path.includes('12345'))).toBe(false)
  })

  it('explains a load failure and loads again on "Try again"', async () => {
    let down = true
    server({ [DETAIL]: () => (down ? problem(500, 'Server error') : jsonResponse(200, customer())) })
    const user = renderApp([`/customers/${CUSTOMER_ID}`])

    expect(await screen.findByRole('alert')).toHaveTextContent('Could not load this customer.')

    down = false
    await user.click(screen.getByRole('button', { name: 'Try again' }))

    expect(await findHeading('Ramesh Kumar')).toBeInTheDocument()
  })

  describe('success message from the previous screen', () => {
    it('is shown once, can be dismissed, and is removed from the history entry so a reload does not repeat it', async () => {
      server()
      const user = renderApp([{ pathname: `/customers/${CUSTOMER_ID}`, state: { notice: 'Invoice INV-000012 created for ₹47,500.00.' } }])

      expect(await screen.findByText('Invoice INV-000012 created for ₹47,500.00.')).toBeInTheDocument()
      await waitFor(() => expect(currentState()).toBe('null'))
      expect(currentPath()).toBe(`/customers/${CUSTOMER_ID}`)

      await user.click(screen.getByRole('button', { name: 'Dismiss message' }))

      expect(screen.queryByText('Invoice INV-000012 created for ₹47,500.00.')).not.toBeInTheDocument()
    })

    it('is not shown when the page is opened normally', async () => {
      server()
      renderApp([`/customers/${CUSTOMER_ID}`])
      await findHeading('Ramesh Kumar')

      expect(screen.queryByRole('button', { name: 'Dismiss message' })).not.toBeInTheDocument()
    })

    it.each([
      ['a number', 42],
      ['an empty text', ''],
      ['an overlong text', 'x'.repeat(600)],
      ['an object', { text: 'hi' }],
    ])('ignores a notice that is %s', async (_name, notice) => {
      server()
      renderApp([{ pathname: `/customers/${CUSTOMER_ID}`, state: { notice } }])
      await findHeading('Ramesh Kumar')

      expect(screen.queryByRole('button', { name: 'Dismiss message' })).not.toBeInTheDocument()
    })
  })

  describe('an inactive customer', () => {
    const inactive = () => jsonResponse(200, customer({ isActive: false, balance: balanceOf(1500, 1500) }))

    it('hides "Add sale" and "Record payment" and says why', async () => {
      server({ [DETAIL]: inactive })
      renderApp([`/customers/${CUSTOMER_ID}`])
      await findHeading('Ramesh Kumar')

      expect(screen.queryByRole('link', { name: '+ Add sale' })).not.toBeInTheDocument()
      expect(screen.queryByRole('link', { name: '+ Record payment' })).not.toBeInTheDocument()
      expect(screen.getByText('Inactive')).toBeInTheDocument()
      expect(screen.getByText(/This customer is inactive, so sales and payments cannot be added\. Activate the customer to continue\./)).toBeInTheDocument()
      expect(screen.getByRole('link', { name: 'Edit details' })).toBeInTheDocument()
    })

    it('tells Staff to ask an Admin, and gives them no activate button', async () => {
      server({ [DETAIL]: inactive }, staffUser)
      renderApp([`/customers/${CUSTOMER_ID}`])
      await findHeading('Ramesh Kumar')

      expect(screen.getByText(/Ask an Admin to activate the customer\./)).toBeInTheDocument()
      expect(screen.queryByRole('button', { name: /activate/i })).not.toBeInTheDocument()
    })
  })

  describe('deactivate and activate (Admin only)', () => {
    it('gives Staff no deactivate button', async () => {
      server({}, staffUser)
      renderApp([`/customers/${CUSTOMER_ID}`])
      await findHeading('Ramesh Kumar')

      expect(screen.queryByRole('button', { name: /activate/i })).not.toBeInTheDocument()
    })

    it('asks "Are you sure?" first, and Cancel closes the question without sending anything', async () => {
      const api = server()
      const user = renderApp([`/customers/${CUSTOMER_ID}`])
      await findHeading('Ramesh Kumar')

      await user.click(screen.getByRole('button', { name: 'Deactivate customer' }))

      const panel = screen.getByRole('group', { name: 'Deactivate Ramesh Kumar?' })
      expect(panel).toHaveTextContent('The balance must be ₹0.00 first.')
      expect(screen.queryByRole('button', { name: 'Deactivate customer' })).not.toBeInTheDocument()

      await user.click(within(panel).getByRole('button', { name: 'Cancel' }))

      expect(screen.queryByRole('group', { name: 'Deactivate Ramesh Kumar?' })).not.toBeInTheDocument()
      expect(screen.getByRole('button', { name: 'Deactivate customer' })).toBeInTheDocument()
      expect(api.count(DEACTIVATE)).toBe(0)
    })

    it('deactivates after confirmation and then shows the customer as inactive, without sale and payment buttons', async () => {
      let active = true
      const api = server({
        [DETAIL]: () => jsonResponse(200, customer({ isActive: active, balance: balanceOf(1500, 1500) })),
        [DEACTIVATE]: () => {
          active = false
          return jsonResponse(200, customer({ isActive: false }))
        },
      })
      const user = renderApp([`/customers/${CUSTOMER_ID}`])
      await findHeading('Ramesh Kumar')

      await user.click(screen.getByRole('button', { name: 'Deactivate customer' }))
      await user.click(screen.getByRole('button', { name: 'Yes, deactivate' }))

      expect(await screen.findByRole('button', { name: 'Activate customer' })).toBeInTheDocument()
      expect(screen.getByText('Inactive')).toBeInTheDocument()
      expect(screen.queryByRole('link', { name: '+ Add sale' })).not.toBeInTheDocument()
      expect(screen.queryByRole('group', { name: /Deactivate/ })).not.toBeInTheDocument()
      expect(api.count(DEACTIVATE)).toBe(1)
    })

    it('shows the server reason inside the question when deactivating is refused, and the question stays open', async () => {
      const api = server({ [DEACTIVATE]: () => problem(409, 'Conflict', 'The balance must be ₹0.00 before this customer can be deactivated.') })
      const user = renderApp([`/customers/${CUSTOMER_ID}`])
      await findHeading('Ramesh Kumar')
      await user.click(screen.getByRole('button', { name: 'Deactivate customer' }))

      await user.click(screen.getByRole('button', { name: 'Yes, deactivate' }))

      const panel = screen.getByRole('group', { name: 'Deactivate Ramesh Kumar?' })
      expect(await within(panel).findByRole('alert')).toHaveTextContent('The balance must be ₹0.00 before this customer can be deactivated.')
      expect(within(panel).getByRole('button', { name: 'Yes, deactivate' })).toBeEnabled()
      expect(screen.queryByText('Inactive')).not.toBeInTheDocument()
      expect(screen.getByRole('link', { name: '+ Add sale' })).toBeInTheDocument()

      await user.click(within(panel).getByRole('button', { name: 'Cancel' }))
      await user.click(screen.getByRole('button', { name: 'Deactivate customer' }))

      expect(within(screen.getByRole('group', { name: 'Deactivate Ramesh Kumar?' })).queryByRole('alert')).not.toBeInTheDocument()
      expect(api.count(DEACTIVATE)).toBe(1)
    })

    it('disables the buttons while deactivating, so it cannot be sent twice', async () => {
      let release: () => void = () => undefined
      const gate = new Promise<void>((resolve) => {
        release = resolve
      })
      const api = server({
        [DEACTIVATE]: async () => {
          await gate
          return jsonResponse(200, customer({ isActive: false }))
        },
      })
      const user = renderApp([`/customers/${CUSTOMER_ID}`])
      await findHeading('Ramesh Kumar')
      await user.click(screen.getByRole('button', { name: 'Deactivate customer' }))

      await user.dblClick(screen.getByRole('button', { name: 'Yes, deactivate' }))

      expect(screen.getByRole('button', { name: 'Deactivating…' })).toBeDisabled()
      expect(within(screen.getByRole('group', { name: 'Deactivate Ramesh Kumar?' })).getByRole('button', { name: 'Cancel' })).toBeDisabled()
      expect(api.count(DEACTIVATE)).toBe(1)
      release()
      await waitFor(() => expect(screen.queryByRole('group', { name: 'Deactivate Ramesh Kumar?' })).not.toBeInTheDocument())
    })

    it('activates an inactive customer and offers the sale and payment buttons again', async () => {
      let active = false
      const api = server({
        [DETAIL]: () => jsonResponse(200, customer({ isActive: active })),
        [ACTIVATE]: () => {
          active = true
          return jsonResponse(200, customer())
        },
      })
      const user = renderApp([`/customers/${CUSTOMER_ID}`])
      await findHeading('Ramesh Kumar')
      expect(screen.queryByRole('link', { name: '+ Add sale' })).not.toBeInTheDocument()

      await user.click(screen.getByRole('button', { name: 'Activate customer' }))

      expect(await screen.findByRole('link', { name: '+ Add sale' })).toBeInTheDocument()
      expect(screen.getByRole('button', { name: 'Deactivate customer' })).toBeInTheDocument()
      expect(screen.queryByText('Inactive')).not.toBeInTheDocument()
      expect(api.count(ACTIVATE)).toBe(1)
    })

    it('shows the reason when activating fails', async () => {
      server({
        [DETAIL]: () => jsonResponse(200, customer({ isActive: false })),
        [ACTIVATE]: () => problem(500, 'Server error'),
      })
      const user = renderApp([`/customers/${CUSTOMER_ID}`])
      await findHeading('Ramesh Kumar')

      await user.click(screen.getByRole('button', { name: 'Activate customer' }))

      expect(await screen.findByRole('alert')).toHaveTextContent(/something went wrong on the server/i)
      expect(screen.getByRole('button', { name: 'Activate customer' })).toBeEnabled()
    })
  })
})
