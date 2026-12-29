import { useRef, useState, type FormEvent } from 'react'
import { Link, useNavigate, useParams } from 'react-router-dom'
import { apiRequest } from '../../api/apiClient'
import { ApiError, defaultMessage, fieldError } from '../../api/ApiError'
import type { QuotationResponse } from '../../api/types'
import { FormError, LoadError, Loading } from '../../components/Feedback'
import { TextField } from '../../components/FormFields'
import { useApiData } from '../../hooks/useApiData'
import { useT } from '../../i18n/i18nContext'
import { todayInIndia } from '../../lib/dates'
import { parseDecimal } from '../../lib/money'
import { estimateQuotationLine, formatHundredths } from '../../lib/quotationMath'
import { isGuid } from '../../lib/requestId'
import { NotFoundPage } from '../NotFoundPage'

const MAX_LINES = 100
const DEFAULT_TERMS = 'Final billing as per actual measurement on site.'
const rupeeFormat = new Intl.NumberFormat('en-IN', { maximumFractionDigits: 0 })

/** /quotations/new and /quotations/:quotationId/edit */
export function QuotationFormPage() {
  const { quotationId } = useParams()
  if (quotationId === undefined) {
    return <QuotationForm existing={null} />
  }
  if (!isGuid(quotationId)) {
    return <NotFoundPage />
  }
  return <EditQuotation key={quotationId} quotationId={quotationId} />
}

function EditQuotation({ quotationId }: { quotationId: string }) {
  const { data, error, reload } = useApiData<QuotationResponse>(`/api/v1/quotations/${quotationId}`)
  if (error?.status === 404) {
    return <NotFoundPage />
  }
  if (error) {
    return <LoadError error={error} onRetry={reload} what="this quotation" />
  }
  if (!data) {
    return <Loading what="quotation" />
  }
  if (data.invoice) {
    return <InvoicedQuotation quotation={data} invoice={data.invoice} />
  }
  return <QuotationForm existing={data} />
}

/** An invoiced quotation is kept as billed (the server refuses changes too). */
function InvoicedQuotation({ quotation, invoice }: { quotation: QuotationResponse; invoice: { id: string; invoiceNumber: string } }) {
  const t = useT()
  return (
    <section aria-labelledby="quotation-locked-heading">
      <p>
        <Link to={`/quotations/${quotation.id}`} className="back-link">
          {t('← Back to quotation {number}', { number: quotation.quotationNumber })}
        </Link>
      </p>
      <h1 id="quotation-locked-heading">{t('Edit quotation {number}', { number: quotation.quotationNumber })}</h1>
      <div className="notice notice-warning" role="status">
        <p>
          {t('Invoiced as')} <Link to={`/sales/${invoice.id}`}>{invoice.invoiceNumber}</Link>.{' '}
          {t('An invoiced quotation cannot be changed. To change it, cancel that invoice first.')}
        </p>
      </div>
    </section>
  )
}

interface LineState {
  key: number
  description: string
  length: string
  width: string
  depth: string
  nangs: string
  rate: string
}

type LineField = Exclude<keyof LineState, 'key'>
type LineErrors = Partial<Record<LineField, string>>

const SERVER_KEYS: Record<LineField, string> = {
  description: 'description',
  length: 'lengthInch',
  width: 'widthInch',
  depth: 'depthInch',
  nangs: 'nangs',
  rate: 'rate',
}

function numberText(value: number | null): string {
  return value === null ? '' : String(value)
}

function QuotationForm({ existing }: { existing: QuotationResponse | null }) {
  const t = useT()
  const navigate = useNavigate()
  const today = todayInIndia()
  const nextKey = useRef(existing ? existing.lines.length : 1)

  const [quotationDate, setQuotationDate] = useState(existing?.quotationDate ?? today)
  const [toName, setToName] = useState(existing?.toName ?? '')
  const [toAddress, setToAddress] = useState(existing?.toAddress ?? '')
  const [toPhone, setToPhone] = useState(existing?.toPhone ?? '')
  const [terms, setTerms] = useState(existing?.terms ?? DEFAULT_TERMS)
  const [lines, setLines] = useState<LineState[]>(
    existing
      ? existing.lines.map((line, index) => ({
          key: index,
          description: line.description,
          length: numberText(line.lengthInch),
          width: numberText(line.widthInch),
          depth: numberText(line.depthInch),
          nangs: String(line.nangs),
          rate: numberText(line.rate),
        }))
      : [{ key: 0, description: '', length: '', width: '', depth: '', nangs: '1', rate: '' }],
  )
  const [lineErrors, setLineErrors] = useState<LineErrors[]>([])
  const [toNameError, setToNameError] = useState<string | undefined>()
  const [serverError, setServerError] = useState<ApiError | null>(null)
  const [submitting, setSubmitting] = useState(false)

  function changed() {
    setServerError((previous) => (previous?.status === 400 ? null : previous))
  }

  function updateLine(index: number, field: LineField, value: string) {
    setLines((previous) => previous.map((line, i) => (i === index ? { ...line, [field]: value } : line)))
    setLineErrors((previous) => previous.map((e, i) => (i === index ? { ...e, [field]: undefined } : e)))
    changed()
  }

  function addLine() {
    setLines((previous) => [
      ...previous,
      { key: nextKey.current++, description: '', length: '', width: '', depth: '', nangs: '1', rate: '' },
    ])
  }

  function removeLine(index: number) {
    setLines((previous) => previous.filter((_, i) => i !== index))
    setLineErrors((previous) => previous.filter((_, i) => i !== index))
    changed()
  }

  const estimates = lines.map((line) => estimateQuotationLine(line.length, line.width, line.depth, line.nangs, line.rate))
  const everyLineEstimated = estimates.every((estimate) => estimate !== null)
  const estimatedTotal = estimates.reduce((sum, estimate) => sum + (estimate?.amountRupees ?? 0n), 0n)

  function validate(): LineErrors[] {
    return lines.map((line) => {
      const e: LineErrors = {}
      if (line.description.trim() === '') {
        e.description = 'Enter the item name.'
      }
      for (const [field, message] of [['length', 'Enter the length in inches (up to 2 decimals).'], ['width', 'Enter the width in inches (up to 2 decimals).']] as const) {
        const value = parseDecimal(line[field], 2)
        if (value === null || value <= 0) {
          e[field] = message
        }
      }
      if (line.depth.trim() !== '') {
        const depth = parseDecimal(line.depth, 2)
        if (depth === null || depth <= 0) {
          e.depth = 'Enter the depth in inches, or leave it empty.'
        }
      }
      const nangs = parseDecimal(line.nangs, 0)
      if (nangs === null || nangs < 1) {
        e.nangs = 'Enter a whole number, 1 or more.'
      }
      if (parseDecimal(line.rate, 2) === null) {
        e.rate = 'Enter the rate, like 850.'
      }
      return e
    })
  }

  async function handleSubmit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    if (submitting) {
      return
    }
    const found = validate()
    const nameProblem = toName.trim() === '' ? 'Enter the party name.' : undefined
    setLineErrors(found)
    setToNameError(nameProblem)
    if (nameProblem || found.some((e) => Object.keys(e).length > 0)) {
      return
    }

    const payload = {
      quotationDate,
      toName,
      toAddress: toAddress.trim() || null,
      toPhone: toPhone.trim() || null,
      terms: terms.trim() || null,
      lines: lines.map((line) => ({
        description: line.description,
        lengthInch: parseDecimal(line.length, 2),
        widthInch: parseDecimal(line.width, 2),
        depthInch: line.depth.trim() === '' ? null : parseDecimal(line.depth, 2),
        nangs: parseDecimal(line.nangs, 0),
        rate: parseDecimal(line.rate, 2),
      })),
    }

    setSubmitting(true)
    setServerError(null)
    try {
      const saved = await apiRequest<QuotationResponse>(
        existing ? `/api/v1/quotations/${existing.id}` : '/api/v1/quotations',
        { method: existing ? 'PUT' : 'POST', body: payload },
      )
      navigate(`/quotations/${saved.id}`, {
        state: {
          notice: t(existing ? 'Quotation {number} updated. Grand total {amount}.' : 'Quotation {number} saved. Grand total {amount}.', {
            number: saved.quotationNumber,
            amount: `₹${rupeeFormat.format(saved.grandTotal)}`,
          }),
        },
      })
    } catch (caught) {
      setServerError(caught instanceof ApiError ? caught : new ApiError(500, 'Server error', defaultMessage(500)))
      setSubmitting(false)
    }
  }

  function lineMessage(index: number, field: LineField): string | undefined {
    return lineErrors[index]?.[field] ?? fieldError(serverError, `lines[${index}].${SERVER_KEYS[field]}`)
  }

  const bannerExtra = fieldError(serverError, 'lines')
  const title = existing ? t('Edit quotation {number}', { number: existing.quotationNumber }) : t('New quotation')

  return (
    <section aria-labelledby="quotation-form-heading">
      <p>
        <Link to={existing ? `/quotations/${existing.id}` : '/quotations'} className="back-link">{'← '}{existing ? t('Back to the quotation') : t('All quotations')}</Link>
      </p>
      <h1 id="quotation-form-heading">{title}</h1>

      <form className="form-card form-card-wide" onSubmit={handleSubmit} noValidate>
        {serverError && (
          <FormError>
            {serverError.message}
            {bannerExtra ? ` ${bannerExtra}` : ''}
          </FormError>
        )}

        <div className="quote-party-grid">
          <TextField
            id="quotation-to"
            label="To (party name)"
            required
            maxLength={200}
            value={toName}
            onChange={(value) => {
              setToName(value)
              setToNameError(undefined)
              changed()
            }}
            error={toNameError ?? fieldError(serverError, 'toName')}
          />
          <TextField
            id="quotation-date"
            label="Date"
            type="date"
            required
            max={today}
            value={quotationDate}
            onChange={(value) => {
              setQuotationDate(value)
              changed()
            }}
            error={fieldError(serverError, 'quotationDate')}
          />
          <TextField
            id="quotation-address"
            label="Branch / address (optional)"
            multiline
            rows={2}
            maxLength={500}
            value={toAddress}
            onChange={(value) => {
              setToAddress(value)
              changed()
            }}
            error={fieldError(serverError, 'toAddress')}
          />
          <TextField
            id="quotation-phone"
            label="Party mobile (optional)"
            type="tel"
            inputMode="tel"
            maxLength={30}
            value={toPhone}
            onChange={(value) => {
              setToPhone(value)
              changed()
            }}
            error={fieldError(serverError, 'toPhone')}
          />
        </div>

        <p className="field-hint">
          {t('Size in inches. With depth: Sq. Ft. = L × W × D ÷ 1728 × Nangs. Without depth (shutter, glass, panel): L × W ÷ 144 × Nangs. Amount = Sq. Ft. × Rate.')}
        </p>

        <div className="table-wrap">
          <table className="data-table card-table quote-entry-table">
            <caption className="sr-only">{t('Quotation items')}</caption>
            <thead>
              <tr>
                <th scope="col">#</th>
                <th scope="col">{t('Item description')}</th>
                <th scope="col" className="num">{t('L (inch)')}</th>
                <th scope="col" className="num">{t('W (inch)')}</th>
                <th scope="col" className="num">{t('D (inch)')}</th>
                <th scope="col" className="num">{t('Nangs')}</th>
                <th scope="col" className="num">{t('Rate (₹)')}</th>
                <th scope="col" className="num">{t('Sq. Ft.')}</th>
                <th scope="col" className="num">{t('Amount (₹)')}</th>
                <th scope="col">
                  <span className="sr-only">{t('Remove')}</span>
                </th>
              </tr>
            </thead>
            <tbody>
              {lines.map((line, index) => {
                const estimate = estimates[index]
                const cell = (field: LineField, label: string, inputMode: 'text' | 'decimal' | 'numeric', className = 'num') => {
                  const error = lineMessage(index, field)
                  const id = `q-line-${line.key}-${field}`
                  return (
                    <td className={className} data-label={label} data-title={t(label)}>
                      <input
                        id={id}
                        aria-label={t('{label}, item {number}', { label: t(label), number: index + 1 })}
                        inputMode={inputMode}
                        autoComplete="off"
                        maxLength={field === 'description' ? 200 : 12}
                        value={line[field]}
                        aria-invalid={error ? true : undefined}
                        aria-describedby={error ? `${id}-error` : undefined}
                        onChange={(event) => updateLine(index, field, event.target.value)}
                      />
                      {error && (
                        <p id={`${id}-error`} className="field-error">
                          {t(error)}
                        </p>
                      )}
                    </td>
                  )
                }
                return (
                  <tr key={line.key}>
                    <td data-label="#">{index + 1}</td>
                    {cell('description', 'Item description', 'text', 'quote-desc')}
                    {cell('length', 'Length', 'decimal')}
                    {cell('width', 'Width', 'decimal')}
                    {cell('depth', 'Depth', 'decimal')}
                    {cell('nangs', 'Nangs', 'numeric')}
                    {cell('rate', 'Rate', 'decimal')}
                    <td className="num" data-label="Sq. Ft." data-title={t('Sq. Ft.')}>
                      {estimate ? formatHundredths(estimate.sqFtHundredths) : '—'}
                    </td>
                    <td className="num" data-label="Amount" data-title={t('Amount')}>
                      <strong>{estimate ? rupeeFormat.format(Number(estimate.amountRupees)) : '—'}</strong>
                    </td>
                    <td>
                      <button
                        type="button"
                        className="button button-outline button-small"
                        onClick={() => removeLine(index)}
                        disabled={lines.length === 1}
                        aria-label={t('Remove item {number}', { number: index + 1 })}
                      >
                        ✕
                      </button>
                    </td>
                  </tr>
                )
              })}
            </tbody>
          </table>
        </div>

        <button type="button" className="button button-outline button-inline" onClick={addLine} disabled={lines.length >= MAX_LINES}>
          {t('+ Add item')}
        </button>

        <p className="estimate-total">
          {t('Grand total:')} <strong>{everyLineEstimated ? `₹${rupeeFormat.format(Number(estimatedTotal))}` : '—'}</strong>
          <span className="muted small"> {t('The server works out the final numbers when you save.')}</span>
        </p>

        <TextField
          id="quotation-terms"
          label="Terms & conditions (one per line)"
          multiline
          rows={3}
          maxLength={2000}
          value={terms}
          onChange={(value) => {
            setTerms(value)
            changed()
          }}
          error={fieldError(serverError, 'terms')}
        />

        <div className="button-row">
          <button type="submit" className="button button-primary button-inline" disabled={submitting}>
            {submitting ? t('Saving…') : existing ? t('Save changes') : t('Save quotation')}
          </button>
          <Link to={existing ? `/quotations/${existing.id}` : '/quotations'} className="button button-outline button-inline">
            {t('Cancel')}
          </Link>
        </div>
      </form>
    </section>
  )
}
