import { APP_LOGO_URL } from '../../branding/tenantLogoContext'
import { useT } from '../../i18n/i18nContext'

/**
 * Super Admin only. The platform owner has no business data, and businesses (tenants) are managed
 * through the API, not through a screen in the app. This page only explains where to do that.
 */
export function PlatformPage() {
  const t = useT()
  return (
    <section className="platform-page">
      <img src={APP_LOGO_URL} alt="OM INTERIOR" className="platform-logo" />
      <h1>{t('Platform owner')}</h1>
      <p className="muted">
        {t("You are logged in as the platform Super Admin. You do not see any business's customers, invoices or khata.")}
      </p>

      <div className="card">
        <h2>{t('Manage businesses through the API')}</h2>
        <p>
          {t('Create, change, switch off, delete (soft) and restore businesses, and add their logo, with the endpoints below. In development they are listed in Swagger (/swagger).')}{' '}
          <code>/api/v1/tenants</code>
        </p>
        <ol>
          <li>
            <code>POST /api/v1/auth/login</code> {t('with your user name and password (leave the business code empty).')}
          </li>
          <li>{t('Copy the access token and press Authorize in Swagger.')}</li>
          <li>
            <code>POST /api/v1/tenants</code> {t('creates a business together with its first Admin.')}
          </li>
          <li>
            <code>PUT /api/v1/tenants/&#123;id&#125;/logo</code> {t('adds its logo (PNG, JPG, WEBP or SVG, at most 512 KB).')}
          </li>
        </ol>
        <p className="muted small">{t("The business's people then log in here with its business code.")}</p>
      </div>
    </section>
  )
}
