import { useState } from 'react'
import { Link, useParams } from 'react-router-dom'
import { apiRequest } from '../../api/apiClient'
import { ApiError, defaultMessage } from '../../api/ApiError'
import type { ItemResponse, StockChangeResponse } from '../../api/types'
import { useIsAdmin } from '../../auth/useAuth'
import { ConfirmPanel, LoadError, Loading, Notice } from '../../components/Feedback'
import { useApiData } from '../../hooks/useApiData'
import { useFlashNotice } from '../../hooks/useFlashNotice'
import { useT } from '../../i18n/i18nContext'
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
  const t = useT()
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
      t(change.quantityChange >= 0 ? 'Added {quantity} {unit}. Stock of {item} is now {stock} {unit}.' : 'Removed {quantity} {unit}. Stock of {item} is now {stock} {unit}.', {
        quantity: moved,
        unit: change.unit,
        item: change.itemName,
        stock: formatQuantity(change.currentStock),
      }),
    )
    setHistoryVersion((version) => version + 1)
    reload()
  }

  return (
    <article aria-labelledby="item-heading">
      <p>
        <Link to="/items" className="back-link">{t('← All items')}</Link>
      </p>

      {notice && <Notice onDismiss={dismissNotice}>{notice}</Notice>}
      {stockNotice && <Notice onDismiss={() => setStockNotice(null)}>{stockNotice}</Notice>}

      <div className="page-head">
        <div>
          <h1 id="item-heading">{item.name}</h1>
          <p className="muted">
            {item.code}
            {item.categoryName && ` · ${item.categoryName}`}
            {!item.isActive && <span className="tag tag-warning"> {t('Inactive')}</span>}
          </p>
        </div>
        <div className="button-row">
          {item.tracksStock && panel !== 'receive' && (
            <button type="button" className="button button-primary button-inline" onClick={() => setPanel('receive')}>
              {t('+ Receive stock')}
            </button>
          )}
          <Link to={`/items/${item.id}/edit`} className="button button-outline button-inline">
            {t('Edit details')}
          </Link>
        </div>
      </div>

      <dl className="balance-summary" aria-label={t('Item summary')}>
        <div>
          <dt>{t('Selling price')}</dt>
          <dd>
            {formatMoney(item.sellingPrice)} <span className="muted small">/ {item.unit}</span>
          </dd>
        </div>
        {isAdmin && (
          <div>
            <dt>{t('Cost price')}</dt>
            <dd>{item.costPrice === null ? t('Not set') : formatMoney(item.costPrice)}</dd>
          </div>
        )}
        <div className="balance-main">
          <dt>{t('In stock')}</dt>
          <dd>
            {item.tracksStock ? (
              <>
                {formatQuantity(item.currentStock)} {item.unit}
                {item.currentStock <= 0 && <span className="tag tag-warning"> {t('Out of stock')}</span>}
              </>
            ) : (
              t('Service (stock is not counted)')
            )}
          </dd>
        </div>
      </dl>

      <dl className="profile-list" aria-label={t('Item details')}>
        {item.description && (
          <div>
            <dt>{t('Description')}</dt>
            <dd className="preserve-lines">{item.description}</dd>
          </div>
        )}
        <div>
          <dt>{t('Added on')}</dt>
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
                {t('Adjust stock')}
              </button>
            )}
            {item.isActive && !confirmingDeactivate && (
              <button type="button" className="button button-outline" onClick={() => setConfirmingDeactivate(true)}>
                {t('Deactivate item')}
              </button>
            )}
            {!item.isActive && (
              <button type="button" className="button button-outline" onClick={() => changeStatus('activate')} disabled={changingStatus}>
                {changingStatus ? t('Activating…') : t('Activate item')}
              </button>
            )}
          </div>
          {item.isActive && confirmingDeactivate && (
            <ConfirmPanel
              title={t('Deactivate {name}?', { name: item.name })}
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
              <p>{t('It will no longer be offered when making new invoices. Old invoices and the stock history are kept. You can activate it again later.')}</p>
            </ConfirmPanel>
          )}
          {!item.isActive && statusError && (
            <p className="field-error" role="alert">
              {t(statusError)}
            </p>
          )}
        </div>
      )}

      {item.tracksStock && <StockHistory key={historyVersion} itemId={item.id} unit={item.unit} />}
    </article>
  )
}
