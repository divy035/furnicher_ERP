import { useState, type FormEvent } from 'react'
import { apiRequest } from '../../api/apiClient'
import { ApiError, defaultMessage, fieldError } from '../../api/ApiError'
import type { ItemResponse, StockChangeResponse } from '../../api/types'
import { FormError } from '../../components/Feedback'
import { SelectField, TextField } from '../../components/FormFields'
import { useT } from '../../i18n/i18nContext'
import { todayInIndia } from '../../lib/dates'
import { parseDecimal } from '../../lib/money'

interface StockFormProps {
  item: ItemResponse
  onDone: (change: StockChangeResponse) => void
  onCancel: () => void
}

type Errors = Partial<Record<'quantity' | 'reason' | 'date', string>>

const NETWORK_HINT =
  'If you are not sure whether it was saved, look at the stock history below before trying again, so the stock is not changed twice.'

/** Add stock that arrived (for example a delivery from the supplier). Staff and Admin. */
export function ReceiveStockForm({ item, onDone, onCancel }: StockFormProps) {
  const t = useT()
  const today = todayInIndia()
  const [quantity, setQuantity] = useState('')
  const [date, setDate] = useState(today)
  const [note, setNote] = useState('')
  const [errors, setErrors] = useState<Errors>({})
  const [serverError, setServerError] = useState<ApiError | null>(null)
  const [submitting, setSubmitting] = useState(false)

  async function handleSubmit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    if (submitting) {
      return
    }
    const amount = parseDecimal(quantity, 3)
    const found: Errors = {}
    if (amount === null || amount <= 0) {
      found.quantity = 'Enter the quantity received, above 0 (up to 3 decimals).'
    }
    setErrors(found)
    if (found.quantity) {
      return
    }

    setSubmitting(true)
    setServerError(null)
    try {
      const change = await apiRequest<StockChangeResponse>(`/api/v1/items/${item.id}/stock/receive`, {
        method: 'POST',
        body: { quantity: amount, date, note: note.trim() || null },
      })
      onDone(change)
    } catch (caught) {
      setServerError(caught instanceof ApiError ? caught : new ApiError(500, 'Server error', defaultMessage(500)))
      setSubmitting(false)
    }
  }

  return (
    <form className="form-card" onSubmit={handleSubmit} noValidate aria-label={t('Receive stock')}>
      <h2>{t('Receive stock')}</h2>
      {serverError && (
        <FormError>
          {t(serverError.message)}
          {serverError.isNetworkError && ' ' + t(NETWORK_HINT)}
        </FormError>
      )}
      <TextField
        id="receive-quantity"
        label={t('Quantity received ({unit})', { unit: item.unit })}
        required
        inputMode="decimal"
        autoComplete="off"
        value={quantity}
        onChange={(value) => {
          setQuantity(value)
          setErrors({})
        }}
        error={errors.quantity ?? fieldError(serverError, 'quantity')}
      />
      <TextField id="receive-date" label="Date received" type="date" required max={today} value={date} onChange={setDate} error={fieldError(serverError, 'date')} />
      <TextField id="receive-note" label="Note (optional)" maxLength={400} value={note} onChange={setNote} hint="For example the supplier or the delivery challan number." error={fieldError(serverError, 'note')} />
      <div className="button-row">
        <button type="submit" className="button button-primary button-inline" disabled={submitting}>
          {submitting ? t('Saving…') : t('Add to stock')}
        </button>
        <button type="button" className="button button-outline button-inline" onClick={onCancel} disabled={submitting}>
          {t('Cancel')}
        </button>
      </div>
    </form>
  )
}

const DIRECTIONS = [
  { value: 'Decrease', label: 'Decrease: stock is lower than the book says (damaged, lost, miscounted)' },
  { value: 'Increase', label: 'Increase: stock is higher than the book says' },
]

/** Correct the stock count with a permanent reason. Admin only. */
export function AdjustStockForm({ item, onDone, onCancel }: StockFormProps) {
  const t = useT()
  const today = todayInIndia()
  const [direction, setDirection] = useState('Decrease')
  const [quantity, setQuantity] = useState('')
  const [date, setDate] = useState(today)
  const [reason, setReason] = useState('')
  const [errors, setErrors] = useState<Errors>({})
  const [serverError, setServerError] = useState<ApiError | null>(null)
  const [submitting, setSubmitting] = useState(false)

  async function handleSubmit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    if (submitting) {
      return
    }
    const amount = parseDecimal(quantity, 3)
    const found: Errors = {}
    if (amount === null || amount <= 0) {
      found.quantity = 'Enter the quantity to add or remove, above 0 (up to 3 decimals).'
    }
    if (reason.trim().length < 5) {
      found.reason = 'Write a reason of at least 5 characters, so the history makes sense later.'
    }
    setErrors(found)
    if (found.quantity || found.reason) {
      return
    }

    setSubmitting(true)
    setServerError(null)
    try {
      const change = await apiRequest<StockChangeResponse>(`/api/v1/items/${item.id}/stock/adjust`, {
        method: 'POST',
        body: { direction, quantity: amount, date, reason: reason.trim() },
      })
      onDone(change)
    } catch (caught) {
      setServerError(caught instanceof ApiError ? caught : new ApiError(500, 'Server error', defaultMessage(500)))
      setSubmitting(false)
    }
  }

  return (
    <form className="form-card" onSubmit={handleSubmit} noValidate aria-label={t('Adjust stock')}>
      <h2>{t('Adjust stock')}</h2>
      <p className="muted small">
        {t('Use this only to correct a mistake. The change and your reason stay in the stock history forever. Stock that arrived from a supplier is added with “Receive stock”.')}
      </p>
      {serverError && (
        <FormError>
          {t(serverError.message)}
          {serverError.isNetworkError && ' ' + t(NETWORK_HINT)}
        </FormError>
      )}
      <SelectField id="adjust-direction" label="What happened" required value={direction} onChange={setDirection} options={DIRECTIONS} error={fieldError(serverError, 'direction')} />
      <TextField
        id="adjust-quantity"
        label={t('Quantity ({unit})', { unit: item.unit })}
        required
        inputMode="decimal"
        autoComplete="off"
        value={quantity}
        onChange={(value) => {
          setQuantity(value)
          setErrors((previous) => ({ ...previous, quantity: undefined }))
        }}
        error={errors.quantity ?? fieldError(serverError, 'quantity')}
      />
      <TextField id="adjust-date" label="Date" type="date" required max={today} value={date} onChange={setDate} error={fieldError(serverError, 'date')} />
      <TextField
        id="adjust-reason"
        label="Reason"
        required
        multiline
        rows={2}
        maxLength={400}
        value={reason}
        onChange={(value) => {
          setReason(value)
          setErrors((previous) => ({ ...previous, reason: undefined }))
        }}
        error={errors.reason ?? fieldError(serverError, 'reason')}
      />
      <div className="button-row">
        <button type="submit" className="button button-primary button-inline" disabled={submitting}>
          {submitting ? t('Saving…') : t('Save adjustment')}
        </button>
        <button type="button" className="button button-outline button-inline" onClick={onCancel} disabled={submitting}>
          {t('Cancel')}
        </button>
      </div>
    </form>
  )
}
