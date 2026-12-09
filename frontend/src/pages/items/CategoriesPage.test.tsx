import { fireEvent, screen, waitFor, within } from '@testing-library/react'
import { describe, expect, it } from 'vitest'
import type { ItemCategory, UserSummary } from '../../api/types'
import { bodyOf, installFakeApi, jsonResponse, problem, queryOf, type FakeHandler } from '../../test/fakeApi'
import { CATEGORY_ID, categoryRow } from '../../test/fixtures'
import { findHeading, renderApp, sessionHandlers, staffUser } from '../../test/renderApp'

const LIST = 'GET /api/v1/item-categories'
const CREATE = 'POST /api/v1/item-categories'
const RENAME = `PUT /api/v1/item-categories/${CATEGORY_ID}`
const DEACTIVATE = `POST /api/v1/item-categories/${CATEGORY_ID}/deactivate`
const OLD_ID = 'c0000000-0000-4000-8000-000000000003'
const ACTIVATE = `POST /api/v1/item-categories/${OLD_ID}/activate`

const beds = categoryRow({ id: 'c0000000-0000-4000-8000-000000000002', name: 'Beds', itemCount: 0 })

function server(extra: Record<string, FakeHandler> = {}, user?: UserSummary, rows: ItemCategory[] = [categoryRow(), beds]) {
  return installFakeApi({
    ...sessionHandlers(user),
    [LIST]: () => jsonResponse(200, rows),
    ...extra,
  })
}

async function openPage(extra: Record<string, FakeHandler> = {}, user?: UserSummary, rows?: ItemCategory[]) {
  const api = server(extra, user, rows)
  const typist = renderApp(['/items/categories'])
  await findHeading('Item categories')
  await screen.findByRole('table', { name: 'Item categories' })
  return { api, user: typist }
}

describe('Item categories', () => {
  it('lists every category with the number of items, linking to those items, and asks for all of them (also inactive ones)', async () => {
    const { api } = await openPage({}, undefined, [categoryRow(), categoryRow({ id: 'c0000000-0000-4000-8000-000000000003', name: 'Old range', isActive: false, itemCount: 2 })])

    const rows = within(screen.getByRole('table', { name: 'Item categories' })).getAllByRole('row').slice(1)
    expect(rows[0]).toHaveTextContent('Sofas')
    expect(within(rows[0]!).getByRole('link', { name: '3' })).toHaveAttribute('href', `/items?categoryId=${CATEGORY_ID}&status=All`)
    expect(rows[1]).toHaveTextContent('Old range')
    expect(rows[1]).toHaveTextContent('Inactive')
    expect(queryOf(api.lastCall(LIST)).get('status')).toBe('All')
  })

  it('says there are no categories yet', async () => {
    server({}, undefined, [])
    renderApp(['/items/categories'])

    expect(await screen.findByText(/No categories yet/)).toBeInTheDocument()
  })

  it('Staff can add a category, but see no Rename or Deactivate buttons', async () => {
    const { api, user } = await openPage({ [CREATE]: () => jsonResponse(201, categoryRow({ name: 'Wardrobes' })) }, staffUser)

    expect(screen.queryByRole('button', { name: 'Rename' })).not.toBeInTheDocument()
    expect(screen.queryByRole('button', { name: 'Deactivate' })).not.toBeInTheDocument()
    expect(screen.queryByRole('columnheader', { name: 'Actions' })).not.toBeInTheDocument()

    fireEvent.change(screen.getByLabelText('New category'), { target: { value: '  Wardrobes ' } })
    await user.click(screen.getByRole('button', { name: 'Add category' }))

    expect(await screen.findByText('Category “Wardrobes” added.')).toBeInTheDocument()
    expect(bodyOf(api.lastCall(CREATE))).toEqual({ name: 'Wardrobes' })
    expect(screen.getByLabelText('New category')).toHaveValue('')
    expect(api.count(LIST)).toBeGreaterThan(1) // the list was loaded again
  })

  it('asks for a name before calling the server', async () => {
    const { api, user } = await openPage()

    await user.click(screen.getByRole('button', { name: 'Add category' }))

    expect(await screen.findByText('Enter the category name.')).toBeInTheDocument()
    expect(api.count(CREATE)).toBe(0)
  })

  it('says when the name is already used, and keeps the typed name', async () => {
    const { user } = await openPage({ [CREATE]: () => problem(409, 'Conflict', 'A category named "Sofas" already exists.') })

    fireEvent.change(screen.getByLabelText('New category'), { target: { value: 'sofas' } })
    await user.click(screen.getByRole('button', { name: 'Add category' }))

    expect(await screen.findByText('A category named "Sofas" already exists.')).toBeInTheDocument()
    expect(screen.getByLabelText('New category')).toHaveValue('sofas')
  })

  it('an Admin renames a category', async () => {
    const { api, user } = await openPage({ [RENAME]: () => jsonResponse(200, categoryRow({ name: 'Sofa sets' })) })

    await user.click(screen.getAllByRole('button', { name: 'Rename' })[0]!)
    const box = screen.getByLabelText('Category name')
    expect(box).toHaveValue('Sofas')
    fireEvent.change(box, { target: { value: ' Sofa sets ' } })
    await user.click(screen.getByRole('button', { name: 'Save name' }))

    await waitFor(() => expect(api.count(RENAME)).toBe(1))
    expect(bodyOf(api.lastCall(RENAME))).toEqual({ name: 'Sofa sets' })
    await waitFor(() => expect(screen.queryByLabelText('Category name')).not.toBeInTheDocument())
  })

  it('shows a duplicate name under the rename box and lets the Admin cancel', async () => {
    const { user } = await openPage({ [RENAME]: () => problem(409, 'Conflict', 'A category named "Beds" already exists.') })

    await user.click(screen.getAllByRole('button', { name: 'Rename' })[0]!)
    fireEvent.change(screen.getByLabelText('Category name'), { target: { value: 'Beds' } })
    await user.click(screen.getByRole('button', { name: 'Save name' }))

    expect(await screen.findByText('A category named "Beds" already exists.')).toBeInTheDocument()

    await user.click(screen.getByRole('button', { name: 'Cancel' }))

    expect(screen.queryByLabelText('Category name')).not.toBeInTheDocument()
    expect(screen.queryByText('A category named "Beds" already exists.')).not.toBeInTheDocument()
  })

  it('an Admin deactivates a category and activates an inactive one', async () => {
    const { api, user } = await openPage(
      {
        [DEACTIVATE]: () => jsonResponse(200, categoryRow({ isActive: false })),
        [ACTIVATE]: () => jsonResponse(200, categoryRow({ id: OLD_ID, name: 'Old range' })),
      },
      undefined,
      [categoryRow(), categoryRow({ id: OLD_ID, name: 'Old range', isActive: false })],
    )

    await user.click(screen.getByRole('button', { name: 'Deactivate' }))
    await waitFor(() => expect(api.count(DEACTIVATE)).toBe(1))

    expect(api.count(ACTIVATE)).toBe(0)
    expect(screen.getAllByRole('button', { name: 'Activate' })).toHaveLength(1)

    await user.click(screen.getByRole('button', { name: 'Activate' }))
    await waitFor(() => expect(api.count(ACTIVATE)).toBe(1))
  })
})
