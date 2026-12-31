import type { SalesReportResponse } from '../../api/types'
import { CsvDownload } from '../../components/CsvDownload'
import { CustomerFilterNote } from '../../components/CustomerFilterNote'
import { DateRangeFields, RangeProblem } from '../../components/DateRange'
import { ExportButtons } from '../../components/ExportButtons'
import { LoadError, Loading } from '../../components/Feedback'
import { SelectField } from '../../components/FormFields'
import { useApiData } from '../../hooks/useApiData'
import { useCellLabel, useT } from '../../i18n/i18nContext'
import { readChoice, readDate, useListParams } from '../../hooks/useListParams'
import { formatDate, formatMonth, isRangeInvalid } from '../../lib/dates'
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
  const t = useT()
  const cell = useCellLabel()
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
      <h2 id="sales-report-heading">{t('Sales report')}</h2>

      {customerId && <CustomerFilterNote customerId={customerId} what="sales" onShowAll={() => change({ customerId: '' })} />}

      <form className="toolbar" onSubmit={(event) => event.preventDefault()} aria-label={t('Sales report filters')}>
        <DateRangeFields idPrefix="sales-report" what="Invoice date" from={from} to={to} onFrom={(value) => change({ from: value })} onTo={(value) => change({ to: value })} />
        <SelectField id="sales-report-group" label="Group by" value={groupBy} onChange={(value) => change({ groupBy: value })} options={GROUP_OPTIONS} />
      </form>
      {from === '' && to === '' && <p className="muted small">{t('No dates chosen: showing this month so far.')}</p>}

      {rangeInvalid && <RangeProblem />}
      {error && <LoadError error={error} onRetry={reload} what="the report" />}
      {!rangeInvalid && !error && !data && <Loading what="the report" />}

      {data && !rangeInvalid && (
        <div aria-busy={loading}>
          <p className="muted">
            {t('Invoices dated {from} to {to}', { from: formatDate(data.from), to: formatDate(data.to) })}
          </p>
          <dl className="balance-summary" aria-label={t('Sales summary')}>
            <div>
              <dt>{t('Invoices')}</dt>
              <dd>{data.summary.invoiceCount}</dd>
            </div>
            <div>
              <dt>{t('Sub-total')}</dt>
              <dd>{formatMoney(data.summary.subTotal)}</dd>
            </div>
            <div>
              <dt>{t('Discount given')}</dt>
              <dd>{formatMoney(data.summary.discountTotal)}</dd>
            </div>
            <div className="balance-main">
              <dt>{t('Total sales')}</dt>
              <dd>{formatMoney(data.summary.grandTotal)}</dd>
            </div>
          </dl>
          {data.summary.cancelledInvoiceCount > 0 && (
            <p className="muted">
              {t(data.summary.cancelledInvoiceCount === 1 ? 'Not counted above: {count} cancelled invoice worth {amount}.' : 'Not counted above: {count} cancelled invoices worth {amount}.', {
                count: data.summary.cancelledInvoiceCount,
                amount: formatMoney(data.summary.cancelledTotal),
              })}
            </p>
          )}

          {data.rows.length === 0 ? (
            <div className="empty-state">
              <p>{t('No sales in this period.')}</p>
            </div>
          ) : (
            <div className="table-wrap">
              <table className="data-table card-table report-table">
                <caption className="sr-only">{t(groupBy === 'Day' ? 'Sales by day' : 'Sales by month')}</caption>
                <thead>
                  <tr>
                    <th scope="col">{t(groupBy === 'Day' ? 'Day' : 'Month')}</th>
                    <th scope="col" className="num">{t('Invoices')}</th>
                    <th scope="col" className="num">{t('Sub-total')}</th>
                    <th scope="col" className="num">{t('Discount')}</th>
                    <th scope="col" className="num">{t('Total')}</th>
                  </tr>
                </thead>
                <tbody>
                  {data.rows.map((row) => (
                    <tr key={row.period}>
                      <td {...cell(groupBy === 'Day' ? 'Day' : 'Month')}>{groupBy === 'Day' ? formatDate(row.period) : formatMonth(row.period)}</td>
                      <td {...cell('Invoices')} className="num">{row.invoiceCount}</td>
                      <td {...cell('Sub-total')} className="num">{formatMoney(row.subTotal)}</td>
                      <td {...cell('Discount')} className="num">{formatMoney(row.discountTotal)}</td>
                      <td {...cell('Total')} className="num">{formatMoney(row.grandTotal)}</td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>
          )}
        </div>
      )}

      {!rangeInvalid && <ExportButtons base="/api/v1/reports/sales" query={new URLSearchParams(filters).toString()} adminOnly fileStem="sales-report" />}
      {!rangeInvalid && <CsvDownload path={`/api/v1/reports/sales.csv?${new URLSearchParams(filters)}`} label="Download CSV (every invoice in this period)" />}
    </section>
  )
}
