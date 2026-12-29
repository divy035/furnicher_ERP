import { useState, type FormEvent } from 'react'
import { Link, useNavigate, useParams } from 'react-router-dom'
import { apiRequest } from '../../api/apiClient'
import { ApiError, defaultMessage, fieldError } from '../../api/ApiError'
import type { CustomerResponse, LedgerEntry } from '../../api/types'
import { useIsAdmin } from '../../auth/useAuth'
import { CustomerContext, CustomerGate } from '../../components/CustomerGate'
import { FormError } from '../../components/Feedback'
import { SelectField, TextField } from '../../components/FormFields'
import { useT } from '../../i18n/i18nContext'
import { todayInIndia } from '../../lib/dates'
import { formatMoney, parseDecimal } from '../../lib/money'
import { isGuid } from '../../lib/requestId'
import { NotFoundPage } from '../NotFoundPage'

export function AdjustmentFormPage() {
  const { customerId } = useParams()
  const isAdmin = useIsAdmin()
  const t = useT()
  if (!isGuid(customerId)) {
    return <NotFoundPage />
  }
  if (!isAdmin) {
    return (
      <section>
        <h1>{t('Only an Admin can add an adjustment')}</h1>
        <p>{t("An adjustment changes a customer's balance without a sale or payment, so it is limited to Admins. Ask an Admin to add it.")}</p>
        <p>
          <Link to={`/customers/${customerId}`} className="back-link">{t('← Back to the customer')}</Link>
        </p>
      </section>
    )
  }
  return <CustomerGate customerId={customerId}>{(customer) => <AdjustmentForm customer={customer} />}</CustomerGate>
}

const DIRECTION_OPTIONS = [
  { value: 'IncreaseDue', label: 'Increase due: the customer owes more' },
  { value: 'DecreaseDue', label: 'Decrease due: the customer owes less (or has more advance)' },
]

type Errors = Partial<Record<'amount' | 'reason' | 'date', string>>

function AdjustmentForm({ customer }: { customer: CustomerResponse }) {
  const t = useT()
  const navigate = useNavigate()
  const today = todayInIndia()

  const [direction, setDirection] = useState('IncreaseDue')
  const [amount, setAmount] = useState('')
  const [entryDate, setEntryDate] = useState(today)
  const [reason, setReason] = useState('')
  const [errors, setErrors] = useState<Errors>({})
  const [serverError, setServerError] = useState<ApiError | null>(null)
  const [submitting, setSubmitting] = useState(false)

  function edited<T>(key: keyof Errors | null, setter: (value: T) => void) {
    return (value: T) => {
      setter(value)
      if (key) {
        setErrors((previous) => ({ ...previous, [key]: undefined }))
      }
      setServerError((previous) => (previous?.status === 400 ? null : previous))
    }
  }

  async function handleSubmit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    if (submitting) {
      return
    }
    const typedAmount = parseDecimal(amount, 2)
    const found: Errors = {}
    if (typedAmount === null || typedAmount <= 0) {
      found.amount = 'Enter the amount above 0 with at most 2 decimals, like 500 or 500.50.'
    }
    if (reason.trim().length < 5) {
      found.reason = 'Write a reason of at least 5 characters, so the khata makes sense later.'
    }
    if (!entryDate) {
      found.date = 'Choose the date of the adjustment.'
    }
    setErrors(found)
    if (found.amount || found.reason || found.date) {
      return
    }

    setSubmitting(true)
    setServerError(null)
    try {
      const entry = await apiRequest<LedgerEntry>(`/api/v1/customers/${customer.id}/ledger/adjustments`, {
        method: 'POST',
        body: { direction, amount: typedAmount, entryDate, reason: reason.trim() },
      })
      const amountNow = formatMoney(Math.abs(entry.balance))
      const after =
        entry.balanceStatus === 'Settled'
          ? t('Nothing is due now.')
          : t(entry.balanceStatus === 'Due' ? 'Balance now: {amount} due.' : 'Balance now: {amount} advance.', { amount: amountNow })
      const added = entry.referenceNumber ? t('Adjustment {number} added.', { number: entry.referenceNumber }) : t('Adjustment added.')
      navigate(`/customers/${customer.id}`, { state: { notice: `${added} ${after}` } })
    } catch (caught) {
      setServerError(caught instanceof ApiError ? caught : new ApiError(500, 'Server error', defaultMessage(500)))
      setSubmitting(false)
    }
  }

  return (
    <section aria-label={t('Add adjustment')}>
      <CustomerContext customer={customer} action="Add adjustment" />
      <p className="muted">
        {t('Use this only to correct the khata, for example a wrong old balance or a goodwill write-off. It appears in the khata with your reason and cannot be deleted; it can only be reversed.')}
      </p>

      <form className="form-card" onSubmit={handleSubmit} noValidate>
        {serverError && (
          <FormError>
            {t(serverError.message)}
            {serverError.isNetworkError && ' ' + t("If you are not sure whether it was saved, look at the customer's khata before trying again, so it is not added twice.")}
          </FormError>
        )}

        <SelectField
          id="adjustment-direction"
          label="What should change"
          required
          value={direction}
          onChange={edited(null, setDirection)}
          options={DIRECTION_OPTIONS}
          error={fieldError(serverError, 'direction')}
        />
        <TextField
          id="adjustment-amount"
          label="Amount (₹)"
          required
          inputMode="decimal"
          autoComplete="off"
          value={amount}
          onChange={edited('amount', setAmount)}
          error={errors.amount ?? fieldError(serverError, 'amount')}
        />
        <TextField
          id="adjustment-date"
          label="Date"
          type="date"
          required
          max={today}
          value={entryDate}
          onChange={edited('date', setEntryDate)}
          error={errors.date ?? fieldError(serverError, 'entryDate')}
        />
        <TextField
          id="adjustment-reason"
          label="Reason"
          required
          multiline
          rows={2}
          maxLength={400}
          value={reason}
          onChange={edited('reason', setReason)}
          hint="Kept in the khata with your name and the date."
          error={errors.reason ?? fieldError(serverError, 'reason')}
        />

        <div className="button-row">
          <button type="submit" className="button button-primary button-inline" disabled={submitting}>
            {submitting ? t('Saving adjustment…') : t('Save adjustment')}
          </button>
          <Link to={`/customers/${customer.id}`} className="button button-outline button-inline">
            {t('Cancel')}
          </Link>
        </div>
      </form>
    </section>
  )
}
