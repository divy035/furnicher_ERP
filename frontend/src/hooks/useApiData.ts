import { useCallback, useEffect, useState } from 'react'
import { apiRequest } from '../api/apiClient'
import { ApiError } from '../api/ApiError'

interface Settled<T> {
  /** The address this result belongs to. A result for an old address is never shown as the current one. */
  path: string
  reloads: number
  data?: T
  error?: ApiError
}

export interface ApiData<T> {
  /** The loaded data for the CURRENT address (or, with keepPreviousData, the last data while a new one loads). */
  data: T | undefined
  error: ApiError | undefined
  /** True until the current address has answered. */
  loading: boolean
  /** Ask the server again (for example after "Try again", or after a change was saved). */
  reload: () => void
}

/**
 * Loads data from the API and keeps track of "loading / failed / ready". Cancels the request when the
 * screen goes away or the address changes, so a slow old answer can never overwrite a newer one.
 * Pass null to load nothing yet.
 */
export function useApiData<T>(path: string | null, options: { keepPreviousData?: boolean } = {}): ApiData<T> {
  const [settled, setSettled] = useState<Settled<T> | null>(null)
  const [reloads, setReloads] = useState(0)

  useEffect(() => {
    if (path === null) {
      return
    }
    const controller = new AbortController()

    apiRequest<T>(path, { signal: controller.signal })
      .then((data) => {
        if (!controller.signal.aborted) {
          setSettled({ path, reloads, data })
        }
      })
      .catch((caught: unknown) => {
        if (controller.signal.aborted) {
          return // the screen moved on; this answer is no longer wanted
        }
        setSettled({
          path,
          reloads,
          error: caught instanceof ApiError ? caught : new ApiError(500, 'Server error', 'Something went wrong. Please try again.'),
        })
      })

    return () => controller.abort()
  }, [path, reloads])

  const reload = useCallback(() => setReloads((count) => count + 1), [])

  const current = path !== null && settled !== null && settled.path === path && settled.reloads === reloads
  return {
    data: current ? settled.data : options.keepPreviousData ? settled?.data : undefined,
    error: current ? settled.error : undefined,
    loading: !current,
    reload,
  }
}
