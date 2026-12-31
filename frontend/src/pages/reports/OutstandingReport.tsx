import { useState } from 'react'
import { Link } from 'react-router-dom'
import type { OutstandingReportResponse } from '../../api/types'
import { BalanceAmount } from '../../components/BalanceAmount'
import { CsvDownload } from '../../components/CsvDownload'
import { ExportButtons } from '../../components/ExportButtons'
import { LoadError, Loading } from '../../components/Feedback'
import { ListSearch } from '../../components/ListSearch'
import { SelectField, TextField } from '../../components/FormFields'
import { Pagination } from '../../components/Pagination'
import { useApiData } from '../../hooks/useApiData'
import { showing, useCellLabel, useT } from '../../i18n/i18nContext'
import { useDebouncedValue } from '../../hooks/useDebouncedValue'
import { readChoice, useListParams } from '../../hooks/useListParams'
import { formatDate } from '../../lib/dates'
import { formatMoney, parseDecimal } from '../../lib/money'

const PAGE_SIZE = 25

const TYPE_OPTIONS = [
  { value: 'Due', label: 'Customers who owe us' },
  { value: 'Advance', label: 'Customers who paid in advance' },
  { value: 'All', label: 'Both' },
]

const SORTS = {
  balance: { label: 'Balance: highest first', sortBy: 'Balance', sortDirection: 'Desc' },
  'balance-low': { label: 'Balance: lowest first', sortBy: 'Balance', sortDirection: 'Asc' },
  name: { label: 'Name (A to Z)', sortBy: 'Name', sortDirection: 'Asc' },
  code: { label: 'Customer code', sortBy: 'Code', sortDirection: 'Asc' },
  'oldest-payment': { label: 'Longest since a payment', sortBy: 'LastPayment', sortDirection: 'Asc' },
} as const
type SortKey = keyof typeof SORTS

/**
 * Who owes money (or has paid in advance), biggest first. The figures are the customers' real khata balances,
 * worked out by the server. The summary counts every matching customer, not just this page.
 */
export function OutstandingReport() {
  const t = useT()
  const cell = useCellLabel()
  const { params, search, searchText, onSearchInput, change, page } = useListParams()
  const type = readChoice(params.get('type'), TYPE_OPTIONS.map((o) => o.value), 'Due')
  const sort = readChoice(params.get('sort'), Object.keys(SORTS) as SortKey[], 'balance')
  const sortRule = SORTS[sort]

  // The minimum amount is typed; the report follows after a short pause, and only for a valid amount.
  const [minText, setMinText] = useState('')
  const settledMinText = useDebouncedValue(minText, 400)
  const minValid = minText.trim() === '' || parseDecimal(minText, 2) !== null
  const minAmount = settledMinText.trim() !== '' && parseDecimal(settledMinText, 2) !== null ? settledMinText.trim() : ''

  const filters = {
    type,
    ...(search ? { search } : {}),
    ...(minAmount ? { minAmount } : {}),
    sortBy: sortRule.sortBy,
    sortDirection: sortRule.sortDirection,
  }
  const { data, error, loading, reload } = useApiData<OutstandingReportResponse>(
    `/api/v1/reports/outstanding?${new URLSearchParams({ ...filters, page: String(page), pageSize: String(PAGE_SIZE) })}`,
    { keepPreviousData: true },
  )

  function changeMinimum(text: string) {
    setMinText(text)
    if (params.has('page')) {
      change({}) // a different filter starts again on page 1
    }
  }

  const summary = data?.summary
  // The first matches of the report itself, shown under the search box (no extra request).
  const suggestions =
    data && !loading && search !== '' && searchText.trim() === search
      ? data.customers.items.slice(0, 5).map((c) => ({ id: c.customerId, title: c.name, detail: `${c.code} · ${c.phone}`, to: `/customers/${c.customerId}` }))
      : undefined

  return (
    <section aria-labelledby="outstanding-heading">
      <h2 id="outstanding-heading">{t('Who owes (outstanding)')}</h2>

      <form className="toolbar list-toolbar" role="search" onSubmit={(event) => event.preventDefault()}>
        <ListSearch
          id="outstanding-search"
          label="Search customers"
          placeholder="Name, phone number or customer code"
          value={searchText}
          onChange={onSearchInput}
          suggestions={suggestions}
        />
        <SelectField id="outstanding-type" label="Show" value={type} onChange={(value) => change({ type: value })} options={TYPE_OPTIONS} />
        <TextField
          id="outstanding-min"
          label="Balance of at least (₹)"
          inputMode="decimal"
          autoComplete="off"
          value={minText}
          onChange={changeMinimum}
          error={minValid ? undefined : 'Enter an amount like 5000 or 5000.50.'}
        />
        <SelectField
          id="outstanding-sort"
          label="Sort by"
          value={sort}
          onChange={(value) => change({ sort: value })}
          options={(Object.keys(SORTS) as SortKey[]).map((key) => ({ value: key, label: SORTS[key].label }))}
        />
      </form>

      {error && <LoadError error={error} onRetry={reload} what="the report" />}
      {!error && !data && <Loading what="the report" />}

      {summary && (
        <dl className="balance-summary" aria-label={t('Outstanding summary')}>
          <div>
            <dt>{t('Customers in this report')}</dt>
            <dd>{summary.customerCount}</dd>
          </div>
          <div>
            <dt>{t('Total due from customers')}</dt>
            <dd className="balance-due">{formatMoney(summary.totalDue)}</dd>
          </div>
          <div>
            <dt>{t('Advance held for customers')}</dt>
            <dd className="balance-advance">{formatMoney(summary.totalAdvance)}</dd>
          </div>
          <div>
            <dt>{t('Net (due minus advance)')}</dt>
            <dd>{formatMoney(summary.netBalance)}</dd>
          </div>
        </dl>
      )}

      {data && data.customers.totalCount === 0 && (
        <div className="empty-state">
          <p>{t('No customers match this report.')}</p>
        </div>
      )}

      {data && data.customers.totalCount > 0 && (
        <div aria-busy={loading}>
          <div className="table-wrap">
            <table className="data-table card-table outstanding-table">
              <caption className="sr-only">{t('Customers and their balances')}</caption>
              <thead>
                <tr>
                  <th scope="col">{t('Customer')}</th>
                  <th scope="col">{t('Phone')}</th>
                  <th scope="col" className="num">{t('Balance')}</th>
                  <th scope="col">{t('Last sale')}</th>
                  <th scope="col">{t('Last payment')}</th>
                </tr>
              </thead>
              <tbody>
                {data.customers.items.map((row) => (
                  <tr key={row.customerId}>
                    <td {...cell('Customer')}>
                      <Link to={`/customers/${row.customerId}`}>{row.name}</Link> <span className="muted small">{row.code}</span>
                      {!row.isActive && <span className="tag"> {t('Inactive')}</span>}
                    </td>
                    <td {...cell('Phone')}>{row.phone}</td>
                    <td {...cell('Balance')} className="num">
                      <BalanceAmount balance={row.balance} status={row.status} />
                    </td>
                    <td {...cell('Last sale')}>{row.lastSaleDate ? formatDate(row.lastSaleDate) : '—'}</td>
                    <td {...cell('Last payment')}>{row.lastPaymentDate ? formatDate(row.lastPaymentDate) : t('No payment yet')}</td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
          <Pagination
            label="Outstanding report pages"
            page={data.customers.page}
            totalPages={data.customers.totalPages}
            onPage={(next) => change({ page: String(next) }, true)}
            summary={showing(t, data.customers)}
          />
        </div>
      )}

      <ExportButtons base="/api/v1/reports/outstanding" query={new URLSearchParams(filters).toString()} adminOnly fileStem="outstanding-report" />
      <CsvDownload path={`/api/v1/reports/outstanding.csv?${new URLSearchParams(filters)}`} label="Download CSV (all matching customers)" />
    </section>
  )
}
