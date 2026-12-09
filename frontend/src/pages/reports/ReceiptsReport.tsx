import type { ReceiptsReportResponse } from '../../api/types'
import { CsvDownload } from '../../components/CsvDownload'
import { CustomerFilterNote } from '../../components/CustomerFilterNote'
import { DateRangeFields, RangeProblem } from '../../components/DateRange'
import { LoadError, Loading } from '../../components/Feedback'
import { SelectField } from '../../components/FormFields'
import { useApiData } from '../../hooks/useApiData'
import { readChoice, readDate, useListParams } from '../../hooks/useListParams'
import { formatDate, isRangeInvalid } from '../../lib/dates'
import { formatMoney } from '../../lib/money'
import { PAYMENT_MODE_OPTIONS, modeLabel } from '../../lib/paymentModes'
import { isGuid } from '../../lib/requestId'

const GROUP_OPTIONS = [
  { value: 'Day', label: 'Day by day' },
  { value: 'Month', label: 'Month by month' },
]

const MODE_FILTER_OPTIONS = [{ value: '', label: 'Any mode' }, ...PAYMENT_MODE_OPTIONS]

/**
 * Money received per day or month, with a split by payment mode. Reversed payments are not counted; they are
 * shown separately. With no dates chosen, the server uses the 1st of this month until today.
 */
export function ReceiptsReport() {
  const { params, change } = useListParams()
  const from = readDate(params.get('from'))
  const to = readDate(params.get('to'))
  const groupBy = readChoice(params.get('groupBy'), GROUP_OPTIONS.map((o) => o.value), 'Day')
  const mode = readChoice(params.get('mode'), PAYMENT_MODE_OPTIONS.map((o) => o.value as string), '')
  const customerParam = params.get('customerId') ?? ''
  const customerId = isGuid(customerParam) ? customerParam : ''
  const rangeInvalid = isRangeInvalid(from, to)

  const filters = {
    groupBy,
    ...(from ? { from } : {}),
    ...(to ? { to } : {}),
    ...(mode ? { mode } : {}),
    ...(customerId ? { customerId } : {}),
  }
  const { data, error, loading, reload } = useApiData<ReceiptsReportResponse>(
    rangeInvalid ? null : `/api/v1/reports/receipts?${new URLSearchParams(filters)}`,
    { keepPreviousData: true },
  )

  return (
    <section aria-labelledby="receipts-report-heading">
      <h2 id="receipts-report-heading">Receipts report</h2>

      {customerId && <CustomerFilterNote customerId={customerId} what="receipts" onShowAll={() => change({ customerId: '' })} />}

      <form className="toolbar" onSubmit={(event) => event.preventDefault()} aria-label="Receipts report filters">
        <DateRangeFields idPrefix="receipts-report" what="Payment date" from={from} to={to} onFrom={(value) => change({ from: value })} onTo={(value) => change({ to: value })} />
        <SelectField id="receipts-report-mode" label="Payment mode" value={mode} onChange={(value) => change({ mode: value })} options={MODE_FILTER_OPTIONS} />
        <SelectField id="receipts-report-group" label="Group by" value={groupBy} onChange={(value) => change({ groupBy: value })} options={GROUP_OPTIONS} />
      </form>
      {from === '' && to === '' && <p className="muted small">No dates chosen: showing this month so far.</p>}

      {rangeInvalid && <RangeProblem />}
      {error && <LoadError error={error} onRetry={reload} what="the report" />}
      {!rangeInvalid && !error && !data && <Loading what="the report" />}

      {data && !rangeInvalid && (
        <div aria-busy={loading}>
          <p className="muted">
            Payments dated {formatDate(data.from)} to {formatDate(data.to)}
          </p>
          <dl className="balance-summary" aria-label="Receipts summary">
            <div>
              <dt>Payments</dt>
              <dd>{data.summary.paymentCount}</dd>
            </div>
            <div className="balance-main">
              <dt>Total received</dt>
              <dd>{formatMoney(data.summary.totalReceived)}</dd>
            </div>
          </dl>
          {data.summary.reversedPaymentCount > 0 && (
            <p className="muted">
              Not counted above: {data.summary.reversedPaymentCount} reversed {data.summary.reversedPaymentCount === 1 ? 'payment' : 'payments'} worth{' '}
              {formatMoney(data.summary.reversedTotal)}.
            </p>
          )}

          {data.summary.byMode.length > 0 && (
            <>
              <h3 className="report-subheading">By payment mode</h3>
              <div className="table-wrap">
                <table className="data-table card-table mode-table">
                  <caption className="sr-only">Received money by payment mode</caption>
                  <thead>
                    <tr>
                      <th scope="col">Paid by</th>
                      <th scope="col" className="num">Payments</th>
                      <th scope="col" className="num">Amount</th>
                    </tr>
                  </thead>
                  <tbody>
                    {data.summary.byMode.map((row) => (
                      <tr key={row.mode}>
                        <td data-label="Paid by">{modeLabel(row.mode)}</td>
                        <td data-label="Payments" className="num">{row.paymentCount}</td>
                        <td data-label="Amount" className="num">{formatMoney(row.amount)}</td>
                      </tr>
                    ))}
                  </tbody>
                </table>
              </div>
            </>
          )}

          <h3 className="report-subheading">{groupBy === 'Day' ? 'Day by day' : 'Month by month'}</h3>
          {data.rows.length === 0 ? (
            <div className="empty-state">
              <p>No payments in this period.</p>
            </div>
          ) : (
            <div className="table-wrap report-rows">
              <table className="data-table card-table report-table">
                <caption className="sr-only">Receipts {groupBy === 'Day' ? 'by day' : 'by month'}</caption>
                <thead>
                  <tr>
                    <th scope="col">{groupBy === 'Day' ? 'Day' : 'Month'}</th>
                    <th scope="col" className="num">Payments</th>
                    <th scope="col" className="num">Amount received</th>
                  </tr>
                </thead>
                <tbody>
                  {data.rows.map((row) => (
                    <tr key={row.period}>
                      <td data-label={groupBy === 'Day' ? 'Day' : 'Month'}>{row.label}</td>
                      <td data-label="Payments" className="num">{row.paymentCount}</td>
                      <td data-label="Amount received" className="num">{formatMoney(row.amount)}</td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>
          )}        </div>
      )}

      {!rangeInvalid && <CsvDownload path={`/api/v1/reports/receipts.csv?${new URLSearchParams(filters)}`} label="Download CSV (every payment in this period)" />}
    </section>
  )
}
