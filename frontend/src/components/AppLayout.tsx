import { useState } from 'react'
import { NavLink, Outlet } from 'react-router-dom'
import { useAuth, useIsSuperAdmin } from '../auth/useAuth'

/**
 * The frame around every logged-in page: top bar with the app name, logged-in user and Logout,
 * ERP-style navigation in the left sidebar, and main content on the right. There is no dashboard:
 * the first page after login is Customers / Khata. Staff and Admin see the same navigation;
 * what differs is the buttons inside the pages (the server enforces the real rules).
 * The platform Super Admin has no business, so they only see "Businesses" (tenant management).
 */
export function AppLayout() {
  const { user, logout } = useAuth()
  const isSuperAdmin = useIsSuperAdmin()
  const [loggingOut, setLoggingOut] = useState(false)

  async function handleLogout() {
    setLoggingOut(true)
    await logout() // the auth provider then shows the login page
  }

  return (
    <div className="app-shell">
      <header className="app-header">
        <span className="brand">
          Furniture Khata
          {user?.tenant && <span className="brand-business"> · {user.tenant.name}</span>}
        </span>

        <div className="user-box">
          <span className="user-name">{user?.fullName}</span>
          {user?.roles.map((role) => (
            <span key={role} className="role-badge">
              {role}
            </span>
          ))}
          <button type="button" className="button button-secondary" onClick={handleLogout} disabled={loggingOut}>
            {loggingOut ? 'Logging out…' : 'Log out'}
          </button>
        </div>
      </header>

      <div className="app-body">
        <aside className="app-sidebar no-print">
          <nav aria-label="Main" className="main-nav">
            {isSuperAdmin ? (
              <NavLink to="/platform/tenants">Businesses</NavLink>
            ) : (
              <>
                <NavLink to="/customers">Customers / Khata</NavLink>
                <NavLink to="/items">Items</NavLink>
                <NavLink to="/sales">Invoices</NavLink>
                <NavLink to="/payments">Receipts</NavLink>
                <NavLink to="/quotations">Quotations</NavLink>
                <NavLink to="/reports">Reports</NavLink>
                <NavLink to="/settings">Settings</NavLink>
              </>
            )}
          </nav>
        </aside>

        <main className="app-main">
          <Outlet />
        </main>
      </div>
    </div>
  )
}
