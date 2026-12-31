import { describe, expect, it, vi } from 'vitest'
import { ApiError } from './ApiError'
import { apiDownload, apiRequest, fileNameFrom, refreshSession, setSessionLostHandler } from './apiClient'
import { tokenStore } from './tokenStore'
import { installFakeApi, jsonResponse, problem, sampleSession } from '../test/fakeApi'

describe('apiRequest', () => {
  it('sends the access token as a Bearer header and returns the JSON', async () => {
    tokenStore.set('abc')
    const api = installFakeApi({ 'GET /api/v1/things': () => jsonResponse(200, { hello: 'world' }) })

    const result = await apiRequest<{ hello: string }>('/api/v1/things')

    expect(result).toEqual({ hello: 'world' })
    expect(api.calls[0]?.headers.get('Authorization')).toBe('Bearer abc')
    expect(api.calls[0]?.headers.get('Accept')).toBe('application/json')
  })

  it('sends a body as JSON with the right content type', async () => {
    const api = installFakeApi({ 'POST /api/v1/things': () => jsonResponse(201, { id: 1 }) })

    await apiRequest('/api/v1/things', { method: 'POST', body: { name: 'Sofa' } })

    expect(api.calls[0]?.headers.get('Content-Type')).toBe('application/json')
    expect(api.calls[0]?.body).toEqual({ name: 'Sofa' })
  })

  it('returns undefined for 204 No Content', async () => {
    installFakeApi({ 'POST /api/v1/things/1/deactivate': () => jsonResponse(204) })
    await expect(apiRequest('/api/v1/things/1/deactivate', { method: 'POST' })).resolves.toBeUndefined()
  })

  it('never writes the token into localStorage or sessionStorage', async () => {
    installFakeApi({ 'POST /api/v1/auth/refresh': () => jsonResponse(200, sampleSession('secret-token')) })

    await refreshSession()

    expect(tokenStore.get()).toBe('secret-token')
    expect(JSON.stringify({ ...window.localStorage })).not.toContain('secret-token')
    expect(JSON.stringify({ ...window.sessionStorage })).not.toContain('secret-token')
    expect(window.localStorage.length + window.sessionStorage.length).toBe(0)
  })

  describe('when the access token has expired (401)', () => {
    it('refreshes once with the X-CSRF header, then repeats the call with the new token', async () => {
      tokenStore.set('old')
      const api = installFakeApi({
        'GET /api/v1/things': (call) =>
          call.headers.get('Authorization') === 'Bearer new' ? jsonResponse(200, { ok: true }) : problem(401, 'Unauthorized'),
        'POST /api/v1/auth/refresh': () => jsonResponse(200, sampleSession('new')),
      })

      const result = await apiRequest<{ ok: boolean }>('/api/v1/things')

      expect(result).toEqual({ ok: true })
      expect(api.count('POST /api/v1/auth/refresh')).toBe(1)
      expect(api.count('GET /api/v1/things')).toBe(2)
      const refresh = api.calls.find((call) => call.path === '/api/v1/auth/refresh')
      expect(refresh?.headers.get('X-CSRF')).toBe('1')
      expect(tokenStore.get()).toBe('new')
    })

    it('shares ONE refresh between requests that fail at the same moment', async () => {
      // The server treats a second use of the same refresh cookie as theft and logs everyone out,
      // so two parallel refreshes would be a real bug, not just a waste.
      tokenStore.set('old')
      const api = installFakeApi({
        'GET /api/v1/a': (call) => (call.headers.get('Authorization') === 'Bearer new' ? jsonResponse(200, 'a') : problem(401, 'x')),
        'GET /api/v1/b': (call) => (call.headers.get('Authorization') === 'Bearer new' ? jsonResponse(200, 'b') : problem(401, 'x')),
        'GET /api/v1/c': (call) => (call.headers.get('Authorization') === 'Bearer new' ? jsonResponse(200, 'c') : problem(401, 'x')),
        'POST /api/v1/auth/refresh': async () => {
          await new Promise((resolve) => setTimeout(resolve, 20))
          return jsonResponse(200, sampleSession('new'))
        },
      })

      const results = await Promise.all([apiRequest('/api/v1/a'), apiRequest('/api/v1/b'), apiRequest('/api/v1/c')])

      expect(results).toEqual(['a', 'b', 'c'])
      expect(api.count('POST /api/v1/auth/refresh')).toBe(1)
    })

    it('takes a cross-tab lock around the refresh when the browser supports Web Locks', async () => {
      const request = vi.fn((_name: string, task: () => Promise<unknown>) => task())
      Object.defineProperty(navigator, 'locks', { value: { request }, configurable: true })
      try {
        installFakeApi({ 'POST /api/v1/auth/refresh': () => jsonResponse(200, sampleSession('new')) })

        await refreshSession()

        expect(request).toHaveBeenCalledTimes(1)
        expect(request.mock.calls[0]?.[0]).toBe('furniture-khata-refresh')
      } finally {
        Reflect.deleteProperty(navigator, 'locks')
      }
    })

    it('tells the app the session is over when the refresh is refused', async () => {
      tokenStore.set('old')
      const onSessionLost = vi.fn()
      setSessionLostHandler(onSessionLost)
      installFakeApi({
        'GET /api/v1/things': () => problem(401, 'Unauthorized'),
        'POST /api/v1/auth/refresh': () => problem(401, 'Unauthorized', 'Please log in again.'),
      })

      await expect(apiRequest('/api/v1/things')).rejects.toMatchObject({ status: 401 })

      expect(onSessionLost).toHaveBeenCalledTimes(1)
      expect(tokenStore.get()).toBeNull()
    })

    it('does NOT log the user out when the refresh fails because the server is unreachable', async () => {
      tokenStore.set('old')
      const onSessionLost = vi.fn()
      setSessionLostHandler(onSessionLost)
      const api = installFakeApi({ 'GET /api/v1/things': () => problem(401, 'Unauthorized') })
      api.fetchMock.mockImplementation(async (input: RequestInfo | URL) => {
        if (String(input).includes('/auth/refresh')) {
          throw new TypeError('Failed to fetch')
        }
        return problem(401, 'Unauthorized')
      })

      await expect(apiRequest('/api/v1/things')).rejects.toMatchObject({ status: 0 })

      expect(onSessionLost).not.toHaveBeenCalled()
      expect(tokenStore.get()).toBe('old')
    })

    it('does not log the user out when the refresh is rate-limited (429)', async () => {
      tokenStore.set('old')
      const onSessionLost = vi.fn()
      setSessionLostHandler(onSessionLost)
      installFakeApi({
        'GET /api/v1/things': () => problem(401, 'Unauthorized'),
        'POST /api/v1/auth/refresh': () => problem(429, 'Too many requests'),
      })

      await expect(apiRequest('/api/v1/things')).rejects.toMatchObject({ status: 429 })

      expect(onSessionLost).not.toHaveBeenCalled()
    })

    it('ends the session when even a brand-new token is refused (account disabled)', async () => {
      tokenStore.set('old')
      const onSessionLost = vi.fn()
      setSessionLostHandler(onSessionLost)
      installFakeApi({
        'GET /api/v1/things': () => problem(401, 'Unauthorized'),
        'POST /api/v1/auth/refresh': () => jsonResponse(200, sampleSession('new')),
      })

      await expect(apiRequest('/api/v1/things')).rejects.toMatchObject({ status: 401 })

      expect(onSessionLost).toHaveBeenCalledTimes(1)
    })
  })

  describe('errors', () => {
    it('turns a problem-details response into an ApiError with title, message, field errors and trace id', async () => {
      installFakeApi({
        'POST /api/v1/things': () =>
          problem(400, 'One or more validation errors occurred.', 'Check the fields.', {
            errors: { 'lines[0].quantity': ['Quantity must be above 0.'] },
          }),
      })

      const error = await apiRequest('/api/v1/things', { method: 'POST', body: {} }).catch((caught: unknown) => caught)

      expect(error).toBeInstanceOf(ApiError)
      expect(error).toMatchObject({
        status: 400,
        title: 'One or more validation errors occurred.',
        message: 'Check the fields.',
        errors: { 'lines[0].quantity': ['Quantity must be above 0.'] },
        traceId: 'trace-123',
      })
    })

    it('shows a friendly message, never raw server text, when the error body is not JSON', async () => {
      installFakeApi({
        'GET /api/v1/things': () =>
          new Response('<html>Stack trace at Server.Internal.Secret()</html>', { status: 500, headers: { 'Content-Type': 'text/html' } }),
      })

      const error = (await apiRequest('/api/v1/things').catch((caught: unknown) => caught)) as ApiError

      expect(error.status).toBe(500)
      expect(error.message).not.toContain('Stack trace')
      expect(error.message).toMatch(/something went wrong/i)
    })

    it('uses a friendly message for 403 and 429 when the server sent none', async () => {
      installFakeApi({
        'GET /api/v1/forbidden': () => new Response(null, { status: 403 }),
        'GET /api/v1/busy': () => new Response(null, { status: 429 }),
      })

      expect(((await apiRequest('/api/v1/forbidden').catch((e: unknown) => e)) as ApiError).message).toMatch(/permission/i)
      expect(((await apiRequest('/api/v1/busy').catch((e: unknown) => e)) as ApiError).message).toMatch(/wait a minute/i)
    })

    it('says the server is stopped or restarting when a gateway answers 502/503/504 without a message', async () => {
      installFakeApi({
        'GET /api/v1/bad-gateway': () => new Response(null, { status: 502 }),
        'GET /api/v1/unavailable': () => new Response('', { status: 503, headers: { 'Content-Type': 'text/html' } }),
        'GET /api/v1/timeout': () => new Response(null, { status: 504 }),
      })

      for (const path of ['/api/v1/bad-gateway', '/api/v1/unavailable', '/api/v1/timeout']) {
        const error = (await apiRequest(path).catch((e: unknown) => e)) as ApiError
        expect(error.message, path).toMatch(/not reachable right now: it may be stopped or restarting/)
        expect(error.message, path).not.toMatch(/something went wrong/i)
      }
    })

    it('still shows the server\'s own message for a 503 that has one', async () => {
      installFakeApi({ 'GET /api/v1/things': () => problem(503, 'Service unavailable', 'The database is being backed up.') })

      const error = (await apiRequest('/api/v1/things').catch((e: unknown) => e)) as ApiError
      expect(error.message).toBe('The database is being backed up.')
    })

    it('reports an unreachable server as a network error with a clear message', async () => {
      const api = installFakeApi({})
      api.fetchMock.mockRejectedValue(new TypeError('Failed to fetch'))

      const error = (await apiRequest('/api/v1/things').catch((caught: unknown) => caught)) as ApiError

      expect(error).toBeInstanceOf(ApiError)
      expect(error.isNetworkError).toBe(true)
      expect(error.message).toMatch(/cannot reach the server/i)
    })

    it('lets a cancelled request stay a cancellation instead of showing an error', async () => {
      const api = installFakeApi({})
      api.fetchMock.mockRejectedValue(new DOMException('Aborted', 'AbortError'))

      const error = await apiRequest('/api/v1/things').catch((caught: unknown) => caught)

      expect(error).toBeInstanceOf(DOMException)
      expect(error).not.toBeInstanceOf(ApiError)
    })
  })
})

describe('apiDownload (CSV files)', () => {
  const csv = (disposition: string | null = 'attachment; filename=sales-2026-12-09.csv') =>
    new Response('\uFEFFinvoice,total\r\nINV-000001,100.00\r\n', {
      status: 200,
      headers: { 'Content-Type': 'text/csv; charset=utf-8', ...(disposition ? { 'Content-Disposition': disposition } : {}) },
    })

  it('sends the access token and asks for CSV, then returns the file and the name the server suggested', async () => {
    tokenStore.set('abc')
    const api = installFakeApi({ 'GET /api/v1/reports/sales.csv': () => csv() })

    const file = await apiDownload('/api/v1/reports/sales.csv?from=2026-12-01')

    expect(api.calls[0]?.headers.get('Authorization')).toBe('Bearer abc')
    expect(api.calls[0]?.headers.get('Accept')).toBe('text/csv, application/problem+json')
    expect(api.calls[0]?.path).toBe('/api/v1/reports/sales.csv?from=2026-12-01')
    expect(file.fileName).toBe('sales-2026-12-09.csv')
    expect(await file.blob.text()).toContain('INV-000001,100.00')
  })

  it('refreshes an expired token once and repeats the download', async () => {
    tokenStore.set('old')
    const api = installFakeApi({
      'GET /api/v1/reports/sales.csv': (call) => (call.headers.get('Authorization') === 'Bearer new' ? csv() : problem(401, 'Unauthorized')),
      'POST /api/v1/auth/refresh': () => jsonResponse(200, sampleSession('new')),
    })

    const file = await apiDownload('/api/v1/reports/sales.csv')

    expect(file.fileName).toBe('sales-2026-12-09.csv')
    expect(api.count('POST /api/v1/auth/refresh')).toBe(1)
  })

  it('throws the ApiError for a refused download (403 for Staff, 400 for too many rows)', async () => {
    installFakeApi({
      'GET /api/v1/reports/sales.csv': () => problem(403, 'Not allowed', 'You do not have permission to do this.'),
      'GET /api/v1/reports/receipts.csv': () => problem(400, 'Too many rows', 'The report has 25,000 rows; the limit is 20,000. Choose a shorter period.'),
    })

    await expect(apiDownload('/api/v1/reports/sales.csv')).rejects.toMatchObject({ status: 403 })
    await expect(apiDownload('/api/v1/reports/receipts.csv')).rejects.toMatchObject({ status: 400, message: expect.stringContaining('20,000') })
  })

  it('uses a plain name when the server suggests none', async () => {
    installFakeApi({ 'GET /api/v1/reports/sales.csv': () => csv(null) })

    expect((await apiDownload('/api/v1/reports/sales.csv')).fileName).toBe('report.csv')
  })
})

describe('fileNameFrom', () => {
  it.each([
    ['attachment; filename=outstanding.csv', 'outstanding.csv'],
    ['attachment; filename="sales 2026.csv"', 'sales 2026.csv'],
    ["attachment; filename=fallback.csv; filename*=UTF-8''receipts%202026-12.csv", 'receipts 2026-12.csv'],
    ['attachment', 'report.csv'],
    [null, 'report.csv'],
  ])('reads %s as %s', (header, expected) => {
    expect(fileNameFrom(header)).toBe(expected)
  })

  it('never lets the server suggest a folder or odd characters', () => {
    expect(fileNameFrom('attachment; filename="..\\..\\evil.csv"')).toBe('.._.._evil.csv')
    expect(fileNameFrom('attachment; filename="a/b:c*d.csv"')).toBe('a_b_c_d.csv')
    expect(fileNameFrom("attachment; filename*=UTF-8''%2E%2E%2Fx.csv")).toBe('.._x.csv')
    expect(fileNameFrom('attachment; filename="  "')).toBe('report.csv')
  })
})
