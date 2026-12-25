import { useContext } from 'react'
import { AuthContext, type AuthContextValue } from './authContext'

export function useAuth(): AuthContextValue {
  const value = useContext(AuthContext)
  if (value === null) {
    throw new Error('useAuth must be used inside <AuthProvider>.')
  }
  return value
}

/**
 * True for an Admin. Screens use it only to HIDE buttons Staff cannot use; the server checks the role
 * on every request anyway, so hiding a button is a convenience and never the protection.
 */
export function useIsAdmin(): boolean {
  return useAuth().user?.roles.includes('Admin') ?? false
}

/** True for the platform owner (manages businesses only; never sees any business's data). */
export function useIsSuperAdmin(): boolean {
  return useAuth().user?.roles.includes('SuperAdmin') ?? false
}
