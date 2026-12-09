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
  return (
    <>
      <TextField id={`${idPrefix}-from`} label={what ? `${what} from` : 'From date'} type="date" value={from} onChange={onFrom} />
      <TextField id={`${idPrefix}-to`} label={what ? `${what} to` : 'To date'} type="date" value={to} onChange={onTo} />
    </>
  )
}

/** Shown instead of asking the server when "from" is after "to". */
export function RangeProblem() {
  return (
    <p className="field-error" role="alert">
      The “from” date must be on or before the “to” date.
    </p>
  )
}
