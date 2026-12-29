import type { ReactNode } from 'react'
import { Link } from 'react-router-dom'

/**
 * The "← Back" button at the top of a page. It always goes to the page one level up (the list, or the
 * customer / item the form belongs to), never "wherever the browser history was", so it is predictable
 * after saving a form or when the page was opened from a link. Not printed.
 */
export function BackLink({ to, children }: { to: string; children: ReactNode }) {
  return (
    <p className="back-row no-print">
      <Link to={to} className="back-link">
        {children}
      </Link>
    </p>
  )
}
