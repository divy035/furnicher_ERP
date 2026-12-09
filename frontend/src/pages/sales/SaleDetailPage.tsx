import { useState } from 'react'
import { Link, useParams } from 'react-router-dom'
import { apiRequest } from '../../api/apiClient'
import { ApiError, defaultMessage } from '../../api/ApiError'
import type { SaleResponse } from '../../api/types'
import { useIsAdmin } from '../../auth/useAuth'
import { LoadError, Loading, Notice } from '../../components/Feedback'
import { ReasonPanel } from '../../components/ReasonPanel'
import { useApiData } from '../../hooks/useApiData'
import { useFlashNotice } from '../../hooks/useFlashNotice'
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
      setDoneNotice(`Invoice ${cancelled.invoiceNumber} cancelled. The customer's khata was credited and the stock was put back.`)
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
        <Link to="/sales">← All invoices</Link>
      </p>

      {notice && <Notice onDismiss={dismissNotice}>{notice}</Notice>}
      {doneNotice && <Notice onDismiss={() => setDoneNotice(null)}>{doneNotice}</Notice>}

      <div className="page-head">
        <div>
          <h1 id="sale-heading">Invoice {sale.invoiceNumber}</h1>
          <p className="muted">
            {formatDate(sale.invoiceDate)}
            {cancelled && <span className="tag tag-warning"> Cancelled</span>}
          </p>
        </div>
        <div className="button-row no-print">
          <button type="button" className="button button-outline button-inline" onClick={() => window.print()}>
            Print
          </button>
        </div>
      </div>

      <dl className="profile-list" aria-label="Invoice details">
        <div>
          <dt>Customer</dt>
          <dd>
            <Link to={`/customers/${sale.customer.id}`}>{sale.customer.name}</Link>
            <br />
            <span className="muted small">
              {sale.customer.code} · {sale.customer.phone}
            </span>
          </dd>
        </div>
        {sale.notes && (
          <div>
            <dt>Notes</dt>
            <dd className="preserve-lines">{sale.notes}</dd>
          </div>
        )}
        <div>
          <dt>Created</dt>
          <dd>
            {formatUtcDate(sale.createdAtUtc)}
            {sale.createdBy && ` by ${sale.createdBy}`}
          </dd>
        </div>
      </dl>

      {cancelled && (
        <div className="notice notice-warning" role="group" aria-label="Cancellation">
          <div>
            <p className="confirm-title">This invoice was cancelled.</p>
            <p>
              Reason: <span className="preserve-lines">{sale.cancellationReason}</span>
            </p>
            <p className="muted small">
              {sale.cancellationDate && `On ${formatDate(sale.cancellationDate)}`}
              {sale.cancelledBy && ` by ${sale.cancelledBy}`}. The amount below stays on record; the khata has an equal credit.
            </p>
          </div>
        </div>
      )}

      <div className="table-wrap">
        <table className="data-table card-table lines-table">
          <caption className="sr-only">Items on the invoice</caption>
          <thead>
            <tr>
              <th scope="col">#</th>
              <th scope="col">Item</th>
              <th scope="col" className="num">Quantity</th>
              <th scope="col" className="num">Price</th>
              <th scope="col" className="num">Discount</th>
              <th scope="col" className="num">Amount</th>
            </tr>
          </thead>
          <tbody>
            {sale.lines.map((line) => (
              <tr key={line.id}>
                <td data-label="#">{line.lineNumber}</td>
                <td data-label="Item">
                  {line.itemName} <span className="muted small">{line.itemCode}</span>
                </td>
                <td data-label="Quantity" className="num">
                  {formatQuantity(line.quantity)} {line.unit}
                </td>
                <td data-label="Price" className="num">{formatMoney(line.unitPrice)}</td>
                <td data-label="Discount" className="num">{line.discountAmount > 0 ? formatMoney(line.discountAmount) : ''}</td>
                <td data-label="Amount" className="num">{formatMoney(line.lineTotal)}</td>
              </tr>
            ))}
          </tbody>
        </table>
      </div>

      <dl className="totals" aria-label="Invoice totals">
        <div>
          <dt>Sub-total</dt>
          <dd>{formatMoney(sale.subTotal)}</dd>
        </div>
        {sale.discountTotal > 0 && (
          <div>
            <dt>Discount</dt>
            <dd>− {formatMoney(sale.discountTotal)}</dd>
          </div>
        )}
        {sale.taxTotal > 0 && (
          <div>
            <dt>Tax</dt>
            <dd>{formatMoney(sale.taxTotal)}</dd>
          </div>
        )}
        <div className="totals-grand">
          <dt>Total</dt>
          <dd>{formatMoney(sale.grandTotal)}</dd>
        </div>
      </dl>

      {!cancelled && (
        <div className="admin-actions no-print">
          {isAdmin ? (
            cancelling ? (
              <ReasonPanel
                title={`Cancel invoice ${sale.invoiceNumber}?`}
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
                  The invoice stays in the records as “Cancelled”; it is not deleted. The customer's khata gets a credit of {formatMoney(sale.grandTotal)} and the
                  stock is put back. This cannot be undone: to sell again, make a new invoice.
                </p>
              </ReasonPanel>
            ) : (
              <button type="button" className="button button-outline" onClick={() => setCancelling(true)}>
                Cancel invoice
              </button>
            )
          ) : (
            <p className="muted small">Only an Admin can cancel an invoice.</p>
          )}
        </div>
      )}
    </article>
  )
}
