import { createContext } from 'react'
import type { UserSummary } from '../api/types'

export type AuthStatus =
  /** The page just opened and we are asking the server whether a session exists. */
  | 'loading'
  | 'authenticated'
  | 'unauthenticated'

export interface AuthContextValue {
  status: AuthStatus
  user: UserSummary | null
  /** Throws ApiError when the login fails. */
  login: (userName: string, password: string, tenantCode?: string) => Promise<void>
  logout: () => Promise<void>
}

export const AuthContext = createContext<AuthContextValue | null>(null)
