import type { ReactNode } from 'react'
import type { ApiError } from '../api/ApiError'
import { useT, type Translate } from '../i18n/i18nContext'

/** Plain text is translated; anything else (already built from translated parts) is shown as it is. */
function translated(t: Translate, children: ReactNode): ReactNode {
  return typeof children === 'string' ? t(children) : children
}

/** A one-time success message with a Close button ("Invoice INV-000012 created."). */
export function Notice({ children, onDismiss }: { children: ReactNode; onDismiss: () => void }) {
  const t = useT()
  return (
    <div className="notice notice-success" role="status">
      <span>{translated(t, children)}</span>
      <button type="button" className="notice-close" onClick={onDismiss} aria-label={t('Dismiss message')}>
        ×
      </button>
    </div>
  )
}

/** A failed load, with the reason and a "Try again" button. The reference lets an administrator find the error in the log. */
export function LoadError({ error, onRetry, what }: { error: ApiError; onRetry: () => void; what: string }) {
  const t = useT()
  return (
    <div className="load-error" role="alert">
      <p>
        <strong>{t('Could not load {what}.', { what: t(what) })}</strong> {t(error.message)}
      </p>
      {error.traceId && <p className="muted small">{t('Reference: {id}', { id: error.traceId })}</p>}
      <button type="button" className="button button-outline" onClick={onRetry}>
        {t('Try again')}
      </button>
    </div>
  )
}

/** Shown while data is loading. */
export function Loading({ what }: { what: string }) {
  const t = useT()
  return (
    <p className="loading" role="status">
      {t('Loading {what}…', { what: t(what) })}
    </p>
  )
}

/** An error banner at the top of a form. */
export function FormError({ children }: { children: ReactNode }) {
  const t = useT()
  return (
    <div className="form-banner" role="alert">
      {translated(t, children)}
    </div>
  )
}

interface ConfirmPanelProps {
  title: string
  children?: ReactNode
  confirmLabel: string
  busyLabel: string
  busy: boolean
  error?: string | null
  onConfirm: () => void
  onCancel: () => void
}

/**
 * An "Are you sure?" box that opens in the page (not a pop-up window), for actions that are hard to undo.
 * The error, if the server refuses, appears inside the box.
 */
export function ConfirmPanel({ title, children, confirmLabel, busyLabel, busy, error, onConfirm, onCancel }: ConfirmPanelProps) {
  const t = useT()
  return (
    <div className="confirm-panel" role="group" aria-label={t(title)}>
      <p className="confirm-title">{t(title)}</p>
      {translated(t, children)}
      {error && (
        <p className="field-error" role="alert">
          {t(error)}
        </p>
      )}
      <div className="button-row">
        <button type="button" className="button button-danger" onClick={onConfirm} disabled={busy}>
          {busy ? t(busyLabel) : t(confirmLabel)}
        </button>
        <button type="button" className="button button-outline" onClick={onCancel} disabled={busy}>
          {t('Cancel')}
        </button>
      </div>
    </div>
  )
}
