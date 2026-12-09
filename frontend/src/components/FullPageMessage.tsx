import type { ReactNode } from 'react'

/** A centred message that fills the screen: "Loading…" while the app starts. */
export function FullPageMessage({ children }: { children: ReactNode }) {
  return (
    <div className="full-page-message" role="status">
      {children}
    </div>
  )
}
