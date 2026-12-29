import { Link } from 'react-router-dom'
import type { ItemCategory, ItemListItem, PagedResult } from '../../api/types'
import { useIsAdmin } from '../../auth/useAuth'
import { LoadError, Loading } from '../../components/Feedback'
import { SelectField } from '../../components/FormFields'
import { ListSearch } from '../../components/ListSearch'
import { Pagination } from '../../components/Pagination'
import { useApiData } from '../../hooks/useApiData'
import { readChoice, useListParams } from '../../hooks/useListParams'
import { showing, useCellLabel, useT } from '../../i18n/i18nContext'
import { formatMoney, formatQuantity } from '../../lib/money'

const PAGE_SIZE = 20

const SORTS = {
  name: { label: 'Name (A to Z)', sortBy: 'Name', sortDirection: 'Asc' },
  code: { label: 'Item code', sortBy: 'Code', sortDirection: 'Asc' },
  'price-high': { label: 'Price: highest first', sortBy: 'Price', sortDirection: 'Desc' },
  'price-low': { label: 'Price: lowest first', sortBy: 'Price', sortDirection: 'Asc' },
  'stock-low': { label: 'Stock: lowest first', sortBy: 'Stock', sortDirection: 'Asc' },
  'stock-high': { label: 'Stock: highest first', sortBy: 'Stock', sortDirection: 'Desc' },
  newest: { label: 'Newest first', sortBy: 'CreatedAt', sortDirection: 'Desc' },
} as const
type SortKey = keyof typeof SORTS

const STATUS_OPTIONS = [
  { value: 'Active', label: 'Active items' },
  { value: 'Inactive', label: 'Inactive items' },
  { value: 'All', label: 'All items' },
]

const STOCK_OPTIONS = [
  { value: 'All', label: 'Any stock' },
  { value: 'InStock', label: 'In stock' },
  { value: 'OutOfStock', label: 'Out of stock' },
]

/**
 * The item catalogue with the stock on hand. Search, filters, sort and page live in the address, so Back
 * returns to the same list. Staff and Admin see the same list; only the cost price column is Admin-only
 * (the server sends no cost price to Staff at all).
 */
export function ItemsPage() {
  const isAdmin = useIsAdmin()
  const t = useT()
  const cell = useCellLabel()
  const { params, search, searchText, onSearchInput, change, clearAll, page } = useListParams()
  const status = readChoice(params.get('status'), STATUS_OPTIONS.map((o) => o.value), 'Active')
  const stock = readChoice(params.get('stock'), STOCK_OPTIONS.map((o) => o.value), 'All')
  const sort = readChoice(params.get('sort'), Object.keys(SORTS) as SortKey[], 'name')
  const categoryId = params.get('categoryId') ?? ''
  const sortRule = SORTS[sort]

  const categories = useApiData<ItemCategory[]>('/api/v1/item-categories?status=All')
  const list = useApiData<PagedResult<ItemListItem>>(
    `/api/v1/items?${new URLSearchParams({
      ...(search ? { search } : {}),
      ...(categoryId ? { categoryId } : {}),
      status,
      stock,
      sortBy: sortRule.sortBy,
      sortDirection: sortRule.sortDirection,
      page: String(page),
      pageSize: String(PAGE_SIZE),
    })}`,
    { keepPreviousData: true },
  )

  const filtered = search !== '' || categoryId !== '' || status !== 'Active' || stock !== 'All'
  const data = list.data
  const suggestions =
    data && !list.loading && search !== '' && searchText.trim() === search
      ? data.items.slice(0, 5).map((item) => ({
          id: item.id,
          title: item.name,
          detail: `${item.code} · ${formatMoney(item.sellingPrice)}${item.tracksStock ? ` · ${t('Stock: {stock} {unit}', { stock: formatQuantity(item.currentStock), unit: item.unit })}` : ''}`,
          to: `/items/${item.id}`,
        }))
      : undefined

  return (
    <section aria-labelledby="items-heading">
      <div className="page-head">
        <h1 id="items-heading">{t('Items & stock')}</h1>
        <div className="button-row">
          <Link to="/items/categories" className="button button-outline button-inline">
            {t('Categories')}
          </Link>
          <Link to="/items/new" className="button button-primary button-inline">
            {t('+ New item')}
          </Link>
        </div>
      </div>

      <form className="toolbar list-toolbar" role="search" onSubmit={(event) => event.preventDefault()}>
        <ListSearch
          id="item-search"
          label="Search items"
          placeholder="Item name or code"
          value={searchText}
          onChange={onSearchInput}
          suggestions={suggestions}
        />
        <SelectField
          id="item-category"
          label="Category"
          value={categoryId}
          onChange={(value) => change({ categoryId: value })}
          options={[
            { value: '', label: 'All categories' },
            ...(categories.data ?? []).map((category) => ({ value: category.id, label: category.isActive ? category.name : t('{name} (inactive)', { name: category.name }) })),
          ]}
        />
        <SelectField id="item-status" label="Show" value={status} onChange={(value) => change({ status: value })} options={STATUS_OPTIONS} />
        <SelectField id="item-stock" label="Stock" value={stock} onChange={(value) => change({ stock: value })} options={STOCK_OPTIONS} />
        <SelectField
          id="item-sort"
          label="Sort by"
          value={sort}
          onChange={(value) => change({ sort: value })}
          options={(Object.keys(SORTS) as SortKey[]).map((key) => ({ value: key, label: SORTS[key].label }))}
        />
      </form>

      {list.error && <LoadError error={list.error} onRetry={list.reload} what="items" />}
      {!list.error && !data && <Loading what="items" />}

      {data && data.totalCount === 0 && (
        <div className="empty-state">
          {filtered ? (
            <>
              <h2>{t('No items match')}</h2>
              <p>{t('Nothing matches your search or filter.')}</p>
              <button type="button" className="button button-outline" onClick={() => clearAll()}>
                {t('Clear search and filters')}
              </button>
            </>
          ) : (
            <>
              <h2>{t('No items yet')}</h2>
              <p>{t('Add the things you sell, with their price and opening stock, before making invoices.')}</p>
              <Link to="/items/new" className="button button-primary button-inline">
                {t('+ New item')}
              </Link>
            </>
          )}
        </div>
      )}

      {data && data.totalCount > 0 && (
        <div aria-busy={list.loading}>
          <div className="table-wrap">
            <table className="data-table card-table items-table">
              <caption className="sr-only">{t('Items')}</caption>
              <thead>
                <tr>
                  <th scope="col">{t('Code')}</th>
                  <th scope="col">{t('Item')}</th>
                  <th scope="col">{t('Category')}</th>
                  <th scope="col" className="num">{t('Selling price')}</th>
                  {isAdmin && <th scope="col" className="num">{t('Cost price')}</th>}
                  <th scope="col" className="num">{t('In stock')}</th>
                </tr>
              </thead>
              <tbody>
                {data.items.map((item) => (
                  <tr key={item.id}>
                    <td {...cell('Code')}>{item.code}</td>
                    <td {...cell('Item')}>
                      <div className="cell-value">
                        <Link to={`/items/${item.id}`}>{item.name}</Link>
                        {!item.isActive && <span className="tag"> {t('Inactive')}</span>}
                      </div>
                    </td>
                    <td {...cell('Category')}>{item.categoryName ?? ''}</td>
                    <td {...cell('Selling price')} className="num">
                      <div className="cell-value">
                        {formatMoney(item.sellingPrice)} <span className="muted small">/ {item.unit}</span>
                      </div>
                    </td>
                    {isAdmin && (
                      <td {...cell('Cost price')} className="num">
                        {item.costPrice === null ? '' : formatMoney(item.costPrice)}
                      </td>
                    )}
                    <td {...cell('In stock')} className="num">
                      <div className="cell-value">
                        {item.tracksStock ? (
                          <>
                            {formatQuantity(item.currentStock)} {item.unit}
                            {item.currentStock <= 0 && <span className="tag tag-warning"> {t('Out of stock')}</span>}
                          </>
                        ) : (
                          <span className="muted">{t('Service')}</span>
                        )}
                      </div>
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
          <Pagination
            label="Items pages"
            page={data.page}
            totalPages={data.totalPages}
            onPage={(next) => change({ page: String(next) }, true)}
            summary={showing(t, data)}
          />
        </div>
      )}
    </section>
  )
}
