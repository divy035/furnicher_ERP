import { useLocation } from 'react-router-dom'

/** Shows where the app is (and the router state) so a test can check navigation. */
export function LocationDisplay() {
  const location = useLocation()
  return (
    <div data-testid="location" data-state={JSON.stringify(location.state ?? null)}>
      {location.pathname + location.search}
    </div>
  )
}
