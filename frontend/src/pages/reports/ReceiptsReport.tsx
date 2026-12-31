import type { ReceiptsReportResponse } from '../../api/types'
import { CsvDownload } from '../../components/CsvDownload'
import { ExportButtons } from '../../components/ExportButtons'
import { CustomerFilterNote } from '../../components/CustomerFilterNote'
import { DateRangeFields, RangeProblem } from '../../components/DateRange'
import { LoadError, Loading } from '../../components/Feedback'
import { SelectField } from '../../components/FormFields'
import { useApiData } from '../../hooks/useApiData'
import { useCellLabel, useT } from '../../i18n/i18nContext'
import { readChoice, readDate, useListParams } from '../../hooks/useListParams'
import { formatDate, formatMonth, isRangeInvalid } from '../../lib/dates'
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
  const t = useT()
  const cell = useCellLabel()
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
      <h2 id="receipts-report-heading">{t('Receipts report')}</h2>

      {customerId && <CustomerFilterNote customerId={customerId} what="receipts" onShowAll={() => change({ customerId: '' })} />}

      <form className="toolbar" onSubmit={(event) => event.preventDefault()} aria-label={t('Receipts report filters')}>
        <DateRangeFields idPrefix="receipts-report" what="Payment date" from={from} to={to} onFrom={(value) => change({ from: value })} onTo={(value) => change({ to: value })} />
        <SelectField id="receipts-report-mode" label="Payment mode" value={mode} onChange={(value) => change({ mode: value })} options={MODE_FILTER_OPTIONS} />
        <SelectField id="receipts-report-group" label="Group by" value={groupBy} onChange={(value) => change({ groupBy: value })} options={GROUP_OPTIONS} />
      </form>
      {from === '' && to === '' && <p className="muted small">{t('No dates chosen: showing this month so far.')}</p>}

      {rangeInvalid && <RangeProblem />}
      {error && <LoadError error={error} onRetry={reload} what="the report" />}
      {!rangeInvalid && !error && !data && <Loading what="the report" />}

      {data && !rangeInvalid && (
        <div aria-busy={loading}>
          <p className="muted">
            {t('Payments dated {from} to {to}', { from: formatDate(data.from), to: formatDate(data.to) })}
          </p>
          <dl className="balance-summary" aria-label={t('Receipts summary')}>
            <div>
              <dt>{t('Payments')}</dt>
              <dd>{data.summary.paymentCount}</dd>
            </div>
            <div className="balance-main">
              <dt>{t('Total received')}</dt>
              <dd>{formatMoney(data.summary.totalReceived)}</dd>
            </div>
          </dl>
          {data.summary.reversedPaymentCount > 0 && (
            <p className="muted">
              {t(data.summary.reversedPaymentCount === 1 ? 'Not counted above: {count} reversed payment worth {amount}.' : 'Not counted above: {count} reversed payments worth {amount}.', {
                count: data.summary.reversedPaymentCount,
                amount: formatMoney(data.summary.reversedTotal),
              })}
            </p>
          )}

          {data.summary.byMode.length > 0 && (
            <>
              <h3 className="report-subheading">{t('By payment mode')}</h3>
              <div className="table-wrap">
                <table className="data-table card-table mode-table">
                  <caption className="sr-only">{t('Received money by payment mode')}</caption>
                  <thead>
                    <tr>
                      <th scope="col">{t('Paid by')}</th>
                      <th scope="col" className="num">{t('Payments')}</th>
                      <th scope="col" className="num">{t('Amount')}</th>
                    </tr>
                  </thead>
                  <tbody>
                    {data.summary.byMode.map((row) => (
                      <tr key={row.mode}>
                        <td {...cell('Paid by')}>{t(modeLabel(row.mode))}</td>
                        <td {...cell('Payments')} className="num">{row.paymentCount}</td>
                        <td {...cell('Amount')} className="num">{formatMoney(row.amount)}</td>
                      </tr>
                    ))}
                  </tbody>
                </table>
              </div>
            </>
          )}

          <h3 className="report-subheading">{t(groupBy === 'Day' ? 'Day by day' : 'Month by month')}</h3>
          {data.rows.length === 0 ? (
            <div className="empty-state">
              <p>{t('No payments in this period.')}</p>
            </div>
          ) : (
            <div className="table-wrap report-rows">
              <table className="data-table card-table report-table">
                <caption className="sr-only">{t(groupBy === 'Day' ? 'Receipts by day' : 'Receipts by month')}</caption>
                <thead>
                  <tr>
                    <th scope="col">{t(groupBy === 'Day' ? 'Day' : 'Month')}</th>
                    <th scope="col" className="num">{t('Payments')}</th>
                    <th scope="col" className="num">{t('Amount received')}</th>
                  </tr>
                </thead>
                <tbody>
                  {data.rows.map((row) => (
                    <tr key={row.period}>
                      <td {...cell(groupBy === 'Day' ? 'Day' : 'Month')}>{groupBy === 'Day' ? formatDate(row.period) : formatMonth(row.period)}</td>
                      <td {...cell('Payments')} className="num">{row.paymentCount}</td>
                      <td {...cell('Amount received')} className="num">{formatMoney(row.amount)}</td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>
          )}
        </div>
      )}

      {!rangeInvalid && <ExportButtons base="/api/v1/reports/receipts" query={new URLSearchParams(filters).toString()} adminOnly fileStem="receipts-report" />}
      {!rangeInvalid && <CsvDownload path={`/api/v1/reports/receipts.csv?${new URLSearchParams(filters)}`} label="Download CSV (every payment in this period)" />}
    </section>
  )
}
