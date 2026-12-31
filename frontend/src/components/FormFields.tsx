import { useT } from '../i18n/i18nContext'
import { DateField } from './DateField'
import { Dropdown } from './Dropdown'

// Labels, hints, options and error messages are given in English and translated here, so every form follows
// the chosen language. A text without a translation (a customer's name, a server message) stays as it is.

interface FieldShared {
  id: string
  label: string
  /** Error message shown under the box and linked to it for screen readers. */
  error?: string | undefined
  /** Short help text shown under the label. */
  hint?: string | undefined
  required?: boolean
  disabled?: boolean
}

function describedBy(id: string, hint: string | undefined, error: string | undefined): string | undefined {
  const ids = [hint ? `${id}-hint` : '', error ? `${id}-error` : ''].filter(Boolean)
  return ids.length > 0 ? ids.join(' ') : undefined
}

interface TextFieldProps extends FieldShared {
  value: string
  onChange: (value: string) => void
  type?: 'text' | 'email' | 'tel' | 'date' | 'password'
  inputMode?: 'text' | 'decimal' | 'numeric' | 'tel' | 'email'
  maxLength?: number
  /** Latest allowed value for a date box (a date in the future is not accepted by the server).
   *  A date box (type "date") is the app's own DateField: "31 Dec 2026" plus a calendar. */
  max?: string
  autoComplete?: string
  multiline?: boolean
  rows?: number
}

/** A labelled text box (or text area) that shows its own error. */
export function TextField(props: TextFieldProps) {
  const t = useT()
  const { id, label, error, hint, required, disabled, value, onChange, multiline } = props
  const common = {
    id,
    value,
    disabled,
    maxLength: props.maxLength,
    autoComplete: props.autoComplete,
    'aria-invalid': error ? true : undefined,
    'aria-required': required ? true : undefined,
    'aria-describedby': describedBy(id, hint, error),
  }

  return (
    <div className={`field${error ? ' field-invalid' : ''}`}>
      <label htmlFor={id} data-required={required ? 'true' : undefined}>
        {t(label)}
      </label>
      {hint && (
        <p id={`${id}-hint`} className="field-hint">
          {t(hint)}
        </p>
      )}
      {props.type === 'date' ? (
        <DateField
          id={id}
          value={value}
          onChange={onChange}
          max={props.max}
          disabled={disabled}
          required={required}
          invalid={Boolean(error)}
          describedBy={describedBy(id, hint, error)}
        />
      ) : multiline ? (
        <textarea {...common} rows={props.rows ?? 3} onChange={(event) => onChange(event.target.value)} />
      ) : (
        <input
          {...common}
          type={props.type ?? 'text'}
          inputMode={props.inputMode}
          max={props.max}
          onChange={(event) => onChange(event.target.value)}
        />
      )}
      {error && (
        <p id={`${id}-error`} className="field-error">
          {t(error)}
        </p>
      )}
    </div>
  )
}

interface SelectFieldProps extends FieldShared {
  value: string
  onChange: (value: string) => void
  options: ReadonlyArray<{ value: string; label: string }>
}

export function SelectField({ id, label, error, hint, required, disabled, value, onChange, options }: SelectFieldProps) {
  const t = useT()
  return (
    <div className={`field${error ? ' field-invalid' : ''}`}>
      <label id={`${id}-label`} htmlFor={id} data-required={required ? 'true' : undefined}>
        {t(label)}
      </label>
      {hint && (
        <p id={`${id}-hint`} className="field-hint">
          {t(hint)}
        </p>
      )}
      <Dropdown
        id={id}
        labelId={`${id}-label`}
        value={value}
        options={options}
        onChange={onChange}
        disabled={disabled}
        invalid={Boolean(error)}
        required={required}
        describedBy={describedBy(id, hint, error)}
      />
      {error && (
        <p id={`${id}-error`} className="field-error">
          {t(error)}
        </p>
      )}
    </div>
  )
}
