import { fireEvent, screen, waitFor } from '@testing-library/react'
import { chooseOption } from '../../test/dropdown'
import { describe, expect, it } from 'vitest'
import type { CustomerResponse } from '../../api/types'
import { formatDate, todayInIndia } from '../../lib/dates'
import { bodyOf, installFakeApi, jsonResponse, problem, type FakeHandler } from '../../test/fakeApi'
import { CUSTOMER_ID, customer, ledgerResponse, twoEntries } from '../../test/fixtures'
import { currentPath, findHeading, renderApp, sessionHandlers } from '../../test/renderApp'

const DETAIL = `GET /api/v1/customers/${CUSTOMER_ID}`
const LEDGER = `GET /api/v1/customers/${CUSTOMER_ID}/ledger`

/** Fake server for the form screens. Saving works unless a test replaces the handler. */
function server(extra: Record<string, FakeHandler> = {}) {
  return installFakeApi({
    ...sessionHandlers(),
    'POST /api/v1/customers': () => jsonResponse(201, customer()),
    [`PUT /api/v1/customers/${CUSTOMER_ID}`]: () => jsonResponse(200, customer()),
    [DETAIL]: () => jsonResponse(200, customer()),
    [LEDGER]: () => jsonResponse(200, ledgerResponse(twoEntries())),
    ...extra,
  })
}

const submit = () => screen.getByRole('button', { name: /save customer|saving/i })

describe('New customer', () => {
  it('shows the empty form with the optional opening balance section', async () => {
    server()
    renderApp(['/customers/new'])

    expect(await findHeading('New customer')).toBeInTheDocument()
    expect(screen.getByLabelText('Name')).toHaveValue('')
    expect(screen.getByLabelText('Phone')).toHaveAttribute('type', 'tel')
    expect(screen.getByLabelText('Email (optional)')).toHaveAttribute('type', 'email')
    expect(screen.getByRole('group', { name: 'Opening balance (optional)' })).toBeInTheDocument()
    expect(screen.getByLabelText('As of date')).toHaveValue(formatDate(todayInIndia()))
    expect(screen.getByLabelText('As of date')).toHaveAttribute('data-max', todayInIndia())
    expect(screen.getByRole('link', { name: '← Back to customers' })).toHaveAttribute('href', '/customers')
    expect(screen.getByRole('link', { name: 'Cancel' })).toHaveAttribute('href', '/customers')
  })

  it('marks the required boxes for screen readers', async () => {
    server()
    renderApp(['/customers/new'])
    await findHeading('New customer')

    expect(screen.getByLabelText('Name')).toHaveAttribute('aria-required', 'true')
    expect(screen.getByLabelText('Phone')).toHaveAttribute('aria-required', 'true')
    expect(screen.getByLabelText('Email (optional)')).not.toHaveAttribute('aria-required')
  })

  it('refuses an empty form with clear messages and sends nothing', async () => {
    const api = server()
    const user = renderApp(['/customers/new'])
    await findHeading('New customer')

    await user.click(submit())

    expect(screen.getByText('Enter the customer name.')).toBeInTheDocument()
    expect(screen.getByText('Enter a phone number, for example 98765 43210.')).toBeInTheDocument()
    expect(screen.getByLabelText('Name')).toHaveAttribute('aria-invalid', 'true')
    expect(screen.getByLabelText('Name')).toHaveAccessibleDescription('Enter the customer name.')
    expect(api.count('POST /api/v1/customers')).toBe(0)
  })

  it('clears a message as soon as that box is edited', async () => {
    server()
    const user = renderApp(['/customers/new'])
    await findHeading('New customer')
    await user.click(submit())

    await user.type(screen.getByLabelText('Name'), 'R')

    expect(screen.queryByText('Enter the customer name.')).not.toBeInTheDocument()
    expect(screen.getByLabelText('Name')).not.toHaveAttribute('aria-invalid')
    expect(screen.getByText('Enter a phone number, for example 98765 43210.')).toBeInTheDocument()
  })

  it('treats spaces only as empty', async () => {
    const api = server()
    const user = renderApp(['/customers/new'])
    await findHeading('New customer')

    await user.type(screen.getByLabelText('Name'), '   ')
    await user.type(screen.getByLabelText('Phone'), '   ')
    await user.click(submit())

    expect(screen.getByText('Enter the customer name.')).toBeInTheDocument()
    expect(api.count('POST /api/v1/customers')).toBe(0)
  })

  it('saves a customer, sends trimmed values and shows a success message on the customer page', async () => {
    const api = server()
    const user = renderApp(['/customers/new'])
    await findHeading('New customer')

    await user.type(screen.getByLabelText('Name'), '  Ramesh Kumar ')
    await user.type(screen.getByLabelText('Phone'), ' 98765 43210 ')
    await user.type(screen.getByLabelText('Email (optional)'), 'ramesh@example.com')
    await user.type(screen.getByLabelText('Address (optional)'), 'Shop 4, Main Road')
    await user.type(screen.getByLabelText('Notes (optional)'), 'Pays by cheque')
    await user.click(submit())

    expect(await screen.findByText('Customer C-00012 (Ramesh Kumar) added.')).toBeInTheDocument()
    expect(currentPath()).toBe(`/customers/${CUSTOMER_ID}`)
    expect(bodyOf(api.lastCall('POST /api/v1/customers'))).toEqual({
      name: 'Ramesh Kumar',
      phone: '98765 43210',
      email: 'ramesh@example.com',
      address: 'Shop 4, Main Road',
      notes: 'Pays by cheque',
      allowDuplicatePhone: false,
      openingBalance: null,
    })
  })

  it('sends empty optional boxes as null, not as empty text', async () => {
    const api = server()
    const user = renderApp(['/customers/new'])
    await findHeading('New customer')

    await user.type(screen.getByLabelText('Name'), 'Ramesh Kumar')
    await user.type(screen.getByLabelText('Phone'), '98765 43210')
    await user.click(submit())
    await screen.findByText('Customer C-00012 (Ramesh Kumar) added.')

    const body = bodyOf(api.lastCall('POST /api/v1/customers'))
    expect(body.email).toBeNull()
    expect(body.address).toBeNull()
    expect(body.notes).toBeNull()
    expect(body.openingBalance).toBeNull()
  })

  describe('opening balance', () => {
    it('is sent as a dated entry when an amount is typed', async () => {
      const api = server()
      const user = renderApp(['/customers/new'])
      await findHeading('New customer')
      await user.type(screen.getByLabelText('Name'), 'Ramesh Kumar')
      await user.type(screen.getByLabelText('Phone'), '98765 43210')

      await user.type(screen.getByLabelText('Amount (₹)'), '5000.50')
      await chooseOption(user, screen.getByLabelText('This amount is'), 'Advance')
      fireEvent.change(screen.getByLabelText('As of date'), { target: { value: '2026-04-01' } })
      await user.type(screen.getByLabelText('Note (optional)'), ' Old khata book ')
      await user.click(submit())

      await screen.findByText('Customer C-00012 (Ramesh Kumar) added.')
      expect(bodyOf(api.lastCall('POST /api/v1/customers')).openingBalance).toEqual({
        amount: 5000.5,
        type: 'Advance',
        asOfDate: '2026-04-01',
        note: 'Old khata book',
      })
    })

    it('defaults to "Due", today, and no note', async () => {
      const api = server()
      const user = renderApp(['/customers/new'])
      await findHeading('New customer')
      await user.type(screen.getByLabelText('Name'), 'Ramesh Kumar')
      await user.type(screen.getByLabelText('Phone'), '98765 43210')

      await user.type(screen.getByLabelText('Amount (₹)'), '1200')
      await user.click(submit())

      await screen.findByText('Customer C-00012 (Ramesh Kumar) added.')
      expect(bodyOf(api.lastCall('POST /api/v1/customers')).openingBalance).toEqual({
        amount: 1200,
        type: 'Due',
        asOfDate: todayInIndia(),
        note: null,
      })
    })

    it('is left out completely when no amount is typed, even if the other boxes were touched', async () => {
      const api = server()
      const user = renderApp(['/customers/new'])
      await findHeading('New customer')
      await user.type(screen.getByLabelText('Name'), 'Ramesh Kumar')
      await user.type(screen.getByLabelText('Phone'), '98765 43210')

      await chooseOption(user, screen.getByLabelText('This amount is'), 'Advance')
      await user.type(screen.getByLabelText('Note (optional)'), 'Forgot to add an amount')
      await user.click(submit())

      await screen.findByText('Customer C-00012 (Ramesh Kumar) added.')
      expect(bodyOf(api.lastCall('POST /api/v1/customers')).openingBalance).toBeNull()
    })

    it.each(['5,000', '0', '-5', '12.345', 'abc', '5.'])('refuses the amount "%s" and sends nothing', async (amount) => {
      const api = server()
      const user = renderApp(['/customers/new'])
      await findHeading('New customer')
      await user.type(screen.getByLabelText('Name'), 'Ramesh Kumar')
      await user.type(screen.getByLabelText('Phone'), '98765 43210')

      await user.type(screen.getByLabelText('Amount (₹)'), amount)
      await user.click(submit())

      expect(screen.getByText(/Enter an amount above 0 with at most 2 decimals/)).toBeInTheDocument()
      expect(screen.getByLabelText('Amount (₹)')).toHaveAttribute('aria-invalid', 'true')
      expect(api.count('POST /api/v1/customers')).toBe(0)
    })

    it('needs a date when an amount is typed', async () => {
      const api = server()
      const user = renderApp(['/customers/new'])
      await findHeading('New customer')
      await user.type(screen.getByLabelText('Name'), 'Ramesh Kumar')
      await user.type(screen.getByLabelText('Phone'), '98765 43210')

      await user.type(screen.getByLabelText('Amount (₹)'), '100')
      fireEvent.change(screen.getByLabelText('As of date'), { target: { value: '' } })
      await user.click(submit())

      expect(screen.getByText('Choose the date this amount is as of.')).toBeInTheDocument()
      expect(api.count('POST /api/v1/customers')).toBe(0)
    })
  })

  describe('when the server says no', () => {
    async function fillBasics(user: Awaited<ReturnType<typeof renderApp>>) {
      await findHeading('New customer')
      await user.type(screen.getByLabelText('Name'), 'Ramesh Kumar')
      await user.type(screen.getByLabelText('Phone'), '98765 43210')
    }

    it('asks before saving a phone number that another customer already has, then saves when confirmed', async () => {
      let allowed = false
      const api = server({
        'POST /api/v1/customers': (call) => {
          allowed = bodyOf(call).allowDuplicatePhone === true
          return allowed
            ? jsonResponse(201, customer())
            : problem(409, 'Conflict', 'Another customer (Sunita Devi, C-00013) already uses this phone number.', { code: 'duplicate_phone' })
        },
      })
      const user = renderApp(['/customers/new'])
      await fillBasics(user)

      await user.click(submit())

      const message = await screen.findByText('Another customer (Sunita Devi, C-00013) already uses this phone number.')
      expect(screen.getByLabelText('Phone')).toHaveAccessibleDescription(expect.stringContaining('Another customer'))
      expect(message).toBeInTheDocument()
      expect(screen.queryByRole('alert')).not.toBeInTheDocument() // the question sits next to the phone box, not in a red banner
      const confirm = screen.getByLabelText(/Save anyway/)
      expect(confirm).not.toBeChecked()
      expect(screen.getByLabelText('Name')).toHaveValue('Ramesh Kumar') // nothing typed was lost

      await user.click(confirm)
      await user.click(submit())

      expect(await screen.findByText('Customer C-00012 (Ramesh Kumar) added.')).toBeInTheDocument()
      expect(api.callsTo('POST /api/v1/customers')).toHaveLength(2)
      expect(bodyOf(api.lastCall('POST /api/v1/customers')).allowDuplicatePhone).toBe(true)
    })

    it('withdraws the "save anyway" question when the phone number is changed', async () => {
      server({ 'POST /api/v1/customers': () => problem(409, 'Conflict', 'This phone number is already used.', { code: 'duplicate_phone' }) })
      const user = renderApp(['/customers/new'])
      await fillBasics(user)
      await user.click(submit())
      await user.click(await screen.findByLabelText(/Save anyway/))

      await user.type(screen.getByLabelText('Phone'), '1')

      expect(screen.queryByLabelText(/Save anyway/)).not.toBeInTheDocument()
      expect(screen.queryByText('This phone number is already used.')).not.toBeInTheDocument()
    })

    it('shows the server message at the top and next to the boxes it names, and removes them once the user edits', async () => {
      server({
        'POST /api/v1/customers': () =>
          problem(400, 'Validation failed', 'One or more fields are not valid.', {
            errors: { name: ['The name is too long.'], 'openingBalance.amount': ['The opening amount is too large.'] },
          }),
      })
      const user = renderApp(['/customers/new'])
      await fillBasics(user)
      await user.type(screen.getByLabelText('Amount (₹)'), '5000')

      await user.click(submit())

      expect(await screen.findByRole('alert')).toHaveTextContent('One or more fields are not valid.')
      expect(screen.getByLabelText('Name')).toHaveAccessibleDescription('The name is too long.')
      expect(screen.getByLabelText('Amount (₹)')).toHaveAccessibleDescription('The opening amount is too large.')
      expect(submit()).toBeEnabled()

      await user.type(screen.getByLabelText('Name'), 'x')

      expect(screen.queryByRole('alert')).not.toBeInTheDocument()
      expect(screen.queryByText('The name is too long.')).not.toBeInTheDocument()
    })

    it('keeps what was typed and says so when the server cannot be reached', async () => {
      const api = server({ 'POST /api/v1/customers': () => Promise.reject(new TypeError('Failed to fetch')) })
      const user = renderApp(['/customers/new'])
      await fillBasics(user)

      await user.click(submit())

      expect(await screen.findByRole('alert')).toHaveTextContent(/cannot reach the server/i)
      expect(screen.getByLabelText('Name')).toHaveValue('Ramesh Kumar')
      expect(submit()).toBeEnabled()
      expect(currentPath()).toBe('/customers/new')
      expect(api.count('POST /api/v1/customers')).toBe(1)
    })

    it('shows a plain message for an unexpected server error', async () => {
      server({ 'POST /api/v1/customers': () => problem(500, 'Server error') })
      const user = renderApp(['/customers/new'])
      await fillBasics(user)

      await user.click(submit())

      expect(await screen.findByRole('alert')).toHaveTextContent(/something went wrong on the server/i)
    })
  })

  it('sends only one request when the Save button is double-clicked', async () => {
    let release: () => void = () => undefined
    const gate = new Promise<void>((resolve) => {
      release = resolve
    })
    const api = server({
      'POST /api/v1/customers': async () => {
        await gate
        return jsonResponse(201, customer())
      },
    })
    const user = renderApp(['/customers/new'])
    await findHeading('New customer')
    await user.type(screen.getByLabelText('Name'), 'Ramesh Kumar')
    await user.type(screen.getByLabelText('Phone'), '98765 43210')

    await user.dblClick(submit())

    expect(submit()).toBeDisabled()
    expect(submit()).toHaveTextContent('Saving…')
    expect(api.count('POST /api/v1/customers')).toBe(1)

    release()
    await screen.findByText('Customer C-00012 (Ramesh Kumar) added.')
    expect(api.count('POST /api/v1/customers')).toBe(1)
  })
})

describe('Edit customer', () => {
  const existing = (over: Partial<CustomerResponse> = {}) =>
    customer({ email: 'ramesh@example.com', address: 'Shop 4\nMain Road', notes: 'Pays by cheque', ...over })

  it('opens with the saved details, without an opening balance section, and explains that the balance is not editable', async () => {
    server({ [DETAIL]: () => jsonResponse(200, existing()) })
    renderApp([`/customers/${CUSTOMER_ID}/edit`])

    expect(await findHeading('Edit Ramesh Kumar')).toBeInTheDocument()
    expect(screen.getByLabelText('Name')).toHaveValue('Ramesh Kumar')
    expect(screen.getByLabelText('Phone')).toHaveValue('98765 43210')
    expect(screen.getByLabelText('Email (optional)')).toHaveValue('ramesh@example.com')
    expect(screen.getByLabelText('Address (optional)')).toHaveValue('Shop 4\nMain Road')
    expect(screen.getByLabelText('Notes (optional)')).toHaveValue('Pays by cheque')
    expect(screen.queryByRole('group', { name: /Opening balance/ })).not.toBeInTheDocument()
    expect(screen.getByText(/Customer code C-00012\. The code and the balance cannot be changed here/)).toBeInTheDocument()
    expect(screen.getByRole('link', { name: '← Back to Ramesh Kumar' })).toHaveAttribute('href', `/customers/${CUSTOMER_ID}`)
  })

  it('saves with the row version it was opened with, then shows "Customer details saved."', async () => {
    const api = server({ [DETAIL]: () => jsonResponse(200, existing()) })
    const user = renderApp([`/customers/${CUSTOMER_ID}/edit`])
    await findHeading('Edit Ramesh Kumar')

    await user.clear(screen.getByLabelText('Phone'))
    await user.type(screen.getByLabelText('Phone'), '99999 00000')
    await user.click(submit())

    expect(await screen.findByText('Customer details saved.')).toBeInTheDocument()
    expect(currentPath()).toBe(`/customers/${CUSTOMER_ID}`)
    expect(bodyOf(api.lastCall(`PUT /api/v1/customers/${CUSTOMER_ID}`))).toEqual({
      name: 'Ramesh Kumar',
      phone: '99999 00000',
      email: 'ramesh@example.com',
      address: 'Shop 4\nMain Road',
      notes: 'Pays by cheque',
      allowDuplicatePhone: false,
      rowVersion: 'AAAAAAAAB1E=',
    })
  })

  it('sends a cleared optional box as null', async () => {
    const api = server({ [DETAIL]: () => jsonResponse(200, existing()) })
    const user = renderApp([`/customers/${CUSTOMER_ID}/edit`])
    await findHeading('Edit Ramesh Kumar')

    await user.clear(screen.getByLabelText('Email (optional)'))
    await user.clear(screen.getByLabelText('Address (optional)'))
    await user.click(submit())

    await screen.findByText('Customer details saved.')
    const body = bodyOf(api.lastCall(`PUT /api/v1/customers/${CUSTOMER_ID}`))
    expect(body.email).toBeNull()
    expect(body.address).toBeNull()
    expect(body.notes).toBe('Pays by cheque')
  })

  it('does not let the name be saved empty', async () => {
    const api = server({ [DETAIL]: () => jsonResponse(200, existing()) })
    const user = renderApp([`/customers/${CUSTOMER_ID}/edit`])
    await findHeading('Edit Ramesh Kumar')

    await user.clear(screen.getByLabelText('Name'))
    await user.click(submit())

    expect(screen.getByText('Enter the customer name.')).toBeInTheDocument()
    expect(api.count(`PUT /api/v1/customers/${CUSTOMER_ID}`)).toBe(0)
  })

  it('offers the latest version when someone else changed the customer, and starts again from it', async () => {
    let current = existing()
    const api = server({
      [DETAIL]: () => jsonResponse(200, current),
      [`PUT /api/v1/customers/${CUSTOMER_ID}`]: (call) =>
        bodyOf(call).rowVersion === 'AAAAAAAAB1E='
          ? problem(409, 'Conflict', 'This customer was changed by someone else. Load the latest version and try again.', { code: 'stale_data' })
          : jsonResponse(200, current),
    })
    const user = renderApp([`/customers/${CUSTOMER_ID}/edit`])
    await findHeading('Edit Ramesh Kumar')
    await user.type(screen.getByLabelText('Notes (optional)'), ' - my change')
    await user.click(submit())

    const banner = await screen.findByRole('alert')
    expect(banner).toHaveTextContent('This customer was changed by someone else.')

    // Meanwhile the other person's version is on the server.
    current = existing({ name: 'Ramesh K. Kumar', rowVersion: 'AAAAAAAAB2E=' })
    await user.click(screen.getByRole('button', { name: 'Load the latest version' }))

    expect(await findHeading('Edit Ramesh K. Kumar')).toBeInTheDocument()
    expect(screen.getByLabelText('Name')).toHaveValue('Ramesh K. Kumar')
    expect(screen.getByLabelText('Notes (optional)')).toHaveValue('Pays by cheque') // the unsaved edit is dropped on purpose
    expect(screen.queryByRole('alert')).not.toBeInTheDocument()

    await user.click(submit())
    await screen.findByText('Customer details saved.')
    expect(bodyOf(api.lastCall(`PUT /api/v1/customers/${CUSTOMER_ID}`)).rowVersion).toBe('AAAAAAAAB2E=')
  })

  it('asks before saving a phone number another customer already has', async () => {
    const api = server({
      [DETAIL]: () => jsonResponse(200, existing()),
      [`PUT /api/v1/customers/${CUSTOMER_ID}`]: (call) =>
        bodyOf(call).allowDuplicatePhone === true
          ? jsonResponse(200, existing())
          : problem(409, 'Conflict', 'Another customer already uses this phone number.', { code: 'duplicate_phone' }),
    })
    const user = renderApp([`/customers/${CUSTOMER_ID}/edit`])
    await findHeading('Edit Ramesh Kumar')

    await user.click(submit())
    await user.click(await screen.findByLabelText(/Save anyway/))
    await user.click(submit())

    expect(await screen.findByText('Customer details saved.')).toBeInTheDocument()
    expect(api.callsTo(`PUT /api/v1/customers/${CUSTOMER_ID}`)).toHaveLength(2)
  })

  it('shows "Page not found" for a customer that does not exist', async () => {
    server({ [DETAIL]: () => problem(404, 'Not found', 'Customer not found.') })
    renderApp([`/customers/${CUSTOMER_ID}/edit`])

    expect(await findHeading('Page not found')).toBeInTheDocument()
  })

  it('shows "Page not found" for an address that is not an id, without asking the server', async () => {
    const api = server()
    renderApp(['/customers/not-an-id/edit'])

    expect(await findHeading('Page not found')).toBeInTheDocument()
    expect(api.calls.some((call) => call.path.includes('not-an-id'))).toBe(false)
  })

  it('explains a load failure and tries again', async () => {
    let down = true
    server({ [DETAIL]: () => (down ? problem(500, 'Server error') : jsonResponse(200, existing())) })
    const user = renderApp([`/customers/${CUSTOMER_ID}/edit`])

    expect(await screen.findByRole('alert')).toHaveTextContent('Could not load this customer.')

    down = false
    await user.click(screen.getByRole('button', { name: 'Try again' }))

    expect(await findHeading('Edit Ramesh Kumar')).toBeInTheDocument()
    await waitFor(() => expect(screen.queryByRole('alert')).not.toBeInTheDocument())
  })
})
