import { useState } from 'react'
import { NavLink, Outlet } from 'react-router-dom'
import { useAuth } from '../auth/useAuth'

/**
 * The frame around every logged-in page: top bar with the app name, navigation, the logged-in user and
 * Logout. There is no dashboard: the first page after login is Customers / Khata. Staff and Admin see the
 * same navigation; what differs is the buttons inside the pages (the server enforces the real rules).
 */
export function AppLayout() {
  const { user, logout } = useAuth()
  const [loggingOut, setLoggingOut] = useState(false)

  async function handleLogout() {
    setLoggingOut(true)
    await logout() // the auth provider then shows the login page
  }

  return (
    <div className="app-shell">
      <header className="app-header">
        <span className="brand">Furniture Khata</span>

        <nav aria-label="Main" className="main-nav">
          <NavLink to="/customers">Customers / Khata</NavLink>
          <NavLink to="/items">Items</NavLink>
          <NavLink to="/sales">Invoices</NavLink>
          <NavLink to="/payments">Receipts</NavLink>
          <NavLink to="/reports">Reports</NavLink>
        </nav>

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

      <main className="app-main">
        <Outlet />
      </main>
    </div>
  )
}
