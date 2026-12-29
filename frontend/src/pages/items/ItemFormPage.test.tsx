import { fireEvent, screen, waitFor } from '@testing-library/react'
import { chooseOption } from '../../test/dropdown'
import { describe, expect, it } from 'vitest'
import type { UserSummary } from '../../api/types'
import { bodyOf, installFakeApi, jsonResponse, problem, type FakeHandler } from '../../test/fakeApi'
import { CATEGORY_ID, ITEM_ID, categoryRow, itemResponse, paged } from '../../test/fixtures'
import { currentPath, currentState, findHeading, renderApp, sessionHandlers, staffUser } from '../../test/renderApp'

const CATEGORIES = 'GET /api/v1/item-categories'
const CREATE = 'POST /api/v1/items'
const DETAIL = `GET /api/v1/items/${ITEM_ID}`
const UPDATE = `PUT /api/v1/items/${ITEM_ID}`

function server(extra: Record<string, FakeHandler> = {}, user?: UserSummary) {
  return installFakeApi({
    ...sessionHandlers(user),
    [CATEGORIES]: () => jsonResponse(200, [categoryRow(), categoryRow({ id: 'c0000000-0000-4000-8000-000000000002', name: 'Old range', isActive: false })]),
    [CREATE]: () => jsonResponse(201, itemResponse({ code: 'TABLE-9', name: 'Oak Table' })),
    [DETAIL]: () => jsonResponse(200, itemResponse({ costPrice: 12000, description: 'Solid teak' })),
    [UPDATE]: () => jsonResponse(200, itemResponse()),
    // The page the form goes to after saving.
    'GET /api/v1/items/a1000000-0000-4000-8000-000000000001/stock/movements': () => jsonResponse(200, { item: {}, movements: paged([]) }),
    ...extra,
  })
}

const typeInto = (label: string | RegExp, value: string) => fireEvent.change(screen.getByLabelText(label), { target: { value } })
const saveButton = () => screen.getByRole('button', { name: /save item|saving/i })

async function openNewForm(user?: UserSummary, extra: Record<string, FakeHandler> = {}) {
  const api = server(extra, user)
  const typist = renderApp(['/items/new'])
  await findHeading('New item')
  return { api, user: typist }
}

describe('New item form', () => {
  it('creates a stocked item with an opening stock and goes to the item with a success message', async () => {
    const { api, user } = await openNewForm()

    typeInto('Item code', ' table-9 ')
    typeInto('Name', ' Oak Table ')
    await chooseOption(user, screen.getByLabelText('Category (optional)'), CATEGORY_ID)
    typeInto('Unit', 'pcs')
    typeInto(/Selling price/, '15000.50')
    typeInto(/Cost price/, '9000')
    typeInto('Quantity in stock now', '4')
    await user.click(saveButton())

    await waitFor(() => expect(api.count(CREATE)).toBe(1))
    expect(bodyOf(api.lastCall(CREATE))).toEqual({
      code: 'table-9',
      name: 'Oak Table',
      categoryId: CATEGORY_ID,
      description: null,
      unit: 'pcs',
      sellingPrice: 15000.5,
      costPrice: 9000,
      tracksStock: true,
      openingStock: 4,
    })
    expect(await screen.findByText('Item TABLE-9 (Oak Table) added.')).toBeInTheDocument()
    expect(currentPath()).toBe(`/items/${ITEM_ID}`)
  })

  it('treats an empty opening stock as 0 and an empty category as none', async () => {
    const { api, user } = await openNewForm()

    typeInto('Item code', 'LAMP-1')
    typeInto('Name', 'Table Lamp')
    typeInto(/Selling price/, '1200')
    await user.click(saveButton())

    await waitFor(() => expect(api.count(CREATE)).toBe(1))
    expect(bodyOf(api.lastCall(CREATE))).toMatchObject({ categoryId: null, costPrice: null, openingStock: 0, tracksStock: true })
  })

  it('a service is not counted in stock: no opening stock box, and 0 is sent', async () => {
    const { api, user } = await openNewForm()

    await user.click(screen.getByLabelText('Count stock for this item'))
    expect(screen.queryByLabelText('Quantity in stock now')).not.toBeInTheDocument()

    typeInto('Item code', 'SVC-1')
    typeInto('Name', 'Home Delivery')
    typeInto('Unit', 'job')
    typeInto(/Selling price/, '500')
    await user.click(saveButton())

    await waitFor(() => expect(api.count(CREATE)).toBe(1))
    expect(bodyOf(api.lastCall(CREATE))).toMatchObject({ tracksStock: false, openingStock: 0, unit: 'job' })
  })

  it('a quantity typed before switching to "service" is not sent: a service never holds stock', async () => {
    const { api, user } = await openNewForm()

    typeInto('Quantity in stock now', '7')
    await user.click(screen.getByLabelText('Count stock for this item'))
    typeInto('Item code', 'SVC-2')
    typeInto('Name', 'Assembly')
    typeInto(/Selling price/, '300')
    await user.click(saveButton())

    await waitFor(() => expect(api.count(CREATE)).toBe(1))
    expect(bodyOf(api.lastCall(CREATE))).toMatchObject({ tracksStock: false, openingStock: 0 })
  })

  it('Staff do not see a cost price box and never send a cost price', async () => {
    const { api, user } = await openNewForm(staffUser)

    expect(screen.queryByLabelText(/Cost price/)).not.toBeInTheDocument()
    typeInto('Item code', 'LAMP-1')
    typeInto('Name', 'Table Lamp')
    typeInto(/Selling price/, '1200')
    await user.click(saveButton())

    await waitFor(() => expect(api.count(CREATE)).toBe(1))
    expect(bodyOf(api.lastCall(CREATE)).costPrice).toBeNull()
  })

  it('asks for the missing fields before calling the server', async () => {
    const { api, user } = await openNewForm()

    await user.click(saveButton())

    expect(await screen.findByText('Enter an item code, for example SOFA-3S.')).toBeInTheDocument()
    expect(screen.getByText('Enter the item name.')).toBeInTheDocument()
    expect(screen.getByText('Enter the selling price, like 24999 or 24999.50.')).toBeInTheDocument()
    expect(api.count(CREATE)).toBe(0)
  })

  it('rejects a price with three decimals and a stock with four, and a typed cost price that is not a number', async () => {
    const { api, user } = await openNewForm()

    typeInto('Item code', 'LAMP-1')
    typeInto('Name', 'Table Lamp')
    typeInto(/Selling price/, '12.345')
    typeInto(/Cost price/, 'abc')
    typeInto('Quantity in stock now', '1.2345')
    await user.click(saveButton())

    expect(await screen.findByText('Enter the selling price, like 24999 or 24999.50.')).toBeInTheDocument()
    expect(screen.getByText('Enter the cost price with at most 2 decimals, or leave it empty.')).toBeInTheDocument()
    expect(screen.getByText(/at most 3 decimals/)).toBeInTheDocument()
    expect(api.count(CREATE)).toBe(0)
  })

  it('shows a duplicate code under the code box, keeps what was typed, and clears the message when the code is changed', async () => {
    const { user } = await openNewForm(undefined, {
      [CREATE]: () => problem(409, 'Conflict', "Item code SOFA-01 is already used by 'Teak Sofa'. Choose a different code."),
    })

    typeInto('Item code', 'SOFA-01')
    typeInto('Name', 'Another sofa')
    typeInto(/Selling price/, '1000')
    await user.click(saveButton())

    expect(await screen.findByText("Item code SOFA-01 is already used by 'Teak Sofa'. Choose a different code.")).toBeInTheDocument()
    expect(screen.getByLabelText('Item code')).toHaveValue('SOFA-01')
    expect(screen.getByLabelText('Name')).toHaveValue('Another sofa')

    typeInto('Item code', 'SOFA-02')

    expect(screen.queryByText(/is already used by/)).not.toBeInTheDocument()
  })

  it('shows the server message for a field it rejects and keeps the typed values', async () => {
    const { user } = await openNewForm(undefined, {
      [CREATE]: () => problem(400, 'Validation failed', 'One or more fields are invalid.', { errors: { sellingPrice: ['Selling price cannot be more than ₹999,999,999.99.'] } }),
    })

    typeInto('Item code', 'LAMP-1')
    typeInto('Name', 'Table Lamp')
    typeInto(/Selling price/, '99999999999')
    await user.click(saveButton())

    expect(await screen.findByText('Selling price cannot be more than ₹999,999,999.99.')).toBeInTheDocument()
    expect(screen.getByLabelText(/Selling price/)).toHaveValue('99999999999')
  })

  it('sends one request even when Save is pressed twice quickly', async () => {
    let release: () => void = () => undefined
    const gate = new Promise<void>((resolve) => {
      release = resolve
    })
    const { api, user } = await openNewForm(undefined, {
      [CREATE]: async () => {
        await gate
        return jsonResponse(201, itemResponse())
      },
    })

    typeInto('Item code', 'LAMP-1')
    typeInto('Name', 'Table Lamp')
    typeInto(/Selling price/, '1200')
    await user.dblClick(saveButton())

    expect(saveButton()).toBeDisabled()
    release()
    await waitFor(() => expect(currentPath()).toBe(`/items/${ITEM_ID}`))
    expect(api.count(CREATE)).toBe(1)
  })
})

describe('Edit item form', () => {
  async function openEditForm(extra: Record<string, FakeHandler> = {}, user?: UserSummary) {
    const api = server(extra, user)
    const typist = renderApp([`/items/${ITEM_ID}/edit`])
    await findHeading('Edit Teak Sofa')
    return { api, user: typist }
  }

  it('shows the current values, cannot change the code or stock counting, and saves with the version it loaded', async () => {
    const { api, user } = await openEditForm()

    expect(screen.getByLabelText('Name')).toHaveValue('Teak Sofa')
    expect(screen.getByLabelText(/Selling price/)).toHaveValue('24999')
    expect(screen.getByLabelText(/Cost price/)).toHaveValue('12000')
    expect(screen.getByLabelText('Description (optional)')).toHaveValue('Solid teak')
    expect(screen.queryByLabelText('Item code')).not.toBeInTheDocument()
    expect(screen.queryByLabelText('Count stock for this item')).not.toBeInTheDocument()
    expect(screen.queryByLabelText('Quantity in stock now')).not.toBeInTheDocument()
    expect(screen.getByText(/Item code SOFA-01\./)).toBeInTheDocument()

    typeInto(/Selling price/, '25999')
    await user.click(saveButton())

    await waitFor(() => expect(api.count(UPDATE)).toBe(1))
    expect(bodyOf(api.lastCall(UPDATE))).toEqual({
      name: 'Teak Sofa',
      categoryId: CATEGORY_ID,
      description: 'Solid teak',
      unit: 'pcs',
      sellingPrice: 25999,
      costPrice: 12000,
      rowVersion: 'AAAAAAAAC1F=',
    })
    expect(await screen.findByText('Item details saved.')).toBeInTheDocument()
    expect(currentPath()).toBe(`/items/${ITEM_ID}`)
  })

  it('lets an Admin clear the cost price by emptying the box', async () => {
    const { api, user } = await openEditForm()

    typeInto(/Cost price/, '')
    await user.click(saveButton())

    await waitFor(() => expect(api.count(UPDATE)).toBe(1))
    expect(bodyOf(api.lastCall(UPDATE)).costPrice).toBeNull()
  })

  it('a Staff edit has no cost price box and sends no cost price, so the Admin value is left alone by the server', async () => {
    const { api, user } = await openEditForm({ [DETAIL]: () => jsonResponse(200, itemResponse({ costPrice: null })) }, staffUser)

    expect(screen.queryByLabelText(/Cost price/)).not.toBeInTheDocument()
    typeInto(/Selling price/, '26000')
    await user.click(saveButton())

    await waitFor(() => expect(api.count(UPDATE)).toBe(1))
    expect(bodyOf(api.lastCall(UPDATE)).costPrice).toBeNull()
  })

  it('when someone else changed the item, says so and loads the latest version into the form on request', async () => {
    let changed = false
    const { user } = await openEditForm({
      [DETAIL]: () => jsonResponse(200, itemResponse(changed ? { name: 'Teak Sofa 3-seater', rowVersion: 'AAAAAAAAC2G=' } : {})),
      [UPDATE]: () => problem(409, 'Conflict', 'This item was changed by someone else (or its stock changed) after you opened it. Reload the item and try again.', { code: 'stale_data' }),
    })

    typeInto('Name', 'My own edit')
    await user.click(saveButton())
    expect(await screen.findByText(/changed by someone else/)).toBeInTheDocument()
    expect(screen.getByLabelText('Name')).toHaveValue('My own edit')

    changed = true
    await user.click(screen.getByRole('button', { name: 'Load the latest version' }))

    expect(await screen.findByDisplayValue('Teak Sofa 3-seater')).toBeInTheDocument()
    expect(screen.queryByText(/changed by someone else/)).not.toBeInTheDocument()
  })

  it('shows "Page not found" for an item that does not exist and for an address that is not an id', async () => {
    server({ [DETAIL]: () => problem(404, 'Not found', 'Item not found.') })
    renderApp([`/items/${ITEM_ID}/edit`])
    expect(await findHeading('Page not found')).toBeInTheDocument()
  })

  it('does not ask the server for an address that is not an id', async () => {
    const api = server()
    renderApp(['/items/12345/edit'])

    expect(await findHeading('Page not found')).toBeInTheDocument()
    expect(api.calls.some((call) => call.path.includes('12345'))).toBe(false)
  })

  it('keeps no leftover success message in the history after saving', async () => {
    const { user } = await openEditForm()
    await user.click(saveButton())

    await screen.findByText('Item details saved.')
    await waitFor(() => expect(currentState()).toBe('null'))
  })
})
