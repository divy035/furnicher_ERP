import { act, renderHook } from '@testing-library/react'
import { createElement, type ReactNode } from 'react'
import { MemoryRouter } from 'react-router-dom'
import { describe, expect, it, vi } from 'vitest'
import { readChoice, readDate, readPage, useListParams } from './useListParams'

describe('useListParams', () => {
  it('keeps the paused search when a filter changes before the screen renders again', () => {
    vi.useFakeTimers()
    try {
      const wrapper = ({ children }: { children: ReactNode }) =>
        createElement(MemoryRouter, { initialEntries: ['/list'] }, children)
      const { result } = renderHook(() => useListParams(), { wrapper })

      act(() => result.current.onSearchInput('CHQ'))
      const changeFromOldRender = result.current.change
      act(() => {
        vi.advanceTimersByTime(300) // the search lands in the address...
        changeFromOldRender({ status: 'Reversed' }) // ...and a filter changes in the same moment
      })

      expect(result.current.params.get('search')).toBe('CHQ')
      expect(result.current.params.get('status')).toBe('Reversed')
    } finally {
      vi.useRealTimers()
    }
  })

  it('clearAll keeps only the named parameters', () => {
    const wrapper = ({ children }: { children: ReactNode }) =>
      createElement(MemoryRouter, { initialEntries: ['/list?customerId=5&search=a&status=All&page=3'] }, children)
    const { result } = renderHook(() => useListParams(), { wrapper })

    act(() => result.current.clearAll(['customerId']))

    expect(result.current.params.toString()).toBe('customerId=5')
    expect(result.current.searchText).toBe('')
  })
})

describe('readPage', () => {
  it.each([
    ['1', 1],
    ['7', 7],
    [null, 1],
    ['0', 1],
    ['-3', 1],
    ['2.5', 1],
    ['abc', 1],
    ['', 1],
  ])('reads %s as page %s', (text, expected) => {
    expect(readPage(text)).toBe(expected)
  })
})

describe('readChoice', () => {
  const allowed = ['Active', 'Inactive', 'All'] as const

  it('keeps an allowed value', () => {
    expect(readChoice('Inactive', allowed, 'Active')).toBe('Inactive')
  })

  it('falls back for a missing, unknown or differently written value', () => {
    expect(readChoice(null, allowed, 'Active')).toBe('Active')
    expect(readChoice('Deleted', allowed, 'Active')).toBe('Active')
    expect(readChoice('inactive', allowed, 'Active')).toBe('Active')
  })

  it('does not accept names every object inherits ("constructor", "toString", "__proto__")', () => {
    for (const name of ['constructor', 'toString', '__proto__', 'hasOwnProperty']) {
      expect(readChoice(name, allowed, 'Active')).toBe('Active')
    }
  })
})

describe('readDate', () => {
  it('keeps a yyyy-MM-dd date and drops anything else', () => {
    expect(readDate('2026-12-09')).toBe('2026-12-09')
    expect(readDate(null)).toBe('')
    expect(readDate('09-12-2026')).toBe('')
    expect(readDate('2026-12-09T10:00')).toBe('')
    expect(readDate('yesterday')).toBe('')
  })
})
