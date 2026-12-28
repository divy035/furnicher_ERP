import { useState } from 'react'
import { Link } from 'react-router-dom'
import { apiRequest } from '../../api/apiClient'
import { ApiError, defaultMessage } from '../../api/ApiError'
import type { BalanceStatus, LedgerEntry, LedgerEntryType, LedgerResponse } from '../../api/types'
import { useIsAdmin } from '../../auth/useAuth'
import { BalanceAmount } from '../../components/BalanceAmount'
import { LoadError, Loading } from '../../components/Feedback'
import { TextField } from '../../components/FormFields'
import { Pagination } from '../../components/Pagination'
import { ReasonPanel } from '../../components/ReasonPanel'
import { useApiData } from '../../hooks/useApiData'
import { useCellLabel, useT } from '../../i18n/i18nContext'
import { formatDate } from '../../lib/dates'
import { formatMoney } from '../../lib/money'

const PAGE_SIZE = 100

const TYPE_OPTIONS: ReadonlyArray<{ value: LedgerEntryType; label: string }> = [
  { value: 'Sale', label: 'Sales' },
  { value: 'Payment', label: 'Payments' },
  { value: 'OpeningBalance', label: 'Opening balance' },
  { value: 'Adjustment', label: 'Adjustments' },
  { value: 'SaleCancellation', label: 'Cancelled sales' },
  { value: 'PaymentReversal', label: 'Reversed payments' },
]

const TYPE_LABELS: Record<LedgerEntryType, string> = {
  Sale: 'Sale',
  Payment: 'Payment',
  OpeningBalance: 'Opening balance',
  Adjustment: 'Adjustment',
  SaleCancellation: 'Sale cancelled',
  PaymentReversal: 'Payment reversed',
}

/** Only used to label a figure that the API sends without a status (the balance brought forward). */
function statusOf(balance: number): BalanceStatus {
  return balance > 0 ? 'Due' : balance < 0 ? 'Advance' : 'Settled'
}

/**
 * The customer's khata: every entry in date order with the running balance after it. The balance on each
 * row comes from the server (it is always the true balance, even when a filter hides other rows).
 * By default the newest entries are shown first-in-view: the last page is opened.
 */
export function LedgerSection({ customerId, onChanged }: { customerId: string; onChanged: (message: string) => void }) {
  const t = useT()
  const cell = useCellLabel()
  const isAdmin = useIsAdmin()
  const [from, setFrom] = useState('')
  const [to, setTo] = useState('')
  const [types, setTypes] = useState<LedgerEntryType[]>([])
  // null = "not chosen yet": show the newest page (found after the first answer says how many pages exist).
  const [page, setPage] = useState<number | null>(null)

  const rangeInvalid = from !== '' && to !== '' && from > to
  const filtered = from !== '' || to !== '' || types.length > 0

  const query = new URLSearchParams()
  if (from) {
    query.set('from', from)
  }
  if (to) {
    query.set('to', to)
  }
  for (const type of types) {
    query.append('types', type)
  }
  query.set('page', String(page ?? 1))
  query.set('pageSize', String(PAGE_SIZE))

  const { data, error, reload } = useApiData<LedgerResponse>(
    rangeInvalid ? null : `/api/v1/customers/${customerId}/ledger?${query}`,
  )

  // Once the first answer says how many pages exist, jump to the newest one. This is state that is derived
  // from the data, so it is adjusted while rendering (React re-renders at once) instead of inside an effect.
  const newestPage = data?.entries.totalPages ?? 1
  if (page === null && data && newestPage > 1) {
    setPage(newestPage)
  }

  // Reversing an opening balance or an adjustment (Admin). Only one row is open for reversing at a time.
  const [reversingId, setReversingId] = useState<string | null>(null)
  const [reversing, setReversing] = useState(false)
  const [reverseError, setReverseError] = useState<ApiError | null>(null)

  function openReverse(entryId: string | null) {
    setReversingId(entryId)
    setReverseError(null)
  }

  async function reverseEntry(entry: LedgerEntry, reason: string) {
    setReversing(true)
    setReverseError(null)
    try {
      await apiRequest<LedgerEntry>(`/api/v1/customers/${customerId}/ledger/${entry.id}/reverse`, { method: 'POST', body: { reason } })
      setReversingId(null)
      reload()
      onChanged(
        t('{reference} reversed. The khata now has a matching entry; nothing was deleted.', {
          reference: entry.referenceNumber ?? t('The entry'),
        }),
      )
    } catch (caught) {
      setReverseError(caught instanceof ApiError ? caught : new ApiError(500, 'Server error', defaultMessage(500)))
      if (caught instanceof ApiError && caught.status === 409) {
        reload() // it was reversed a moment ago: show the khata as it is now
      }
    } finally {
      setReversing(false)
    }
  }

  function changeFilter(apply: () => void) {
    apply()
    setPage(null)
  }

  function toggleType(type: LedgerEntryType, checked: boolean) {
    changeFilter(() => setTypes((previous) => (checked ? [...previous, type] : previous.filter((item) => item !== type))))
  }

  function clearFilters() {
    setFrom('')
    setTo('')
    setTypes([])
    setPage(null)
  }

  const settlingOnNewest = page === null && data !== undefined && newestPage > 1

  return (
    <section aria-labelledby="ledger-heading" className="ledger">
      <h2 id="ledger-heading">{t('Khata (ledger)')}</h2>

      <form className="toolbar ledger-filters" onSubmit={(event) => event.preventDefault()} aria-label={t('Ledger filters')}>
        <TextField id="ledger-from" label="From date" type="date" value={from} onChange={(value) => changeFilter(() => setFrom(value))} />
        <TextField id="ledger-to" label="To date" type="date" value={to} onChange={(value) => changeFilter(() => setTo(value))} />
        <fieldset className="type-filter">
          <legend>{t('Show only')}</legend>
          {TYPE_OPTIONS.map((option) => (
            <label key={option.value} className="checkbox-label">
              <input type="checkbox" checked={types.includes(option.value)} onChange={(event) => toggleType(option.value, event.target.checked)} />
              {t(option.label)}
            </label>
          ))}
        </fieldset>
        {filtered && (
          <button type="button" className="button button-outline" onClick={clearFilters}>
            {t('Clear filters')}
          </button>
        )}
      </form>

      {rangeInvalid && (
        <p className="field-error" role="alert">
          {t('The “From” date must be on or before the “To” date.')}
        </p>
      )}
      {error && <LoadError error={error} onRetry={reload} what="the khata" />}
      {!rangeInvalid && !error && (!data || settlingOnNewest) && <Loading what="the khata" />}

      {data && !settlingOnNewest && !rangeInvalid && (
        <>
          {data.entries.totalCount === 0 ? (
            <div className="empty-state">
              <p>{filtered ? t('No entries match these filters.') : t('No entries yet. Add a sale or record a payment to start this khata.')}</p>
            </div>
          ) : (
            <>
              <div className="table-wrap">
                <table className="data-table ledger-table">
                  <caption className="sr-only">{t('Ledger entries with running balance')}</caption>
                  <thead>
                    <tr>
                      <th scope="col">{t('Date')}</th>
                      <th scope="col">{t('Reference')}</th>
                      <th scope="col">{t('Description')}</th>
                      <th scope="col" className="num">{t('Charged (Debit)')}</th>
                      <th scope="col" className="num">{t('Received (Credit)')}</th>
                      <th scope="col" className="num">{t('Balance')}</th>
                    </tr>
                  </thead>
                  <tbody>
                    {data.period.from && (
                      <tr className="ledger-row-brought">
                        <td {...cell('Date')}>{formatDate(data.period.from)}</td>
                        <td {...cell('Reference')} />
                        <td {...cell('Description')}>{t('Brought forward')}</td>
                        <td {...cell('Charged (Debit)')} className="num" />
                        <td {...cell('Received (Credit)')} className="num" />
                        <td {...cell('Balance')} className="num">
                          <BalanceAmount balance={data.period.broughtForward} status={statusOf(data.period.broughtForward)} />
                        </td>
                      </tr>
                    )}
                    {data.entries.items.map((entry) => (
                      <LedgerRow
                        key={entry.id}
                        entry={entry}
                        canReverse={isAdmin && entry.canReverse}
                        isReversing={reversingId === entry.id}
                        busy={reversing}
                        error={reverseError}
                        onOpenReverse={() => openReverse(entry.id)}
                        onCancelReverse={() => openReverse(null)}
                        onReverse={(reason) => reverseEntry(entry, reason)}
                      />
                    ))}
                  </tbody>
                  <tfoot>
                    <tr>
                      <th scope="row" colSpan={3}>{t('Totals for the entries shown')}</th>
                      <td {...cell('Charged (Debit)')} className="num">{formatMoney(data.period.totalDebit)}</td>
                      <td {...cell('Received (Credit)')} className="num">{formatMoney(data.period.totalCredit)}</td>
                      <td />
                    </tr>
                    <tr>
                      <th scope="row" colSpan={5}>
                        {data.period.to ? t('Balance at the end of {date}', { date: formatDate(data.period.to) }) : t('Balance now')}
                      </th>
                      <td {...cell('Balance')} className="num">
                        <BalanceAmount balance={data.period.closingBalance} status={data.period.closingStatus} />
                      </td>
                    </tr>
                  </tfoot>
                </table>
              </div>
              <Pagination
                label="Ledger pages"
                page={data.entries.page}
                totalPages={data.entries.totalPages}
                previousLabel="Older entries"
                nextLabel="Newer entries"
                onPage={setPage}
                summary={t('Entries {from}-{to} of {total}', {
                  from: (data.entries.page - 1) * data.entries.pageSize + 1,
                  to: (data.entries.page - 1) * data.entries.pageSize + data.entries.items.length,
                  total: data.entries.totalCount,
                })}
              />
            </>
          )}
        </>
      )}
    </section>
  )
}

interface LedgerRowProps {
  entry: LedgerEntry
  /** An Admin may reverse this entry (an opening balance or adjustment that is not reversed yet). */
  canReverse: boolean
  isReversing: boolean
  busy: boolean
  error: ApiError | null
  onOpenReverse: () => void
  onCancelReverse: () => void
  onReverse: (reason: string) => void
}

/** The reference ("INV-000012") links to the invoice or receipt it belongs to. */
function ReferenceCell({ entry }: { entry: LedgerEntry }) {
  const label = entry.referenceNumber ?? ''
  if (entry.saleId) {
    return <Link to={`/sales/${entry.saleId}`}>{label}</Link>
  }
  if (entry.paymentId) {
    return <Link to={`/payments/${entry.paymentId}`}>{label}</Link>
  }
  return <>{label}</>
}

function LedgerRow({ entry, canReverse, isReversing, busy, error, onOpenReverse, onCancelReverse, onReverse }: LedgerRowProps) {
  const t = useT()
  const cell = useCellLabel()
  return (
    <>
      <tr>
        <td {...cell('Date')}>{formatDate(entry.entryDate)}</td>
        <td {...cell('Reference')}>
          <ReferenceCell entry={entry} />
        </td>
        <td {...cell('Description')}>
          <span>{t(entry.description)}</span> <span className="tag">{t(TYPE_LABELS[entry.entryType])}</span>
          {entry.reversedByEntryId && <span className="tag tag-warning"> {t('Reversed')}</span>}
          {entry.reversesEntryId && <span className="tag"> {t('Reversal')}</span>}
          {entry.reason && <span className="ledger-reason muted small">{t('Reason: {reason}', { reason: entry.reason })}</span>}
          {canReverse && !isReversing && (
            <button type="button" className="link-button ledger-reverse" onClick={onOpenReverse}>
              {t('Reverse this entry')}
            </button>
          )}
        </td>
        <td {...cell('Charged (Debit)')} className="num">{entry.debit > 0 ? formatMoney(entry.debit) : ''}</td>
        <td {...cell('Received (Credit)')} className="num">{entry.credit > 0 ? formatMoney(entry.credit) : ''}</td>
        <td {...cell('Balance')} className="num">
          <BalanceAmount balance={entry.balance} status={entry.balanceStatus} />
        </td>
      </tr>
      {isReversing && (
        <tr className="ledger-action-row">
          <td colSpan={6}>
            <ReasonPanel
              title={t('Reverse {reference}?', { reference: entry.referenceNumber ?? t('this entry') })}
              confirmLabel="Yes, reverse entry"
              busyLabel="Reversing…"
              busy={busy}
              error={error}
              onConfirm={onReverse}
              onCancel={onCancelReverse}
            >
              <p>
                {t(
                  'The entry stays in the khata and a matching opposite entry is added, which cancels its effect on the balance. Nothing is deleted. This cannot be undone: to apply it again, add a new adjustment.',
                )}
              </p>
            </ReasonPanel>
          </td>
        </tr>
      )}
    </>
  )
}
