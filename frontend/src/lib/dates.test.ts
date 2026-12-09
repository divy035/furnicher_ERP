import { describe, expect, it } from 'vitest'
import { formatDate, formatUtcDate, isRangeInvalid, todayInIndia } from './dates'

describe('todayInIndia', () => {
  it('uses the Indian calendar day, not the computer time zone', () => {
    // 20:00 UTC on 8 Dec is 01:30 on 9 Dec in India.
    expect(todayInIndia(new Date('2026-12-08T20:00:00Z'))).toBe('2026-12-09')
    // 18:29 UTC is 23:59 in India: still the same day.
    expect(todayInIndia(new Date('2026-12-08T18:29:59Z'))).toBe('2026-12-08')
    // 18:30 UTC is exactly midnight in India: the next day starts.
    expect(todayInIndia(new Date('2026-12-08T18:30:00Z'))).toBe('2026-12-09')
  })

  it('handles the end of a year and a leap day', () => {
    expect(todayInIndia(new Date('2026-12-31T19:00:00Z'))).toBe('2027-01-01')
    expect(todayInIndia(new Date('2028-02-28T19:00:00Z'))).toBe('2028-02-29')
  })
})

describe('formatDate', () => {
  it('shows day, short month and year', () => {
    expect(formatDate('2026-12-08')).toBe('08 Dec 2026')
    expect(formatDate('2026-01-01')).toBe('01 Jan 2026')
  })

  it('does not shift the day, whatever the time zone', () => {
    expect(formatDate('2026-03-31')).toBe('31 Mar 2026')
  })

  it('accepts a date with a time after it and ignores the time', () => {
    expect(formatDate('2026-12-08T23:59:00')).toBe('08 Dec 2026')
  })

  it('returns an empty text for nothing and the original text for something unreadable', () => {
    expect(formatDate(null)).toBe('')
    expect(formatDate(undefined)).toBe('')
    expect(formatDate('')).toBe('')
    expect(formatDate('yesterday')).toBe('yesterday')
    expect(formatDate('2026-13-01')).toBe('2026-13-01')
  })
})

describe('formatUtcDate', () => {
  it('converts a UTC time to the Indian day', () => {
    expect(formatUtcDate('2026-03-04T20:00:00Z')).toBe('05 Mar 2026')
    expect(formatUtcDate('2026-03-04T10:00:00Z')).toBe('04 Mar 2026')
  })

  it('gives an empty text for nothing or an invalid time', () => {
    expect(formatUtcDate(null)).toBe('')
    expect(formatUtcDate('not a date')).toBe('')
  })
})

describe('isRangeInvalid', () => {
  it('is true only when both dates are given and "from" is after "to"', () => {
    expect(isRangeInvalid('2026-12-10', '2026-12-01')).toBe(true)
    expect(isRangeInvalid('2026-12-01', '2026-12-10')).toBe(false)
    expect(isRangeInvalid('2026-12-05', '2026-12-05')).toBe(false) // the same day is a valid range
    expect(isRangeInvalid('2026-12-10', '')).toBe(false)
    expect(isRangeInvalid('', '2026-12-01')).toBe(false)
    expect(isRangeInvalid('', '')).toBe(false)
    expect(isRangeInvalid('2025-12-31', '2026-01-01')).toBe(false) // across a year end
  })
})
