import type { ReactNode } from 'react'
import { useT } from '../i18n/i18nContext'

/** A centred message that fills the screen: "Loading…" while the app starts. Plain text is translated. */
export function FullPageMessage({ children }: { children: ReactNode }) {
  const t = useT()
  return (
    <div className="full-page-message" role="status">
      {typeof children === 'string' ? t(children) : children}
    </div>
  )
}
