import { CSRF_HEADERS, send } from './apiClient'
import { readApiError } from './ApiError'
import { tokenStore } from './tokenStore'
import type { LoginResponse } from './types'

/**
 * Logs in. On success the access token is kept in memory (never in browser storage) and the server has
 * set the HttpOnly refresh cookie. On failure an ApiError is thrown; a wrong password always gives the
 * same message, whatever the reason, so nobody can find out which user names exist.
 */
export async function login(userName: string, password: string, tenantCode?: string): Promise<LoginResponse> {
  // An empty business code is only for the platform Super Admin; the field is then left out.
  const body = tenantCode ? { tenantCode, userName, password } : { userName, password }
  const response = await send('/api/v1/auth/login', {
    method: 'POST',
    headers: { Accept: 'application/json', 'Content-Type': 'application/json' },
    body: JSON.stringify(body),
  })
  if (!response.ok) {
    throw await readApiError(response)
  }
  const session = (await response.json()) as LoginResponse
  tokenStore.set(session.accessToken)
  return session
}

/**
 * Logs out: the server revokes the refresh token and clears the cookie. The in-memory token is
 * dropped even when the server cannot be reached, so this browser is logged out either way.
 */
export async function logout(): Promise<void> {
  try {
    await send('/api/v1/auth/logout', {
      method: 'POST',
      headers: { Accept: 'application/json', ...CSRF_HEADERS },
    })
  } finally {
    tokenStore.clear()
  }
}
