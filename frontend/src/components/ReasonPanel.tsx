import { useId, useState, type ReactNode } from 'react'
import { fieldError, type ApiError } from '../api/ApiError'
import { useT } from '../i18n/i18nContext'
import { ConfirmPanel } from './Feedback'
import { TextField } from './FormFields'

const REASON_MIN = 5
const REASON_MAX = 400

interface ReasonPanelProps {
  title: string
  /** Explains what will happen. */
  children?: ReactNode
  confirmLabel: string
  busyLabel: string
  busy: boolean
  /** The server's answer when it refused (shown inside the box; a problem with the reason is shown under the reason). */
  error: ApiError | null
  onConfirm: (reason: string) => void
  onCancel: () => void
}

/**
 * An "Are you sure?" box that also asks WHY. Cancelling an invoice, reversing a payment or a khata entry
 * and adjusting stock all need a reason that is kept forever in the history, so nobody can do them by
 * accident. The server checks the reason too; this only saves a round trip for the obvious mistakes.
 */
export function ReasonPanel({ title, children, confirmLabel, busyLabel, busy, error, onConfirm, onCancel }: ReasonPanelProps) {
  const id = useId()
  const t = useT()
  const [reason, setReason] = useState('')
  const [localError, setLocalError] = useState<string | undefined>()

  function confirm() {
    const trimmed = reason.trim()
    if (trimmed.length < REASON_MIN) {
      setLocalError(t('Write a reason of at least {min} characters, so the history makes sense later.', { min: REASON_MIN }))
      return
    }
    setLocalError(undefined)
    onConfirm(trimmed)
  }

  const reasonProblem = localError ?? fieldError(error, 'reason')
  // Keep the whole message for problems that are not about the reason (already reversed, no permission, no connection...).
  const generalProblem = error && !fieldError(error, 'reason') ? error.message : null

  return (
    <ConfirmPanel title={title} confirmLabel={confirmLabel} busyLabel={busyLabel} busy={busy} error={generalProblem} onConfirm={confirm} onCancel={onCancel}>
      {children}
      <TextField
        id={`${id}-reason`}
        label="Reason"
        required
        multiline
        rows={2}
        maxLength={REASON_MAX}
        value={reason}
        onChange={(value) => {
          setReason(value)
          setLocalError(undefined)
        }}
        error={reasonProblem}
        hint="Kept in the history with your name and the date."
      />
    </ConfirmPanel>
  )
}
