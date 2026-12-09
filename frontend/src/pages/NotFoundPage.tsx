import { Link } from 'react-router-dom'

export function NotFoundPage() {
  return (
    <section>
      <h1>Page not found</h1>
      <p className="muted">This page does not exist.</p>
      <p>
        <Link to="/customers">Go to Customers / Khata</Link>
      </p>
    </section>
  )
}
