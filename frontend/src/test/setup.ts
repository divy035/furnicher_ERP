import '@testing-library/jest-dom/vitest'
import { cleanup } from '@testing-library/react'
import { afterEach, vi } from 'vitest'
import { tokenStore } from '../api/tokenStore'
import { setSessionLostHandler } from '../api/apiClient'

// Every test starts clean: no leftover token, no leftover session handler, no leftover mocks.
afterEach(() => {
  cleanup()
  tokenStore.clear()
  setSessionLostHandler(null)
  vi.unstubAllGlobals()
  vi.restoreAllMocks()
  window.localStorage.clear()
  window.sessionStorage.clear()
})
