import { useAuth } from '../auth/useAuth'
import { TenantLogo } from '../branding/TenantLogoProvider'
import { useT } from '../i18n/i18nContext'

/**
 * Shown only on paper (invoice, receipt): the business's logo and name at the top, because the app's
 * header bar is not printed.
 */
export function PrintLetterhead() {
  const tenant = useAuth().user?.tenant
  const t = useT()
  if (!tenant) {
    return null
  }
  return (
    <div className="print-letterhead print-only">
      <TenantLogo className="print-letterhead-logo" alt={t('{name} logo', { name: tenant.name })} />
      <span className="print-letterhead-name">{tenant.name}</span>
    </div>
  )
}
