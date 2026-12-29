import { screen, waitFor, within } from '@testing-library/react'
import { chooseOption } from '../../test/dropdown'
import { describe, expect, it } from 'vitest'
import type { UserSummary } from '../../api/types'
import { installFakeApi, jsonResponse, problem, queryOf, type FakeHandler } from '../../test/fakeApi'
import { CATEGORY_ID, categoryRow, itemRow, paged } from '../../test/fixtures'
import { currentPath, findHeading, renderApp, sessionHandlers, staffUser } from '../../test/renderApp'

const ITEMS = 'GET /api/v1/items'
const CATEGORIES = 'GET /api/v1/item-categories'

const sofa = itemRow({ costPrice: 12000 })
const chair = itemRow({ id: 'a1000000-0000-4000-8000-000000000002', code: 'CHAIR-01', name: 'Dining Chair', categoryName: 'Chairs', sellingPrice: 3500, costPrice: 1800, currentStock: 0 })
const delivery = itemRow({ id: 'a1000000-0000-4000-8000-000000000003', code: 'SVC-01', name: 'Home Delivery', categoryName: null, unit: 'job', sellingPrice: 500, tracksStock: false, currentStock: 0, isActive: false })

function server(extra: Record<string, FakeHandler> = {}, user?: UserSummary) {
  return installFakeApi({
    ...sessionHandlers(user),
    [CATEGORIES]: () => jsonResponse(200, [categoryRow(), categoryRow({ id: 'c0000000-0000-4000-8000-000000000002', name: 'Old range', isActive: false })]),
    [ITEMS]: () => jsonResponse(200, paged([sofa, chair, delivery])),
    ...extra,
  })
}

describe('Items page', () => {
  it('lists the items with price, unit and stock; services say Service and a zero stock says Out of stock', async () => {
    server()
    renderApp(['/items'])
    await findHeading('Items & stock')

    const table = await screen.findByRole('table', { name: 'Items' })
    const rows = within(table).getAllByRole('row').slice(1)

    expect(rows).toHaveLength(3)
    expect(rows[0]).toHaveTextContent('SOFA-01')
    expect(rows[0]).toHaveTextContent('Teak Sofa')
    expect(rows[0]).toHaveTextContent('₹24,999.00 / pcs')
    expect(rows[0]).toHaveTextContent('8 pcs')
    expect(rows[1]).toHaveTextContent('0 pcs')
    expect(rows[1]).toHaveTextContent('Out of stock')
    expect(rows[2]).toHaveTextContent('Service')
    expect(rows[2]).toHaveTextContent('Inactive')
    expect(within(rows[0]!).getByRole('link', { name: 'Teak Sofa' })).toHaveAttribute('href', `/items/${sofa.id}`)
  })

  it('becomes one labelled card per item on a phone, so the price and the stock are never hidden off to the side', async () => {
    server()
    renderApp(['/items'])
    const table = await screen.findByRole('table', { name: 'Items' })

    // The phone layout (see index.css) turns every row of a "card-table" into a card using each cell's data-label.
    expect(table).toHaveClass('card-table')
    const cells = within(table).getAllByRole('cell')
    expect(cells.length).toBeGreaterThan(0)
    for (const cell of cells) {
      expect(cell).toHaveAttribute('data-label')
    }
    const labels = new Set(cells.map((cell) => cell.getAttribute('data-label')))
    expect(labels).toContain('Selling price')
    expect(labels).toContain('In stock')
  })

  it('shows the cost price column to an Admin only', async () => {
    server()
    renderApp(['/items'])
    const table = await screen.findByRole('table', { name: 'Items' })

    expect(within(table).getByRole('columnheader', { name: 'Cost price' })).toBeInTheDocument()
    expect(table).toHaveTextContent('₹12,000.00')
  })

  it('hides the cost price column from Staff (and the server sends no cost price to them anyway)', async () => {
    server({ [ITEMS]: () => jsonResponse(200, paged([itemRow({ costPrice: null })])) }, staffUser)
    renderApp(['/items'])
    const table = await screen.findByRole('table', { name: 'Items' })

    expect(within(table).queryByRole('columnheader', { name: 'Cost price' })).not.toBeInTheDocument()
    expect(screen.getByRole('link', { name: '+ New item' })).toBeInTheDocument()
  })

  it('asks the server for active items by name first, in pages of 20', async () => {
    const api = server()
    renderApp(['/items'])
    await screen.findByRole('table', { name: 'Items' })

    const query = queryOf(api.lastCall(ITEMS))
    expect(query.get('status')).toBe('Active')
    expect(query.get('stock')).toBe('All')
    expect(query.get('sortBy')).toBe('Name')
    expect(query.get('sortDirection')).toBe('Asc')
    expect(query.get('page')).toBe('1')
    expect(query.get('pageSize')).toBe('20')
    expect(query.has('search')).toBe(false)
    expect(query.has('categoryId')).toBe(false)
  })

  it('searches after a short pause, keeps the words in the address and starts on page 1', async () => {
    const api = server()
    const user = renderApp(['/items?page=3'])
    await screen.findByRole('table', { name: 'Items' })

    await user.type(screen.getByLabelText('Search items'), 'sofa')

    await waitFor(() => expect(queryOf(api.lastCall(ITEMS)).get('search')).toBe('sofa'))
    expect(queryOf(api.lastCall(ITEMS)).get('page')).toBe('1')
    expect(currentPath()).toContain('search=sofa')
    expect(currentPath()).not.toContain('page=')
  })

  it('filters by category, status and stock, and sorts, through the server', async () => {
    const api = server()
    const user = renderApp(['/items'])
    await screen.findByRole('table', { name: 'Items' })

    await chooseOption(user, screen.getByLabelText('Category'), CATEGORY_ID)
    await chooseOption(user, screen.getByLabelText('Show'), 'All')
    await chooseOption(user, screen.getByLabelText('Stock'), 'OutOfStock')
    await chooseOption(user, screen.getByLabelText('Sort by'), 'price-high')

    await waitFor(() => {
      const query = queryOf(api.lastCall(ITEMS))
      expect(query.get('categoryId')).toBe(CATEGORY_ID)
      expect(query.get('status')).toBe('All')
      expect(query.get('stock')).toBe('OutOfStock')
      expect(query.get('sortBy')).toBe('Price')
      expect(query.get('sortDirection')).toBe('Desc')
    })
  })

  it('offers inactive categories in the filter, marked as inactive', async () => {
    server()
    const user = renderApp(['/items'])
    await screen.findByRole('table', { name: 'Items' })

    await user.click(screen.getByLabelText('Category'))
    const list = screen.getByRole('listbox', { name: 'Category' })
    expect(await within(list).findByRole('option', { name: 'Old range (inactive)' })).toBeInTheDocument()
  })

  it('ignores nonsense in the address instead of sending it to the server', async () => {
    const api = server()
    renderApp(['/items?sort=constructor&status=Deleted&stock=none&page=-4'])
    await screen.findByRole('table', { name: 'Items' })

    const query = queryOf(api.lastCall(ITEMS))
    expect(query.get('sortBy')).toBe('Name')
    expect(query.get('status')).toBe('Active')
    expect(query.get('stock')).toBe('All')
    expect(query.get('page')).toBe('1')
  })

  it('moves between pages and keeps the page in the address', async () => {
    const api = server({
      [ITEMS]: (call) => {
        const page = Number(queryOf(call).get('page'))
        return jsonResponse(200, paged([sofa], { page, totalCount: 45, totalPages: 3 }))
      },
    })
    const user = renderApp(['/items'])
    await screen.findByRole('table', { name: 'Items' })
    expect(screen.getByText('Showing 1-1 of 45')).toBeInTheDocument()

    await user.click(screen.getByRole('button', { name: 'Next' }))

    await waitFor(() => expect(queryOf(api.lastCall(ITEMS)).get('page')).toBe('2'))
    expect(currentPath()).toContain('page=2')
    expect(await screen.findByText('Page 2 of 3')).toBeInTheDocument()
  })

  it('says there are no items yet and offers to add the first one', async () => {
    server({ [ITEMS]: () => jsonResponse(200, paged([])) })
    renderApp(['/items'])

    expect(await screen.findByRole('heading', { name: 'No items yet' })).toBeInTheDocument()
    expect(screen.getAllByRole('link', { name: '+ New item' }).length).toBeGreaterThan(0)
  })

  it('says nothing matches a filter and clears it', async () => {
    server({ [ITEMS]: (call) => jsonResponse(200, paged(queryOf(call).get('stock') === 'OutOfStock' ? [] : [sofa])) })
    const user = renderApp(['/items?stock=OutOfStock'])

    expect(await screen.findByRole('heading', { name: 'No items match' })).toBeInTheDocument()
    await user.click(screen.getByRole('button', { name: 'Clear search and filters' }))

    expect(await screen.findByRole('table', { name: 'Items' })).toBeInTheDocument()
    expect(currentPath()).toBe('/items')
  })

  it('explains a load failure and loads again on "Try again"', async () => {
    let down = true
    server({ [ITEMS]: () => (down ? problem(500, 'Server error') : jsonResponse(200, paged([sofa]))) })
    const user = renderApp(['/items'])

    expect(await screen.findByRole('alert')).toHaveTextContent('Could not load items.')

    down = false
    await user.click(screen.getByRole('button', { name: 'Try again' }))

    expect(await screen.findByRole('table', { name: 'Items' })).toBeInTheDocument()
  })

  it('links to the new-item form and to the categories', async () => {
    server()
    renderApp(['/items'])
    await findHeading('Items & stock')

    expect(screen.getByRole('link', { name: '+ New item' })).toHaveAttribute('href', '/items/new')
    expect(screen.getByRole('link', { name: 'Categories' })).toHaveAttribute('href', '/items/categories')
  })
})
