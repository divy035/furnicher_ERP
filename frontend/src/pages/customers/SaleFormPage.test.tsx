import { fireEvent, screen, waitFor, within } from '@testing-library/react'
import { describe, expect, it } from 'vitest'
import type { SaleResponse } from '../../api/types'
import { isGuid } from '../../lib/requestId'
import { todayInIndia } from '../../lib/dates'
import { bodyOf, installFakeApi, jsonResponse, problem, queryOf, type FakeHandler } from '../../test/fakeApi'
import { CUSTOMER_ID, customer, itemRow, ledgerResponse, paged, saleResponse, twoEntries } from '../../test/fixtures'
import { findHeading, renderApp, sessionHandlers, type User } from '../../test/renderApp'

const DETAIL = `GET /api/v1/customers/${CUSTOMER_ID}`
const LEDGER = `GET /api/v1/customers/${CUSTOMER_ID}/ledger`
const SALES = 'POST /api/v1/sales'
const ITEMS = 'GET /api/v1/items'

const sofa = itemRow()
const diningChair = itemRow({ id: 'a1000000-0000-4000-8000-000000000002', code: 'CHAIR-01', name: 'Dining Chair', sellingPrice: 3500, currentStock: 20 })
const officeChair = itemRow({ id: 'a1000000-0000-4000-8000-000000000003', code: 'CHAIR-02', name: 'Office Chair', sellingPrice: 4200, currentStock: 0 })
const delivery = itemRow({ id: 'a1000000-0000-4000-8000-000000000004', code: 'SVC-01', name: 'Home Delivery', unit: 'job', sellingPrice: 500, tracksStock: false, currentStock: 0 })
const catalogue = [sofa, diningChair, officeChair, delivery]

const savedSale = (over: Partial<SaleResponse> = {}): SaleResponse => saleResponse({ invoiceDate: todayInIndia(), ...over })

function server(extra: Record<string, FakeHandler> = {}) {
  return installFakeApi({
    ...sessionHandlers(),
    [DETAIL]: () => jsonResponse(200, customer()),
    [LEDGER]: () => jsonResponse(200, ledgerResponse(twoEntries())),
    [ITEMS]: (call) => {
      const search = (queryOf(call).get('search') ?? '').toLowerCase()
      return jsonResponse(200, paged(catalogue.filter((item) => `${item.name} ${item.code}`.toLowerCase().includes(search))))
    },
    [SALES]: () => jsonResponse(201, savedSale()),
    ...extra,
  })
}

function nth<T>(list: readonly T[], index: number): T {
  const found = list[index]
  if (found === undefined) {
    throw new Error(`There is no item number ${index} (only ${list.length})`)
  }
  return found
}

async function openForm() {
  const user = renderApp([`/customers/${CUSTOMER_ID}/sale`])
  await findHeading('New invoice for Ramesh Kumar')
  return user
}

/** Chooses an item in the first picker that has no item yet. */
async function pickItem(user: User, name: RegExp | string) {
  await user.click(nth(screen.getAllByRole('combobox'), 0))
  await user.click(await screen.findByRole('option', { name }))
}

const createButton = () => screen.getByRole('button', { name: /create invoice|creating invoice/i })
const quantity = (line = 0) => nth(screen.getAllByLabelText('Quantity'), line)
const price = (line = 0) => nth(screen.getAllByLabelText('Unit price (₹)'), line)
const discount = (line = 0) => nth(screen.getAllByLabelText('Discount (₹, optional)'), line)

async function typeInto(user: User, box: HTMLElement, text: string) {
  await user.clear(box)
  if (text !== '') {
    await user.type(box, text)
  }
}

describe('New invoice: the form', () => {
  it('shows which customer the invoice is for, with the balance right now', async () => {
    server()
    await openForm()

    expect(screen.getByText(/C-00012 · 98765 43210/)).toHaveTextContent('Balance right now: ₹9,000.00 Due')
    expect(screen.getByRole('link', { name: '← Back to Ramesh Kumar' })).toHaveAttribute('href', `/customers/${CUSTOMER_ID}`)
    expect(screen.getByRole('link', { name: 'Cancel' })).toHaveAttribute('href', `/customers/${CUSTOMER_ID}`)
    expect(screen.getByLabelText('Invoice date')).toHaveValue(todayInIndia())
    expect(screen.getByLabelText('Invoice date')).toHaveAttribute('max', todayInIndia())
    expect(quantity()).toHaveValue('1')
  })

  it('does not offer a form for an inactive customer', async () => {
    server({ [DETAIL]: () => jsonResponse(200, customer({ isActive: false })) })
    renderApp([`/customers/${CUSTOMER_ID}/sale`])

    expect(await findHeading('Ramesh Kumar is inactive')).toBeInTheDocument()
    expect(screen.getByText(/Sales and payments cannot be added for an inactive customer/)).toBeInTheDocument()
    expect(screen.queryByRole('button', { name: 'Create invoice' })).not.toBeInTheDocument()
    expect(screen.getByRole('link', { name: '← Back to Ramesh Kumar' })).toBeInTheDocument()
  })

  it('shows "Page not found" for an unknown customer and for an address that is not an id', async () => {
    server({ [DETAIL]: () => problem(404, 'Not found') })
    renderApp([`/customers/${CUSTOMER_ID}/sale`])

    expect(await findHeading('Page not found')).toBeInTheDocument()
  })

  it('shows "Page not found" for an address that is not an id, without asking the server', async () => {
    const api = server()
    renderApp(['/customers/abc/sale'])

    expect(await findHeading('Page not found')).toBeInTheDocument()
    expect(api.calls.some((call) => call.path.includes('/abc'))).toBe(false)
  })

  it('explains a load failure and tries again', async () => {
    let down = true
    server({ [DETAIL]: () => (down ? problem(500, 'Server error') : jsonResponse(200, customer())) })
    const user = renderApp([`/customers/${CUSTOMER_ID}/sale`])

    expect(await screen.findByRole('alert')).toHaveTextContent('Could not load this customer.')
    down = false
    await user.click(screen.getByRole('button', { name: 'Try again' }))

    expect(await findHeading('New invoice for Ramesh Kumar')).toBeInTheDocument()
  })
})

describe('New invoice: choosing an item', () => {
  it('lists the active items with price and stock when the box is focused', async () => {
    const api = server()
    const user = await openForm()

    await user.click(screen.getByRole('combobox'))

    const options = await screen.findAllByRole('option')
    expect(options.map((o) => o.textContent)).toEqual([
      'Teak Sofa SOFA-01 · ₹24,999.00 / pcs · 8 pcs in stock',
      'Dining Chair CHAIR-01 · ₹3,500.00 / pcs · 20 pcs in stock',
      'Office Chair CHAIR-02 · ₹4,200.00 / pcs · Out of stock',
      'Home Delivery SVC-01 · ₹500.00 / job · Service',
    ])
    const query = queryOf(api.lastCall(ITEMS))
    expect(query.get('status')).toBe('Active')
    expect(query.get('pageSize')).toBe('10')
    expect(query.has('search')).toBe(false)
  })

  it('searches while typing, after a short pause', async () => {
    const api = server()
    const user = await openForm()

    await user.type(screen.getByRole('combobox'), 'chair')

    await waitFor(() => expect(queryOf(api.lastCall(ITEMS)).get('search')).toBe('chair'))
    await waitFor(() => expect(screen.queryByRole('option', { name: /Teak Sofa/ })).not.toBeInTheDocument())
    expect(screen.getAllByRole('option').map((o) => o.querySelector('.picker-name')?.textContent)).toEqual(['Dining Chair', 'Office Chair'])
  })

  it('fills in the item, its selling price and an estimate when an option is clicked', async () => {
    server()
    const user = await openForm()

    await pickItem(user, /Teak Sofa/)

    const chosen = screen.getByRole('group', { name: 'Item' })
    expect(chosen).toHaveTextContent('Teak Sofa')
    expect(chosen).toHaveTextContent('SOFA-01 · ₹24,999.00 / pcs · 8 pcs in stock')
    expect(price()).toHaveValue('24999.00')
    expect(quantity()).toHaveValue('1')
    expect(screen.getByText('Line total (estimate)').nextElementSibling).toHaveTextContent('₹24,999.00')
    expect(screen.getByText(/Estimated invoice total/)).toHaveTextContent('₹24,999.00')
  })

  it('works with the keyboard: arrows move, Enter chooses, and Enter does not send the invoice', async () => {
    const api = server()
    const user = await openForm()
    await user.type(screen.getByRole('combobox'), 'chair')
    await waitFor(() => expect(screen.queryByRole('option', { name: /Teak Sofa/ })).not.toBeInTheDocument())
    const box = screen.getByRole('combobox')
    expect(box).toHaveAttribute('aria-expanded', 'true')
    expect(nth(screen.getAllByRole('option'), 0)).toHaveAttribute('aria-selected', 'true')

    await user.keyboard('{ArrowDown}')

    expect(nth(screen.getAllByRole('option'), 1)).toHaveAttribute('aria-selected', 'true')
    expect(box).toHaveAttribute('aria-activedescendant', nth(screen.getAllByRole('option'), 1).id)

    await user.keyboard('{ArrowUp}{ArrowDown}{Enter}')

    expect(screen.getByRole('group', { name: 'Item' })).toHaveTextContent('Office Chair')
    expect(price()).toHaveValue('4200.00')
    expect(api.count(SALES)).toBe(0)
    // Enter must only choose the item. If it also submitted the form, the empty-price message would appear.
    expect(screen.queryByText('Enter the price, like 2500 or 2500.50.')).not.toBeInTheDocument()
    expect(screen.queryByText('Choose an item.')).not.toBeInTheDocument()
  })

  it('consumes the Enter key when it chooses an item, so the browser cannot also submit the form', async () => {
    server()
    const user = await openForm()
    await user.click(screen.getByRole('combobox'))
    await screen.findAllByRole('option')

    // fireEvent returns false when the handler called preventDefault() (the browser's own "submit the form" step is cancelled).
    const notCancelled = fireEvent.keyDown(screen.getByRole('combobox'), { key: 'Enter' })

    expect(notCancelled).toBe(false)
  })

  it('does not cancel Enter when no item is highlighted (nothing to choose)', async () => {
    server({ [ITEMS]: () => jsonResponse(200, paged([])) })
    const user = await openForm()
    await user.type(screen.getByRole('combobox'), 'zzz')
    await screen.findByText('No active item matches.')

    const notCancelled = fireEvent.keyDown(screen.getByRole('combobox'), { key: 'Enter' })

    expect(notCancelled).toBe(true)
  })

  it('closes the list with Escape', async () => {
    server()
    const user = await openForm()
    await user.click(screen.getByRole('combobox'))
    await screen.findAllByRole('option')

    await user.keyboard('{Escape}')

    expect(screen.getByRole('combobox')).toHaveAttribute('aria-expanded', 'false')
    expect(screen.queryByRole('option')).not.toBeInTheDocument()
  })

  it('lets the user change the item, and puts the cursor back in the search box', async () => {
    server()
    const user = await openForm()
    await pickItem(user, /Teak Sofa/)

    await user.click(screen.getByRole('button', { name: 'Change item' }))

    const box = screen.getByRole('combobox')
    expect(box).toHaveFocus()
    expect(box).toHaveValue('')
    expect(price()).toHaveValue('') // the old price goes with the old item
  })

  it('says when no active item matches', async () => {
    server({ [ITEMS]: () => jsonResponse(200, paged([])) })
    const user = await openForm()

    await user.type(screen.getByRole('combobox'), 'zzz')

    expect(await screen.findByText('No active item matches.')).toBeInTheDocument()
  })

  it('shows the reason when items cannot be loaded', async () => {
    server({ [ITEMS]: () => problem(500, 'Server error') })
    const user = await openForm()

    await user.click(screen.getByRole('combobox'))

    expect(await screen.findByText(/something went wrong on the server/i)).toBeInTheDocument()
  })
})

describe('New invoice: lines and estimates', () => {
  it('works out the line total and the invoice total from quantity, price and discount', async () => {
    server()
    const user = await openForm()
    await pickItem(user, /Teak Sofa/)

    await typeInto(user, quantity(), '2')
    await typeInto(user, price(), '24000')
    await typeInto(user, discount(), '500')

    expect(screen.getByText('Line total (estimate)').nextElementSibling).toHaveTextContent('₹47,500.00')
    expect(screen.getByText(/Estimated invoice total/)).toHaveTextContent('₹47,500.00')
    expect(screen.getByText(/No tax is added/)).toBeInTheDocument()
  })

  it('adds up several lines', async () => {
    server()
    const user = await openForm()
    await pickItem(user, /Teak Sofa/)
    await user.click(screen.getByRole('button', { name: '+ Add another item' }))
    expect(screen.getByRole('group', { name: 'Item 2' })).toBeInTheDocument()
    await pickItem(user, /Dining Chair/)
    await typeInto(user, quantity(1), '4')

    expect(screen.getByText(/Estimated invoice total/)).toHaveTextContent('₹38,999.00') // 24,999 + 4 x 3,500
  })

  it('removes a line, but never the last one', async () => {
    server()
    const user = await openForm()
    expect(screen.getByRole('button', { name: 'Remove item 1' })).toBeDisabled()

    await user.click(screen.getByRole('button', { name: '+ Add another item' }))
    expect(screen.getByRole('button', { name: 'Remove item 1' })).toBeEnabled()
    await user.click(screen.getByRole('button', { name: 'Remove item 2' }))

    expect(screen.queryByRole('group', { name: 'Item 2' })).not.toBeInTheDocument()
    expect(screen.getByRole('button', { name: 'Remove item 1' })).toBeDisabled()
  })

  it('removing the first line keeps the second line\'s item', async () => {
    server()
    const user = await openForm()
    await pickItem(user, /Teak Sofa/)
    await user.click(screen.getByRole('button', { name: '+ Add another item' }))
    await pickItem(user, /Dining Chair/)

    await user.click(screen.getByRole('button', { name: 'Remove item 1' }))

    expect(screen.getByRole('group', { name: 'Item' })).toHaveTextContent('Dining Chair')
    expect(price()).toHaveValue('3500.00')
    expect(screen.queryByText('Teak Sofa')).not.toBeInTheDocument()
  })

  it('shows a dash instead of a total while any line is not valid yet', async () => {
    server()
    const user = await openForm()
    await pickItem(user, /Teak Sofa/)
    await typeInto(user, quantity(), 'abc')

    expect(screen.getByText('Line total (estimate)').nextElementSibling).toHaveTextContent('—')
    expect(screen.getByText(/Estimated invoice total/)).toHaveTextContent('—')
  })

  it('warns, without blocking, when the quantity is more than the stock', async () => {
    server()
    const user = await openForm()
    await pickItem(user, /Teak Sofa/)

    await typeInto(user, quantity(), '10')

    expect(screen.getByRole('status')).toHaveTextContent('Only 8 pcs in stock when you chose this item. The invoice will be refused if the stock is not enough.')
    expect(createButton()).toBeEnabled()

    await typeInto(user, quantity(), '8')
    expect(screen.queryByText(/in stock when you chose this item/)).not.toBeInTheDocument()
  })

  it('does not warn about stock for a service', async () => {
    server()
    const user = await openForm()
    await pickItem(user, /Home Delivery/)

    await typeInto(user, quantity(), '100')

    expect(screen.queryByText(/in stock when you chose this item/)).not.toBeInTheDocument()
  })
})

describe('New invoice: checking before sending', () => {
  it('refuses a form with no item and no price, and sends nothing', async () => {
    const api = server()
    const user = await openForm()

    await user.click(createButton())

    expect(screen.getByText('Choose an item.')).toBeInTheDocument()
    expect(screen.getByText('Enter the price, like 2500 or 2500.50.')).toBeInTheDocument()
    expect(screen.getByRole('combobox')).toHaveAttribute('aria-invalid', 'true')
    expect(price()).toHaveAttribute('aria-invalid', 'true')
    expect(api.count(SALES)).toBe(0)
  })

  it.each(['0', 'abc', '1.2345', '-1', '1,5', ''])('refuses the quantity "%s"', async (text) => {
    const api = server()
    const user = await openForm()
    await pickItem(user, /Teak Sofa/)
    await typeInto(user, quantity(), text)

    await user.click(createButton())

    expect(screen.getByText('Enter a quantity above 0 (up to 3 decimals).')).toBeInTheDocument()
    expect(api.count(SALES)).toBe(0)
  })

  it('accepts a quantity with three decimals', async () => {
    const api = server()
    const user = await openForm()
    await pickItem(user, /Teak Sofa/)
    await typeInto(user, quantity(), '1.375')

    await user.click(createButton())

    await screen.findByText('Invoice INV-000012 created for ₹24,999.00.')
    expect(nth(bodyOf(api.lastCall(SALES)).lines as Array<Record<string, unknown>>, 0).quantity).toBe(1.375)
  })

  it.each(['0', 'abc', '10.123'])('refuses the price "%s"', async (text) => {
    const api = server()
    const user = await openForm()
    await pickItem(user, /Teak Sofa/)
    await typeInto(user, price(), text)

    await user.click(createButton())

    expect(screen.getByText('Enter the price, like 2500 or 2500.50.')).toBeInTheDocument()
    expect(api.count(SALES)).toBe(0)
  })

  it('refuses a discount that is not a number, and a discount larger than the line', async () => {
    const api = server()
    const user = await openForm()
    await pickItem(user, /Home Delivery/) // ₹500.00
    await typeInto(user, discount(), 'ten')
    await user.click(createButton())
    expect(screen.getByText('Enter the discount in rupees, like 100, or leave it empty.')).toBeInTheDocument()

    await typeInto(user, discount(), '600')
    await user.click(createButton())

    expect(screen.getByText('The discount is more than the amount of this line.')).toBeInTheDocument()
    expect(api.count(SALES)).toBe(0)
  })

  it('points at the line that has the problem when there are several', async () => {
    const api = server()
    const user = await openForm()
    await pickItem(user, /Teak Sofa/)
    await user.click(screen.getByRole('button', { name: '+ Add another item' }))

    await user.click(createButton())

    const second = screen.getByRole('group', { name: 'Item 2' })
    expect(within(second).getByText('Choose an item.')).toBeInTheDocument()
    expect(within(screen.getByRole('group', { name: 'Item 1' })).queryByText('Choose an item.')).not.toBeInTheDocument()
    expect(api.count(SALES)).toBe(0)
  })

  it('clears "Choose an item" AND "Enter the price" when an item is chosen, because choosing fills the price in', async () => {
    server()
    const user = await openForm()
    await user.click(createButton()) // nothing chosen yet: both messages appear
    expect(screen.getByText('Enter the price, like 2500 or 2500.50.')).toBeInTheDocument()

    await pickItem(user, /Teak Sofa/)

    expect(price()).toHaveValue('24999.00')
    expect(screen.queryByText('Enter the price, like 2500 or 2500.50.')).not.toBeInTheDocument()
    expect(screen.queryByText('Choose an item.')).not.toBeInTheDocument()
    expect(price()).not.toHaveAttribute('aria-invalid')
  })

  it('clears an old "discount is more than the line" message when the quantity or price changes', async () => {
    server()
    const user = await openForm()
    await pickItem(user, /Home Delivery/) // ₹500.00
    await typeInto(user, discount(), '600')
    await user.click(createButton())
    expect(screen.getByText('The discount is more than the amount of this line.')).toBeInTheDocument()

    await typeInto(user, price(), '900')

    expect(screen.queryByText('The discount is more than the amount of this line.')).not.toBeInTheDocument()
  })

  it('clears a line message once that box is edited', async () => {
    server()
    const user = await openForm()
    await pickItem(user, /Teak Sofa/)
    await typeInto(user, quantity(), '0')
    await user.click(createButton())

    await typeInto(user, quantity(), '2')

    expect(screen.queryByText('Enter a quantity above 0 (up to 3 decimals).')).not.toBeInTheDocument()
  })
})

describe('New invoice: saving', () => {
  it('sends exactly what was entered and then shows the new invoice number on the customer page', async () => {
    const api = server({ [SALES]: () => jsonResponse(201, savedSale({ grandTotal: 47500 })) })
    const user = await openForm()
    await pickItem(user, /Teak Sofa/)
    await typeInto(user, quantity(), '2')
    await typeInto(user, price(), '24000')
    await typeInto(user, discount(), '500')
    fireEvent.change(screen.getByLabelText('Invoice date'), { target: { value: '2026-12-01' } })
    await user.type(screen.getByLabelText('Notes (optional)'), '  Deliver on Sunday ')

    await user.click(createButton())

    expect(await screen.findByText('Invoice INV-000012 created for ₹47,500.00.')).toBeInTheDocument()
    expect(await findHeading('Ramesh Kumar')).toBeInTheDocument()
    const body = bodyOf(api.lastCall(SALES))
    expect(isGuid(body.clientRequestId as string)).toBe(true)
    expect(body).toEqual({
      customerId: CUSTOMER_ID,
      invoiceDate: '2026-12-01',
      lines: [{ itemId: sofa.id, quantity: 2, unitPrice: 24000, discountAmount: 500 }],
      notes: 'Deliver on Sunday',
      clientRequestId: body.clientRequestId,
    })
  })

  it('sends a blank discount as 0 and blank notes as null', async () => {
    const api = server()
    const user = await openForm()
    await pickItem(user, /Teak Sofa/)

    await user.click(createButton())

    await screen.findByText('Invoice INV-000012 created for ₹24,999.00.')
    const body = bodyOf(api.lastCall(SALES))
    expect(body.notes).toBeNull()
    expect(body.lines).toEqual([{ itemId: sofa.id, quantity: 1, unitPrice: 24999, discountAmount: 0 }])
  })

  it('sends every line, in order', async () => {
    const api = server()
    const user = await openForm()
    await pickItem(user, /Teak Sofa/)
    await user.click(screen.getByRole('button', { name: '+ Add another item' }))
    await pickItem(user, /Dining Chair/)
    await typeInto(user, quantity(1), '4')

    await user.click(createButton())

    await screen.findByText(/Invoice INV-000012 created/)
    expect(bodyOf(api.lastCall(SALES)).lines).toEqual([
      { itemId: sofa.id, quantity: 1, unitPrice: 24999, discountAmount: 0 },
      { itemId: diningChair.id, quantity: 4, unitPrice: 3500, discountAmount: 0 },
    ])
  })

  it('shows the server message and keeps everything typed when the stock is not enough', async () => {
    server({ [SALES]: () => problem(409, 'Conflict', 'Not enough stock for Teak Sofa: 8 available, 10 requested.') })
    const user = await openForm()
    await pickItem(user, /Teak Sofa/)
    await typeInto(user, quantity(), '10')

    await user.click(createButton())

    expect(await screen.findByRole('alert')).toHaveTextContent('Not enough stock for Teak Sofa: 8 available, 10 requested.')
    expect(quantity()).toHaveValue('10')
    expect(screen.getByRole('group', { name: 'Item' })).toHaveTextContent('Teak Sofa')
    expect(createButton()).toBeEnabled()
  })

  it('shows a server message next to the line box it is about, and removes it when the user edits', async () => {
    server({
      [SALES]: () => problem(400, 'Validation failed', 'One or more fields are not valid.', { errors: { 'lines[0].quantity': ['Quantity must be greater than zero.'], lines: ['Add at most 50 items.'] } }),
    })
    const user = await openForm()
    await pickItem(user, /Teak Sofa/)

    await user.click(createButton())

    const alert = await screen.findByRole('alert')
    expect(alert).toHaveTextContent('One or more fields are not valid. Add at most 50 items.')
    expect(quantity()).toHaveAccessibleDescription('Quantity must be greater than zero.')

    await typeInto(user, quantity(), '2')

    expect(screen.queryByRole('alert')).not.toBeInTheDocument()
    expect(screen.queryByText('Quantity must be greater than zero.')).not.toBeInTheDocument()
  })

  it('sends only one request when "Create invoice" is double-clicked', async () => {
    let release: () => void = () => undefined
    const gate = new Promise<void>((resolve) => {
      release = resolve
    })
    const api = server({
      [SALES]: async () => {
        await gate
        return jsonResponse(201, savedSale())
      },
    })
    const user = await openForm()
    await pickItem(user, /Teak Sofa/)

    await user.dblClick(createButton())

    expect(createButton()).toBeDisabled()
    expect(createButton()).toHaveTextContent('Creating invoice…')
    expect(api.count(SALES)).toBe(1)

    release()
    await screen.findByText(/Invoice INV-000012 created/)
    expect(api.count(SALES)).toBe(1)
  })

  describe('retrying after a failure', () => {
    it('re-sends the SAME request id for the same invoice, so it can never be saved twice, and a new id once anything changed', async () => {
      let attempt = 0
      const api = server({
        [SALES]: () => {
          attempt += 1
          if (attempt === 1) {
            return Promise.reject(new TypeError('Failed to fetch'))
          }
          return attempt === 2 ? problem(503, 'Service unavailable') : jsonResponse(201, savedSale())
        },
      })
      const user = await openForm()
      await pickItem(user, /Teak Sofa/)

      await user.click(createButton()) // 1st try: the connection drops
      expect(await screen.findByRole('alert')).toHaveTextContent(/cannot reach the server/i)
      expect(screen.getByRole('alert')).toHaveTextContent('It is safe to press “Create invoice” again: the same invoice is never created twice.')
      await user.click(createButton()) // 2nd try, nothing changed
      await waitFor(() => expect(screen.getByRole('alert')).toHaveTextContent(/something went wrong on the server/i))
      await user.type(screen.getByLabelText('Notes (optional)'), 'Deliver on Sunday') // the invoice is now a different one
      await user.click(createButton()) // 3rd try

      await screen.findByText(/Invoice INV-000012 created/)
      const ids = api.callsTo(SALES).map((call) => bodyOf(call).clientRequestId as string)
      expect(ids).toHaveLength(3)
      expect(ids.every(isGuid)).toBe(true)
      expect(ids[1]).toBe(ids[0])
      expect(ids[2]).not.toBe(ids[0])
    })
  })
})
