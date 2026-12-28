import { Link } from 'react-router-dom'
import type { CustomerResponse } from '../api/types'
import { useApiData } from '../hooks/useApiData'
import { useT } from '../i18n/i18nContext'
import { isGuid } from '../lib/requestId'

/**
 * Shown on the invoice and receipt lists when they were opened from one customer's page
 * ("Showing only Ramesh Kumar's invoices · Show all"). The filtering itself is done by the server.
 */
export function CustomerFilterNote({ customerId, what, onShowAll }: { customerId: string; what: string; onShowAll: () => void }) {
  const t = useT()
  const { data } = useApiData<CustomerResponse>(isGuid(customerId) ? `/api/v1/customers/${customerId}` : null)
  return (
    <p className="filter-note">
      {t('Showing only {what} of', { what: t(what) })}{' '}
      {data ? <Link to={`/customers/${customerId}`}>{data.name}</Link> : t('one customer')}.{' '}
      <button type="button" className="link-button" onClick={onShowAll}>
        {t('Show everyone')}
      </button>
    </p>
  )
}
