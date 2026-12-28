import { useRef, useState, type FormEvent } from 'react'
import { Link, useNavigate, useParams } from 'react-router-dom'
import { apiRequest } from '../../api/apiClient'
import { ApiError, defaultMessage, fieldError } from '../../api/ApiError'
import type { CustomerResponse, PaymentMode, PaymentResponse } from '../../api/types'
import { CustomerContext, CustomerGate } from '../../components/CustomerGate'
import { FormError } from '../../components/Feedback'
import { SelectField, TextField } from '../../components/FormFields'
import { useT } from '../../i18n/i18nContext'
import { todayInIndia } from '../../lib/dates'
import { formatMoney, parseDecimal } from '../../lib/money'
import { PAYMENT_MODE_OPTIONS } from '../../lib/paymentModes'
import { isGuid, newRequestId } from '../../lib/requestId'
import { NotFoundPage } from '../NotFoundPage'

export function PaymentFormPage() {
  const { customerId } = useParams()
  if (!isGuid(customerId)) {
    return <NotFoundPage />
  }
  return <CustomerGate customerId={customerId}>{(customer) => <PaymentForm customer={customer} />}</CustomerGate>
}

type Errors = Partial<Record<'amount' | 'reference', string>>

function PaymentForm({ customer }: { customer: CustomerResponse }) {
  const t = useT()
  const navigate = useNavigate()
  const today = todayInIndia()
  // Same idea as the invoice form: one id per distinct payment, reused only when the SAME payment is sent again.
  const sentRequest = useRef<{ fingerprint: string; id: string } | null>(null)

  const [amount, setAmount] = useState('')
  const [mode, setMode] = useState<PaymentMode>('Cash')
  const [paymentDate, setPaymentDate] = useState(today)
  const [reference, setReference] = useState('')
  const [notes, setNotes] = useState('')
  const [errors, setErrors] = useState<Errors>({})
  const [serverError, setServerError] = useState<ApiError | null>(null)
  const [submitting, setSubmitting] = useState(false)

  const isCheque = mode === 'Cheque'

  function edited<T>(key: keyof Errors | null, setter: (value: T) => void) {
    return (value: T) => {
      setter(value)
      if (key) {
        setErrors((previous) => ({ ...previous, [key]: undefined }))
      }
      setServerError((previous) => (previous?.status === 400 ? null : previous))
    }
  }

  // A hint only: the server decides whether an overpayment is accepted and how the balance changes.
  const typedAmount = parseDecimal(amount, 2)
  const due = customer.balance.balance
  let amountHint: string | undefined
  if (typedAmount !== null && typedAmount > 0) {
    if (due <= 0) {
      amountHint = 'Nothing is due from this customer. This payment will be kept as advance credit, if advance payments are allowed.'
    } else if (typedAmount > due) {
      amountHint = t('More than the {due} due. The extra {extra} will be kept as advance credit, if advance payments are allowed.', {
        due: formatMoney(due),
        extra: formatMoney(Math.round((typedAmount - due) * 100) / 100),
      })
    }
  }

  async function handleSubmit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    if (submitting) {
      return
    }
    const found: Errors = {}
    if (typedAmount === null || typedAmount <= 0) {
      found.amount = 'Enter the amount received, like 5000 or 5000.50.'
    }
    if (isCheque && !reference.trim()) {
      found.reference = 'Enter the cheque number.'
    }
    setErrors(found)
    if (found.amount || found.reference) {
      return
    }

    const payload = {
      customerId: customer.id,
      amount: typedAmount,
      mode,
      paymentDate,
      referenceNumber: reference.trim() || null,
      notes: notes.trim() || null,
    }
    const fingerprint = JSON.stringify(payload)
    if (sentRequest.current?.fingerprint !== fingerprint) {
      sentRequest.current = { fingerprint, id: newRequestId() }
    }

    setSubmitting(true)
    setServerError(null)
    try {
      const payment = await apiRequest<PaymentResponse>('/api/v1/payments', {
        method: 'POST',
        body: { ...payload, clientRequestId: sentRequest.current.id },
      })
      const after = payment.customerBalance
      const balanceText =
        after.status === 'Settled'
          ? t('Nothing is due now.')
          : t(after.status === 'Due' ? '{amount} is still due.' : '{amount} is held as advance.', { amount: formatMoney(Math.abs(after.balance)) })
      navigate(`/customers/${customer.id}`, {
        state: { notice: t('Receipt {number}: {amount} received.', { number: payment.receiptNumber, amount: formatMoney(payment.amount) }) + ' ' + balanceText },
      })
    } catch (caught) {
      setServerError(caught instanceof ApiError ? caught : new ApiError(500, 'Server error', defaultMessage(500)))
      setSubmitting(false)
    }
  }

  return (
    <section aria-label={t('Record payment')}>
      <CustomerContext customer={customer} action="Record payment" />

      <form className="form-card" onSubmit={handleSubmit} noValidate>
        {serverError && (
          <FormError>
            {t(serverError.message)}
            {serverError.isNetworkError && ' ' + t('It is safe to press “Save payment” again: the same payment is never recorded twice.')}
          </FormError>
        )}

        <TextField
          id="payment-amount"
          label="Amount received (₹)"
          required
          inputMode="decimal"
          autoComplete="off"
          value={amount}
          onChange={edited('amount', setAmount)}
          hint={amountHint}
          error={errors.amount ?? fieldError(serverError, 'amount')}
        />
        <SelectField
          id="payment-mode"
          label="Payment mode"
          required
          value={mode}
          onChange={edited('reference', (value: string) => setMode(value as PaymentMode))}
          options={PAYMENT_MODE_OPTIONS}
          error={fieldError(serverError, 'mode')}
        />
        <TextField
          id="payment-date"
          label="Payment date"
          type="date"
          required
          max={today}
          value={paymentDate}
          onChange={edited(null, setPaymentDate)}
          error={fieldError(serverError, 'paymentDate')}
        />
        <TextField
          id="payment-reference"
          label={isCheque ? 'Cheque number' : 'Reference or transaction ID (optional)'}
          required={isCheque}
          maxLength={100}
          autoComplete="off"
          value={reference}
          onChange={edited('reference', setReference)}
          error={errors.reference ?? fieldError(serverError, 'referenceNumber')}
        />
        <TextField id="payment-notes" label="Notes (optional)" multiline rows={2} maxLength={1000} value={notes} onChange={edited(null, setNotes)} error={fieldError(serverError, 'notes')} />

        <div className="button-row">
          <button type="submit" className="button button-primary button-inline" disabled={submitting}>
            {submitting ? t('Saving payment…') : t('Save payment')}
          </button>
          <Link to={`/customers/${customer.id}`} className="button button-outline button-inline">
            {t('Cancel')}
          </Link>
        </div>
      </form>
    </section>
  )
}
