import { useRef, useState, type FormEvent } from 'react'
import { Link, useNavigate, useParams } from 'react-router-dom'
import { apiRequest } from '../../api/apiClient'
import { ApiError, defaultMessage, fieldError } from '../../api/ApiError'
import type { CustomerResponse, ItemListItem, SaleResponse } from '../../api/types'
import { CustomerContext, CustomerGate } from '../../components/CustomerGate'
import { FormError } from '../../components/Feedback'
import { TextField } from '../../components/FormFields'
import { ItemPicker } from '../../components/ItemPicker'
import { useT } from '../../i18n/i18nContext'
import { todayInIndia } from '../../lib/dates'
import { formatMoney, formatQuantity, parseDecimal } from '../../lib/money'
import { newRequestId, isGuid } from '../../lib/requestId'
import { estimateLine, paiseToRupees } from '../../lib/saleMath'
import { NotFoundPage } from '../NotFoundPage'

const MAX_LINES = 50

export function SaleFormPage() {
  const { customerId } = useParams()
  if (!isGuid(customerId)) {
    return <NotFoundPage />
  }
  return <CustomerGate customerId={customerId}>{(customer) => <SaleForm customer={customer} />}</CustomerGate>
}

interface LineState {
  key: number
  item: ItemListItem | null
  quantity: string
  unitPrice: string
  discount: string
}

interface LineErrors {
  item?: string
  quantity?: string
  unitPrice?: string
  discount?: string
}

interface FormErrors {
  lines: LineErrors[]
}

function SaleForm({ customer }: { customer: CustomerResponse }) {
  const t = useT()
  const navigate = useNavigate()
  const today = todayInIndia()
  const nextKey = useRef(1)
  // The id sent with the request. The same id is reused when the SAME invoice is sent again after a failure,
  // so a retry can never create a second invoice; any change to the invoice gets a fresh id.
  const sentRequest = useRef<{ fingerprint: string; id: string } | null>(null)

  const [invoiceDate, setInvoiceDate] = useState(today)
  const [notes, setNotes] = useState('')
  const [lines, setLines] = useState<LineState[]>([{ key: 0, item: null, quantity: '1', unitPrice: '', discount: '' }])
  const [errors, setErrors] = useState<FormErrors>({ lines: [] })
  const [serverError, setServerError] = useState<ApiError | null>(null)
  const [submitting, setSubmitting] = useState(false)

  function changed() {
    setServerError((previous) => (previous?.status === 400 ? null : previous))
  }

  /** Changes a line and clears the messages of the boxes that were just changed (a message about an old value must not stay). */
  function updateLine(index: number, patch: Partial<LineState>, clear: ReadonlyArray<keyof LineErrors> = []) {
    setLines((previous) => previous.map((line, i) => (i === index ? { ...line, ...patch } : line)))
    if (clear.length > 0) {
      setErrors((previous) => ({
        ...previous,
        lines: previous.lines.map((e, i) => (i === index ? { ...e, ...Object.fromEntries(clear.map((key) => [key, undefined])) } : e)),
      }))
    }
    changed()
  }

  function chooseItem(index: number, item: ItemListItem | null) {
    // The price starts as the item's selling price (still editable for this invoice only). Choosing an item
    // changes the price box too, so a "Enter the price" message from an earlier try is cleared with it.
    updateLine(index, { item, unitPrice: item ? item.sellingPrice.toFixed(2) : '' }, item ? ['item', 'unitPrice'] : ['item'])
  }

  function addLine() {
    setLines((previous) => [...previous, { key: nextKey.current++, item: null, quantity: '1', unitPrice: '', discount: '' }])
  }

  function removeLine(index: number) {
    setLines((previous) => previous.filter((_, i) => i !== index))
    setErrors((previous) => ({ ...previous, lines: previous.lines.filter((_, i) => i !== index) }))
    changed()
  }

  const estimates = lines.map((line) => (line.item ? estimateLine(line.quantity, line.unitPrice, line.discount) : null))
  const everyLineEstimated = lines.length > 0 && estimates.every((estimate) => estimate !== null && estimate.totalPaise >= 0n)
  const estimatedTotalPaise = estimates.reduce((sum, estimate) => sum + (estimate && estimate.totalPaise >= 0n ? estimate.totalPaise : 0n), 0n)

  function validate(): FormErrors {
    const lineErrors = lines.map((line, index): LineErrors => {
      const lineError: LineErrors = {}
      if (!line.item) {
        lineError.item = 'Choose an item.'
      }
      const quantity = parseDecimal(line.quantity, 3)
      if (quantity === null || quantity <= 0) {
        lineError.quantity = 'Enter a quantity above 0 (up to 3 decimals).'
      }
      const price = parseDecimal(line.unitPrice, 2)
      if (price === null || price <= 0) {
        lineError.unitPrice = 'Enter the price, like 2500 or 2500.50.'
      }
      if (line.discount.trim() !== '' && parseDecimal(line.discount, 2) === null) {
        lineError.discount = 'Enter the discount in rupees, like 100, or leave it empty.'
      } else if ((estimates[index]?.totalPaise ?? 0n) < 0n) {
        lineError.discount = 'The discount is more than the amount of this line.'
      }
      return lineError
    })
    return { lines: lineErrors }
  }

  async function handleSubmit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    if (submitting) {
      return
    }
    const found = validate()
    setErrors(found)
    if (found.lines.some((lineError) => Object.keys(lineError).length > 0)) {
      return
    }

    const payload = {
      customerId: customer.id,
      invoiceDate,
      lines: lines.map((line) => ({
        itemId: line.item?.id,
        quantity: parseDecimal(line.quantity, 3),
        unitPrice: parseDecimal(line.unitPrice, 2),
        discountAmount: line.discount.trim() === '' ? 0 : parseDecimal(line.discount, 2),
      })),
      notes: notes.trim() || null,
    }
    const fingerprint = JSON.stringify(payload)
    if (sentRequest.current?.fingerprint !== fingerprint) {
      sentRequest.current = { fingerprint, id: newRequestId() }
    }

    setSubmitting(true)
    setServerError(null)
    try {
      const sale = await apiRequest<SaleResponse>('/api/v1/sales', {
        method: 'POST',
        body: { ...payload, clientRequestId: sentRequest.current.id },
      })
      navigate(`/customers/${customer.id}`, {
        state: { notice: t('Invoice {number} created for {amount}.', { number: sale.invoiceNumber, amount: formatMoney(sale.grandTotal) }) },
      })
    } catch (caught) {
      setServerError(caught instanceof ApiError ? caught : new ApiError(500, 'Server error', defaultMessage(500)))
      setSubmitting(false)
    }
  }

  function lineMessage(index: number, key: keyof LineErrors, serverKey: string): string | undefined {
    return errors.lines[index]?.[key] ?? fieldError(serverError, `lines[${index}].${serverKey}`)
  }

  const bannerExtra = fieldError(serverError, 'lines')

  return (
    <section aria-label={t('New invoice')}>
      <CustomerContext customer={customer} action="New invoice" />

      <form className="form-card" onSubmit={handleSubmit} noValidate>
        {serverError && (
          <FormError>
            {t(serverError.message)}
            {bannerExtra ? ` ${t(bannerExtra)}` : ''}
            {serverError.isNetworkError && ' ' + t('It is safe to press “Create invoice” again: the same invoice is never created twice.')}
          </FormError>
        )}

        <TextField
          id="sale-date"
          label="Invoice date"
          type="date"
          required
          max={today}
          value={invoiceDate}
          onChange={(value) => {
            setInvoiceDate(value)
            changed()
          }}
          error={fieldError(serverError, 'invoiceDate')}
        />

        {lines.map((line, index) => {
          const estimate = estimates[index]
          const quantity = parseDecimal(line.quantity, 3)
          const shortOnStock = line.item?.tracksStock === true && quantity !== null && quantity > line.item.currentStock
          return (
            <fieldset key={line.key} className="line-card">
              <legend>{t('Item {number}', { number: index + 1 })}</legend>
              <ItemPicker
                id={`line-${line.key}-item`}
                label="Item"
                value={line.item}
                onChange={(item) => chooseItem(index, item)}
                error={lineMessage(index, 'item', 'itemId')}
              />
              <div className="line-grid">
                <TextField
                  id={`line-${line.key}-quantity`}
                  label="Quantity"
                  inputMode="decimal"
                  autoComplete="off"
                  value={line.quantity}
                  onChange={(value) => updateLine(index, { quantity: value }, ['quantity', 'discount'])}
                  error={lineMessage(index, 'quantity', 'quantity')}
                />
                <TextField
                  id={`line-${line.key}-price`}
                  label="Unit price (₹)"
                  inputMode="decimal"
                  autoComplete="off"
                  value={line.unitPrice}
                  onChange={(value) => updateLine(index, { unitPrice: value }, ['unitPrice', 'discount'])}
                  error={lineMessage(index, 'unitPrice', 'unitPrice')}
                />
                <TextField
                  id={`line-${line.key}-discount`}
                  label="Discount (₹, optional)"
                  inputMode="decimal"
                  autoComplete="off"
                  value={line.discount}
                  onChange={(value) => updateLine(index, { discount: value }, ['discount'])}
                  error={lineMessage(index, 'discount', 'discountAmount')}
                />
                <div className="line-total">
                  <span className="small muted">{t('Line total (estimate)')}</span>
                  <strong>{estimate && estimate.totalPaise >= 0n ? formatMoney(paiseToRupees(estimate.totalPaise)) : '—'}</strong>
                </div>
              </div>
              {shortOnStock && line.item && (
                <p className="field-hint" role="status">
                  {t('Only {quantity} {unit} in stock when you chose this item. The invoice will be refused if the stock is not enough.', { quantity: formatQuantity(line.item.currentStock), unit: line.item.unit })}
                </p>
              )}
              <button type="button" className="button button-outline" onClick={() => removeLine(index)} disabled={lines.length === 1}>
                {t('Remove item {number}', { number: index + 1 })}
              </button>
            </fieldset>
          )
        })}

        <button type="button" className="button button-outline" onClick={addLine} disabled={lines.length >= MAX_LINES}>
          {t('+ Add another item')}
        </button>

        <TextField id="sale-notes" label="Notes (optional)" multiline rows={2} maxLength={1000} value={notes} onChange={(value) => { setNotes(value); changed() }} error={fieldError(serverError, 'notes')} />

        <p className="estimate-total">
          {t('Estimated invoice total:')} <strong>{everyLineEstimated ? formatMoney(paiseToRupees(estimatedTotalPaise)) : '—'}</strong>
          <span className="muted small"> {t('The server works out the final amount when you save. No tax is added.')}</span>
        </p>

        <div className="button-row">
          <button type="submit" className="button button-primary button-inline" disabled={submitting}>
            {submitting ? t('Creating invoice…') : t('Create invoice')}
          </button>
          <Link to={`/customers/${customer.id}`} className="button button-outline button-inline">
            {t('Cancel')}
          </Link>
        </div>
      </form>
    </section>
  )
}
