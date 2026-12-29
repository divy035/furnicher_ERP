import { useState, type FormEvent } from 'react'
import { Link, useNavigate, useParams, useSearchParams } from 'react-router-dom'
import { apiRequest } from '../../api/apiClient'
import { ApiError, defaultMessage, fieldError } from '../../api/ApiError'
import type { CustomerResponse } from '../../api/types'
import { FormError, LoadError, Loading } from '../../components/Feedback'
import { SelectField, TextField } from '../../components/FormFields'
import { useApiData } from '../../hooks/useApiData'
import { useT } from '../../i18n/i18nContext'
import { todayInIndia } from '../../lib/dates'
import { isGuid } from '../../lib/requestId'
import { parseDecimal } from '../../lib/money'
import { NotFoundPage } from '../NotFoundPage'

/** One screen for both "New customer" (/customers/new) and "Edit customer" (/customers/:id/edit). */
export function CustomerFormPage() {
  const { customerId } = useParams()
  if (customerId === undefined) {
    return <CustomerForm customer={null} onReload={() => undefined} />
  }
  if (!isGuid(customerId)) {
    return <NotFoundPage />
  }
  return <EditCustomer customerId={customerId} />
}

function EditCustomer({ customerId }: { customerId: string }) {
  const { data, error, reload } = useApiData<CustomerResponse>(`/api/v1/customers/${customerId}`, { keepPreviousData: true })

  if (error?.status === 404) {
    return <NotFoundPage />
  }
  if (error) {
    return <LoadError error={error} onRetry={reload} what="this customer" />
  }
  if (!data) {
    return <Loading what="customer" />
  }
  // key: when newer data arrives (after "Load the latest version") the form starts again from it.
  return <CustomerForm key={data.rowVersion} customer={data} onReload={reload} />
}

const OPENING_TYPE_OPTIONS = [
  { value: 'Due', label: 'Due: the customer owed us this amount' },
  { value: 'Advance', label: 'Advance: the customer had paid us this amount in advance' },
]

type Errors = Partial<Record<'name' | 'phone' | 'email' | 'address' | 'notes' | 'openingAmount' | 'openingType' | 'openingDate' | 'openingNote', string>>

/** Text from the address bar used to pre-fill a box: trimmed and never longer than the box allows. */
function prefill(params: URLSearchParams, key: string, max: number): string {
  return (params.get(key) ?? '').trim().slice(0, max)
}

function CustomerForm({ customer, onReload }: { customer: CustomerResponse | null; onReload: () => void }) {
  const t = useT()
  const navigate = useNavigate()
  const [params] = useSearchParams()
  const editing = customer !== null
  const today = todayInIndia()
  // "New customer" opened from "Make invoice" of a quotation: start with the party's details and go back there after saving.
  const forQuotationParam = editing ? undefined : (params.get('forQuotation') ?? undefined)
  const forQuotation = isGuid(forQuotationParam) ? forQuotationParam : null

  const [name, setName] = useState(customer?.name ?? (forQuotation ? prefill(params, 'name', 200) : ''))
  const [phone, setPhone] = useState(customer?.phone ?? (forQuotation ? prefill(params, 'phone', 20) : ''))
  const [email, setEmail] = useState(customer?.email ?? '')
  const [address, setAddress] = useState(customer?.address ?? (forQuotation ? prefill(params, 'address', 500) : ''))
  const [notes, setNotes] = useState(customer?.notes ?? '')
  const [openingAmount, setOpeningAmount] = useState('')
  const [openingType, setOpeningType] = useState('Due')
  const [openingDate, setOpeningDate] = useState(today)
  const [openingNote, setOpeningNote] = useState('')
  const [allowDuplicatePhone, setAllowDuplicatePhone] = useState(false)

  const [localErrors, setLocalErrors] = useState<Errors>({})
  const [serverError, setServerError] = useState<ApiError | null>(null)
  const [submitting, setSubmitting] = useState(false)

  // Editing a box clears that box's error. A server "invalid field" error goes away once the user starts fixing things,
  // and changing the phone number withdraws the "this phone is already used" question.
  function edited<T>(key: keyof Errors, setter: (value: T) => void) {
    return (value: T) => {
      setter(value)
      setLocalErrors((previous) => ({ ...previous, [key]: undefined }))
      setServerError((previous) => (previous?.status === 400 || (key === 'phone' && previous?.code === 'duplicate_phone') ? null : previous))
      if (key === 'phone') {
        setAllowDuplicatePhone(false)
      }
    }
  }

  const duplicatePhone = serverError?.code === 'duplicate_phone'
  const changedByOthers = serverError?.code === 'stale_data'

  function errorFor(key: keyof Errors, ...serverKeys: string[]): string | undefined {
    return localErrors[key] ?? fieldError(serverError, ...serverKeys)
  }

  function validate(): Errors {
    const errors: Errors = {}
    if (!name.trim()) {
      errors.name = 'Enter the customer name.'
    }
    if (!phone.trim()) {
      errors.phone = 'Enter a phone number, for example 98765 43210.'
    }
    if (!editing && openingAmount.trim() !== '') {
      const amount = parseDecimal(openingAmount, 2)
      if (amount === null || amount <= 0) {
        errors.openingAmount = 'Enter an amount above 0 with at most 2 decimals, like 5000 or 5000.50.'
      }
      if (!openingDate) {
        errors.openingDate = 'Choose the date this amount is as of.'
      }
    }
    return errors
  }

  async function handleSubmit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    if (submitting) {
      return
    }
    const errors = validate()
    setLocalErrors(errors)
    if (Object.values(errors).some(Boolean)) {
      return
    }

    const profile = {
      name: name.trim(),
      phone: phone.trim(),
      email: email.trim() || null,
      address: address.trim() || null,
      notes: notes.trim() || null,
      allowDuplicatePhone,
    }

    setSubmitting(true)
    setServerError(null)
    try {
      const saved = customer
        ? await apiRequest<CustomerResponse>(`/api/v1/customers/${customer.id}`, {
            method: 'PUT',
            body: { ...profile, rowVersion: customer.rowVersion },
          })
        : await apiRequest<CustomerResponse>('/api/v1/customers', {
            method: 'POST',
            body: {
              ...profile,
              openingBalance:
                openingAmount.trim() === ''
                  ? null
                  : {
                      amount: parseDecimal(openingAmount, 2),
                      type: openingType,
                      asOfDate: openingDate,
                      note: openingNote.trim() || null,
                    },
            },
          })
      const notice = customer ? t('Customer details saved.') : t('Customer {code} ({name}) added.', { code: saved.code, name: saved.name })
      navigate(forQuotation ? `/quotations/${forQuotation}/invoice?customerId=${saved.id}` : `/customers/${saved.id}`, {
        state: { notice },
      })
    } catch (caught) {
      setServerError(caught instanceof ApiError ? caught : new ApiError(500, 'Server error', defaultMessage(500)))
      setSubmitting(false)
    }
  }

  const backTo = customer ? `/customers/${customer.id}` : forQuotation ? `/quotations/${forQuotation}/invoice` : '/customers'

  return (
    <section aria-labelledby="form-heading">
      <p>
        <Link to={backTo} className="back-link">{customer ? t('← Back to {name}', { name: customer.name }) : t('← Back to customers')}</Link>
      </p>
      <h1 id="form-heading">{customer ? t('Edit {name}', { name: customer.name }) : t('New customer')}</h1>
      {customer && (
        <p className="muted">
          {t('Customer code {code}. The code and the balance cannot be changed here; the balance is worked out from sales and payments.', { code: customer.code })}
        </p>
      )}

      <form className="form-card" onSubmit={handleSubmit} noValidate>
        {serverError && !duplicatePhone && (
          <FormError>
            {t(serverError.message)}
            {changedByOthers && (
              <>
                {' '}
                <button type="button" className="button button-outline" onClick={onReload}>
                  {t('Load the latest version')}
                </button>
              </>
            )}
          </FormError>
        )}

        <TextField id="customer-name" label="Name" required value={name} onChange={edited('name', setName)} maxLength={200} autoComplete="off" error={errorFor('name', 'name')} />
        <TextField
          id="customer-phone"
          label="Phone"
          required
          type="tel"
          inputMode="tel"
          value={phone}
          onChange={edited('phone', setPhone)}
          maxLength={30}
          autoComplete="off"
          hint="For example 98765 43210 or +91 98765 43210"
          error={errorFor('phone', 'phone') ?? (duplicatePhone ? serverError?.message : undefined)}
        />
        {duplicatePhone && (
          <div className="field">
            <label className="checkbox-label">
              <input type="checkbox" checked={allowDuplicatePhone} onChange={(event) => setAllowDuplicatePhone(event.target.checked)} />
              {t('Save anyway: this phone number may be shared with another customer')}
            </label>
          </div>
        )}
        <TextField id="customer-email" label="Email (optional)" type="email" inputMode="email" value={email} onChange={edited('email', setEmail)} maxLength={254} autoComplete="off" error={errorFor('email', 'email')} />
        <TextField id="customer-address" label="Address (optional)" multiline rows={3} value={address} onChange={edited('address', setAddress)} maxLength={500} error={errorFor('address', 'address')} />
        <TextField id="customer-notes" label="Notes (optional)" multiline rows={3} value={notes} onChange={edited('notes', setNotes)} maxLength={1000} error={errorFor('notes', 'notes')} />

        {!editing && (
          <fieldset className="form-section">
            <legend>{t('Opening balance (optional)')}</legend>
            <p className="muted small">
              {t('Only fill this in if the customer already owed money (or had paid in advance) before you started using this app. It is saved as a dated entry in their khata and cannot be typed over later.')}
            </p>
            <TextField
              id="opening-amount"
              label="Amount (₹)"
              inputMode="decimal"
              value={openingAmount}
              onChange={edited('openingAmount', setOpeningAmount)}
              autoComplete="off"
              error={errorFor('openingAmount', 'openingBalance.amount')}
            />
            <SelectField
              id="opening-type"
              label="This amount is"
              value={openingType}
              onChange={setOpeningType}
              options={OPENING_TYPE_OPTIONS}
              error={errorFor('openingType', 'openingBalance.type')}
            />
            <TextField
              id="opening-date"
              label="As of date"
              type="date"
              max={today}
              value={openingDate}
              onChange={edited('openingDate', setOpeningDate)}
              error={errorFor('openingDate', 'openingBalance.asOfDate')}
            />
            <TextField
              id="opening-note"
              label="Note (optional)"
              value={openingNote}
              onChange={edited('openingNote', setOpeningNote)}
              maxLength={300}
              error={errorFor('openingNote', 'openingBalance.note')}
            />
          </fieldset>
        )}

        <div className="button-row">
          <button type="submit" className="button button-primary button-inline" disabled={submitting}>
            {submitting ? t('Saving…') : t('Save customer')}
          </button>
          <Link to={backTo} className="button button-outline button-inline">
            {t('Cancel')}
          </Link>
        </div>
      </form>
    </section>
  )
}
