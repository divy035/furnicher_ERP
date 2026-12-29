import { useState } from 'react'
import { Link, useParams } from 'react-router-dom'
import { apiRequest } from '../../api/apiClient'
import { ApiError, defaultMessage } from '../../api/ApiError'
import type { SaleResponse } from '../../api/types'
import { useIsAdmin } from '../../auth/useAuth'
import { ExportButtons } from '../../components/ExportButtons'
import { LoadError, Loading, Notice } from '../../components/Feedback'
import { PrintLetterhead } from '../../components/PrintLetterhead'
import { ReasonPanel } from '../../components/ReasonPanel'
import { useApiData } from '../../hooks/useApiData'
import { useFlashNotice } from '../../hooks/useFlashNotice'
import { useCellLabel, useT } from '../../i18n/i18nContext'
import { formatDate, formatUtcDate } from '../../lib/dates'
import { formatMoney, formatQuantity } from '../../lib/money'
import { isGuid } from '../../lib/requestId'
import { NotFoundPage } from '../NotFoundPage'

export function SaleDetailPage() {
  const { saleId } = useParams()
  if (!isGuid(saleId)) {
    return <NotFoundPage />
  }
  return <SaleDetail key={saleId} saleId={saleId} />
}

function SaleDetail({ saleId }: { saleId: string }) {
  const t = useT()
  const cell = useCellLabel()
  const isAdmin = useIsAdmin()
  const [notice, dismissNotice] = useFlashNotice()
  const { data: sale, error, reload } = useApiData<SaleResponse>(`/api/v1/sales/${saleId}`, { keepPreviousData: true })

  const [cancelling, setCancelling] = useState(false)
  const [busy, setBusy] = useState(false)
  const [cancelError, setCancelError] = useState<ApiError | null>(null)
  const [doneNotice, setDoneNotice] = useState<string | null>(null)

  if (error?.status === 404) {
    return <NotFoundPage />
  }
  if (error) {
    return <LoadError error={error} onRetry={reload} what="this invoice" />
  }
  if (!sale) {
    return <Loading what="invoice" />
  }

  async function cancelInvoice(reason: string) {
    setBusy(true)
    setCancelError(null)
    try {
      const cancelled = await apiRequest<SaleResponse>(`/api/v1/sales/${saleId}/cancel`, { method: 'POST', body: { reason } })
      setCancelling(false)
      setDoneNotice(t("Invoice {number} cancelled. The customer's khata was credited and the stock was put back.", { number: cancelled.invoiceNumber }))
      reload()
    } catch (caught) {
      if (caught instanceof ApiError && caught.status === 409) {
        // Someone cancelled it a moment ago: say so and show the invoice as it is now.
        setCancelling(false)
        setDoneNotice(caught.message)
        reload()
      } else {
        setCancelError(caught instanceof ApiError ? caught : new ApiError(500, 'Server error', defaultMessage(500)))
      }
    } finally {
      setBusy(false)
    }
  }

  const cancelled = sale.status === 'Cancelled'

  return (
    <article aria-labelledby="sale-heading" className="document">
      <p className="no-print">
        <Link to="/sales" className="back-link">{t('← All invoices')}</Link>
      </p>

      {notice && <Notice onDismiss={dismissNotice}>{notice}</Notice>}
      {doneNotice && <Notice onDismiss={() => setDoneNotice(null)}>{doneNotice}</Notice>}

      <PrintLetterhead />
      <div className="page-head">
        <div>
          <h1 id="sale-heading">{t('Invoice {number}', { number: sale.invoiceNumber })}</h1>
          <p className="muted">
            {formatDate(sale.invoiceDate)}
            {cancelled && <span className="tag tag-warning"> {t('Cancelled')}</span>}
          </p>
        </div>
        <div className="button-row no-print">
          <button type="button" className="button button-outline button-inline" onClick={() => window.print()}>
            {t('Print')}
          </button>
        </div>
      </div>
      <ExportButtons base={`/api/v1/sales/${saleId}/export`} fileStem={`invoice-${sale.invoiceNumber}`} />

      <dl className="profile-list" aria-label={t('Invoice details')}>
        <div>
          <dt>{t('Customer')}</dt>
          <dd>
            <Link to={`/customers/${sale.customer.id}`}>{sale.customer.name}</Link>
            <br />
            <span className="muted small">
              {sale.customer.code} · {sale.customer.phone}
            </span>
          </dd>
        </div>
        {sale.quotation && (
          <div>
            <dt>{t('From quotation')}</dt>
            <dd>
              <Link to={`/quotations/${sale.quotation.id}`}>{sale.quotation.quotationNumber}</Link>
            </dd>
          </div>
        )}
        {sale.notes && (
          <div>
            <dt>{t('Notes')}</dt>
            <dd className="preserve-lines">{sale.notes}</dd>
          </div>
        )}
        <div>
          <dt>{t('Created')}</dt>
          <dd>
            {formatUtcDate(sale.createdAtUtc)}
            {sale.createdBy && ' ' + t('by {name}', { name: sale.createdBy })}
          </dd>
        </div>
      </dl>

      {cancelled && (
        <div className="notice notice-warning" role="group" aria-label={t('Cancellation')}>
          <div>
            <p className="confirm-title">{t('This invoice was cancelled.')}</p>
            <p>
              {t('Reason:')} <span className="preserve-lines">{sale.cancellationReason}</span>
            </p>
            <p className="muted small">
              {sale.cancellationDate && t('On {date}', { date: formatDate(sale.cancellationDate) })}
              {sale.cancelledBy && ' ' + t('by {name}', { name: sale.cancelledBy })}. {t('The amount below stays on record; the khata has an equal credit.')}
            </p>
          </div>
        </div>
      )}

      <div className="table-wrap">
        <table className="data-table card-table lines-table">
          <caption className="sr-only">{t('Items on the invoice')}</caption>
          <thead>
            <tr>
              <th scope="col">#</th>
              <th scope="col">{t('Item')}</th>
              <th scope="col" className="num">{t('Quantity')}</th>
              <th scope="col" className="num">{t('Price')}</th>
              <th scope="col" className="num">{t('Discount')}</th>
              <th scope="col" className="num">{t('Amount')}</th>
            </tr>
          </thead>
          <tbody>
            {sale.lines.map((line) => (
              <tr key={line.id}>
                <td {...cell('#')}>{line.lineNumber}</td>
                <td {...cell('Item')}>
                  {line.itemName} <span className="muted small">{line.itemCode}</span>
                </td>
                <td {...cell('Quantity')} className="num">
                  {formatQuantity(line.quantity)} {line.unit}
                </td>
                <td {...cell('Price')} className="num">{formatMoney(line.unitPrice)}</td>
                <td {...cell('Discount')} className="num">{line.discountAmount > 0 ? formatMoney(line.discountAmount) : ''}</td>
                <td {...cell('Amount')} className="num">{formatMoney(line.lineTotal)}</td>
              </tr>
            ))}
          </tbody>
        </table>
      </div>

      <dl className="totals" aria-label={t('Invoice totals')}>
        <div>
          <dt>{t('Sub-total')}</dt>
          <dd>{formatMoney(sale.subTotal)}</dd>
        </div>
        {sale.discountTotal > 0 && (
          <div>
            <dt>{t('Discount')}</dt>
            <dd>− {formatMoney(sale.discountTotal)}</dd>
          </div>
        )}
        {sale.taxTotal > 0 && (
          <div>
            <dt>{t('Tax')}</dt>
            <dd>{formatMoney(sale.taxTotal)}</dd>
          </div>
        )}
        <div className="totals-grand">
          <dt>{t('Total')}</dt>
          <dd>{formatMoney(sale.grandTotal)}</dd>
        </div>
      </dl>

      {!cancelled && (
        <div className="admin-actions no-print">
          {isAdmin ? (
            cancelling ? (
              <ReasonPanel
                title={t('Cancel invoice {number}?', { number: sale.invoiceNumber })}
                confirmLabel="Yes, cancel invoice"
                busyLabel="Cancelling…"
                busy={busy}
                error={cancelError}
                onConfirm={cancelInvoice}
                onCancel={() => {
                  setCancelling(false)
                  setCancelError(null)
                }}
              >
                <p>
                  {t(
                    "The invoice stays in the records as “Cancelled”; it is not deleted. The customer's khata gets a credit of {amount} and the stock is put back. This cannot be undone: to sell again, make a new invoice.",
                    { amount: formatMoney(sale.grandTotal) },
                  )}
                </p>
              </ReasonPanel>
            ) : (
              <button type="button" className="button button-outline" onClick={() => setCancelling(true)}>
                {t('Cancel invoice')}
              </button>
            )
          ) : (
            <p className="muted small">{t('Only an Admin can cancel an invoice.')}</p>
          )}
        </div>
      )}
    </article>
  )
}
