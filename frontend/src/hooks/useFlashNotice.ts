import { useEffect, useState } from 'react'
import { useLocation, useNavigate } from 'react-router-dom'

/**
 * A one-time success message passed from the previous screen ("Invoice INV-000012 created."). It is read
 * once, then removed from the browser history entry, so reloading the page does not show it again.
 */
export function useFlashNotice(): [string | null, () => void] {
  const location = useLocation()
  const navigate = useNavigate()

  const [notice, setNotice] = useState<string | null>(() => readNotice(location.state))
  const hasStateNotice = readNotice(location.state) !== null

  useEffect(() => {
    if (hasStateNotice) {
      navigate(location.pathname + location.search, { replace: true, state: null })
    }
  }, [hasStateNotice, location.pathname, location.search, navigate])

  return [notice, () => setNotice(null)]
}

function readNotice(state: unknown): string | null {
  const notice = (state as { notice?: unknown } | null)?.notice
  return typeof notice === 'string' && notice.length > 0 && notice.length < 500 ? notice : null
}
