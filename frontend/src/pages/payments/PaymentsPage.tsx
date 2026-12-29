import { Link } from 'react-router-dom'
import type { PagedResult, PaymentListItem } from '../../api/types'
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
import { PAYMENT_MODE_OPTIONS, modeLabel } from '../../lib/paymentModes'
import { isGuid } from '../../lib/requestId'

const PAGE_SIZE = 20

const SORTS = {
  newest: { label: 'Newest first', sortBy: 'PaymentDate', sortDirection: 'Desc' },
  oldest: { label: 'Oldest first', sortBy: 'PaymentDate', sortDirection: 'Asc' },
  'amount-high': { label: 'Amount: highest first', sortBy: 'Amount', sortDirection: 'Desc' },
  'amount-low': { label: 'Amount: lowest first', sortBy: 'Amount', sortDirection: 'Asc' },
  number: { label: 'Receipt number', sortBy: 'ReceiptNumber', sortDirection: 'Desc' },
  customer: { label: 'Customer (A to Z)', sortBy: 'Customer', sortDirection: 'Asc' },
} as const
type SortKey = keyof typeof SORTS

const STATUS_OPTIONS = [
  { value: 'All', label: 'All receipts' },
  { value: 'Active', label: 'Active receipts' },
  { value: 'Reversed', label: 'Reversed receipts' },
]

const MODE_FILTER_OPTIONS = [{ value: '', label: 'Any mode' }, ...PAYMENT_MODE_OPTIONS]

/**
 * Every payment received (each has a receipt number), newest first. A reversed payment stays in the list with a
 * "Reversed" tag: a receipt is never deleted, so the history always adds up.
 */
export function PaymentsPage() {
  const t = useT()
  const cell = useCellLabel()
  const { params, search, searchText, onSearchInput, change, clearAll, page } = useListParams()
  const status = readChoice(params.get('status'), STATUS_OPTIONS.map((o) => o.value), 'All')
  const mode = readChoice(params.get('mode'), PAYMENT_MODE_OPTIONS.map((o) => o.value as string), '')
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
    ...(mode ? { mode } : {}),
    ...(from ? { from } : {}),
    ...(to ? { to } : {}),
    status,
    sortBy: sortRule.sortBy,
    sortDirection: sortRule.sortDirection,
  }
  const list = useApiData<PagedResult<PaymentListItem>>(
    rangeInvalid
      ? null
      : `/api/v1/payments?${new URLSearchParams({
          ...filters,
          page: String(page),
          pageSize: String(PAGE_SIZE),
        })}`,
    { keepPreviousData: true },
  )

  const filtered = search !== '' || status !== 'All' || mode !== '' || from !== '' || to !== ''
  const data = list.data
  const suggestions =
    data && !list.loading && search !== '' && searchText.trim() === search
      ? data.items.slice(0, 5).map((payment) => ({
          id: payment.id,
          title: `${payment.receiptNumber} · ${payment.customerName}`,
          detail: `${formatDate(payment.paymentDate)} · ${formatMoney(payment.amount)} · ${t(modeLabel(payment.mode))}${payment.status === 'Reversed' ? ` · ${t('Reversed')}` : ''}`,
          to: `/payments/${payment.id}`,
        }))
      : undefined

  return (
    <section aria-labelledby="payments-heading">
      <div className="page-head">
        <h1 id="payments-heading">{t('Receipts')}</h1>
        <Link to="/payments/new" className="button button-primary button-inline">
          {t('+ New receipt')}
        </Link>
      </div>

      {customerId && <CustomerFilterNote customerId={customerId} what="receipts" onShowAll={() => change({ customerId: '' })} />}

      <form className="toolbar list-toolbar" role="search" onSubmit={(event) => event.preventDefault()}>
        <ListSearch
          id="payment-search"
          label="Search receipts"
          placeholder="Receipt number, reference, or the customer's name, phone or code"
          value={searchText}
          onChange={onSearchInput}
          suggestions={suggestions}
        />
        <SelectField id="payment-status" label="Show" value={status} onChange={(value) => change({ status: value })} options={STATUS_OPTIONS} />
        <SelectField id="payment-mode" label="Payment mode" value={mode} onChange={(value) => change({ mode: value })} options={MODE_FILTER_OPTIONS} />
        <DateRangeFields idPrefix="payment" what="Payment date" from={from} to={to} onFrom={(value) => change({ from: value })} onTo={(value) => change({ to: value })} />
        <SelectField
          id="payment-sort"
          label="Sort by"
          value={sort}
          onChange={(value) => change({ sort: value })}
          options={(Object.keys(SORTS) as SortKey[]).map((key) => ({ value: key, label: SORTS[key].label }))}
        />
      </form>

      {rangeInvalid && <RangeProblem />}
      {list.error && <LoadError error={list.error} onRetry={list.reload} what="receipts" />}
      {!rangeInvalid && !list.error && !data && <Loading what="receipts" />}

      {data && !rangeInvalid && data.totalCount === 0 && (
        <div className="empty-state">
          {filtered ? (
            <>
              <h2>{t('No receipts match')}</h2>
              <p>{t('Nothing matches your search or filter.')}</p>
              <button type="button" className="button button-outline" onClick={() => clearAll(['customerId'])}>
                {t('Clear search and filters')}
              </button>
            </>
          ) : (
            <>
              <h2>{t('No receipts yet')}</h2>
              <p>{t('Record the first payment: choose the customer, then enter the amount.')}</p>
              <Link to="/payments/new" className="button button-primary button-inline">
                {t('Record the first payment')}
              </Link>
            </>
          )}
        </div>
      )}

      {data && !rangeInvalid && data.totalCount > 0 && (
        <div aria-busy={list.loading}>
          <div className="table-wrap">
            <table className="data-table card-table payments-table">
              <caption className="sr-only">{t('Receipts')}</caption>
              <thead>
                <tr>
                  <th scope="col">{t('Receipt')}</th>
                  <th scope="col">{t('Date')}</th>
                  <th scope="col">{t('Customer')}</th>
                  <th scope="col">{t('Paid by')}</th>
                  <th scope="col" className="num">{t('Amount')}</th>
                </tr>
              </thead>
              <tbody>
                {data.items.map((payment) => (
                  <tr key={payment.id}>
                    <td {...cell('Receipt')}>
                      <Link to={`/payments/${payment.id}`}>{payment.receiptNumber}</Link>
                      {payment.status === 'Reversed' && <span className="tag tag-warning"> {t('Reversed')}</span>}
                    </td>
                    <td {...cell('Date')}>{formatDate(payment.paymentDate)}</td>
                    <td {...cell('Customer')}>
                      <Link to={`/customers/${payment.customerId}`}>{payment.customerName}</Link> <span className="muted small">{payment.customerCode}</span>
                    </td>
                    <td {...cell('Paid by')}>
                      {t(modeLabel(payment.mode))}
                      {payment.referenceNumber && <span className="muted small"> · {payment.referenceNumber}</span>}
                    </td>
                    <td {...cell('Amount')} className="num">{formatMoney(payment.amount)}</td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
          <Pagination
            label="Receipts pages"
            page={data.page}
            totalPages={data.totalPages}
            onPage={(next) => change({ page: String(next) }, true)}
            summary={showing(t, data)}
          />
          <ExportButtons base="/api/v1/payments/export" query={new URLSearchParams(filters).toString()} adminOnly fileStem="receipts" />
        </div>
      )}
    </section>
  )
}
