import { vi } from 'vitest'
import type { LoginResponse, UserSummary } from '../api/types'

/** One request the app sent to the (fake) server. */
export interface FakeCall {
  method: string
  path: string
  headers: Headers
  body: unknown
}

export type FakeHandler = (call: FakeCall) => Response | Promise<Response>

export const sampleUser: UserSummary = {
  id: '6f1f0c52-3c29-4f0e-9d3a-0d6f8d7f1111',
  userName: 'owner',
  fullName: 'Shop Owner',
  roles: ['Admin'],
  tenant: { id: '7e5a1c00-0000-4000-8000-000000000001', code: 'main', name: 'Sharma Furniture' },
}

/** The platform owner: manages businesses, belongs to none. */
export const superAdminUser: UserSummary = {
  id: '6f1f0c52-3c29-4f0e-9d3a-0d6f8d7f9999',
  userName: 'platform',
  fullName: 'Platform Owner',
  roles: ['SuperAdmin'],
  tenant: null,
}

export function sampleSession(accessToken = 'token-1', user: UserSummary = sampleUser): LoginResponse {
  return { accessToken, accessTokenExpiresAtUtc: '2030-01-01T00:00:00Z', user }
}

export function jsonResponse(status: number, body?: unknown): Response {
  if (body === undefined) {
    return new Response(null, { status })
  }
  return new Response(JSON.stringify(body), { status, headers: { 'Content-Type': 'application/json' } })
}

/** An error in the same "problem details" format the real API uses. */
export function problem(status: number, title: string, detail?: string, extra: Record<string, unknown> = {}): Response {
  return new Response(JSON.stringify({ status, title, detail, traceId: 'trace-123', ...extra }), {
    status,
    headers: { 'Content-Type': 'application/problem+json' },
  })
}

/**
 * Replaces the browser's fetch with a fake server. Handlers are keyed "METHOD /path", for example
 * "POST /api/v1/auth/login". A request without a handler is answered 404 (and shows up in `calls`).
 */
export function installFakeApi(handlers: Record<string, FakeHandler>) {
  const calls: FakeCall[] = []

  const fetchMock = vi.fn(async (input: RequestInfo | URL, init?: RequestInit): Promise<Response> => {
    const url = new URL(String(input), 'http://localhost')
    const method = (init?.method ?? 'GET').toUpperCase()
    let body: unknown
    if (typeof init?.body === 'string') {
      body = JSON.parse(init.body)
    }
    const call: FakeCall = { method, path: url.pathname + url.search, headers: new Headers(init?.headers), body }
    calls.push(call)

    const handler = handlers[`${method} ${url.pathname}`]
    return handler ? handler(call) : problem(404, 'Not found', `No fake handler for ${method} ${url.pathname}`)
  })
  vi.stubGlobal('fetch', fetchMock)

  const callsTo = (key: string) => calls.filter((call) => `${call.method} ${call.path.split('?')[0]}` === key)

  return {
    calls,
    fetchMock,
    /** The requests that went to "METHOD /path" (the query string is ignored), oldest first. */
    callsTo,
    /** How many requests went to "METHOD /path". */
    count: (key: string) => callsTo(key).length,
    /** The newest request that went to "METHOD /path"; fails the test if there was none. */
    lastCall: (key: string): FakeCall => {
      const call = callsTo(key).at(-1)
      if (!call) {
        throw new Error(`No request was sent to ${key}`)
      }
      return call
    },
  }
}

/** The query string of a request as URLSearchParams, e.g. queryOf(call).get('page'). */
export function queryOf(call: FakeCall): URLSearchParams {
  return new URL(call.path, 'http://localhost').searchParams
}

/** The JSON body of a request as an object (the fake server already parsed it). */
export function bodyOf(call: FakeCall | undefined): Record<string, unknown> {
  return (call?.body ?? {}) as Record<string, unknown>
}
