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

/** A UTC timestamp from the API -> "08 Dec 2026" in Indian time. */
export function formatUtcDate(utcIso: string | null | undefined): string {
  if (!utcIso) {
    return ''
  }
  const date = new Date(utcIso)
  return Number.isNaN(date.getTime()) ? '' : formatDate(todayInIndia(date))
}
