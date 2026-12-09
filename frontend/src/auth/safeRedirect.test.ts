import { describe, expect, it } from 'vitest'
import { AFTER_LOGIN_PATH, safeRedirect } from './safeRedirect'

describe('safeRedirect', () => {
  it.each(['/customers', '/customers?search=ramesh', '/customers/123/ledger', '/items#top', '/'])(
    'keeps the safe in-app path %s',
    (path) => {
      expect(safeRedirect(path)).toBe(path)
    },
  )

  it.each([
    ['another website', 'https://evil.example.com'],
    ['a protocol-relative URL', '//evil.example.com'],
    ['a backslash trick', '/\\evil.example.com'],
    ['a backslash inside the path', '/customers\\..\\evil'],
    ['a javascript: URL', 'javascript:alert(1)'],
    ['a relative path', 'customers'],
    ['an empty string', ''],
    ['a newline injected into the path', '/customers\nSet-Cookie: x=1'],
    ['a tab', '/cust\tomers'],
    ['the login page itself (would loop)', '/login'],
    ['the login page with a query', '/login?x=1'],
    ['an absurdly long path', '/' + 'a'.repeat(3000)],
  ])('falls back to the default for %s', (_name, input) => {
    expect(safeRedirect(input)).toBe(AFTER_LOGIN_PATH)
  })

  it.each([undefined, null, 42, {}, ['/customers']])('falls back to the default for the non-string %j', (input) => {
    expect(safeRedirect(input)).toBe(AFTER_LOGIN_PATH)
  })
})
