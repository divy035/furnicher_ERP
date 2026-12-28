import { Navigate, Outlet, useLocation } from 'react-router-dom'
import { FullPageMessage } from '../components/FullPageMessage'
import { useAuth } from './useAuth'

/**
 * Wraps every page that needs a login. Not logged in = sent to /login, and after logging in the user
 * comes back to the page they wanted.
 *
 * This only decides what the SCREEN shows. The real protection is on the server: the API refuses every
 * request without a valid token, whatever this component does.
 */
export function ProtectedRoute() {
  const { status } = useAuth()
  const location = useLocation()

  if (status === 'loading') {
    return <FullPageMessage>Loading…</FullPageMessage> // translated inside FullPageMessage
  }
  if (status === 'unauthenticated') {
    return <Navigate to="/login" replace state={{ from: location.pathname + location.search }} />
  }
  return <Outlet />
}
