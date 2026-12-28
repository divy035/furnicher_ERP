import { useState } from 'react'
import { Link } from 'react-router-dom'
import type { StockHistoryResponse, StockMovement, StockMovementType } from '../../api/types'
import { LoadError, Loading } from '../../components/Feedback'
import { SelectField, TextField } from '../../components/FormFields'
import { Pagination } from '../../components/Pagination'
import { useApiData } from '../../hooks/useApiData'
import { useCellLabel, useT } from '../../i18n/i18nContext'
import { formatDate } from '../../lib/dates'
import { formatQuantity } from '../../lib/money'

const PAGE_SIZE = 50

const TYPE_LABELS: Record<StockMovementType, string> = {
  OpeningStock: 'Opening stock',
  StockIn: 'Stock received',
  Sale: 'Sold',
  SaleCancellation: 'Sale cancelled',
  Adjustment: 'Adjustment',
}

const TYPE_OPTIONS = [
  { value: '', label: 'All movements' },
  ...(Object.keys(TYPE_LABELS) as StockMovementType[]).map((type) => ({ value: type, label: TYPE_LABELS[type] })),
]

/** "+5" or "−2": the sign is written out, and the type next to it says why. */
function signedQuantity(value: number): string {
  return value > 0 ? `+${formatQuantity(value)}` : value < 0 ? `−${formatQuantity(-value)}` : formatQuantity(0)
}

/**
 * Every stock movement of one item with the stock after it. This is the record behind the "In stock" figure:
 * the figure only ever changes by a movement listed here. The newest entries are shown first-in-view.
 */
export function StockHistory({ itemId, unit }: { itemId: string; unit: string }) {
  const t = useT()
  const [from, setFrom] = useState('')
  const [to, setTo] = useState('')
  const [type, setType] = useState('')
  // null = "not chosen yet": show the newest page (found after the first answer says how many pages exist).
  const [page, setPage] = useState<number | null>(null)

  const rangeInvalid = from !== '' && to !== '' && from > to
  const filtered = from !== '' || to !== '' || type !== ''

  const query = new URLSearchParams()
  if (from) {
    query.set('from', from)
  }
  if (to) {
    query.set('to', to)
  }
  if (type) {
    query.append('types', type)
  }
  query.set('page', String(page ?? 1))
  query.set('pageSize', String(PAGE_SIZE))

  const { data, error, reload } = useApiData<StockHistoryResponse>(rangeInvalid ? null : `/api/v1/items/${itemId}/stock/movements?${query}`)

  // Once the first answer says how many pages exist, jump to the newest one (adjusted while rendering, not in an effect).
  const newestPage = data?.movements.totalPages ?? 1
  if (page === null && data && newestPage > 1) {
    setPage(newestPage)
  }
  const settlingOnNewest = page === null && data !== undefined && newestPage > 1

  function changeFilter(apply: () => void) {
    apply()
    setPage(null)
  }

  return (
    <section aria-labelledby="stock-history-heading" className="stock-history">
      <h2 id="stock-history-heading">{t('Stock history')}</h2>

      <form className="toolbar" onSubmit={(event) => event.preventDefault()} aria-label={t('Stock history filters')}>
        <TextField id="stock-from" label="From date" type="date" value={from} onChange={(value) => changeFilter(() => setFrom(value))} />
        <TextField id="stock-to" label="To date" type="date" value={to} onChange={(value) => changeFilter(() => setTo(value))} />
        <SelectField id="stock-type" label="Show" value={type} onChange={(value) => changeFilter(() => setType(value))} options={TYPE_OPTIONS} />
        {filtered && (
          <button
            type="button"
            className="button button-outline"
            onClick={() => {
              setFrom('')
              setTo('')
              setType('')
              setPage(null)
            }}
          >
            {t('Clear filters')}
          </button>
        )}
      </form>

      {rangeInvalid && (
        <p className="field-error" role="alert">
          {t('The “From” date must be on or before the “To” date.')}
        </p>
      )}
      {error && <LoadError error={error} onRetry={reload} what="the stock history" />}
      {!rangeInvalid && !error && (!data || settlingOnNewest) && <Loading what="the stock history" />}

      {data && !settlingOnNewest && !rangeInvalid && (
        <>
          {data.movements.totalCount === 0 ? (
            <div className="empty-state">
              <p>{filtered ? t('No stock movements match these filters.') : t('No stock movements yet.')}</p>
            </div>
          ) : (
            <>
              <div className="table-wrap">
                <table className="data-table card-table movements-table">
                  <caption className="sr-only">{t('Stock movements with the stock after each one')}</caption>
                  <thead>
                    <tr>
                      <th scope="col">{t('Date')}</th>
                      <th scope="col">{t('What happened')}</th>
                      <th scope="col" className="num">{t('Change ({unit})', { unit })}</th>
                      <th scope="col" className="num">{t('Stock after ({unit})', { unit })}</th>
                      <th scope="col">{t('By')}</th>
                    </tr>
                  </thead>
                  <tbody>
                    {data.movements.items.map((movement) => (
                      <MovementRow key={movement.id} movement={movement} />
                    ))}
                  </tbody>
                </table>
              </div>
              <Pagination
                label="Stock history pages"
                page={data.movements.page}
                totalPages={data.movements.totalPages}
                previousLabel="Older"
                nextLabel="Newer"
                onPage={setPage}
                summary={t('Entries {from}-{to} of {total}', {
                  from: (data.movements.page - 1) * data.movements.pageSize + 1,
                  to: (data.movements.page - 1) * data.movements.pageSize + data.movements.items.length,
                  total: data.movements.totalCount,
                })}
              />
            </>
          )}
        </>
      )}
    </section>
  )
}

function MovementRow({ movement }: { movement: StockMovement }) {
  const t = useT()
  const cell = useCellLabel()
  return (
    <tr>
      <td {...cell('Date')}>{formatDate(movement.date)}</td>
      <td {...cell('What happened')}>
        {/* One wrapper, so on a phone the tag, the link and the reason stay together in one block */}
        <div className="cell-value">
          <span className="tag">{t(TYPE_LABELS[movement.movementType])}</span>
          {movement.saleId && (
            <>
              {' '}
              <Link to={`/sales/${movement.saleId}`}>{t('View invoice')}</Link>
            </>
          )}
          {movement.reason && <span className="ledger-reason muted small">{movement.reason}</span>}
        </div>
      </td>
      <td {...cell('Change')} className="num">{signedQuantity(movement.quantity)}</td>
      <td {...cell('Stock after')} className="num">{formatQuantity(movement.stockAfter)}</td>
      <td {...cell('By')}>{movement.createdBy ?? ''}</td>
    </tr>
  )
}
