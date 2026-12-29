import { Link } from 'react-router-dom'
import type { CustomerListItem, OutstandingReportResponse, PagedResult } from '../../api/types'
import { BalanceAmount } from '../../components/BalanceAmount'
import { LoadError, Loading } from '../../components/Feedback'
import { SelectField } from '../../components/FormFields'
import { ListSearch } from '../../components/ListSearch'
import { Pagination } from '../../components/Pagination'
import { useApiData } from '../../hooks/useApiData'
import { readChoice, useListParams } from '../../hooks/useListParams'
import { showing, useCellLabel, useT } from '../../i18n/i18nContext'
import { formatMoney } from '../../lib/money'

const PAGE_SIZE = 20

const SORTS = {
  name: { label: 'Name (A to Z)', sortBy: 'Name', sortDirection: 'Asc' },
  balance: { label: 'Balance: highest first', sortBy: 'Balance', sortDirection: 'Desc' },
  'balance-low': { label: 'Balance: lowest first', sortBy: 'Balance', sortDirection: 'Asc' },
  newest: { label: 'Newest first', sortBy: 'CreatedAt', sortDirection: 'Desc' },
  code: { label: 'Customer code', sortBy: 'Code', sortDirection: 'Asc' },
} as const
type SortKey = keyof typeof SORTS

const STATUS_OPTIONS = [
  { value: 'Active', label: 'Active customers' },
  { value: 'Inactive', label: 'Inactive customers' },
  { value: 'All', label: 'All customers' },
]

function readSort(value: string | null): SortKey {
  return readChoice(value, Object.keys(SORTS) as SortKey[], 'name')
}

function readStatus(value: string | null): string {
  return readChoice(value, STATUS_OPTIONS.map((option) => option.value), 'Active')
}

/**
 * The home page after login: every customer with what was billed, what was received and what is still
 * due (or paid in advance). The search, filter, sort and page are kept in the address, so the Back button
 * from a customer returns to the same list.
 */
export function CustomersPage() {
  const t = useT()
  const cell = useCellLabel()
  const { params, search, searchText, onSearchInput, change, clearAll, page } = useListParams()
  const status = readStatus(params.get('status'))
  const sort = readSort(params.get('sort'))
  const sortRule = SORTS[sort]
  const list = useApiData<PagedResult<CustomerListItem>>(
    `/api/v1/customers?${new URLSearchParams({
      ...(search ? { search } : {}),
      status,
      sortBy: sortRule.sortBy,
      sortDirection: sortRule.sortDirection,
      page: String(page),
      pageSize: String(PAGE_SIZE),
    })}`,
    { keepPreviousData: true },
  )
  // The totals come from the outstanding report, which uses the same ledger rules as the khata. That report
  // searches every field, so with a narrower "Search by" the strip shows the totals of all customers instead.
  const totalsSearch = search
  const totals = useApiData<OutstandingReportResponse>(
    `/api/v1/reports/outstanding?${new URLSearchParams({ type: 'All', ...(totalsSearch ? { search: totalsSearch } : {}), pageSize: '1' })}`,
    { keepPreviousData: true },
  )

  const filtered = search !== '' || status !== 'Active'
  const data = list.data
  const suggestions =
    data && !list.loading && search !== '' && searchText.trim() === search
      ? data.items.slice(0, 5).map((c) => ({ id: c.id, title: c.name, detail: `${c.code} · ${c.phone}`, to: `/customers/${c.id}` }))
      : undefined

  return (
    <section aria-labelledby="customers-heading">
      <div className="page-head">
        <h1 id="customers-heading">{t('Customers / Khata')}</h1>
        <Link to="/customers/new" className="button button-primary button-inline">
          {t('+ New customer')}
        </Link>
      </div>

      {totals.data && (
        <p className="summary-strip" aria-label={t('Balance summary')}>
          <span>
            {totalsSearch ? t('Total due from matching customers:') : t('Total due from customers:')}{' '}
            <strong className="balance-due">{formatMoney(totals.data.summary.totalDue)}</strong>
          </span>
          <span>
            {t('Advance received:')} <strong className="balance-advance">{formatMoney(totals.data.summary.totalAdvance)}</strong>
          </span>
        </p>
      )}

      <form className="toolbar list-toolbar" role="search" onSubmit={(event) => event.preventDefault()}>
        <ListSearch
          id="customer-search"
          label="Search customers"
          placeholder="Name, phone number or customer code"
          value={searchText}
          onChange={onSearchInput}
          suggestions={suggestions}
        />
        <SelectField
          id="customer-status"
          label="Show"
          value={status}
          onChange={(value) => change({ status: value })}
          options={STATUS_OPTIONS}
        />
        <SelectField
          id="customer-sort"
          label="Sort by"
          value={sort}
          onChange={(value) => change({ sort: value })}
          options={(Object.keys(SORTS) as SortKey[]).map((key) => ({ value: key, label: SORTS[key].label }))}
        />
      </form>

      {list.error && <LoadError error={list.error} onRetry={list.reload} what="customers" />}
      {!list.error && !data && <Loading what="customers" />}

      {data && data.totalCount === 0 && (
        <div className="empty-state">
          {filtered ? (
            <>
              <h2>{t('No customers match')}</h2>
              <p>{t('Nothing matches your search or filter.')}</p>
              <button type="button" className="button button-outline" onClick={() => clearAll()}>
                {t('Clear search and filters')}
              </button>
            </>
          ) : (
            <>
              <h2>{t('No customers yet')}</h2>
              <p>{t('Add your first customer to start their khata.')}</p>
              <Link to="/customers/new" className="button button-primary button-inline">
                {t('+ New customer')}
              </Link>
            </>
          )}
        </div>
      )}

      {data && data.totalCount > 0 && (
        <div aria-busy={list.loading}>
          <div className="table-wrap">
            <table className="data-table customers-table">
              <caption className="sr-only">{t('Customers')}</caption>
              <thead>
                <tr>
                  <th scope="col">{t('Code')}</th>
                  <th scope="col">{t('Customer')}</th>
                  <th scope="col">{t('Phone')}</th>
                  <th scope="col" className="num">{t('Total billed')}</th>
                  <th scope="col" className="num">{t('Received')}</th>
                  <th scope="col" className="num">{t('Balance')}</th>
                </tr>
              </thead>
              <tbody>
                {data.items.map((customer) => (
                  <tr key={customer.id}>
                    <td {...cell('Code')}>{customer.code}</td>
                    <td {...cell('Customer')}>
                      <Link to={`/customers/${customer.id}`}>{customer.name}</Link>
                      {!customer.isActive && <span className="tag"> {t('Inactive')}</span>}
                    </td>
                    <td {...cell('Phone')}>{customer.phone}</td>
                    <td {...cell('Total billed')} className="num">{formatMoney(customer.totalCharged)}</td>
                    <td {...cell('Received')} className="num">{formatMoney(customer.totalReceived)}</td>
                    <td {...cell('Balance')} className="num">
                      <BalanceAmount balance={customer.balance} status={customer.balanceStatus} />
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
          <Pagination
            label="Customers pages"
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
