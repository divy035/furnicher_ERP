import type { SalesReportResponse } from '../../api/types'
import { CsvDownload } from '../../components/CsvDownload'
import { CustomerFilterNote } from '../../components/CustomerFilterNote'
import { DateRangeFields, RangeProblem } from '../../components/DateRange'
import { LoadError, Loading } from '../../components/Feedback'
import { SelectField } from '../../components/FormFields'
import { useApiData } from '../../hooks/useApiData'
import { readChoice, readDate, useListParams } from '../../hooks/useListParams'
import { formatDate, isRangeInvalid } from '../../lib/dates'
import { formatMoney } from '../../lib/money'
import { isGuid } from '../../lib/requestId'

const GROUP_OPTIONS = [
  { value: 'Day', label: 'Day by day' },
  { value: 'Month', label: 'Month by month' },
]

/**
 * Sales per day or month. Only active invoices are counted; cancelled ones are shown separately so they are
 * never mistaken for sales. With no dates chosen, the server uses the 1st of this month until today.
 */
export function SalesReport() {
  const { params, change } = useListParams()
  const from = readDate(params.get('from'))
  const to = readDate(params.get('to'))
  const groupBy = readChoice(params.get('groupBy'), GROUP_OPTIONS.map((o) => o.value), 'Day')
  const customerParam = params.get('customerId') ?? ''
  const customerId = isGuid(customerParam) ? customerParam : ''
  const rangeInvalid = isRangeInvalid(from, to)

  const filters = { groupBy, ...(from ? { from } : {}), ...(to ? { to } : {}), ...(customerId ? { customerId } : {}) }
  const { data, error, loading, reload } = useApiData<SalesReportResponse>(
    rangeInvalid ? null : `/api/v1/reports/sales?${new URLSearchParams(filters)}`,
    { keepPreviousData: true },
  )

  return (
    <section aria-labelledby="sales-report-heading">
      <h2 id="sales-report-heading">Sales report</h2>

      {customerId && <CustomerFilterNote customerId={customerId} what="sales" onShowAll={() => change({ customerId: '' })} />}

      <form className="toolbar" onSubmit={(event) => event.preventDefault()} aria-label="Sales report filters">
        <DateRangeFields idPrefix="sales-report" what="Invoice date" from={from} to={to} onFrom={(value) => change({ from: value })} onTo={(value) => change({ to: value })} />
        <SelectField id="sales-report-group" label="Group by" value={groupBy} onChange={(value) => change({ groupBy: value })} options={GROUP_OPTIONS} />
      </form>
      {from === '' && to === '' && <p className="muted small">No dates chosen: showing this month so far.</p>}

      {rangeInvalid && <RangeProblem />}
      {error && <LoadError error={error} onRetry={reload} what="the report" />}
      {!rangeInvalid && !error && !data && <Loading what="the report" />}

      {data && !rangeInvalid && (
        <div aria-busy={loading}>
          <p className="muted">
            Invoices dated {formatDate(data.from)} to {formatDate(data.to)}
          </p>
          <dl className="balance-summary" aria-label="Sales summary">
            <div>
              <dt>Invoices</dt>
              <dd>{data.summary.invoiceCount}</dd>
            </div>
            <div>
              <dt>Sub-total</dt>
              <dd>{formatMoney(data.summary.subTotal)}</dd>
            </div>
            <div>
              <dt>Discount given</dt>
              <dd>{formatMoney(data.summary.discountTotal)}</dd>
            </div>
            <div className="balance-main">
              <dt>Total sales</dt>
              <dd>{formatMoney(data.summary.grandTotal)}</dd>
            </div>
          </dl>
          {data.summary.cancelledInvoiceCount > 0 && (
            <p className="muted">
              Not counted above: {data.summary.cancelledInvoiceCount} cancelled {data.summary.cancelledInvoiceCount === 1 ? 'invoice' : 'invoices'} worth{' '}
              {formatMoney(data.summary.cancelledTotal)}.
            </p>
          )}

          {data.rows.length === 0 ? (
            <div className="empty-state">
              <p>No sales in this period.</p>
            </div>
          ) : (
            <div className="table-wrap">
              <table className="data-table card-table report-table">
                <caption className="sr-only">Sales {groupBy === 'Day' ? 'by day' : 'by month'}</caption>
                <thead>
                  <tr>
                    <th scope="col">{groupBy === 'Day' ? 'Day' : 'Month'}</th>
                    <th scope="col" className="num">Invoices</th>
                    <th scope="col" className="num">Sub-total</th>
                    <th scope="col" className="num">Discount</th>
                    <th scope="col" className="num">Total</th>
                  </tr>
                </thead>
                <tbody>
                  {data.rows.map((row) => (
                    <tr key={row.period}>
                      <td data-label={groupBy === 'Day' ? 'Day' : 'Month'}>{row.label}</td>
                      <td data-label="Invoices" className="num">{row.invoiceCount}</td>
                      <td data-label="Sub-total" className="num">{formatMoney(row.subTotal)}</td>
                      <td data-label="Discount" className="num">{formatMoney(row.discountTotal)}</td>
                      <td data-label="Total" className="num">{formatMoney(row.grandTotal)}</td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>
          )}
        </div>
      )}

      {!rangeInvalid && <CsvDownload path={`/api/v1/reports/sales.csv?${new URLSearchParams(filters)}`} label="Download CSV (every invoice in this period)" />}
    </section>
  )
}
