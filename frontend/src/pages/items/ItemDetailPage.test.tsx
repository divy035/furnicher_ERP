import { fireEvent, screen, waitFor, within } from '@testing-library/react'
import { chooseOption } from '../../test/dropdown'
import { describe, expect, it } from 'vitest'
import type { StockChangeResponse, UserSummary } from '../../api/types'
import { todayInIndia } from '../../lib/dates'
import { bodyOf, installFakeApi, jsonResponse, problem, queryOf, type FakeHandler } from '../../test/fakeApi'
import { ITEM_ID, SALE_ID, itemResponse, stockHistory, stockMovement } from '../../test/fixtures'
import { currentPath, findHeading, renderApp, sessionHandlers, staffUser } from '../../test/renderApp'

const DETAIL = `GET /api/v1/items/${ITEM_ID}`
const MOVEMENTS = `GET /api/v1/items/${ITEM_ID}/stock/movements`
const RECEIVE = `POST /api/v1/items/${ITEM_ID}/stock/receive`
const ADJUST = `POST /api/v1/items/${ITEM_ID}/stock/adjust`
const DEACTIVATE = `POST /api/v1/items/${ITEM_ID}/deactivate`
const ACTIVATE = `POST /api/v1/items/${ITEM_ID}/activate`

const change = (over: Partial<StockChangeResponse> = {}): StockChangeResponse => ({
  itemId: ITEM_ID,
  itemCode: 'SOFA-01',
  itemName: 'Teak Sofa',
  unit: 'pcs',
  movementId: 'f0000000-0000-4000-8000-0000000000aa',
  movementType: 'StockIn',
  date: todayInIndia(),
  quantityChange: 5,
  currentStock: 13,
  ...over,
})

function server(extra: Record<string, FakeHandler> = {}, user?: UserSummary) {
  return installFakeApi({
    ...sessionHandlers(user),
    [DETAIL]: () => jsonResponse(200, itemResponse({ costPrice: 12000, description: 'Solid teak' })),
    [MOVEMENTS]: () => jsonResponse(200, stockHistory([stockMovement({ movementType: 'OpeningStock', quantity: 8, stockAfter: 8 })])),
    ...extra,
  })
}

const typeInto = (label: string | RegExp, value: string) => fireEvent.change(screen.getByLabelText(label), { target: { value } })

async function openItem(extra: Record<string, FakeHandler> = {}, user?: UserSummary) {
  const api = server(extra, user)
  const typist = renderApp([`/items/${ITEM_ID}`])
  await findHeading('Teak Sofa')
  return { api, user: typist }
}

describe('Item page', () => {
  it('shows the price, stock and details; an Admin also sees the cost price and the Admin actions', async () => {
    await openItem()

    const summary = screen.getByLabelText('Item summary')
    expect(summary).toHaveTextContent('₹24,999.00')
    expect(summary).toHaveTextContent('₹12,000.00')
    expect(summary).toHaveTextContent('8 pcs')
    expect(screen.getByLabelText('Item details')).toHaveTextContent('Solid teak')
    expect(screen.getByText(/SOFA-01 · Sofas/)).toBeInTheDocument()
    expect(screen.getByRole('button', { name: 'Adjust stock' })).toBeInTheDocument()
    expect(screen.getByRole('button', { name: 'Deactivate item' })).toBeInTheDocument()
    expect(screen.getByRole('link', { name: 'Edit details' })).toHaveAttribute('href', `/items/${ITEM_ID}/edit`)
  })

  it('shows Staff the item and "Receive stock", but no cost price, no stock adjustment and no deactivate', async () => {
    await openItem({ [DETAIL]: () => jsonResponse(200, itemResponse({ costPrice: null })) }, staffUser)

    expect(screen.getByLabelText('Item summary')).not.toHaveTextContent('Cost price')
    expect(screen.getByRole('button', { name: '+ Receive stock' })).toBeInTheDocument()
    expect(screen.queryByRole('button', { name: 'Adjust stock' })).not.toBeInTheDocument()
    expect(screen.queryByRole('button', { name: 'Deactivate item' })).not.toBeInTheDocument()
  })

  it('says Out of stock when nothing is left', async () => {
    await openItem({ [DETAIL]: () => jsonResponse(200, itemResponse({ currentStock: 0 })) })

    expect(screen.getByLabelText('Item summary')).toHaveTextContent('0 pcs')
    expect(screen.getByLabelText('Item summary')).toHaveTextContent('Out of stock')
  })

  it('a service has no stock: no Receive stock, no Adjust stock and no stock history', async () => {
    const { api } = await openItem({ [DETAIL]: () => jsonResponse(200, itemResponse({ tracksStock: false, currentStock: 0, unit: 'job' })) })

    expect(screen.getByLabelText('Item summary')).toHaveTextContent('Service (stock is not counted)')
    expect(screen.queryByRole('button', { name: '+ Receive stock' })).not.toBeInTheDocument()
    expect(screen.queryByRole('button', { name: 'Adjust stock' })).not.toBeInTheDocument()
    expect(screen.queryByRole('heading', { name: 'Stock history' })).not.toBeInTheDocument()
    expect(api.count(MOVEMENTS)).toBe(0)
  })

  it('shows the success message from the previous screen once', async () => {
    server()
    renderApp([{ pathname: `/items/${ITEM_ID}`, state: { notice: 'Item SOFA-01 (Teak Sofa) added.' } }])

    expect(await screen.findByText('Item SOFA-01 (Teak Sofa) added.')).toBeInTheDocument()
  })

  it('shows "Page not found" for an unknown item and for an address that is not an id', async () => {
    server({ [DETAIL]: () => problem(404, 'Not found', 'Item not found.') })
    renderApp([`/items/${ITEM_ID}`])
    expect(await findHeading('Page not found')).toBeInTheDocument()
  })

  it('does not ask the server for an address that is not an id', async () => {
    const api = server()
    renderApp(['/items/12345'])

    expect(await findHeading('Page not found')).toBeInTheDocument()
    expect(api.calls.some((call) => call.path.includes('12345'))).toBe(false)
  })
})

describe('Receive stock', () => {
  it('adds the quantity, tells the new stock and refreshes the figures and the history', async () => {
    let received = false
    const { api, user } = await openItem({
      [DETAIL]: () => jsonResponse(200, itemResponse({ currentStock: received ? 13 : 8 })),
      [RECEIVE]: () => {
        received = true
        return jsonResponse(201, change())
      },
    })
    const historyCallsBefore = api.count(MOVEMENTS)

    await user.click(screen.getByRole('button', { name: '+ Receive stock' }))
    typeInto(/Quantity received/, '5')
    typeInto('Note (optional)', ' Delivery challan 441 ')
    await user.click(screen.getByRole('button', { name: 'Add to stock' }))

    expect(await screen.findByText('Added 5 pcs. Stock of Teak Sofa is now 13 pcs.')).toBeInTheDocument()
    expect(bodyOf(api.lastCall(RECEIVE))).toEqual({ quantity: 5, date: todayInIndia(), note: 'Delivery challan 441' })
    await waitFor(() => expect(screen.getByLabelText('Item summary')).toHaveTextContent('13 pcs'))
    expect(api.count(MOVEMENTS)).toBeGreaterThan(historyCallsBefore) // the history was loaded again
    expect(screen.queryByLabelText(/Quantity received/)).not.toBeInTheDocument() // the form closed
  })

  it('needs a quantity above 0 with at most 3 decimals, and does not call the server otherwise', async () => {
    const { api, user } = await openItem()
    await user.click(screen.getByRole('button', { name: '+ Receive stock' }))

    typeInto(/Quantity received/, '0')
    await user.click(screen.getByRole('button', { name: 'Add to stock' }))
    expect(await screen.findByText('Enter the quantity received, above 0 (up to 3 decimals).')).toBeInTheDocument()

    typeInto(/Quantity received/, '1.2345')
    await user.click(screen.getByRole('button', { name: 'Add to stock' }))

    expect(screen.getByText('Enter the quantity received, above 0 (up to 3 decimals).')).toBeInTheDocument()
    expect(api.count(RECEIVE)).toBe(0)
  })

  it('shows what the server says and keeps the typed quantity', async () => {
    const { user } = await openItem({
      [RECEIVE]: () => problem(400, 'Validation failed', 'One or more fields are invalid.', { errors: { quantity: ['Quantity cannot be more than 1,000,000.'] } }),
    })
    await user.click(screen.getByRole('button', { name: '+ Receive stock' }))

    typeInto(/Quantity received/, '5')
    await user.click(screen.getByRole('button', { name: 'Add to stock' }))

    expect(await screen.findByText('Quantity cannot be more than 1,000,000.')).toBeInTheDocument()
    expect(screen.getByLabelText(/Quantity received/)).toHaveValue('5')
  })

  it('on a lost connection warns not to add the stock twice, and keeps the form open', async () => {
    const { user } = await openItem({ [RECEIVE]: () => Promise.reject(new TypeError('Failed to fetch')) })
    await user.click(screen.getByRole('button', { name: '+ Receive stock' }))

    typeInto(/Quantity received/, '5')
    await user.click(screen.getByRole('button', { name: 'Add to stock' }))

    expect(await screen.findByRole('alert')).toHaveTextContent('look at the stock history below before trying again')
    expect(screen.getByLabelText(/Quantity received/)).toHaveValue('5')
  })

  it('the Cancel button closes the form without calling the server', async () => {
    const { api, user } = await openItem()
    await user.click(screen.getByRole('button', { name: '+ Receive stock' }))

    await user.click(screen.getByRole('button', { name: 'Cancel' }))

    expect(screen.queryByLabelText(/Quantity received/)).not.toBeInTheDocument()
    expect(api.count(RECEIVE)).toBe(0)
  })
})

describe('Adjust stock (Admin)', () => {
  it('sends the direction, quantity, date and reason, then tells what changed', async () => {
    const { api, user } = await openItem({ [ADJUST]: () => jsonResponse(200, change({ movementType: 'Adjustment', quantityChange: -2, currentStock: 6 })) })

    await user.click(screen.getByRole('button', { name: 'Adjust stock' }))
    typeInto(/Quantity/, '2')
    typeInto('Reason', '  Two legs broken in the godown ')
    await user.click(screen.getByRole('button', { name: 'Save adjustment' }))

    expect(await screen.findByText('Removed 2 pcs. Stock of Teak Sofa is now 6 pcs.')).toBeInTheDocument()
    expect(bodyOf(api.lastCall(ADJUST))).toEqual({
      direction: 'Decrease',
      quantity: 2,
      date: todayInIndia(),
      reason: 'Two legs broken in the godown',
    })
  })

  it('can increase the stock', async () => {
    const { api, user } = await openItem({ [ADJUST]: () => jsonResponse(200, change({ movementType: 'Adjustment', quantityChange: 1, currentStock: 9 })) })

    await user.click(screen.getByRole('button', { name: 'Adjust stock' }))
    await chooseOption(user, screen.getByLabelText('What happened'), 'Increase')
    typeInto(/Quantity/, '1')
    typeInto('Reason', 'Found one more in the shop')
    await user.click(screen.getByRole('button', { name: 'Save adjustment' }))

    expect(await screen.findByText('Added 1 pcs. Stock of Teak Sofa is now 9 pcs.')).toBeInTheDocument()
    expect(bodyOf(api.lastCall(ADJUST)).direction).toBe('Increase')
  })

  it('refuses an adjustment without a real reason or quantity before calling the server', async () => {
    const { api, user } = await openItem()
    await user.click(screen.getByRole('button', { name: 'Adjust stock' }))

    typeInto('Reason', 'oops')
    await user.click(screen.getByRole('button', { name: 'Save adjustment' }))

    expect(await screen.findByText('Write a reason of at least 5 characters, so the history makes sense later.')).toBeInTheDocument()
    expect(screen.getByText('Enter the quantity to add or remove, above 0 (up to 3 decimals).')).toBeInTheDocument()
    expect(api.count(ADJUST)).toBe(0)
  })

  it('shows the server reason when it refuses (for example the stock would go below zero)', async () => {
    const { user } = await openItem({ [ADJUST]: () => problem(422, 'Business rule', 'Only 8 pcs are in stock, so 20 pcs cannot be removed.') })
    await user.click(screen.getByRole('button', { name: 'Adjust stock' }))

    typeInto(/Quantity/, '20')
    typeInto('Reason', 'Stock count correction')
    await user.click(screen.getByRole('button', { name: 'Save adjustment' }))

    expect(await screen.findByRole('alert')).toHaveTextContent('Only 8 pcs are in stock, so 20 pcs cannot be removed.')
    expect(screen.getByLabelText('Reason')).toHaveValue('Stock count correction')
  })
})

describe('Deactivate and activate (Admin)', () => {
  it('asks first, can be cancelled, and deactivates only after "Yes"', async () => {
    const { api, user } = await openItem({ [DEACTIVATE]: () => jsonResponse(200, itemResponse({ isActive: false })) })

    await user.click(screen.getByRole('button', { name: 'Deactivate item' }))
    expect(screen.getByRole('group', { name: 'Deactivate Teak Sofa?' })).toBeInTheDocument()
    await user.click(within(screen.getByRole('group', { name: 'Deactivate Teak Sofa?' })).getByRole('button', { name: 'Cancel' }))
    expect(api.count(DEACTIVATE)).toBe(0)

    await user.click(screen.getByRole('button', { name: 'Deactivate item' }))
    await user.click(screen.getByRole('button', { name: 'Yes, deactivate' }))

    await waitFor(() => expect(api.count(DEACTIVATE)).toBe(1))
  })

  it('shows the server message inside the box when deactivating fails', async () => {
    const { user } = await openItem({ [DEACTIVATE]: () => problem(403, 'Not allowed', 'You do not have permission to do this.') })

    await user.click(screen.getByRole('button', { name: 'Deactivate item' }))
    await user.click(screen.getByRole('button', { name: 'Yes, deactivate' }))

    expect(await screen.findByRole('alert')).toHaveTextContent('You do not have permission to do this.')
  })

  it('an inactive item shows a tag and an Activate button', async () => {
    const { api, user } = await openItem({
      [DETAIL]: () => jsonResponse(200, itemResponse({ isActive: false })),
      [ACTIVATE]: () => jsonResponse(200, itemResponse()),
    })

    expect(screen.getByText('Inactive')).toBeInTheDocument()
    expect(screen.queryByRole('button', { name: 'Deactivate item' })).not.toBeInTheDocument()

    await user.click(screen.getByRole('button', { name: 'Activate item' }))

    await waitFor(() => expect(api.count(ACTIVATE)).toBe(1))
  })
})

describe('Stock history', () => {
  it('lists the movements with a written sign, the reason, who did it and a link to the invoice of a sale', async () => {
    await openItem({
      [MOVEMENTS]: () =>
        jsonResponse(
          200,
          stockHistory([
            stockMovement({ date: '2026-11-01', movementType: 'OpeningStock', quantity: 10, stockAfter: 10 }),
            stockMovement({ date: '2026-11-05', movementType: 'Sale', quantity: -2, stockAfter: 8, saleId: SALE_ID }),
            stockMovement({ date: '2026-11-06', movementType: 'Adjustment', quantity: -1, stockAfter: 7, reason: 'Scratched in transport', createdBy: 'boss' }),
          ]),
        ),
    })

    const table = await screen.findByRole('table', { name: /Stock movements/ })
    const rows = within(table).getAllByRole('row').slice(1)

    expect(rows).toHaveLength(3)
    expect(rows[0]).toHaveTextContent('01 Nov 2026')
    expect(rows[0]).toHaveTextContent('Opening stock')
    expect(rows[0]).toHaveTextContent('+10')
    expect(rows[1]).toHaveTextContent('Sold')
    expect(rows[1]).toHaveTextContent('−2')
    expect(rows[1]).toHaveTextContent('8')
    expect(within(rows[1]!).getByRole('link', { name: 'View invoice' })).toHaveAttribute('href', `/sales/${SALE_ID}`)
    expect(rows[2]).toHaveTextContent('Adjustment')
    expect(rows[2]).toHaveTextContent('Scratched in transport')
    expect(rows[2]).toHaveTextContent('boss')
  })

  it('opens on the newest page and can go back to older entries', async () => {
    const pageOne = [stockMovement({ date: '2026-10-01', stockAfter: 1, quantity: 1 })]
    const pageTwo = [stockMovement({ date: '2026-12-01', stockAfter: 99, quantity: 3 })]
    const api = server({
      [MOVEMENTS]: (call) => {
        const page = Number(queryOf(call).get('page'))
        return jsonResponse(200, stockHistory(page === 2 ? pageTwo : pageOne, { page, totalCount: 51, totalPages: 2 }))
      },
    })
    const user = renderApp([`/items/${ITEM_ID}`])
    await findHeading('Teak Sofa')

    const table = await screen.findByRole('table', { name: /Stock movements/ })
    expect(table).toHaveTextContent('01 Dec 2026') // the newest page
    expect(queryOf(api.lastCall(MOVEMENTS)).get('page')).toBe('2')

    await user.click(screen.getByRole('button', { name: 'Older' }))

    expect(await screen.findByText('01 Oct 2026')).toBeInTheDocument()
  })

  it('filters by the kind of movement through the server', async () => {
    const api = server()
    const user = renderApp([`/items/${ITEM_ID}`])
    await findHeading('Teak Sofa')
    await screen.findByRole('table', { name: /Stock movements/ })

    await chooseOption(user, screen.getByLabelText('Show'), 'Sale')

    await waitFor(() => expect(queryOf(api.lastCall(MOVEMENTS)).getAll('types')).toEqual(['Sale']))
  })

  it('does not ask the server when the From date is after the To date', async () => {
    const api = server()
    renderApp([`/items/${ITEM_ID}`])
    await findHeading('Teak Sofa')
    await screen.findByRole('table', { name: /Stock movements/ })
    const callsBefore = api.count(MOVEMENTS)

    fireEvent.change(screen.getByLabelText('From date'), { target: { value: '2026-12-10' } })
    fireEvent.change(screen.getByLabelText('To date'), { target: { value: '2026-12-01' } })

    expect(await screen.findByText('The “From” date must be on or before the “To” date.')).toBeInTheDocument()
    expect(api.calls.filter((call) => call.path.includes('from=2026-12-10') && call.path.includes('to=2026-12-01'))).toHaveLength(0)
    expect(callsBefore).toBeGreaterThan(0)
  })

  it('says there are no movements yet', async () => {
    await openItem({ [MOVEMENTS]: () => jsonResponse(200, stockHistory([])) })

    expect(await screen.findByText('No stock movements yet.')).toBeInTheDocument()
  })

  it('explains a failure to load the history and tries again', async () => {
    let down = true
    const { user } = await openItem({
      [MOVEMENTS]: () => (down ? problem(500, 'Server error') : jsonResponse(200, stockHistory([stockMovement()]))),
    })

    expect(await screen.findByText(/Could not load the stock history\./)).toBeInTheDocument()

    down = false
    await user.click(screen.getByRole('button', { name: 'Try again' }))

    expect(await screen.findByRole('table', { name: /Stock movements/ })).toBeInTheDocument()
    expect(currentPath()).toBe(`/items/${ITEM_ID}`)
  })
})
