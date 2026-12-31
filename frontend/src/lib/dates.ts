const MONTHS = ['Jan', 'Feb', 'Mar', 'Apr', 'May', 'Jun', 'Jul', 'Aug', 'Sep', 'Oct', 'Nov', 'Dec'] as const

const indiaParts = new Intl.DateTimeFormat('en-US', {
  timeZone: 'Asia/Kolkata',
  year: 'numeric',
  month: '2-digit',
  day: '2-digit',
})

/**
 * Today's date in India as "yyyy-MM-dd". The server decides "today" and "not in the future" using Indian
 * time, so date boxes use the same clock, whatever time zone this computer is set to.
 */
export function todayInIndia(now: Date = new Date()): string {
  const parts = Object.fromEntries(indiaParts.formatToParts(now).map((part) => [part.type, part.value]))
  return `${parts.year}-${parts.month}-${parts.day}`
}

/** True when both dates are given and "from" is after "to" (yyyy-MM-dd texts compare correctly as text). */
export function isRangeInvalid(from: string, to: string): boolean {
  return from !== '' && to !== '' && from > to
}

/** "2026-12-08" -> "08 Dec 2026". Works on the text only, so no time zone can shift the day. */
export function formatDate(dateOnly: string | null | undefined): string {
  if (!dateOnly) {
    return ''
  }
  const match = /^(\d{4})-(\d{2})-(\d{2})/.exec(dateOnly)
  if (!match) {
    return dateOnly
  }
  const month = MONTHS[Number(match[2]) - 1]
  return month ? `${match[3]} ${month} ${match[1]}` : dateOnly
}

/** "2026-12" (or "2026-12-01") -> "Dec 2026". Text only, like formatDate. */
export function formatMonth(yearMonth: string | null | undefined): string {
  if (!yearMonth) {
    return ''
  }
  const match = /^(\d{4})-(\d{2})/.exec(yearMonth)
  const month = match ? MONTHS[Number(match[2]) - 1] : undefined
  return match && month ? `${month} ${match[1]}` : yearMonth
}

// ---------- calendar arithmetic on "yyyy-MM-dd" texts (UTC dates inside, so no time zone can move a day) ----------

/** "2026-12-31" -> { year: 2026, month: 12, day: 31 }, or null when the text is not a real date. */
export function splitIsoDate(iso: string): { year: number; month: number; day: number } | null {
  const match = /^(\d{4})-(\d{2})-(\d{2})$/.exec(iso)
  if (!match) {
    return null
  }
  const [year, month, day] = [Number(match[1]), Number(match[2]), Number(match[3])]
  return month >= 1 && month <= 12 && day >= 1 && day <= daysInMonth(year, month) ? { year, month, day } : null
}

/** (2026, 12, 1) -> "2026-12-01". */
export function isoDate(year: number, month: number, day: number): string {
  return `${String(year).padStart(4, '0')}-${String(month).padStart(2, '0')}-${String(day).padStart(2, '0')}`
}

/** Days in a month; month is 1-12. */
export function daysInMonth(year: number, month: number): number {
  return new Date(Date.UTC(year, month, 0)).getUTCDate()
}

function fromUtc(date: Date): string {
  return isoDate(date.getUTCFullYear(), date.getUTCMonth() + 1, date.getUTCDate())
}

/** "2026-12-31" + 1 -> "2027-01-01". */
export function addDays(iso: string, days: number): string {
  const parts = splitIsoDate(iso)
  return parts ? fromUtc(new Date(Date.UTC(parts.year, parts.month - 1, parts.day + days))) : iso
}

/** "2026-01-31" + 1 month -> "2026-02-28" (the day is kept when the month has it). */
export function addMonths(iso: string, months: number): string {
  const parts = splitIsoDate(iso)
  if (!parts) {
    return iso
  }
  const first = new Date(Date.UTC(parts.year, parts.month - 1 + months, 1))
  const year = first.getUTCFullYear()
  const month = first.getUTCMonth() + 1
  return isoDate(year, month, Math.min(parts.day, daysInMonth(year, month)))
}

/** 0 = Sunday ... 6 = Saturday. */
export function weekdayOf(iso: string): number {
  const parts = splitIsoDate(iso)
  return parts ? new Date(Date.UTC(parts.year, parts.month - 1, parts.day)).getUTCDay() : 0
}

/** The date as a UTC Date, for Intl formatting with timeZone: 'UTC'. */
export function utcDateOf(iso: string): Date {
  const parts = splitIsoDate(iso) ?? { year: 1970, month: 1, day: 1 }
  return new Date(Date.UTC(parts.year, parts.month - 1, parts.day))
}

const MONTH_WORDS = ['jan', 'feb', 'mar', 'apr', 'may', 'jun', 'jul', 'aug', 'sep', 'oct', 'nov', 'dec']

/**
 * Reads a date typed by a person, Indian style (day first):
 * "31-12-2026", "31/12/26", "31.12.2026", "31 Dec 2026", "31 december 2026", "31122026" and "2026-12-31".
 * Returns "yyyy-MM-dd", "" for an empty box, or null while the text is not (yet) a real date.
 */
export function parseDateInput(text: string): string | null {
  const value = text.trim().toLowerCase()
  if (value === '') {
    return ''
  }
  const iso = /^(\d{4})-(\d{1,2})-(\d{1,2})$/.exec(value)
  if (iso) {
    return checked(Number(iso[1]), Number(iso[2]), Number(iso[3]))
  }
  const numeric = /^(\d{1,2})[-/. ](\d{1,2})[-/. ](\d{2}|\d{4})$/.exec(value)
  if (numeric) {
    return checked(fullYear(numeric[3]!), Number(numeric[2]), Number(numeric[1]))
  }
  const packed = /^(\d{2})(\d{2})(\d{4})$/.exec(value)
  if (packed) {
    return checked(Number(packed[3]), Number(packed[2]), Number(packed[1]))
  }
  const words = /^(\d{1,2})[\s-]*([a-z]{3,9})[\s,-]*(\d{2}|\d{4})$/.exec(value)
  if (words) {
    const month = MONTH_WORDS.findIndex((name) => words[2]!.startsWith(name)) + 1
    return month > 0 ? checked(fullYear(words[3]!), month, Number(words[1])) : null
  }
  return null
}

function fullYear(text: string): number {
  return text.length === 2 ? 2000 + Number(text) : Number(text)
}

function checked(year: number, month: number, day: number): string | null {
  if (year < 1900 || year > 2100) {
    return null
  }
  const iso = isoDate(year, month, day)
  return splitIsoDate(iso) ? iso : null
}

/** A UTC timestamp from the API -> "08 Dec 2026" in Indian time. */
export function formatUtcDate(utcIso: string | null | undefined): string {
  if (!utcIso) {
    return ''
  }
  const date = new Date(utcIso)
  return Number.isNaN(date.getTime()) ? '' : formatDate(todayInIndia(date))
}
