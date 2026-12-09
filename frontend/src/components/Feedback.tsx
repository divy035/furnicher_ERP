import type { ReactNode } from 'react'
import type { ApiError } from '../api/ApiError'

/** A one-time success message with a Close button ("Invoice INV-000012 created."). */
export function Notice({ children, onDismiss }: { children: ReactNode; onDismiss: () => void }) {
  return (
    <div className="notice notice-success" role="status">
      <span>{children}</span>
      <button type="button" className="notice-close" onClick={onDismiss} aria-label="Dismiss message">
        ×
      </button>
    </div>
  )
}

/** A failed load, with the reason and a "Try again" button. The reference lets an administrator find the error in the log. */
export function LoadError({ error, onRetry, what }: { error: ApiError; onRetry: () => void; what: string }) {
  return (
    <div className="load-error" role="alert">
      <p>
        <strong>Could not load {what}.</strong> {error.message}
      </p>
      {error.traceId && <p className="muted small">Reference: {error.traceId}</p>}
      <button type="button" className="button button-outline" onClick={onRetry}>
        Try again
      </button>
    </div>
  )
}

/** Shown while data is loading. */
export function Loading({ what }: { what: string }) {
  return (
    <p className="loading" role="status">
      Loading {what}…
    </p>
  )
}

/** An error banner at the top of a form. */
export function FormError({ children }: { children: ReactNode }) {
  return (
    <div className="form-banner" role="alert">
      {children}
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
  return (
    <div className="confirm-panel" role="group" aria-label={title}>
      <p className="confirm-title">{title}</p>
      {children}
      {error && (
        <p className="field-error" role="alert">
          {error}
        </p>
      )}
      <div className="button-row">
        <button type="button" className="button button-danger" onClick={onConfirm} disabled={busy}>
          {busy ? busyLabel : confirmLabel}
        </button>
        <button type="button" className="button button-outline" onClick={onCancel} disabled={busy}>
          Cancel
        </button>
      </div>
    </div>
  )
}
