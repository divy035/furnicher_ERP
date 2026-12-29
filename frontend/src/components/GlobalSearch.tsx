import { useEffect, useId, useRef, useState, type KeyboardEvent } from 'react'
import { useNavigate } from 'react-router-dom'
import type { SearchResponse } from '../api/types'
import { useApiData } from '../hooks/useApiData'
import { useDebouncedValue } from '../hooks/useDebouncedValue'
import { useT } from '../i18n/i18nContext'
import { formatDate } from '../lib/dates'
import { formatMoney, formatQuantity } from '../lib/money'

const MIN_LENGTH = 2

interface Option {
  id: string
  to: string
  title: string
  detail: string
  /** "Show all" rows that open the full list screen with the same search. */
  more?: boolean
}

interface Group {
  key: string
  heading: string
  options: Option[]
}

/**
 * The search box in the header: one text searches customers, items, invoices, receipts and quotations of
 * this business (GET /api/v1/search, the server decides what may be shown). Results drop down grouped by
 * kind; ↑/↓ choose, Enter opens, Escape closes. "/" anywhere on the page jumps into the box.
 * Built as an ARIA combobox: focus stays in the box, the chosen row is announced via aria-activedescendant.
 */
export function GlobalSearch() {
  const t = useT()
  const navigate = useNavigate()
  const [text, setText] = useState('')
  const [open, setOpen] = useState(false)
  const [active, setActive] = useState(-1)
  const boxRef = useRef<HTMLDivElement>(null)
  const inputRef = useRef<HTMLInputElement>(null)
  const listId = useId()

  const typed = text.trim()
  const settled = useDebouncedValue(typed, 300)
  const ready = settled.length >= MIN_LENGTH && settled === typed
  const { data, error, loading } = useApiData<SearchResponse>(ready ? `/api/v1/search?${new URLSearchParams({ q: settled })}` : null, {
    keepPreviousData: true,
  })

  // "/" focuses the search (like many web apps), unless the user is already typing somewhere.
  useEffect(() => {
    function onKeyDown(event: globalThis.KeyboardEvent) {
      const target = event.target as HTMLElement | null
      const typing = target && (target.isContentEditable || ['INPUT', 'TEXTAREA', 'SELECT'].includes(target.tagName))
      if (event.key === '/' && !typing && !event.ctrlKey && !event.metaKey && !event.altKey) {
        event.preventDefault()
        inputRef.current?.focus()
      }
    }
    document.addEventListener('keydown', onKeyDown)
    return () => document.removeEventListener('keydown', onKeyDown)
  }, [])

  useEffect(() => {
    if (!open) {
      return
    }
    function onPointerDown(event: PointerEvent) {
      if (boxRef.current && !boxRef.current.contains(event.target as Node)) {
        setOpen(false)
      }
    }
    document.addEventListener('pointerdown', onPointerDown)
    return () => document.removeEventListener('pointerdown', onPointerDown)
  }, [open])

  // While the next search is on its way the last results stay (aria-busy says they are being updated).
  const shown = typed.length >= MIN_LENGTH ? data : undefined
  const groups = shown ? buildGroups(shown, t) : []
  const options = groups.flatMap((group) => group.options)
  const nothingFound = shown !== undefined && groups.every((group) => group.options.every((option) => option.more))
  const expanded = open && typed.length > 0

  function choose(option: Option) {
    setOpen(false)
    setActive(-1)
    setText('')
    inputRef.current?.blur()
    navigate(option.to)
  }

  function onKeyDown(event: KeyboardEvent<HTMLInputElement>) {
    if (event.key === 'ArrowDown' || event.key === 'ArrowUp') {
      event.preventDefault()
      setOpen(true)
      const count = options.length
      if (count > 0) {
        setActive((current) =>
          event.key === 'ArrowDown' ? (current < 0 ? 0 : (current + 1) % count) : current <= 0 ? count - 1 : current - 1,
        )
      }
    } else if (event.key === 'Enter') {
      event.preventDefault()
      const option = options[active] ?? options[0]
      if (option) {
        choose(option)
      }
    } else if (event.key === 'Escape') {
      if (expanded) {
        event.preventDefault()
        setOpen(false)
        setActive(-1)
      } else if (text) {
        setText('')
      }
    }
  }

  const optionId = (index: number) => `${listId}-option-${index}`
  return (
    <div className="global-search no-print" ref={boxRef}>
      <span className="global-search-icon" aria-hidden="true">
        <SearchIcon />
      </span>
      <input
        ref={inputRef}
        type="search"
        role="combobox"
        className="global-search-input"
        aria-label={t('Search everything')}
        placeholder={t('Search customers, items, invoices…')}
        autoComplete="off"
        spellCheck={false}
        maxLength={100}
        value={text}
        aria-expanded={expanded}
        aria-controls={listId}
        aria-autocomplete="list"
        aria-activedescendant={expanded && active >= 0 && active < options.length ? optionId(active) : undefined}
        onChange={(event) => {
          setText(event.target.value)
          setOpen(true)
          setActive(-1)
        }}
        onFocus={() => setOpen(true)}
        onKeyDown={onKeyDown}
      />

      {expanded && (
        <div className="global-search-panel">
          {typed.length < MIN_LENGTH && <p className="global-search-note">{t('Type at least 2 letters or digits.')}</p>}
          {typed.length >= MIN_LENGTH && error && (
            <p className="global-search-note" role="alert">
              {error.message}
            </p>
          )}
          {typed.length >= MIN_LENGTH && !error && !shown && (
            <p className="global-search-note" role="status">
              {t('Searching…')}
            </p>
          )}
          {nothingFound && (
            <p className="global-search-note" role="status">
              {t('Nothing found for “{text}”.', { text: shown.q })}
            </p>
          )}

          <ul id={listId} role="listbox" aria-label={t('Search results')} aria-busy={loading} className="global-search-list">
            {!nothingFound &&
              groups.map((group) =>
                group.options.length === 0 ? null : (
                  <li key={group.key} role="presentation">
                    <p className="global-search-group" id={`${listId}-${group.key}`}>
                      {group.heading}
                    </p>
                    <ul role="group" aria-labelledby={`${listId}-${group.key}`}>
                      {group.options.map((option) => {
                        const mine = options.indexOf(option) // its place in the whole list, for the arrow keys
                        return (
                          <li
                            key={option.id}
                            id={optionId(mine)}
                            role="option"
                            aria-selected={mine === active}
                            className={`global-search-option${option.more ? ' global-search-more' : ''}`}
                            onPointerDown={(event) => event.preventDefault()} // keep focus in the box
                            onPointerEnter={() => setActive(mine)}
                            onClick={() => choose(option)}
                          >
                            <span className="global-search-title">{option.title}</span>
                            {option.detail && <span className="global-search-detail">{option.detail}</span>}
                          </li>
                        )
                      })}
                    </ul>
                  </li>
                ),
              )}
          </ul>
        </div>
      )}
    </div>
  )
}

function buildGroups(data: SearchResponse, t: ReturnType<typeof useT>): Group[] {
  const q = encodeURIComponent(data.q)
  const more = (key: string, path: string, count: number, label: string): Option[] =>
    count >= 5 ? [{ id: `${key}-more`, to: `${path}?search=${q}`, title: t(label, { text: data.q }), detail: '', more: true }] : []

  return [
    {
      key: 'customers',
      heading: t('Customers'),
      options: [
        ...data.customers.map((c) => ({
          id: `c-${c.id}`,
          to: `/customers/${c.id}`,
          title: c.name,
          detail: [c.code, c.phone, c.isActive ? '' : t('Inactive')].filter(Boolean).join(' · '),
        })),
        ...more('customers', '/customers', data.customers.length, 'All customers matching “{text}”'),
      ],
    },
    {
      key: 'items',
      heading: t('Items'),
      options: [
        ...data.items.map((i) => ({
          id: `i-${i.id}`,
          to: `/items/${i.id}`,
          title: i.name,
          detail: [
            i.code,
            formatMoney(i.sellingPrice),
            i.tracksStock ? t('Stock: {stock} {unit}', { stock: formatQuantity(i.currentStock), unit: i.unit }) : t('Service'),
            i.isActive ? '' : t('Inactive'),
          ]
            .filter(Boolean)
            .join(' · '),
        })),
        ...more('items', '/items', data.items.length, 'All items matching “{text}”'),
      ],
    },
    {
      key: 'invoices',
      heading: t('Invoices'),
      options: [
        ...data.invoices.map((s) => ({
          id: `s-${s.id}`,
          to: `/sales/${s.id}`,
          title: `${s.invoiceNumber} · ${s.customerName}`,
          detail: [formatDate(s.invoiceDate), formatMoney(s.grandTotal), s.status === 'Cancelled' ? t('Cancelled') : ''].filter(Boolean).join(' · '),
        })),
        ...more('invoices', '/sales', data.invoices.length, 'All invoices matching “{text}”'),
      ],
    },
    {
      key: 'receipts',
      heading: t('Receipts'),
      options: [
        ...data.receipts.map((p) => ({
          id: `p-${p.id}`,
          to: `/payments/${p.id}`,
          title: `${p.receiptNumber} · ${p.customerName}`,
          detail: [formatDate(p.paymentDate), formatMoney(p.amount), p.status === 'Reversed' ? t('Reversed') : ''].filter(Boolean).join(' · '),
        })),
        ...more('receipts', '/payments', data.receipts.length, 'All receipts matching “{text}”'),
      ],
    },
    {
      key: 'quotations',
      heading: t('Quotations'),
      options: [
        ...data.quotations.map((q) => ({
          id: `q-${q.id}`,
          to: `/quotations/${q.id}`,
          title: `${q.quotationNumber} · ${q.toName}`,
          detail: [formatDate(q.quotationDate), formatMoney(q.grandTotal)].join(' · '),
        })),
        ...more('quotations', '/quotations', data.quotations.length, 'All quotations matching “{text}”'),
      ],
    },
  ]
}

function SearchIcon() {
  return (
    <svg viewBox="0 0 24 24" width="18" height="18" focusable="false">
      <path
        fill="currentColor"
        d="M15.5 14h-.79l-.28-.27A6.47 6.47 0 0 0 16 9.5 6.5 6.5 0 1 0 9.5 16a6.47 6.47 0 0 0 4.23-1.57l.27.28v.79l5 4.99L20.49 19l-4.99-5zm-6 0C7.01 14 5 11.99 5 9.5S7.01 5 9.5 5 14 7.01 14 9.5 11.99 14 9.5 14z"
      />
    </svg>
  )
}
