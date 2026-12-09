import { useState } from 'react'
import { Link, useParams } from 'react-router-dom'
import { apiRequest } from '../../api/apiClient'
import { ApiError, defaultMessage } from '../../api/ApiError'
import type { ItemResponse, StockChangeResponse } from '../../api/types'
import { useIsAdmin } from '../../auth/useAuth'
import { ConfirmPanel, LoadError, Loading, Notice } from '../../components/Feedback'
import { useApiData } from '../../hooks/useApiData'
import { useFlashNotice } from '../../hooks/useFlashNotice'
import { formatUtcDate } from '../../lib/dates'
import { formatMoney, formatQuantity } from '../../lib/money'
import { isGuid } from '../../lib/requestId'
import { NotFoundPage } from '../NotFoundPage'
import { AdjustStockForm, ReceiveStockForm } from './StockForms'
import { StockHistory } from './StockHistory'

export function ItemDetailPage() {
  const { itemId } = useParams()
  if (!isGuid(itemId)) {
    return <NotFoundPage />
  }
  return <ItemDetail key={itemId} itemId={itemId} />
}

type StockPanel = 'receive' | 'adjust' | null

function ItemDetail({ itemId }: { itemId: string }) {
  const isAdmin = useIsAdmin()
  const [notice, dismissNotice] = useFlashNotice()
  const { data: item, error, reload } = useApiData<ItemResponse>(`/api/v1/items/${itemId}`, { keepPreviousData: true })

  const [panel, setPanel] = useState<StockPanel>(null)
  const [stockNotice, setStockNotice] = useState<string | null>(null)
  // Changing this remounts the stock history, which then shows its newest page (with the movement just made).
  const [historyVersion, setHistoryVersion] = useState(0)

  const [confirmingDeactivate, setConfirmingDeactivate] = useState(false)
  const [changingStatus, setChangingStatus] = useState(false)
  const [statusError, setStatusError] = useState<string | null>(null)

  if (error?.status === 404) {
    return <NotFoundPage />
  }
  if (error) {
    return <LoadError error={error} onRetry={reload} what="this item" />
  }
  if (!item) {
    return <Loading what="item" />
  }

  async function changeStatus(action: 'deactivate' | 'activate') {
    setChangingStatus(true)
    setStatusError(null)
    try {
      await apiRequest<ItemResponse>(`/api/v1/items/${itemId}/${action}`, { method: 'POST' })
      setConfirmingDeactivate(false)
      reload()
    } catch (caught) {
      setStatusError(caught instanceof ApiError ? caught.message : defaultMessage(500))
    } finally {
      setChangingStatus(false)
    }
  }

  function stockChanged(change: StockChangeResponse) {
    const moved = formatQuantity(Math.abs(change.quantityChange))
    setPanel(null)
    setStockNotice(
      `${change.quantityChange >= 0 ? 'Added' : 'Removed'} ${moved} ${change.unit}. Stock of ${change.itemName} is now ${formatQuantity(change.currentStock)} ${change.unit}.`,
    )
    setHistoryVersion((version) => version + 1)
    reload()
  }

  return (
    <article aria-labelledby="item-heading">
      <p>
        <Link to="/items">← All items</Link>
      </p>

      {notice && <Notice onDismiss={dismissNotice}>{notice}</Notice>}
      {stockNotice && <Notice onDismiss={() => setStockNotice(null)}>{stockNotice}</Notice>}

      <div className="page-head">
        <div>
          <h1 id="item-heading">{item.name}</h1>
          <p className="muted">
            {item.code}
            {item.categoryName && ` · ${item.categoryName}`}
            {!item.isActive && <span className="tag tag-warning"> Inactive</span>}
          </p>
        </div>
        <div className="button-row">
          {item.tracksStock && panel !== 'receive' && (
            <button type="button" className="button button-primary button-inline" onClick={() => setPanel('receive')}>
              + Receive stock
            </button>
          )}
          <Link to={`/items/${item.id}/edit`} className="button button-outline button-inline">
            Edit details
          </Link>
        </div>
      </div>

      <dl className="balance-summary" aria-label="Item summary">
        <div>
          <dt>Selling price</dt>
          <dd>
            {formatMoney(item.sellingPrice)} <span className="muted small">/ {item.unit}</span>
          </dd>
        </div>
        {isAdmin && (
          <div>
            <dt>Cost price</dt>
            <dd>{item.costPrice === null ? 'Not set' : formatMoney(item.costPrice)}</dd>
          </div>
        )}
        <div className="balance-main">
          <dt>In stock</dt>
          <dd>
            {item.tracksStock ? (
              <>
                {formatQuantity(item.currentStock)} {item.unit}
                {item.currentStock <= 0 && <span className="tag tag-warning"> Out of stock</span>}
              </>
            ) : (
              'Service (stock is not counted)'
            )}
          </dd>
        </div>
      </dl>

      <dl className="profile-list" aria-label="Item details">
        {item.description && (
          <div>
            <dt>Description</dt>
            <dd className="preserve-lines">{item.description}</dd>
          </div>
        )}
        <div>
          <dt>Added on</dt>
          <dd>{formatUtcDate(item.createdAtUtc)}</dd>
        </div>
      </dl>

      {panel === 'receive' && <ReceiveStockForm item={item} onDone={stockChanged} onCancel={() => setPanel(null)} />}
      {panel === 'adjust' && <AdjustStockForm item={item} onDone={stockChanged} onCancel={() => setPanel(null)} />}

      {isAdmin && (
        <div className="admin-actions">
          <div className="button-row">
            {item.tracksStock && panel !== 'adjust' && (
              <button type="button" className="button button-outline" onClick={() => setPanel('adjust')}>
                Adjust stock
              </button>
            )}
            {item.isActive && !confirmingDeactivate && (
              <button type="button" className="button button-outline" onClick={() => setConfirmingDeactivate(true)}>
                Deactivate item
              </button>
            )}
            {!item.isActive && (
              <button type="button" className="button button-outline" onClick={() => changeStatus('activate')} disabled={changingStatus}>
                {changingStatus ? 'Activating…' : 'Activate item'}
              </button>
            )}
          </div>
          {item.isActive && confirmingDeactivate && (
            <ConfirmPanel
              title={`Deactivate ${item.name}?`}
              confirmLabel="Yes, deactivate"
              busyLabel="Deactivating…"
              busy={changingStatus}
              error={statusError}
              onConfirm={() => changeStatus('deactivate')}
              onCancel={() => {
                setConfirmingDeactivate(false)
                setStatusError(null)
              }}
            >
              <p>It will no longer be offered when making new invoices. Old invoices and the stock history are kept. You can activate it again later.</p>
            </ConfirmPanel>
          )}
          {!item.isActive && statusError && (
            <p className="field-error" role="alert">
              {statusError}
            </p>
          )}
        </div>
      )}

      {item.tracksStock && <StockHistory key={historyVersion} itemId={item.id} unit={item.unit} />}
    </article>
  )
}
