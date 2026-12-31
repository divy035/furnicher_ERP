import { useEffect, useMemo, useRef, useState, type FocusEvent, type KeyboardEvent } from 'react'
import { useLanguage, type Language } from '../i18n/i18nContext'
import {
  addDays,
  addMonths,
  daysInMonth,
  formatDate,
  isoDate,
  parseDateInput,
  splitIsoDate,
  todayInIndia,
  utcDateOf,
  weekdayOf,
} from '../lib/dates'

const LOCALES: Record<Language, string> = { en: 'en-IN', gu: 'gu-IN', hi: 'hi-IN' }
const POPUP_WIDTH = 320 // when there is less room than this on the right, the calendar opens towards the left
const POPUP_HEIGHT = 400 // ... and when there is less room than this below (but room above), it opens upwards
const HEADER_ROOM = 80 // the app's top bar: the calendar never opens up over it
const A_SUNDAY = '2026-01-04'

interface DateFieldProps {
  id: string
  /** "yyyy-MM-dd" or "" (nothing chosen). */
  value: string
  onChange: (value: string) => void
  /** Earliest and latest dates that can be chosen ("yyyy-MM-dd"). */
  min?: string | undefined
  max?: string | undefined
  disabled?: boolean | undefined
  required?: boolean | undefined
  invalid?: boolean | undefined
  describedBy?: string | undefined
}

/**
 * A date box in the app's own style. It always shows the date the Indian way, "31 Dec 2026", whatever the
 * computer's language is (the browser's own date box shows 12/31/2026 on an American-English computer).
 * The person can type ("31-12-2026", "31/12/26", "31 dec 2026") or pick from the calendar, which has
 * Today / Yesterday buttons, a month-and-year view for dates far back, and full keyboard support:
 * arrows move a day or a week, Page Up/Down a month, Home/End the week, Enter picks, Escape closes.
 */
export function DateField({ id, value, onChange, min, max, disabled, required, invalid, describedBy }: DateFieldProps) {
  const { language, t } = useLanguage()
  const locale = LOCALES[language]
  const popupId = `${id}-calendar`

  const rootRef = useRef<HTMLDivElement>(null)
  const buttonRef = useRef<HTMLButtonElement>(null)
  const popupRef = useRef<HTMLDivElement>(null)
  const keyboardRef = useRef(false) // true when the last move was made with the keyboard, so the focus follows it

  // What is being typed, until the box is left. It belongs to the date it was typed for: when the screen
  // changes the date itself (for example "Clear filters"), the typed text is no longer shown.
  const [typed, setTyped] = useState<{ text: string; forValue: string } | null>(null)
  const draft = typed !== null && typed.forValue === value ? typed.text : null
  const [open, setOpen] = useState(false)
  const [mode, setMode] = useState<'days' | 'months'>('days')
  const [view, setView] = useState({ year: 2026, month: 1 })
  const [focusDate, setFocusDate] = useState('')
  const [place, setPlace] = useState({ end: false, up: false })

  const today = todayInIndia()
  const yesterday = addDays(today, -1)
  const valid = splitIsoDate(value) !== null

  const names = useMemo(() => {
    const month = new Intl.DateTimeFormat(locale, { month: 'long', timeZone: 'UTC' })
    const monthShort = new Intl.DateTimeFormat(locale, { month: 'short', timeZone: 'UTC' })
    const dayLong = new Intl.DateTimeFormat(locale, { weekday: 'long', timeZone: 'UTC' })
    const dayShort = new Intl.DateTimeFormat(locale, { weekday: 'short', timeZone: 'UTC' })
    const full = new Intl.DateTimeFormat(locale, { weekday: 'long', day: 'numeric', month: 'long', year: 'numeric', timeZone: 'UTC' })
    const week = Array.from({ length: 7 }, (_, index) => utcDateOf(addDays(A_SUNDAY, index)))
    return {
      month: (year: number, m: number) => month.format(utcDateOf(isoDate(year, m, 1))),
      monthShort: (m: number) => monthShort.format(utcDateOf(isoDate(2026, m, 1))),
      weekShort: week.map((day) => dayShort.format(day)),
      weekLong: week.map((day) => dayLong.format(day)),
      dayShort: (iso: string) => dayShort.format(utcDateOf(iso)),
      full: (iso: string) => full.format(utcDateOf(iso)),
    }
  }, [locale])

  const allowed = (iso: string) => (!min || iso >= min) && (!max || iso <= max)
  const clamp = (iso: string) => (min && iso < min ? min : max && iso > max ? max : iso)

  // ---------- open / close ----------

  function openCalendar(focusInside: boolean) {
    if (disabled) {
      return
    }
    const start = clamp(valid ? value : today)
    const parts = splitIsoDate(start)
    if (parts) {
      setView({ year: parts.year, month: parts.month })
    }
    setFocusDate(start)
    setMode('days')
    const box = rootRef.current?.getBoundingClientRect()
    if (box) {
      setPlace({
        end: box.left + POPUP_WIDTH > window.innerWidth && box.right > POPUP_WIDTH,
        up: box.bottom + POPUP_HEIGHT > window.innerHeight && box.top - POPUP_HEIGHT > HEADER_ROOM,
      })
    }
    keyboardRef.current = focusInside
    setOpen(true)
  }

  function close(focusButton: boolean) {
    setOpen(false)
    if (focusButton) {
      buttonRef.current?.focus()
    }
  }

  function pick(iso: string) {
    setTyped(null)
    if (iso !== value) {
      onChange(iso)
    }
    close(true)
  }

  // A calendar that opens below, near the bottom of the screen, is scrolled into view (whole, not cut off).
  useEffect(() => {
    if (open) {
      popupRef.current?.scrollIntoView?.({ block: 'nearest' })
    }
  }, [open])

  // The focus follows keyboard moves inside the calendar (never mouse clicks on the arrows).
  useEffect(() => {
    if (!open || !keyboardRef.current) {
      return
    }
    const target =
      mode === 'days'
        ? popupRef.current?.querySelector<HTMLButtonElement>(`[data-date="${focusDate}"]`)
        : popupRef.current?.querySelector<HTMLButtonElement>(`[data-month="${view.month}"]`)
    target?.focus()
  }, [open, mode, focusDate, view])

  // A click anywhere outside closes the calendar.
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

  function onRootBlur(event: FocusEvent<HTMLDivElement>) {
    // Tab moved the focus to something else on the page.
    if (open && event.relatedTarget instanceof Node && !rootRef.current?.contains(event.relatedTarget)) {
      setOpen(false)
    }
  }

  // ---------- typing in the box ----------

  function onType(text: string) {
    const parsed = parseDateInput(text)
    setTyped({ text, forValue: parsed ?? value })
    if (parsed === null) {
      return
    }
    if (parsed !== value) {
      onChange(parsed)
    }
    const parts = splitIsoDate(parsed)
    if (open && parts) {
      setView({ year: parts.year, month: parts.month })
      setFocusDate(parsed)
    }
  }

  function onInputKeyDown(event: KeyboardEvent<HTMLInputElement>) {
    if (event.key === 'ArrowDown' && (event.altKey || !open)) {
      event.preventDefault()
      openCalendar(true)
    } else if (event.key === 'Escape' && open) {
      event.preventDefault()
      event.stopPropagation()
      setOpen(false)
    }
  }

  function onInputClick() {
    if (open) {
      return
    }
    // On a touch screen the calendar is easier than the keyboard, so the focus moves into it (the keyboard closes).
    const touch = typeof window.matchMedia === 'function' && window.matchMedia('(pointer: coarse)').matches
    openCalendar(touch)
  }

  // ---------- moving around the calendar ----------

  function moveTo(iso: string) {
    const next = clamp(iso)
    const parts = splitIsoDate(next)
    if (parts) {
      setView({ year: parts.year, month: parts.month })
    }
    setFocusDate(next)
    keyboardRef.current = true
  }

  function onDayKeyDown(event: KeyboardEvent<HTMLButtonElement>, iso: string) {
    const weekday = weekdayOf(iso)
    const moves: Record<string, () => string> = {
      ArrowLeft: () => addDays(iso, -1),
      ArrowRight: () => addDays(iso, 1),
      ArrowUp: () => addDays(iso, -7),
      ArrowDown: () => addDays(iso, 7),
      Home: () => addDays(iso, -weekday),
      End: () => addDays(iso, 6 - weekday),
      PageUp: () => addMonths(iso, event.shiftKey ? -12 : -1),
      PageDown: () => addMonths(iso, event.shiftKey ? 12 : 1),
    }
    const move = moves[event.key]
    if (move) {
      event.preventDefault()
      moveTo(move())
    } else if (event.key === 'Escape') {
      event.preventDefault()
      event.stopPropagation()
      close(true)
    }
  }

  function onPopupKeyDown(event: KeyboardEvent<HTMLDivElement>) {
    if (event.key === 'Escape') {
      event.preventDefault()
      event.stopPropagation()
      close(true)
    }
  }

  function stepView(step: number) {
    keyboardRef.current = false
    if (mode === 'months') {
      setView((current) => ({ ...current, year: current.year + step }))
      return
    }
    setView((current) => {
      const next = splitIsoDate(addMonths(isoDate(current.year, current.month, 1), step))
      return next ? { year: next.year, month: next.month } : current
    })
  }

  // Whether the arrows can go further (no month that is completely outside min/max).
  const firstOfView = isoDate(view.year, view.month, 1)
  const lastOfView = isoDate(view.year, view.month, daysInMonth(view.year, view.month))
  const canGoBack = mode === 'days' ? !min || firstOfView > min : !min || `${view.year - 1}-12-31` >= min
  const canGoForward = mode === 'days' ? !max || lastOfView < max : !max || `${view.year + 1}-01-01` <= max

  // 6 weeks from the Sunday on or before the 1st, so the calendar never changes height.
  const gridStart = addDays(firstOfView, -weekdayOf(firstOfView))
  const cells = Array.from({ length: 42 }, (_, index) => addDays(gridStart, index))
  const focusInView = focusDate.startsWith(firstOfView.slice(0, 8)) && allowed(focusDate)
  const tabbable = focusInView ? focusDate : (cells.find((cell) => cell.startsWith(firstOfView.slice(0, 8)) && allowed(cell)) ?? '')

  const shown = draft ?? (valid ? formatDate(value) : value)
  const typingWrong = draft !== null && draft.trim() !== '' && parseDateInput(draft) === null
  const tag = draft === null && valid ? (value === today ? t('Today') : value === yesterday ? t('Yesterday') : names.dayShort(value)) : ''

  return (
    <div ref={rootRef} className="date-field" onBlur={onRootBlur}>
      <div className={`date-box${invalid || typingWrong ? ' date-box-invalid' : ''}${disabled ? ' date-box-disabled' : ''}`}>
        <svg className="date-box-icon" viewBox="0 0 24 24" width="18" height="18" aria-hidden="true" focusable="false">
          <rect x="3.5" y="5" width="17" height="15.5" rx="2.5" fill="none" stroke="currentColor" strokeWidth="1.8" />
          <path d="M3.5 10h17M8 3v4M16 3v4" fill="none" stroke="currentColor" strokeWidth="1.8" strokeLinecap="round" />
        </svg>
        <input
          id={id}
          type="text"
          className="date-input"
          inputMode="text"
          autoComplete="off"
          spellCheck={false}
          maxLength={20}
          placeholder="DD-MM-YYYY"
          value={shown}
          disabled={disabled}
          data-value={value}
          data-max={max}
          aria-invalid={invalid || typingWrong ? true : undefined}
          aria-required={required ? true : undefined}
          aria-describedby={describedBy}
          onChange={(event) => onType(event.target.value)}
          onBlur={() => setTyped(null)}
          onClick={onInputClick}
          onKeyDown={onInputKeyDown}
        />
        {tag && (
          <span className={`date-tag${value === today ? ' date-tag-today' : ''}`} aria-hidden="true">
            {tag}
          </span>
        )}
        <button
          ref={buttonRef}
          type="button"
          className="date-open"
          aria-label={t('Open the calendar')}
          aria-haspopup="dialog"
          aria-expanded={open}
          aria-controls={popupId}
          disabled={disabled}
          onClick={() => (open ? close(false) : openCalendar(true))}
        >
          <svg viewBox="0 0 20 20" width="16" height="16" aria-hidden="true" focusable="false">
            <path d="M5 7.5l5 5 5-5" fill="none" stroke="currentColor" strokeWidth="2" strokeLinecap="round" strokeLinejoin="round" />
          </svg>
        </button>
      </div>

      {open && (
        <>
          <div className="date-backdrop" aria-hidden="true" onClick={() => close(true)} />
          <div
            ref={popupRef}
            id={popupId}
            role="dialog"
            aria-label={t('Choose a date')}
            className={`date-pop${place.end ? ' date-pop-end' : ''}${place.up ? ' date-pop-up' : ''}`}
            onKeyDown={onPopupKeyDown}
            onAnimationEnd={() => popupRef.current?.scrollIntoView?.({ block: 'nearest' })}
          >
            <div className="date-pop-head">
              <button
                type="button"
                className="date-nav"
                aria-label={mode === 'days' ? t('Previous month') : t('Previous year')}
                disabled={!canGoBack}
                onClick={() => stepView(-1)}
              >
                <Chevron left />
              </button>
              <button
                type="button"
                className="date-pop-title"
                aria-live="polite"
                onClick={() => {
                  keyboardRef.current = false
                  setMode(mode === 'days' ? 'months' : 'days')
                }}
              >
                {mode === 'days' ? `${names.month(view.year, view.month)} ${view.year}` : view.year}
                <span className="sr-only"> {mode === 'days' ? t('Choose month and year') : t('Back to the days')}</span>
                <svg viewBox="0 0 20 20" width="14" height="14" aria-hidden="true" focusable="false" className={mode === 'months' ? 'date-title-up' : undefined}>
                  <path d="M5 7.5l5 5 5-5" fill="none" stroke="currentColor" strokeWidth="2.2" strokeLinecap="round" strokeLinejoin="round" />
                </svg>
              </button>
              <button
                type="button"
                className="date-nav"
                aria-label={mode === 'days' ? t('Next month') : t('Next year')}
                disabled={!canGoForward}
                onClick={() => stepView(1)}
              >
                <Chevron />
              </button>
            </div>

            {mode === 'days' ? (
              <table className="date-grid">
                <thead>
                  <tr>
                    {names.weekShort.map((day, index) => (
                      <th key={day} scope="col" abbr={names.weekLong[index]} className={index === 0 ? 'date-sunday' : undefined}>
                        {day}
                      </th>
                    ))}
                  </tr>
                </thead>
                <tbody>
                  {[0, 1, 2, 3, 4, 5].map((week) => (
                    <tr key={week}>
                      {cells.slice(week * 7, week * 7 + 7).map((cell, index) => {
                        const outside = !cell.startsWith(firstOfView.slice(0, 8))
                        const classes = [
                          'date-day',
                          outside ? 'is-outside' : '',
                          index === 0 ? 'is-sunday' : '',
                          cell === today ? 'is-today' : '',
                          cell === value ? 'is-selected' : '',
                        ].filter(Boolean)
                        return (
                          <td key={cell}>
                            <button
                              type="button"
                              className={classes.join(' ')}
                              data-date={cell}
                              tabIndex={cell === tabbable ? 0 : -1}
                              aria-label={cell === today ? `${names.full(cell)}, ${t('Today')}` : names.full(cell)}
                              aria-pressed={cell === value}
                              aria-current={cell === today ? 'date' : undefined}
                              disabled={!allowed(cell)}
                              onClick={() => pick(cell)}
                              onKeyDown={(event) => onDayKeyDown(event, cell)}
                            >
                              {Number(cell.slice(8))}
                            </button>
                          </td>
                        )
                      })}
                    </tr>
                  ))}
                </tbody>
              </table>
            ) : (
              <div className="date-months">
                {Array.from({ length: 12 }, (_, index) => index + 1).map((month) => {
                  const first = isoDate(view.year, month, 1)
                  const last = isoDate(view.year, month, daysInMonth(view.year, month))
                  const selectable = (!min || last >= min) && (!max || first <= max)
                  return (
                    <button
                      key={month}
                      type="button"
                      className="date-month"
                      data-month={month}
                      aria-pressed={month === view.month}
                      aria-label={names.month(view.year, month)}
                      disabled={!selectable}
                      onClick={() => {
                        keyboardRef.current = false
                        setView({ year: view.year, month })
                        setMode('days')
                      }}
                    >
                      {names.monthShort(month)}
                    </button>
                  )
                })}
              </div>
            )}

            <div className="date-pop-foot">
              <button type="button" className="date-quick" disabled={!allowed(today)} onClick={() => pick(today)}>
                {t('Today')}
              </button>
              <button type="button" className="date-quick" disabled={!allowed(yesterday)} onClick={() => pick(yesterday)}>
                {t('Yesterday')}
              </button>
              {!required && value !== '' && (
                <button type="button" className="date-quick date-clear" onClick={() => pick('')}>
                  {t('Clear')}
                </button>
              )}
            </div>
          </div>
        </>
      )}
    </div>
  )
}

function Chevron({ left }: { left?: boolean }) {
  return (
    <svg viewBox="0 0 20 20" width="18" height="18" aria-hidden="true" focusable="false">
      <path d={left ? 'M12.5 5l-5 5 5 5' : 'M7.5 5l5 5-5 5'} fill="none" stroke="currentColor" strokeWidth="2.2" strokeLinecap="round" strokeLinejoin="round" />
    </svg>
  )
}
