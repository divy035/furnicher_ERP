import type { ReactNode } from 'react'
import { Link } from 'react-router-dom'
import type {
  ItemListItem,
  OutstandingReportResponse,
  PagedResult,
  QuotationListItem,
  ReceiptsReportResponse,
  SaleListItem,
  SalesReportResponse,
} from '../../api/types'
import type { ApiError } from '../../api/ApiError'
import { BalanceAmount } from '../../components/BalanceAmount'
import { LoadError } from '../../components/Feedback'
import { useApiData } from '../../hooks/useApiData'
import { useCellLabel, useT } from '../../i18n/i18nContext'
import { formatDate, todayInIndia } from '../../lib/dates'
import { formatMoney } from '../../lib/money'

/**
 * The first page after login. Every number comes from the same API the other screens use (reports, invoice,
 * quotation and item lists), so the Dashboard can never show a figure the khata does not agree with. Each
 * panel loads on its own: if one request fails, only that panel shows "try again".
 *
 * The work order is shown as three steps (1 Quotation → 2 Invoice → 3 Receipt), like the menu.
 */
export function DashboardPage() {
  const t = useT()
  const today = todayInIndia()
  const todayRange = new URLSearchParams({ from: today, to: today })

  const salesToday = useApiData<SalesReportResponse>(`/api/v1/reports/sales?${todayRange}`)
  const salesMonth = useApiData<SalesReportResponse>('/api/v1/reports/sales?groupBy=Month')
  const receivedToday = useApiData<ReceiptsReportResponse>(`/api/v1/reports/receipts?${todayRange}`)
  const dues = useApiData<OutstandingReportResponse>('/api/v1/reports/outstanding?type=Due&sortBy=Balance&sortDirection=Desc&page=1&pageSize=5')
  const outOfStock = useApiData<PagedResult<ItemListItem>>('/api/v1/items?status=Active&stock=OutOfStock&page=1&pageSize=5')
  const recentInvoices = useApiData<PagedResult<SaleListItem>>('/api/v1/sales?sortBy=InvoiceDate&sortDirection=Desc&page=1&pageSize=5')
  const recentQuotations = useApiData<PagedResult<QuotationListItem>>('/api/v1/quotations?sortBy=QuotationDate&sortDirection=Desc&page=1&pageSize=5')

  return (
    <section aria-labelledby="dashboard-heading">
      <div className="page-head">
        <div>
          <h1 id="dashboard-heading">{t('Dashboard')}</h1>
          <p className="muted">{t('Today: {date}', { date: formatDate(today) })}</p>
        </div>
      </div>

      <nav className="workflow" aria-label={t('Start new work')}>
        <Link to="/quotations/new" className="workflow-step">
          <span className="workflow-number" aria-hidden="true">1</span>
          <span>
            <strong>{t('New quotation')}</strong>
            <span className="muted small">{t('Price offer for the party')}</span>
          </span>
        </Link>
        <span className="workflow-arrow" aria-hidden="true">→</span>
        <Link to="/sales/new" className="workflow-step">
          <span className="workflow-number" aria-hidden="true">2</span>
          <span>
            <strong>{t('New invoice')}</strong>
            <span className="muted small">{t('Sale: added to the khata, stock goes out')}</span>
          </span>
        </Link>
        <span className="workflow-arrow" aria-hidden="true">→</span>
        <Link to="/payments/new" className="workflow-step">
          <span className="workflow-number" aria-hidden="true">3</span>
          <span>
            <strong>{t('New receipt')}</strong>
            <span className="muted small">{t('Money received from the customer')}</span>
          </span>
        </Link>
      </nav>
      <p className="button-row dashboard-more">
        <Link to="/customers/new" className="button button-outline button-inline">
          {t('+ New customer')}
        </Link>
        <Link to="/items/new" className="button button-outline button-inline">
          {t('+ New item')}
        </Link>
      </p>

      <div className="kpi-grid" aria-label={t('Figures')} role="group">
        <Kpi label={t('Sales today')} loading={!salesToday.data && !salesToday.error} failed={Boolean(salesToday.error)} onRetry={salesToday.reload} to={`/sales?${todayRange}`}>
          {salesToday.data && (
            <>
              <strong>{formatMoney(salesToday.data.summary.grandTotal)}</strong>
              <span className="muted small">{t(salesToday.data.summary.invoiceCount === 1 ? '{count} invoice' : '{count} invoices', { count: salesToday.data.summary.invoiceCount })}</span>
            </>
          )}
        </Kpi>
        <Kpi label={t('Received today')} loading={!receivedToday.data && !receivedToday.error} failed={Boolean(receivedToday.error)} onRetry={receivedToday.reload} to={`/payments?${todayRange}`}>
          {receivedToday.data && (
            <>
              <strong>{formatMoney(receivedToday.data.summary.totalReceived)}</strong>
              <span className="muted small">{t(receivedToday.data.summary.paymentCount === 1 ? '{count} receipt' : '{count} receipts', { count: receivedToday.data.summary.paymentCount })}</span>
            </>
          )}
        </Kpi>
        <Kpi label={t('Sales this month')} loading={!salesMonth.data && !salesMonth.error} failed={Boolean(salesMonth.error)} onRetry={salesMonth.reload} to="/reports/sales">
          {salesMonth.data && (
            <>
              <strong>{formatMoney(salesMonth.data.summary.grandTotal)}</strong>
              <span className="muted small">{t(salesMonth.data.summary.invoiceCount === 1 ? '{count} invoice' : '{count} invoices', { count: salesMonth.data.summary.invoiceCount })}</span>
            </>
          )}
        </Kpi>
        <Kpi label={t('Due from customers')} loading={!dues.data && !dues.error} failed={Boolean(dues.error)} onRetry={dues.reload} to="/reports/outstanding">
          {dues.data && (
            <>
              <strong className="balance-due">{formatMoney(dues.data.summary.totalDue)}</strong>
              <span className="muted small">{t(dues.data.summary.customerCount === 1 ? '{count} customer' : '{count} customers', { count: dues.data.summary.customerCount })}</span>
            </>
          )}
        </Kpi>
        <Kpi label={t('Out of stock')} loading={!outOfStock.data && !outOfStock.error} failed={Boolean(outOfStock.error)} onRetry={outOfStock.reload} to="/items?stock=OutOfStock">
          {outOfStock.data && (
            <>
              <strong className={outOfStock.data.totalCount > 0 ? 'balance-due' : undefined}>{outOfStock.data.totalCount}</strong>
              <span className="muted small">{t(outOfStock.data.totalCount === 1 ? 'item' : 'items')}</span>
            </>
          )}
        </Kpi>
      </div>

      <div className="dashboard-panels">
        <RecentInvoices data={recentInvoices.data} error={recentInvoices.error} onRetry={recentInvoices.reload} />
        <RecentQuotations data={recentQuotations.data} error={recentQuotations.error} onRetry={recentQuotations.reload} />
        <TopDues data={dues.data} error={dues.error} onRetry={dues.reload} />
      </div>
    </section>
  )
}

interface KpiProps {
  label: string
  loading: boolean
  failed: boolean
  onRetry: () => void
  to: string
  children: ReactNode
}

function Kpi({ label, loading, failed, onRetry, to, children }: KpiProps) {
  const t = useT()
  return (
    <div className="kpi">
      <span className="kpi-label">{label}</span>
      {loading && <span className="muted small">{t('Loading…')}</span>}
      {failed && (
        <button type="button" className="link-button small" onClick={onRetry}>
          {t('Could not load. Try again')}
        </button>
      )}
      {!loading && !failed && <span className="kpi-value">{children}</span>}
      <Link to={to} className="kpi-link small" aria-label={t('Open: {what}', { what: label })}>
        {t('Open →')}
      </Link>
    </div>
  )
}

interface PanelProps<T> {
  data: T | undefined
  error: ApiError | null | undefined
  onRetry: () => void
}

function Panel({ id, title, to, toLabel, children }: { id: string; title: string; to: string; toLabel: string; children: ReactNode }) {
  return (
    <section className="panel" aria-labelledby={id}>
      <div className="panel-head">
        <h2 id={id}>{title}</h2>
        <Link to={to} className="small">
          {toLabel}
        </Link>
      </div>
      {children}
    </section>
  )
}

function PanelState({ error, loaded, empty, what, onRetry }: { error: ApiError | null | undefined; loaded: boolean; empty: boolean; what: string; onRetry: () => void }) {
  const t = useT()
  if (error) {
    return <LoadError error={error} onRetry={onRetry} what={what} />
  }
  if (!loaded) {
    return <p className="muted small">{t('Loading…')}</p>
  }
  if (empty) {
    return <p className="muted small">{t('Nothing yet.')}</p>
  }
  return null
}

function RecentInvoices({ data, error, onRetry }: PanelProps<PagedResult<SaleListItem>>) {
  const t = useT()
  const cell = useCellLabel()
  return (
    <Panel id="recent-invoices" title={t('Latest invoices')} to="/sales" toLabel={t('All invoices →')}>
      <PanelState error={error} loaded={Boolean(data)} empty={data?.items.length === 0} what="invoices" onRetry={onRetry} />
      {data && data.items.length > 0 && (
        <table className="data-table compact-table">
          <caption className="sr-only">{t('Latest invoices')}</caption>
          <thead>
            <tr>
              <th scope="col">{t('Invoice')}</th>
              <th scope="col">{t('Customer')}</th>
              <th scope="col" className="num">{t('Total')}</th>
            </tr>
          </thead>
          <tbody>
            {data.items.map((sale) => (
              <tr key={sale.id}>
                <td {...cell('Invoice')}>
                  <Link to={`/sales/${sale.id}`}>{sale.invoiceNumber}</Link>
                  <span className="muted small"> · {formatDate(sale.invoiceDate)}</span>
                  {sale.status === 'Cancelled' && <span className="tag tag-warning"> {t('Cancelled')}</span>}
                </td>
                <td {...cell('Customer')}>{sale.customerName}</td>
                <td {...cell('Total')} className="num">{formatMoney(sale.grandTotal)}</td>
              </tr>
            ))}
          </tbody>
        </table>
      )}
    </Panel>
  )
}

function RecentQuotations({ data, error, onRetry }: PanelProps<PagedResult<QuotationListItem>>) {
  const t = useT()
  const cell = useCellLabel()
  return (
    <Panel id="recent-quotations" title={t('Latest quotations')} to="/quotations" toLabel={t('All quotations →')}>
      <PanelState error={error} loaded={Boolean(data)} empty={data?.items.length === 0} what="quotations" onRetry={onRetry} />
      {data && data.items.length > 0 && (
        <table className="data-table compact-table">
          <caption className="sr-only">{t('Latest quotations')}</caption>
          <thead>
            <tr>
              <th scope="col">{t('Quotation')}</th>
              <th scope="col">{t('Party')}</th>
              <th scope="col" className="num">{t('Grand total')}</th>
            </tr>
          </thead>
          <tbody>
            {data.items.map((quotation) => (
              <tr key={quotation.id}>
                <td {...cell('Quotation')}>
                  <Link to={`/quotations/${quotation.id}`}>{quotation.quotationNumber}</Link>
                  <span className="muted small"> · {formatDate(quotation.quotationDate)}</span>
                </td>
                <td {...cell('Party')}>{quotation.toName}</td>
                <td {...cell('Grand total')} className="num">{formatMoney(quotation.grandTotal)}</td>
              </tr>
            ))}
          </tbody>
        </table>
      )}
    </Panel>
  )
}

function TopDues({ data, error, onRetry }: PanelProps<OutstandingReportResponse>) {
  const t = useT()
  const cell = useCellLabel()
  const rows = data?.customers.items ?? []
  return (
    <Panel id="top-dues" title={t('Biggest dues')} to="/reports/outstanding" toLabel={t('Who owes money →')}>
      <PanelState error={error} loaded={Boolean(data)} empty={rows.length === 0} what="the dues" onRetry={onRetry} />
      {rows.length > 0 && (
        <table className="data-table compact-table">
          <caption className="sr-only">{t('Biggest dues')}</caption>
          <thead>
            <tr>
              <th scope="col">{t('Customer')}</th>
              <th scope="col" className="num">{t('Balance')}</th>
            </tr>
          </thead>
          <tbody>
            {rows.map((row) => (
              <tr key={row.customerId}>
                <td {...cell('Customer')}>
                  <Link to={`/customers/${row.customerId}`}>{row.name}</Link>
                  <span className="muted small"> · {row.code}</span>
                </td>
                <td {...cell('Balance')} className="num">
                  <BalanceAmount balance={row.balance} status={row.status} />
                </td>
              </tr>
            ))}
          </tbody>
        </table>
      )}
    </Panel>
  )
}
