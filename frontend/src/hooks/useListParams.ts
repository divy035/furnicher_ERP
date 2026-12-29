import { useEffect, useRef, useState } from 'react'
import { useSearchParams } from 'react-router-dom'

/** The page number from the address; anything that is not a whole number from 1 up becomes page 1. */
export function readPage(value: string | null): number {
  const page = Number(value)
  return Number.isInteger(page) && page >= 1 ? page : 1
}

/** One of the allowed values, or the fallback. Compares with an array, so inherited names such as "constructor" never pass. */
export function readChoice<T extends string>(value: string | null, allowed: readonly T[], fallback: T): T {
  return value !== null && (allowed as readonly string[]).includes(value) ? (value as T) : fallback
}

/** A yyyy-MM-dd date from the address, or '' when it is missing or not a date. */
export function readDate(value: string | null): string {
  return value !== null && /^\d{4}-\d{2}-\d{2}$/.test(value) ? value : ''
}

/**
 * The state of a list screen (search words, filters, sort, page) lives in the address bar, so the Back
 * button returns to the same list and a list can be bookmarked or shared. This hook holds the common work:
 * the search box follows the keyboard at once, and the address (and so the API call) follows after a
 * short pause.
 */
export function useListParams() {
  const [params, setParams] = useSearchParams()
  const search = params.get('search') ?? ''

  const [searchText, setSearchText] = useState(search)
  const pauseTimer = useRef<ReturnType<typeof setTimeout> | undefined>(undefined)
  const latestSetParams = useRef(setParams)
  // The router hands a setSearchParams callback the parameters of the last render, not the newest ones.
  // When the paused search and a filter change land before React renders again, the second would wipe
  // out the first. So every change starts from the newest parameters kept here.
  const latestParams = useRef(params)
  useEffect(() => {
    latestSetParams.current = setParams
  })
  useEffect(() => {
    latestParams.current = params
  }, [params])
  useEffect(() => () => clearTimeout(pauseTimer.current), [])

  function update(make: (previous: URLSearchParams) => URLSearchParams, replace = false) {
    const previous = latestParams.current
    const next = make(previous)
    if (next === previous) {
      return
    }
    latestParams.current = next
    latestSetParams.current(next, replace ? { replace: true } : undefined)
  }

  function onSearchInput(text: string) {
    setSearchText(text)
    clearTimeout(pauseTimer.current)
    pauseTimer.current = setTimeout(() => {
      const wanted = text.trim()
      update((previous) => {
        if ((previous.get('search') ?? '') === wanted) {
          return previous
        }
        const next = new URLSearchParams(previous)
        if (wanted) {
          next.set('search', wanted)
        } else {
          next.delete('search')
        }
        next.delete('page') // a new search starts on the first page
        return next
      }, true)
    }, 300)
  }

  /** Sets (or, for an empty value, removes) address parameters. Starts again on page 1 unless keepPage. */
  function change(changes: Record<string, string>, keepPage = false) {
    update((previous) => {
      const next = new URLSearchParams(previous)
      for (const [key, value] of Object.entries(changes)) {
        if (value === '') {
          next.delete(key)
        } else {
          next.set(key, value)
        }
      }
      if (!keepPage) {
        next.delete('page')
      }
      return next
    })
  }

  /** Removes the search, filters and page. Parameters named in `keep` stay (for example the customer a list is about). */
  function clearAll(keep: readonly string[] = []) {
    clearTimeout(pauseTimer.current)
    setSearchText('')
    update((previous) => {
      const next = new URLSearchParams()
      for (const key of keep) {
        const value = previous.get(key)
        if (value !== null) {
          next.set(key, value)
        }
      }
      return next
    })
  }

  return { params, search, searchText, onSearchInput, change, clearAll, page: readPage(params.get('page')) }
}
