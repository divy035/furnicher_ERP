import { useState } from 'react'
import { Link, useParams } from 'react-router-dom'
import { apiRequest } from '../../api/apiClient'
import { ApiError, defaultMessage } from '../../api/ApiError'
import type { PaymentResponse } from '../../api/types'
import { useIsAdmin } from '../../auth/useAuth'
import { BalanceAmount } from '../../components/BalanceAmount'
import { ExportButtons } from '../../components/ExportButtons'
import { LoadError, Loading, Notice } from '../../components/Feedback'
import { PrintLetterhead } from '../../components/PrintLetterhead'
import { ReasonPanel } from '../../components/ReasonPanel'
import { useApiData } from '../../hooks/useApiData'
import { useFlashNotice } from '../../hooks/useFlashNotice'
import { useT } from '../../i18n/i18nContext'
import { formatDate, formatUtcDate } from '../../lib/dates'
import { formatMoney } from '../../lib/money'
import { modeLabel } from '../../lib/paymentModes'
import { isGuid } from '../../lib/requestId'
import { NotFoundPage } from '../NotFoundPage'

export function PaymentDetailPage() {
  const { paymentId } = useParams()
  if (!isGuid(paymentId)) {
    return <NotFoundPage />
  }
  return <PaymentDetail key={paymentId} paymentId={paymentId} />
}

function PaymentDetail({ paymentId }: { paymentId: string }) {
  const t = useT()
  const isAdmin = useIsAdmin()
  const [notice, dismissNotice] = useFlashNotice()
  const { data: payment, error, reload } = useApiData<PaymentResponse>(`/api/v1/payments/${paymentId}`, { keepPreviousData: true })

  const [reversing, setReversing] = useState(false)
  const [busy, setBusy] = useState(false)
  const [reverseError, setReverseError] = useState<ApiError | null>(null)
  const [doneNotice, setDoneNotice] = useState<string | null>(null)

  if (error?.status === 404) {
    return <NotFoundPage />
  }
  if (error) {
    return <LoadError error={error} onRetry={reload} what="this receipt" />
  }
  if (!payment) {
    return <Loading what="receipt" />
  }

  async function reversePayment(reason: string) {
    setBusy(true)
    setReverseError(null)
    try {
      const reversed = await apiRequest<PaymentResponse>(`/api/v1/payments/${paymentId}/reverse`, { method: 'POST', body: { reason } })
      setReversing(false)
      setDoneNotice(t('Receipt {number} reversed. {amount} is due from the customer again.', { number: reversed.receiptNumber, amount: formatMoney(reversed.amount) }))
      reload()
    } catch (caught) {
      if (caught instanceof ApiError && caught.status === 409) {
        // Someone reversed it a moment ago: say so and show the receipt as it is now.
        setReversing(false)
        setDoneNotice(caught.message)
        reload()
      } else {
        setReverseError(caught instanceof ApiError ? caught : new ApiError(500, 'Server error', defaultMessage(500)))
      }
    } finally {
      setBusy(false)
    }
  }

  const reversed = payment.status === 'Reversed'
  const balance = payment.customerBalance

  return (
    <article aria-labelledby="payment-heading" className="document">
      <p className="no-print">
        <Link to="/payments" className="back-link">{t('← All receipts')}</Link>
      </p>

      {notice && <Notice onDismiss={dismissNotice}>{notice}</Notice>}
      {doneNotice && <Notice onDismiss={() => setDoneNotice(null)}>{doneNotice}</Notice>}

      <PrintLetterhead />
      <div className="page-head">
        <div>
          <h1 id="payment-heading">{t('Receipt {number}', { number: payment.receiptNumber })}</h1>
          <p className="muted">
            {formatDate(payment.paymentDate)}
            {reversed && <span className="tag tag-warning"> {t('Reversed')}</span>}
          </p>
        </div>
        <div className="button-row no-print">
          <button type="button" className="button button-outline button-inline" onClick={() => window.print()}>
            {t('Print')}
          </button>
        </div>
      </div>
      <ExportButtons base={`/api/v1/payments/${paymentId}/export`} fileStem={`receipt-${payment.receiptNumber}`} />

      <dl className="balance-summary" aria-label={t('Receipt summary')}>
        <div className="balance-main">
          <dt>{t('Amount received')}</dt>
          <dd>{formatMoney(payment.amount)}</dd>
        </div>
        <div>
          <dt>{t('Paid by')}</dt>
          <dd>{t(modeLabel(payment.mode))}</dd>
        </div>
        <div>
          <dt>{t("Customer's balance now")}</dt>
          <dd>
            <BalanceAmount balance={balance.balance} status={balance.status} />
          </dd>
        </div>
      </dl>

      <dl className="profile-list" aria-label={t('Receipt details')}>
        <div>
          <dt>{t('Customer')}</dt>
          <dd>
            <Link to={`/customers/${payment.customer.id}`}>{payment.customer.name}</Link>
            <br />
            <span className="muted small">
              {payment.customer.code} · {payment.customer.phone}
            </span>
          </dd>
        </div>
        {payment.referenceNumber && (
          <div>
            <dt>{t('Reference / transaction ID')}</dt>
            <dd>{payment.referenceNumber}</dd>
          </div>
        )}
        {payment.notes && (
          <div>
            <dt>{t('Notes')}</dt>
            <dd className="preserve-lines">{payment.notes}</dd>
          </div>
        )}
        <div>
          <dt>{t('Recorded')}</dt>
          <dd>
            {formatUtcDate(payment.createdAtUtc)}
            {payment.createdBy && ' ' + t('by {name}', { name: payment.createdBy })}
          </dd>
        </div>
      </dl>

      {reversed && (
        <div className="notice notice-warning" role="group" aria-label={t('Reversal')}>
          <div>
            <p className="confirm-title">{t('This payment was reversed.')}</p>
            <p>
              {t('Reason:')} <span className="preserve-lines">{payment.reversalReason}</span>
            </p>
            <p className="muted small">
              {payment.reversalDate && t('On {date}', { date: formatDate(payment.reversalDate) })}
              {payment.reversedBy && ' ' + t('by {name}', { name: payment.reversedBy })}.{' '}
              {t('The amount above stays on record; the khata has an equal debit, so it no longer counts as received.')}
            </p>
          </div>
        </div>
      )}

      {!reversed && (
        <div className="admin-actions no-print">
          {isAdmin ? (
            reversing ? (
              <ReasonPanel
                title={t('Reverse receipt {number}?', { number: payment.receiptNumber })}
                confirmLabel="Yes, reverse payment"
                busyLabel="Reversing…"
                busy={busy}
                error={reverseError}
                onConfirm={reversePayment}
                onCancel={() => {
                  setReversing(false)
                  setReverseError(null)
                }}
              >
                <p>
                  {t(
                    'Use this when a payment was recorded by mistake or did not clear (for example a cheque bounced). The receipt stays in the records as “Reversed”; it is not deleted. {amount} becomes due from the customer again. This cannot be undone: if the money does arrive later, record a new payment.',
                    { amount: formatMoney(payment.amount) },
                  )}
                </p>
              </ReasonPanel>
            ) : (
              <button type="button" className="button button-outline" onClick={() => setReversing(true)}>
                {t('Reverse payment')}
              </button>
            )
          ) : (
            <p className="muted small">{t('Only an Admin can reverse a payment.')}</p>
          )}
        </div>
      )}
    </article>
  )
}
