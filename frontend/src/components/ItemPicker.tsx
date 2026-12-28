import { useEffect, useRef, useState, type KeyboardEvent } from 'react'
import type { ItemListItem, PagedResult } from '../api/types'
import { useApiData } from '../hooks/useApiData'
import { useDebouncedValue } from '../hooks/useDebouncedValue'
import { useT, type Translate } from '../i18n/i18nContext'
import { formatMoney, formatQuantity } from '../lib/money'

interface ItemPickerProps {
  id: string
  label: string
  value: ItemListItem | null
  onChange: (item: ItemListItem | null) => void
  error?: string | undefined
  disabled?: boolean
}

function stockText(t: Translate, item: ItemListItem): string {
  if (!item.tracksStock) {
    return t('Service')
  }
  return item.currentStock > 0 ? t('{quantity} {unit} in stock', { quantity: formatQuantity(item.currentStock), unit: item.unit }) : t('Out of stock')
}

/**
 * Search-as-you-type picker for one furniture item. Type part of a code, name or category; use the arrow
 * keys and Enter (or click) to choose. Only active items are offered. Once chosen it shows the item with a
 * "Change item" button.
 */
export function ItemPicker({ id, label, value, onChange, error, disabled }: ItemPickerProps) {
  const t = useT()
  const [query, setQuery] = useState('')
  const [open, setOpen] = useState(false)
  const [activeIndex, setActiveIndex] = useState(0)
  const inputRef = useRef<HTMLInputElement>(null)
  const refocus = useRef(false)

  const search = useDebouncedValue(query.trim(), 250)
  const path =
    open && value === null
      ? `/api/v1/items?${new URLSearchParams({ ...(search ? { search } : {}), status: 'Active', pageSize: '10' })}`
      : null
  const { data, error: loadError, loading } = useApiData<PagedResult<ItemListItem>>(path, { keepPreviousData: true })
  const items = data?.items ?? []

  // After "Change item", put the cursor back in the search box (the button it came from has disappeared).
  useEffect(() => {
    if (value === null && refocus.current) {
      refocus.current = false
      inputRef.current?.focus()
    }
  }, [value])

  const listId = `${id}-list`
  const errorId = `${id}-error`

  function choose(item: ItemListItem) {
    onChange(item)
    setOpen(false)
    setQuery('')
    setActiveIndex(0)
  }

  function handleKeyDown(event: KeyboardEvent<HTMLInputElement>) {
    if (event.key === 'ArrowDown') {
      event.preventDefault()
      setOpen(true)
      setActiveIndex((index) => Math.min(index + 1, Math.max(items.length - 1, 0)))
    } else if (event.key === 'ArrowUp') {
      event.preventDefault()
      setActiveIndex((index) => Math.max(index - 1, 0))
    } else if (event.key === 'Enter' && open) {
      const item = items[activeIndex]
      if (item) {
        event.preventDefault() // choosing an item must not submit the whole form
        choose(item)
      }
    } else if (event.key === 'Escape') {
      setOpen(false)
    }
  }

  if (value !== null) {
    return (
      <div className="field">
        <span className="field-label" id={`${id}-label`}>
          {t(label)}
        </span>
        <div className="picker-selected" role="group" aria-labelledby={`${id}-label`}>
          <div>
            <strong>{value.name}</strong>
            <span className="muted small"> {value.code} · {formatMoney(value.sellingPrice)} / {value.unit} · {stockText(t, value)}</span>
          </div>
          <button
            type="button"
            className="button button-outline"
            disabled={disabled}
            onClick={() => {
              refocus.current = true
              onChange(null)
            }}
          >
            {t('Change item')}
          </button>
        </div>
      </div>
    )
  }

  return (
    <div className={`field picker${error ? ' field-invalid' : ''}`}>
      <label htmlFor={id} data-required="true">
        {t(label)}
      </label>
      <input
        ref={inputRef}
        id={id}
        type="text"
        role="combobox"
        autoComplete="off"
        placeholder={t('Type an item code or name')}
        value={query}
        disabled={disabled}
        aria-expanded={open}
        aria-controls={listId}
        aria-autocomplete="list"
        aria-activedescendant={open && items[activeIndex] ? `${id}-option-${activeIndex}` : undefined}
        aria-invalid={error ? true : undefined}
        aria-describedby={error ? errorId : undefined}
        onChange={(event) => {
          setQuery(event.target.value)
          setActiveIndex(0)
          setOpen(true)
        }}
        onFocus={() => setOpen(true)}
        onBlur={() => setOpen(false)}
        onKeyDown={handleKeyDown}
      />
      {/* onMouseDown keeps the cursor in the box, so the click on an option is not lost to the blur. */}
      <ul id={listId} role="listbox" aria-label={t('{label} suggestions', { label: t(label) })} className="picker-list" hidden={!open || items.length === 0} onMouseDown={(event) => event.preventDefault()}>
        {items.map((item, index) => (
          <li
            key={item.id}
            id={`${id}-option-${index}`}
            role="option"
            aria-selected={index === activeIndex}
            className={index === activeIndex ? 'picker-option picker-option-active' : 'picker-option'}
            onClick={() => choose(item)}
          >
            <span className="picker-name">{item.name}</span>
            <span className="muted small">
              {' '}
              {item.code} · {formatMoney(item.sellingPrice)} / {item.unit} · {stockText(t, item)}
            </span>
          </li>
        ))}
      </ul>
      {open && loading && items.length === 0 && (
        <p className="field-hint" role="status">
          {t('Searching…')}
        </p>
      )}
      {open && !loading && !loadError && items.length === 0 && (
        <p className="field-hint" role="status">
          {t('No active item matches.')}
        </p>
      )}
      {open && loadError && (
        <p className="field-error" role="status">
          {t(loadError.message)}
        </p>
      )}
      {error && (
        <p id={errorId} className="field-error">
          {t(error)}
        </p>
      )}
    </div>
  )
}
