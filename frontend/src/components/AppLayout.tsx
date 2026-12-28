import { useState } from 'react'
import { NavLink, Outlet } from 'react-router-dom'
import { useAuth, useIsSuperAdmin } from '../auth/useAuth'
import { TenantLogo, TenantLogoProvider } from '../branding/TenantLogoProvider'
import { APP_MARK_URL } from '../branding/tenantLogoContext'
import { useT } from '../i18n/i18nContext'
import { GlobalSearch } from './GlobalSearch'
import { SettingsMenu } from './SettingsMenu'

/**
 * The frame around every logged-in page: top bar with the OM INTERIOR mark and app name, the user's
 * business (its own logo next to its name, when it has one), the search box (whole business), the logged-in user and the ⚙ settings menu
 * (business details, language, log out); ERP-style navigation in the left sidebar, and main content on the right.
 * There is no dashboard: the first page after login is Customers / Khata. Staff and Admin see the same
 * navigation; what differs is the buttons inside the pages (the server enforces the real rules).
 * The platform Super Admin has no business: businesses are managed through the API (Swagger), so
 * they only see the "Platform" page that explains this.
 */
export function AppLayout() {
  const { user, logout } = useAuth()
  const isSuperAdmin = useIsSuperAdmin()
  const t = useT()
  const [loggingOut, setLoggingOut] = useState(false)

  async function handleLogout() {
    setLoggingOut(true)
    await logout() // the auth provider then shows the login page
  }

  return (
    <TenantLogoProvider>
      <div className="app-shell">
        <header className="app-header">
          <span className="brand">
            <img src={APP_MARK_URL} alt="" className="brand-mark" width={34} height={34} />
            <span className="brand-name">{t('Furniture Khata')}</span>
            {user?.tenant && (
              <span className="brand-business">
                <TenantLogo className="brand-business-logo" alt={t('{name} logo', { name: user.tenant.name })} />
                <span>{user.tenant.name}</span>
              </span>
            )}
          </span>

          {!isSuperAdmin && <GlobalSearch />}

          <div className="user-box">
            <span className="user-name">{user?.fullName}</span>
            {user?.roles.map((role) => (
              <span key={role} className="role-badge">
                {t(role)}
              </span>
            ))}
            <SettingsMenu showBusinessDetails={!isSuperAdmin} loggingOut={loggingOut} onLogout={handleLogout} />
          </div>
        </header>

        <div className="app-body">
          <aside className="app-sidebar no-print">
            <nav aria-label={t('Main')} className="main-nav">
              {isSuperAdmin ? (
                <NavLink to="/platform">{t('Platform')}</NavLink>
              ) : (
                <>
                  <NavLink to="/customers">{t('Customers / Khata')}</NavLink>
                  <NavLink to="/items">{t('Items')}</NavLink>
                  <NavLink to="/sales">{t('Invoices')}</NavLink>
                  <NavLink to="/payments">{t('Receipts')}</NavLink>
                  <NavLink to="/quotations">{t('Quotations')}</NavLink>
                  <NavLink to="/reports">{t('Reports')}</NavLink>
                </>
              )}
            </nav>
          </aside>

          <main className="app-main">
            <Outlet />
          </main>
        </div>
      </div>
    </TenantLogoProvider>
  )
}
