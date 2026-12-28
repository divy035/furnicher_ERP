import { useT } from '../i18n/i18nContext'
import { TextField } from './FormFields'

interface DateRangeProps {
  idPrefix: string
  from: string
  to: string
  onFrom: (value: string) => void
  onTo: (value: string) => void
  /** What the dates are about, e.g. "Invoice date". Appears in the labels. */
  what?: string
}

/** "From date" and "To date" boxes. The server checks the range too; see RangeProblem for the message. */
export function DateRangeFields({ idPrefix, from, to, onFrom, onTo, what }: DateRangeProps) {
  const t = useT()
  return (
    <>
      <TextField id={`${idPrefix}-from`} label={what ? t('{what} from', { what: t(what) }) : 'From date'} type="date" value={from} onChange={onFrom} />
      <TextField id={`${idPrefix}-to`} label={what ? t('{what} to', { what: t(what) }) : 'To date'} type="date" value={to} onChange={onTo} />
    </>
  )
}

/** Shown instead of asking the server when "from" is after "to". */
export function RangeProblem() {
  const t = useT()
  return (
    <p className="field-error" role="alert">
      {t('The “from” date must be on or before the “to” date.')}
    </p>
  )
}
