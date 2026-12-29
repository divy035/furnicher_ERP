import { useId, useState, type KeyboardEvent } from 'react'
import { useNavigate } from 'react-router-dom'
import { useT } from '../i18n/i18nContext'

export interface ListSuggestion {
  id: string
  title: string
  detail?: string
  to: string
}

interface ListSearchProps {
  id: string
  /** English label, e.g. "Search invoices" (translated here). */
  label: string
  /** English placeholder that says what can be typed (translated here). */
  placeholder: string
  value: string
  onChange: (value: string) => void
  /**
   * The first rows of the list the server sent for exactly what is typed now (undefined while that answer is
   * still coming). They are shown under the box; choosing one opens it. No extra request is made for them.
   */
  suggestions: ListSuggestion[] | undefined
}

/**
 * The search bar of a list screen: one search box (it searches every field) with suggestions while typing
 * (combobox pattern: ↑/↓ move, Enter opens, Escape closes). The list below still shows every match;
 * the suggestions are only a quick way to jump to one.
 */
export function ListSearch({ id, label, placeholder, value, onChange, suggestions }: ListSearchProps) {
  const t = useT()
  const navigate = useNavigate()
  const listId = useId()
  const [focused, setFocused] = useState(false)
  const [dismissed, setDismissed] = useState(false)
  const [active, setActive] = useState(-1)

  const options = suggestions ?? []
  const open = focused && !dismissed && value.trim() !== '' && options.length > 0
  const optionId = (index: number) => `${listId}-option-${index}`

  function choose(option: ListSuggestion) {
    setDismissed(true)
    navigate(option.to)
  }

  function onKeyDown(event: KeyboardEvent<HTMLInputElement>) {
    if (event.key === 'Escape') {
      setDismissed(true)
      setActive(-1)
      return
    }
    if (event.key === 'ArrowDown' || event.key === 'ArrowUp') {
      if (options.length === 0) {
        return
      }
      event.preventDefault()
      setDismissed(false)
      const step = event.key === 'ArrowDown' ? 1 : -1
      setActive((current) => (current + step + options.length) % options.length)
      return
    }
    if (event.key === 'Enter' && open && active >= 0 && options[active]) {
      event.preventDefault()
      choose(options[active])
    }
  }

  return (
    <div className="field list-search">
      <label htmlFor={id}>{t(label)}</label>
      <div className="list-search-row">
        <div className="list-search-box">
          <svg className="list-search-icon" viewBox="0 0 20 20" width="18" height="18" aria-hidden="true" focusable="false">
            <circle cx="8.5" cy="8.5" r="5.5" fill="none" stroke="currentColor" strokeWidth="2" />
            <path d="M13 13l4 4" stroke="currentColor" strokeWidth="2" strokeLinecap="round" />
          </svg>
          <input
            id={id}
            type="search"
            role="combobox"
            aria-autocomplete="list"
            aria-expanded={open}
            aria-controls={listId}
            aria-activedescendant={open && active >= 0 ? optionId(active) : undefined}
            autoComplete="off"
            spellCheck={false}
            maxLength={100}
            placeholder={t(placeholder)}
            value={value}
            onChange={(event) => {
              onChange(event.target.value)
              setDismissed(false)
              setActive(-1)
            }}
            onFocus={() => setFocused(true)}
            onBlur={() => setFocused(false)}
            onKeyDown={onKeyDown}
          />
          <ul id={listId} role="listbox" aria-label={t('Suggestions')} className="list-search-suggestions" hidden={!open}>
            {open &&
              options.map((option, index) => (
                <li
                  key={option.id}
                  id={optionId(index)}
                  role="option"
                  aria-selected={index === active}
                  className="list-search-option"
                  onPointerDown={(event) => event.preventDefault()} // keep the focus in the box
                  onPointerEnter={() => setActive(index)}
                  onClick={() => choose(option)}
                >
                  <span className="list-search-title">{option.title}</span>
                  {option.detail && <span className="list-search-detail">{option.detail}</span>}
                </li>
              ))}
          </ul>
        </div>
      </div>
    </div>
  )
}
