import { useEffect, useState } from 'react'

/** Follows `value`, but only after it has stopped changing for `delayMs` (so typing does not call the API on every key). */
export function useDebouncedValue<T>(value: T, delayMs: number): T {
  const [debounced, setDebounced] = useState(value)

  useEffect(() => {
    const timer = setTimeout(() => setDebounced(value), delayMs)
    return () => clearTimeout(timer)
  }, [value, delayMs])

  return debounced
}
