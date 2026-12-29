import { useEffect, useId, useRef, useState, type FocusEvent, type KeyboardEvent } from 'react'
import { useT } from '../i18n/i18nContext'

export interface DropdownOption {
  value: string
  /** English text, translated here. */
  label: string
}

interface DropdownProps {
  /** Id of the button, so a <label htmlFor> can point at it. */
  id?: string
  options: ReadonlyArray<DropdownOption>
  value: string
  onChange: (value: string) => void
  /** Id of the visible label. Use this or `label`. */
  labelId?: string
  /** English name when there is no visible label (translated here). */
  label?: string
  describedBy?: string | undefined
  invalid?: boolean
  required?: boolean
  disabled?: boolean | undefined
  className?: string
}

const POPUP_WIDTH = 288 // 18rem: when there is less room than this on the right, the list opens towards the left

/**
 * A dropdown with its own search box inside (the ERP style): click (or ↓) opens it, typing narrows the choices,
 * ↑/↓ move, Enter picks, Escape closes. It follows the ARIA "select-only combobox" pattern, so screen readers
 * announce it like a normal select.
 */
export function Dropdown({ id, options, value, onChange, labelId, label, describedBy, invalid, required, disabled, className }: DropdownProps) {
  const t = useT()
  const ownId = useId()
  const buttonId = id ?? `${ownId}-dropdown`
  const listId = `${buttonId}-list`
  const optionId = (index: number) => `${buttonId}-option-${index}`

  const rootRef = useRef<HTMLDivElement>(null)
  const buttonRef = useRef<HTMLButtonElement>(null)
  const filterRef = useRef<HTMLInputElement>(null)
  const [open, setOpen] = useState(false)
  const [filter, setFilter] = useState('')
  const [active, setActive] = useState(0)
  const [alignEnd, setAlignEnd] = useState(false)

  const words = filter.trim().toLocaleLowerCase()
  const shown = words
    ? options.filter((option) => t(option.label).toLocaleLowerCase().includes(words) || option.label.toLowerCase().includes(words))
    : options
  const selected = options.find((option) => option.value === value)
  const name = label ? t(label) : undefined

  function openList() {
    if (disabled) {
      return
    }
    setFilter('')
    setActive(Math.max(0, options.findIndex((option) => option.value === value)))
    const box = rootRef.current?.getBoundingClientRect()
    setAlignEnd(box !== undefined && box.left + POPUP_WIDTH > window.innerWidth && box.right > POPUP_WIDTH)
    setOpen(true)
  }

  function close(focusButton: boolean) {
    setOpen(false)
    if (focusButton) {
      buttonRef.current?.focus()
    }
  }

  function pick(option: DropdownOption) {
    close(true)
    if (option.value !== value) {
      onChange(option.value)
    }
  }

  useEffect(() => {
    if (open) {
      filterRef.current?.focus()
    }
  }, [open])

  // A click anywhere outside closes the list.
  useEffect(() => {
    if (!open) {
      return
    }
    const onPointerDown = (event: Event) => {
      if (!rootRef.current?.contains(event.target as Node)) {
        setOpen(false)
      }
    }
    document.addEventListener('pointerdown', onPointerDown)
    return () => document.removeEventListener('pointerdown', onPointerDown)
  }, [open])

  // Keep the highlighted choice in view in a long list.
  useEffect(() => {
    if (open) {
      document.getElementById(`${buttonId}-option-${active}`)?.scrollIntoView?.({ block: 'nearest' })
    }
  }, [open, active, buttonId])

  function onBlur(event: FocusEvent<HTMLDivElement>) {
    // Tab moved the focus to something else on the page.
    if (open && event.relatedTarget instanceof Node && !rootRef.current?.contains(event.relatedTarget)) {
      setOpen(false)
    }
  }

  function onButtonKeyDown(event: KeyboardEvent<HTMLButtonElement>) {
    if ((event.key === 'ArrowDown' || event.key === 'ArrowUp') && !open) {
      event.preventDefault()
      openList()
    }
  }

  function onFilterKeyDown(event: KeyboardEvent<HTMLInputElement>) {
    switch (event.key) {
      case 'ArrowDown':
      case 'ArrowUp': {
        event.preventDefault()
        if (shown.length > 0) {
          const step = event.key === 'ArrowDown' ? 1 : -1
          setActive((current) => (current + step + shown.length) % shown.length)
        }
        return
      }
      case 'Enter': {
        event.preventDefault() // never submits the form around it
        const option = shown[active]
        if (option) {
          pick(option)
        }
        return
      }
      case 'Escape': {
        event.preventDefault()
        event.stopPropagation()
        close(true)
        return
      }
      case 'Tab':
        setOpen(false)
        return
    }
  }

  return (
    <div ref={rootRef} className={`dropdown${className ? ` ${className}` : ''}`} onBlur={onBlur}>
      <button
        ref={buttonRef}
        id={buttonId}
        type="button"
        role="combobox"
        aria-haspopup="listbox"
        aria-expanded={open}
        aria-controls={listId}
        aria-labelledby={labelId}
        aria-label={name}
        aria-describedby={describedBy}
        aria-invalid={invalid ? true : undefined}
        aria-required={required ? true : undefined}
        disabled={disabled}
        data-value={value}
        className="dropdown-button"
        onClick={() => (open ? close(false) : openList())}
        onKeyDown={onButtonKeyDown}
      >
        <span className="dropdown-value">{selected ? t(selected.label) : ''}</span>
        <svg className="dropdown-chevron" viewBox="0 0 20 20" width="18" height="18" aria-hidden="true" focusable="false">
          <path d="M5 7.5l5 5 5-5" fill="none" stroke="currentColor" strokeWidth="2" strokeLinecap="round" strokeLinejoin="round" />
        </svg>
      </button>

      {open && (
        <div className={`dropdown-popup${alignEnd ? ' dropdown-popup-end' : ''}`}>
          <div className="dropdown-search">
            <svg className="dropdown-search-icon" viewBox="0 0 20 20" width="18" height="18" aria-hidden="true" focusable="false">
              <circle cx="8.5" cy="8.5" r="5.5" fill="none" stroke="currentColor" strokeWidth="2" />
              <path d="M13 13l4 4" stroke="currentColor" strokeWidth="2" strokeLinecap="round" />
            </svg>
            <input
              ref={filterRef}
              type="text"
              aria-label={t('Type to filter')}
              aria-controls={listId}
              aria-activedescendant={shown[active] ? optionId(active) : undefined}
              autoComplete="off"
              spellCheck={false}
              maxLength={50}
              value={filter}
              onChange={(event) => {
                setFilter(event.target.value)
                setActive(0)
              }}
              onKeyDown={onFilterKeyDown}
            />
            <button type="button" className="dropdown-close" aria-label={t('Close the list')} onClick={() => close(true)}>
              ×
            </button>
          </div>

          <ul id={listId} role="listbox" aria-labelledby={labelId} aria-label={name} className="dropdown-list">
            {shown.map((option, index) => (
              <li
                key={option.value}
                id={optionId(index)}
                role="option"
                aria-selected={index === active}
                data-value={option.value}
                data-current={option.value === value ? 'true' : undefined}
                className="dropdown-option"
                onMouseDown={(event) => event.preventDefault()} // keep the focus in the search box
                onPointerEnter={() => setActive(index)}
                onClick={() => pick(option)}
              >
                {t(option.label)}
              </li>
            ))}
          </ul>
          {shown.length === 0 && <p className="dropdown-empty">{t('Nothing matches “{text}”.', { text: filter.trim() })}</p>}

          <div className="dropdown-footer">
            <span aria-live="polite">{t('{shown} of {total}', { shown: shown.length, total: options.length })}</span>
            <span aria-hidden="true">{t('↑↓ move · Enter select · Esc close')}</span>
          </div>
        </div>
      )}
    </div>
  )
}
