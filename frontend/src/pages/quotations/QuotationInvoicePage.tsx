import { useState, type FormEvent } from 'react'
import { Link, useNavigate, useParams, useSearchParams } from 'react-router-dom'
import { apiRequest } from '../../api/apiClient'
import { ApiError, defaultMessage, fieldError } from '../../api/ApiError'
import type {
  ConvertQuotationRequest,
  CustomerListItem,
  CustomerResponse,
  ItemListItem,
  ItemResponse,
  PagedResult,
  QuotationResponse,
  SaleResponse,
} from '../../api/types'
import { BackLink } from '../../components/BackLink'
import { FormError, LoadError, Loading, Notice } from '../../components/Feedback'
import { SelectField, TextField } from '../../components/FormFields'
import { useApiData } from '../../hooks/useApiData'
import { useDebouncedValue } from '../../hooks/useDebouncedValue'
import { useFlashNotice } from '../../hooks/useFlashNotice'
import { useCellLabel, useT } from '../../i18n/i18nContext'
import { formatDate, todayInIndia } from '../../lib/dates'
import { formatMoney } from '../../lib/money'
import { quotationLineText } from '../../lib/quotationLineText'
import { isGuid } from '../../lib/requestId'
import { NotFoundPage } from '../NotFoundPage'

export function QuotationInvoicePage() {
  const { quotationId } = useParams()
  if (!isGuid(quotationId)) {
    return <NotFoundPage />
  }
  return <QuotationInvoice key={quotationId} quotationId={quotationId} />
}

/**
 * Quotation → invoice. The quotation only names a party, so the user picks (or adds) the customer whose khata is
 * charged, and the work item every line is billed as (one that keeps no stock). The lines and total stay exactly
 * as quoted; the server does the work in one transaction and refuses a second invoice for the same quotation.
 */
function QuotationInvoice({ quotationId }: { quotationId: string }) {
  const t = useT()
  const quotation = useApiData<QuotationResponse>(`/api/v1/quotations/${quotationId}`)

  if (quotation.error?.status === 404) {
    return <NotFoundPage />
  }
  if (quotation.error) {
    return <LoadError error={quotation.error} onRetry={quotation.reload} what="this quotation" />
  }
  const q = quotation.data
  if (!q) {
    return <Loading what="quotation" />
  }

  if (q.invoice) {
    return (
      <section aria-labelledby="quotation-invoice-heading">
        <BackLink to={`/quotations/${q.id}`}>{t('← Back to quotation {number}', { number: q.quotationNumber })}</BackLink>
        <h1 id="quotation-invoice-heading">{t('Make invoice from {number}', { number: q.quotationNumber })}</h1>
        <div className="notice notice-success" role="status">
          <p>
            {t('This quotation is already invoiced as')} <Link to={`/sales/${q.invoice.id}`}>{q.invoice.invoiceNumber}</Link>.
          </p>
        </div>
      </section>
    )
  }
  return <ConvertForm quotation={q} onStale={quotation.reload} />
}

function ConvertForm({ quotation: q, onStale }: { quotation: QuotationResponse; onStale: () => void }) {
  const t = useT()
  const cell = useCellLabel()
  const navigate = useNavigate()
  const [params] = useSearchParams()
  const [notice, dismissNotice] = useFlashNotice()
  const today = todayInIndia()

  // Customer: picked from the list, or the one just added on "New customer" (it comes back as ?customerId=).
  const returnedParam = params.get('customerId') ?? undefined
  const returnedId = isGuid(returnedParam) ? returnedParam : null
  const returned = useApiData<CustomerResponse>(returnedId ? `/api/v1/customers/${returnedId}` : null)
  const [picked, setPicked] = useState<{ id: string; code: string; name: string; phone: string } | null>(null)
  const customer = picked ?? (returned.data && returned.data.isActive ? returned.data : null)

  const [text, setText] = useState(q.toPhone ?? q.toName)
  const search = useDebouncedValue(text.trim(), 300)
  const customers = useApiData<PagedResult<CustomerListItem>>(
    customer
      ? null
      : `/api/v1/customers?${new URLSearchParams({ ...(search ? { search } : {}), status: 'Active', sortBy: 'Name', sortDirection: 'Asc', page: '1', pageSize: '5' })}`,
    { keepPreviousData: true },
  )

  // Work item: active items that keep no stock.
  const workItems = useApiData<PagedResult<ItemListItem>>('/api/v1/items?status=Active&stock=NotTracked&sortBy=Name&sortDirection=Asc&page=1&pageSize=100')
  const [itemChoice, setItemChoice] = useState('')
  const items = workItems.data?.items ?? []
  const itemId = itemChoice || (items[0]?.id ?? '')

  const [invoiceDate, setInvoiceDate] = useState(today)
  const [serverError, setServerError] = useState<ApiError | null>(null)
  const [submitting, setSubmitting] = useState(false)
  const [creatingItem, setCreatingItem] = useState(false)
  const [localError, setLocalError] = useState<string | null>(null)

  async function createWorkItem() {
    if (creatingItem) {
      return
    }
    setCreatingItem(true)
    setServerError(null)
    try {
      const created = await apiRequest<ItemResponse>('/api/v1/items', {
        method: 'POST',
        body: { code: 'WORK', name: 'Furniture work', categoryId: null, description: 'Used to bill quotations', unit: 'job', sellingPrice: 1, costPrice: null, tracksStock: false, openingStock: 0 },
      })
      setItemChoice(created.id)
      workItems.reload()
    } catch (caught) {
      setServerError(caught instanceof ApiError ? caught : new ApiError(500, 'Server error', defaultMessage(500)))
    } finally {
      setCreatingItem(false)
    }
  }

  async function handleSubmit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    if (submitting) {
      return
    }
    if (!customer) {
      setLocalError('Choose the customer whose khata gets this invoice.')
      return
    }
    if (!itemId) {
      setLocalError('Choose the work item to bill.')
      return
    }
    setLocalError(null)
    setSubmitting(true)
    setServerError(null)
    const body: ConvertQuotationRequest = { customerId: customer.id, itemId, invoiceDate }
    try {
      const sale = await apiRequest<SaleResponse>(`/api/v1/quotations/${q.id}/invoice`, { method: 'POST', body })
      navigate(`/sales/${sale.id}`, {
        state: {
          notice: t('Invoice {number} made from quotation {quotation} for {amount}.', {
            number: sale.invoiceNumber,
            quotation: q.quotationNumber,
            amount: formatMoney(sale.grandTotal),
          }),
        },
      })
    } catch (caught) {
      const error = caught instanceof ApiError ? caught : new ApiError(500, 'Server error', defaultMessage(500))
      setServerError(error)
      setSubmitting(false)
      if (error.code === 'already_invoiced') {
        onStale() // shows the invoice that was already made
      }
    }
  }

  const newCustomerLink = `/customers/new?${new URLSearchParams({
    forQuotation: q.id,
    name: q.toName,
    ...(q.toPhone ? { phone: q.toPhone } : {}),
    ...(q.toAddress ? { address: q.toAddress } : {}),
  })}`

  return (
    <section aria-labelledby="quotation-invoice-heading">
      <BackLink to={`/quotations/${q.id}`}>{t('← Back to quotation {number}', { number: q.quotationNumber })}</BackLink>
      <h1 id="quotation-invoice-heading">{t('Make invoice from {number}', { number: q.quotationNumber })}</h1>
      <p className="muted">
        {t('The invoice gets the same lines and the same total as the quotation. The customer’s khata is charged; no stock changes.')}
      </p>
      {notice && <Notice onDismiss={dismissNotice}>{notice}</Notice>}

      <form className="form-card" onSubmit={handleSubmit} noValidate>
        {(serverError || localError) && (
          <FormError>
            {localError ? t(localError) : serverError ? t(serverError.message) : null}
            {serverError?.code === 'stale_data' && (
              <>
                {' '}
                <button type="button" className="link-button" onClick={onStale}>
                  {t('Load the latest version')}
                </button>
              </>
            )}
          </FormError>
        )}

        <fieldset className="line-card">
          <legend>{t('1. Customer')}</legend>
          <p className="small muted">
            {t('Quotation is to:')} <strong>{q.toName}</strong>
            {q.toPhone ? ` · ${q.toPhone}` : ''}
          </p>
          {returnedId && returned.data && !returned.data.isActive && (
            <p className="field-hint">{t('{name} is inactive. Choose another customer.', { name: returned.data.name })}</p>
          )}
          {customer ? (
            <p className="chosen-row">
              <span>
                {t('Invoice for')} <strong>{customer.name}</strong> ({customer.code}
                {customer.phone ? ` · ${customer.phone}` : ''})
              </span>{' '}
              <button
                type="button"
                className="button button-outline button-inline button-small"
                onClick={() => {
                  setPicked(null)
                  if (returnedId) {
                    navigate(`/quotations/${q.id}/invoice`, { replace: true })
                  }
                }}
              >
                {t('Change')}
              </button>
            </p>
          ) : (
            <>
              <TextField id="convert-customer-search" label="Find the customer" value={text} onChange={setText} autoComplete="off" maxLength={100} />
              {customers.error && <LoadError error={customers.error} onRetry={customers.reload} what="customers" />}
              {customers.data && customers.data.items.length === 0 && (
                <p className="muted">{search ? t('No active customer matches “{text}”.', { text: search }) : t('No customers yet')}</p>
              )}
              {customers.data && customers.data.items.length > 0 && (
                <div className="table-wrap" aria-busy={customers.loading}>
                  <table className="data-table compact-table">
                    <caption className="sr-only">{t('Customers to choose from')}</caption>
                    <thead>
                      <tr>
                        <th scope="col">{t('Code')}</th>
                        <th scope="col">{t('Customer')}</th>
                        <th scope="col">{t('Phone')}</th>
                        <th scope="col">
                          <span className="sr-only">{t('Choose')}</span>
                        </th>
                      </tr>
                    </thead>
                    <tbody>
                      {customers.data.items.map((c) => (
                        <tr key={c.id}>
                          <td {...cell('Code')}>{c.code}</td>
                          <td {...cell('Customer')}>{c.name}</td>
                          <td {...cell('Phone')}>{c.phone}</td>
                          <td>
                            <button
                              type="button"
                              className="button button-primary button-inline button-small"
                              aria-label={t('Choose {name}', { name: c.name })}
                              onClick={() => {
                                setPicked({ id: c.id, code: c.code, name: c.name, phone: c.phone })
                                setLocalError(null)
                              }}
                            >
                              {t('Choose')}
                            </button>
                          </td>
                        </tr>
                      ))}
                    </tbody>
                  </table>
                </div>
              )}
              <p className="small">
                {t('Party not a customer yet?')} <Link to={newCustomerLink}>{t('+ Add {name} as a new customer', { name: q.toName })}</Link>
              </p>
            </>
          )}
        </fieldset>

        <fieldset className="line-card">
          <legend>{t('2. Bill as')}</legend>
          {workItems.error && <LoadError error={workItems.error} onRetry={workItems.reload} what="items" />}
          {workItems.data && items.length === 0 && (
            <div className="notice notice-warning" role="status">
              <p>{t('Every line is billed as one work item that keeps no stock, for example “Furniture work”. There is none yet.')}</p>
              <button type="button" className="button button-primary button-inline" onClick={createWorkItem} disabled={creatingItem}>
                {creatingItem ? t('Creating…') : t('Create the “Furniture work” item')}
              </button>
            </div>
          )}
          {items.length > 0 && (
            <SelectField
              id="convert-item"
              label="Work item"
              hint="Items that keep no stock. The invoice shows each quotation line's own description."
              value={itemId}
              onChange={setItemChoice}
              options={items.map((item) => ({ value: item.id, label: `${item.name} (${item.code})` }))}
              error={fieldError(serverError, 'itemId')}
            />
          )}
        </fieldset>

        <TextField
          id="convert-date"
          label="Invoice date"
          type="date"
          required
          max={today}
          value={invoiceDate}
          onChange={setInvoiceDate}
          error={fieldError(serverError, 'invoiceDate')}
        />

        <div className="table-wrap">
          <table className="data-table">
            <caption>{t('The invoice will have these lines')}</caption>
            <thead>
              <tr>
                <th scope="col">{t('No.')}</th>
                <th scope="col">{t('Line')}</th>
                <th scope="col" className="num">{t('Amount')}</th>
              </tr>
            </thead>
            <tbody>
              {q.lines.map((line) => (
                <tr key={line.lineNumber}>
                  <td {...cell('No.')}>{line.lineNumber}</td>
                  <td {...cell('Line')}>{quotationLineText(line)}</td>
                  <td {...cell('Amount')} className="num">{formatMoney(line.amount)}</td>
                </tr>
              ))}
            </tbody>
            <tfoot>
              <tr>
                <th scope="row" colSpan={2}>
                  {t('Grand total')}
                </th>
                <td className="num">
                  <strong>{formatMoney(q.grandTotal)}</strong>
                </td>
              </tr>
            </tfoot>
          </table>
        </div>
        <p className="small muted">{t('Quotation {number} dated {date}.', { number: q.quotationNumber, date: formatDate(q.quotationDate) })}</p>

        <div className="button-row">
          <button type="submit" className="button button-primary button-inline" disabled={submitting}>
            {submitting ? t('Making invoice…') : t('Make invoice')}
          </button>
          <Link to={`/quotations/${q.id}`} className="button button-outline button-inline">
            {t('Cancel')}
          </Link>
        </div>
      </form>
    </section>
  )
}
