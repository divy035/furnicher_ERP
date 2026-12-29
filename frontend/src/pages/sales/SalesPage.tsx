import { Link } from 'react-router-dom'
import type { PagedResult, SaleListItem } from '../../api/types'
import { CustomerFilterNote } from '../../components/CustomerFilterNote'
import { DateRangeFields, RangeProblem } from '../../components/DateRange'
import { ExportButtons } from '../../components/ExportButtons'
import { LoadError, Loading } from '../../components/Feedback'
import { SelectField } from '../../components/FormFields'
import { ListSearch } from '../../components/ListSearch'
import { Pagination } from '../../components/Pagination'
import { useApiData } from '../../hooks/useApiData'
import { readChoice, readDate, useListParams } from '../../hooks/useListParams'
import { showing, useCellLabel, useT } from '../../i18n/i18nContext'
import { formatDate, isRangeInvalid } from '../../lib/dates'
import { formatMoney } from '../../lib/money'
import { isGuid } from '../../lib/requestId'

const PAGE_SIZE = 20

const SORTS = {
  newest: { label: 'Newest first', sortBy: 'InvoiceDate', sortDirection: 'Desc' },
  oldest: { label: 'Oldest first', sortBy: 'InvoiceDate', sortDirection: 'Asc' },
  'total-high': { label: 'Total: highest first', sortBy: 'Total', sortDirection: 'Desc' },
  'total-low': { label: 'Total: lowest first', sortBy: 'Total', sortDirection: 'Asc' },
  number: { label: 'Invoice number', sortBy: 'InvoiceNumber', sortDirection: 'Desc' },
  customer: { label: 'Customer (A to Z)', sortBy: 'Customer', sortDirection: 'Asc' },
} as const
type SortKey = keyof typeof SORTS

const STATUS_OPTIONS = [
  { value: 'All', label: 'All invoices' },
  { value: 'Active', label: 'Active invoices' },
  { value: 'Cancelled', label: 'Cancelled invoices' },
]

/**
 * Every invoice, newest first. Cancelled invoices stay in the list (with a "Cancelled" tag): an invoice is never
 * deleted, so the history always adds up. Opened from a customer's page, it lists only that customer's invoices.
 */
export function SalesPage() {
  const t = useT()
  const cell = useCellLabel()
  const { params, search, searchText, onSearchInput, change, clearAll, page } = useListParams()
  const status = readChoice(params.get('status'), STATUS_OPTIONS.map((o) => o.value), 'All')
  const sort = readChoice(params.get('sort'), Object.keys(SORTS) as SortKey[], 'newest')
  const from = readDate(params.get('from'))
  const to = readDate(params.get('to'))
  const customerParam = params.get('customerId') ?? ''
  const customerId = isGuid(customerParam) ? customerParam : ''
  const sortRule = SORTS[sort]
  const rangeInvalid = isRangeInvalid(from, to)

  /** The screen's filters; the Excel/PDF download uses the same ones (without paging). */
  const filters: Record<string, string> = {
    ...(search ? { search } : {}),
    ...(customerId ? { customerId } : {}),
    ...(from ? { from } : {}),
    ...(to ? { to } : {}),
    status,
    sortBy: sortRule.sortBy,
    sortDirection: sortRule.sortDirection,
  }
  const list = useApiData<PagedResult<SaleListItem>>(
    rangeInvalid
      ? null
      : `/api/v1/sales?${new URLSearchParams({
          ...filters,
          page: String(page),
          pageSize: String(PAGE_SIZE),
        })}`,
    { keepPreviousData: true },
  )

  const filtered = search !== '' || status !== 'All' || from !== '' || to !== ''
  const data = list.data
  const suggestions =
    data && !list.loading && search !== '' && searchText.trim() === search
      ? data.items.slice(0, 5).map((sale) => ({
          id: sale.id,
          title: `${sale.invoiceNumber} · ${sale.customerName}`,
          detail: `${formatDate(sale.invoiceDate)} · ${formatMoney(sale.grandTotal)}${sale.status === 'Cancelled' ? ` · ${t('Cancelled')}` : ''}`,
          to: `/sales/${sale.id}`,
        }))
      : undefined

  return (
    <section aria-labelledby="sales-heading">
      <div className="page-head">
        <h1 id="sales-heading">{t('Invoices')}</h1>
        <Link to="/sales/new" className="button button-primary button-inline">
          {t('+ New invoice')}
        </Link>
      </div>

      {customerId && <CustomerFilterNote customerId={customerId} what="invoices" onShowAll={() => change({ customerId: '' })} />}

      <form className="toolbar list-toolbar" role="search" onSubmit={(event) => event.preventDefault()}>
        <ListSearch
          id="sale-search"
          label="Search invoices"
          placeholder="Invoice number, or the customer's name, phone or code"
          value={searchText}
          onChange={onSearchInput}
          suggestions={suggestions}
        />
        <SelectField id="sale-status" label="Show" value={status} onChange={(value) => change({ status: value })} options={STATUS_OPTIONS} />
        <DateRangeFields idPrefix="sale" what="Invoice date" from={from} to={to} onFrom={(value) => change({ from: value })} onTo={(value) => change({ to: value })} />
        <SelectField
          id="sale-sort"
          label="Sort by"
          value={sort}
          onChange={(value) => change({ sort: value })}
          options={(Object.keys(SORTS) as SortKey[]).map((key) => ({ value: key, label: SORTS[key].label }))}
        />
      </form>

      {rangeInvalid && <RangeProblem />}
      {list.error && <LoadError error={list.error} onRetry={list.reload} what="invoices" />}
      {!rangeInvalid && !list.error && !data && <Loading what="invoices" />}

      {data && !rangeInvalid && data.totalCount === 0 && (
        <div className="empty-state">
          {filtered ? (
            <>
              <h2>{t('No invoices match')}</h2>
              <p>{t('Nothing matches your search or filter.')}</p>
              <button type="button" className="button button-outline" onClick={() => clearAll(['customerId'])}>
                {t('Clear search and filters')}
              </button>
            </>
          ) : (
            <>
              <h2>{t('No invoices yet')}</h2>
              <p>{t('Make the first invoice: choose the customer, then add the items.')}</p>
              <Link to="/sales/new" className="button button-primary button-inline">
                {t('Make the first invoice')}
              </Link>
            </>
          )}
        </div>
      )}

      {data && !rangeInvalid && data.totalCount > 0 && (
        <div aria-busy={list.loading}>
          <div className="table-wrap">
            <table className="data-table card-table sales-table">
              <caption className="sr-only">{t('Invoices')}</caption>
              <thead>
                <tr>
                  <th scope="col">{t('Invoice')}</th>
                  <th scope="col">{t('Date')}</th>
                  <th scope="col">{t('Customer')}</th>
                  <th scope="col" className="num">{t('Items')}</th>
                  <th scope="col" className="num">{t('Total')}</th>
                </tr>
              </thead>
              <tbody>
                {data.items.map((sale) => (
                  <tr key={sale.id}>
                    <td {...cell('Invoice')}>
                      <Link to={`/sales/${sale.id}`}>{sale.invoiceNumber}</Link>
                      {sale.status === 'Cancelled' && <span className="tag tag-warning"> {t('Cancelled')}</span>}
                    </td>
                    <td {...cell('Date')}>{formatDate(sale.invoiceDate)}</td>
                    <td {...cell('Customer')}>
                      <Link to={`/customers/${sale.customerId}`}>{sale.customerName}</Link> <span className="muted small">{sale.customerCode}</span>
                    </td>
                    <td {...cell('Items')} className="num">{sale.lineCount}</td>
                    <td {...cell('Total')} className="num">{formatMoney(sale.grandTotal)}</td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
          <Pagination
            label="Invoices pages"
            page={data.page}
            totalPages={data.totalPages}
            onPage={(next) => change({ page: String(next) }, true)}
            summary={showing(t, data)}
          />
          <ExportButtons base="/api/v1/sales/export" query={new URLSearchParams(filters).toString()} adminOnly fileStem="invoices" />
        </div>
      )}
    </section>
  )
}
