import { useState } from 'react'
import { Link, useParams } from 'react-router-dom'
import { apiRequest } from '../../api/apiClient'
import { ApiError, defaultMessage } from '../../api/ApiError'
import type { CustomerResponse } from '../../api/types'
import { BalanceAmount } from '../../components/BalanceAmount'
import { ConfirmPanel, LoadError, Loading, Notice } from '../../components/Feedback'
import { useAuth } from '../../auth/useAuth'
import { useApiData } from '../../hooks/useApiData'
import { useFlashNotice } from '../../hooks/useFlashNotice'
import { useT } from '../../i18n/i18nContext'
import { formatUtcDate } from '../../lib/dates'
import { formatMoney } from '../../lib/money'
import { isGuid } from '../../lib/requestId'
import { NotFoundPage } from '../NotFoundPage'
import { LedgerSection } from './LedgerSection'

export function CustomerDetailPage() {
  const { customerId } = useParams()
  if (!isGuid(customerId)) {
    return <NotFoundPage />
  }
  return <CustomerDetail key={customerId} customerId={customerId} />
}

function CustomerDetail({ customerId }: { customerId: string }) {
  const t = useT()
  const { user } = useAuth()
  const isAdmin = user?.roles.includes('Admin') ?? false
  const [notice, dismissNotice] = useFlashNotice()
  const { data: customer, error, reload } = useApiData<CustomerResponse>(`/api/v1/customers/${customerId}`, { keepPreviousData: true })

  const [confirmingDeactivate, setConfirmingDeactivate] = useState(false)
  const [changingStatus, setChangingStatus] = useState(false)
  const [statusError, setStatusError] = useState<string | null>(null)
  const [ledgerNotice, setLedgerNotice] = useState<string | null>(null)

  if (error?.status === 404) {
    return <NotFoundPage />
  }
  if (error) {
    return <LoadError error={error} onRetry={reload} what="this customer" />
  }
  if (!customer) {
    return <Loading what="customer" />
  }

  async function changeStatus(action: 'deactivate' | 'activate') {
    setChangingStatus(true)
    setStatusError(null)
    try {
      await apiRequest<CustomerResponse>(`/api/v1/customers/${customerId}/${action}`, { method: 'POST' })
      setConfirmingDeactivate(false)
      reload()
    } catch (caught) {
      setStatusError(caught instanceof ApiError ? caught.message : defaultMessage(500))
    } finally {
      setChangingStatus(false)
    }
  }

  const { balance } = customer
  const profileRows: Array<[string, string]> = [
    ['Address', customer.address ?? ''],
    ['Email', customer.email ?? ''],
    ['Notes', customer.notes ?? ''],
  ]

  return (
    <article aria-labelledby="customer-heading">
      <p>
        <Link to="/customers" className="back-link">{t('← All customers')}</Link>
      </p>

      {notice && <Notice onDismiss={dismissNotice}>{notice}</Notice>}
      {ledgerNotice && <Notice onDismiss={() => setLedgerNotice(null)}>{ledgerNotice}</Notice>}

      <div className="page-head">
        <div>
          <h1 id="customer-heading">{customer.name}</h1>
          <p className="muted">
            {customer.code} · {customer.phone}
            {!customer.isActive && <span className="tag tag-warning"> {t('Inactive')}</span>}
          </p>
        </div>
        <div className="button-row">
          {customer.isActive ? (
            <>
              <Link to={`/customers/${customer.id}/sale`} className="button button-primary button-inline">
                {t('+ Add sale')}
              </Link>
              <Link to={`/customers/${customer.id}/payment`} className="button button-primary button-inline">
                {t('+ Record payment')}
              </Link>
            </>
          ) : (
            <p className="muted">
              {t('This customer is inactive, so sales and payments cannot be added.')}{' '}
              {isAdmin ? t('Activate the customer to continue.') : t('Ask an Admin to activate the customer.')}
            </p>
          )}
          <Link to={`/customers/${customer.id}/edit`} className="button button-outline button-inline">
            {t('Edit details')}
          </Link>
        </div>
      </div>

      <nav className="button-row customer-links" aria-label={t("This customer's records")}>
        <Link to={`/sales?customerId=${customer.id}`} className="button button-outline button-inline">
          {t('Invoices')}
        </Link>
        <Link to={`/payments?customerId=${customer.id}`} className="button button-outline button-inline">
          {t('Receipts')}
        </Link>
        {isAdmin && customer.isActive && (
          <Link to={`/customers/${customer.id}/adjustment`} className="button button-outline button-inline">
            {t('Add adjustment')}
          </Link>
        )}
      </nav>

      <dl className="balance-summary" aria-label={t('Balance summary')}>
        <div>
          <dt>{t('Total billed')}</dt>
          <dd>{formatMoney(balance.totalCharged)}</dd>
        </div>
        <div>
          <dt>{t('Total received')}</dt>
          <dd>{formatMoney(balance.totalReceived)}</dd>
        </div>
        <div className="balance-main">
          <dt>{t('Balance')}</dt>
          <dd>
            <BalanceAmount balance={balance.balance} status={balance.status} />
          </dd>
        </div>
      </dl>

      <dl className="profile-list" aria-label={t('Customer details')}>
        {profileRows
          .filter(([, value]) => value !== '')
          .map(([label, value]) => (
            <div key={label}>
              <dt>{t(label)}</dt>
              <dd className="preserve-lines">{value}</dd>
            </div>
          ))}
        <div>
          <dt>{t('Customer since')}</dt>
          <dd>{formatUtcDate(customer.createdAtUtc)}</dd>
        </div>
      </dl>

      {isAdmin && (
        <div className="admin-actions">
          {customer.isActive ? (
            confirmingDeactivate ? (
              <ConfirmPanel
                title={t('Deactivate {name}?', { name: customer.name })}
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
                <p>
                  {t(
                    'They will no longer appear in the usual customer list, and no sales or payments can be added until you activate them again. Their history is kept. The balance must be ₹0.00 first.',
                  )}
                </p>
              </ConfirmPanel>
            ) : (
              <button type="button" className="button button-outline" onClick={() => setConfirmingDeactivate(true)}>
                {t('Deactivate customer')}
              </button>
            )
          ) : (
            <>
              <button type="button" className="button button-outline" onClick={() => changeStatus('activate')} disabled={changingStatus}>
                {changingStatus ? t('Activating…') : t('Activate customer')}
              </button>
              {statusError && (
                <p className="field-error" role="alert">
                  {t(statusError)}
                </p>
              )}
            </>
          )}
        </div>
      )}

      <LedgerSection
        customerId={customer.id}
        onChanged={(message) => {
          setLedgerNotice(message)
          reload() // the balance at the top changes too
        }}
      />
    </article>
  )
}
