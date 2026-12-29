import type { ReactNode } from 'react'
import { Link } from 'react-router-dom'
import type { CustomerResponse } from '../api/types'
import { useApiData } from '../hooks/useApiData'
import { useT } from '../i18n/i18nContext'
import { NotFoundPage } from '../pages/NotFoundPage'
import { BalanceAmount } from './BalanceAmount'
import { LoadError, Loading } from './Feedback'

/**
 * Loads the customer for a sale or payment form and decides whether the form may be shown:
 * not found, failed, loading, or inactive (the server refuses sales and payments for inactive customers,
 * so the form is not offered at all). Otherwise it renders the form with the customer.
 */
export function CustomerGate({ customerId, children }: { customerId: string; children: (customer: CustomerResponse) => ReactNode }) {
  const t = useT()
  const { data, error, reload } = useApiData<CustomerResponse>(`/api/v1/customers/${customerId}`)

  if (error?.status === 404) {
    return <NotFoundPage />
  }
  if (error) {
    return <LoadError error={error} onRetry={reload} what="this customer" />
  }
  if (!data) {
    return <Loading what="customer" />
  }
  if (!data.isActive) {
    return (
      <section>
        <h1>{t('{name} is inactive', { name: data.name })}</h1>
        <p>
          {t(
            'Sales and payments cannot be added for an inactive customer (nor adjustments to the khata). An Admin can activate the customer from their page.',
          )}
        </p>
        <p>
          <Link to={`/customers/${data.id}`} className="back-link">{t('← Back to {name}', { name: data.name })}</Link>
        </p>
      </section>
    )
  }
  return <>{children(data)}</>
}

/** "Sale for Ramesh Kumar (C-00012) · Balance ₹9,000.00 Due", shown above a form so the right customer is obvious. */
export function CustomerContext({ customer, action }: { customer: CustomerResponse; action: string }) {
  const t = useT()
  return (
    <>
      <p>
        <Link to={`/customers/${customer.id}`} className="back-link">{t('← Back to {name}', { name: customer.name })}</Link>
      </p>
      <h1>{t('{action} for {name}', { action: t(action), name: customer.name })}</h1>
      <p className="muted">
        {customer.code} · {customer.phone} · {t('Balance right now:')}{' '}
        <BalanceAmount balance={customer.balance.balance} status={customer.balance.status} />
      </p>
    </>
  )
}
