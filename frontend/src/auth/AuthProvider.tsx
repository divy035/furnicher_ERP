import { useCallback, useEffect, useMemo, useState, type ReactNode } from 'react'
import { refreshSession, setSessionLostHandler } from '../api/apiClient'
import * as authApi from '../api/authApi'
import type { UserSummary } from '../api/types'
import { AuthContext, type AuthContextValue, type AuthStatus } from './authContext'

interface AuthState {
  status: AuthStatus
  user: UserSummary | null
}

const LOADING: AuthState = { status: 'loading', user: null }
const LOGGED_OUT: AuthState = { status: 'unauthenticated', user: null }

/**
 * Knows who is logged in. When the page opens it asks the server (through the HttpOnly refresh cookie)
 * whether a session exists, so a page reload does not log the user out.
 */
export function AuthProvider({ children }: { children: ReactNode }) {
  const [state, setState] = useState<AuthState>(LOADING)

  useEffect(() => {
    let cancelled = false

    // The API client calls this when the server says the session is over (for example the account
    // was disabled): the protected pages then send the user back to the login page.
    setSessionLostHandler(() => setState(LOGGED_OUT))

    // In development React runs effects twice. refreshSession() shares ONE request between both,
    // so the refresh cookie is not used twice (see apiClient.ts).
    refreshSession()
      .then((session) => {
        if (!cancelled) {
          setState(session ? { status: 'authenticated', user: session.user } : LOGGED_OUT)
        }
      })
      .catch(() => {
        // Server unreachable: we cannot tell. Show the login page; the cookie is untouched,
        // so reloading once the server is back restores the session.
        if (!cancelled) {
          setState(LOGGED_OUT)
        }
      })

    return () => {
      cancelled = true
      setSessionLostHandler(null)
    }
  }, [])

  const login = useCallback(async (userName: string, password: string, tenantCode?: string) => {
    const session = await authApi.login(userName, password, tenantCode)
    setState({ status: 'authenticated', user: session.user })
  }, [])

  const logout = useCallback(async () => {
    try {
      await authApi.logout()
    } catch {
      // Even if the server could not be reached, this browser is logged out (token dropped).
    } finally {
      setState(LOGGED_OUT)
    }
  }, [])

  const value = useMemo<AuthContextValue>(
    () => ({ status: state.status, user: state.user, login, logout }),
    [state, login, logout],
  )

  return <AuthContext.Provider value={value}>{children}</AuthContext.Provider>
}
