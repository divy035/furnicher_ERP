import { API_BASE_URL } from '../config'
import { ApiError, defaultMessage, readApiError } from './ApiError'
import { tokenStore } from './tokenStore'
import type { LoginResponse } from './types'

/**
 * The API requires this header on refresh and logout. A browser will not add a custom header on
 * its own to a request started from another website, so it proves the request came from this app
 * (protection against CSRF for the cookie-based endpoints).
 */
export const CSRF_HEADERS = { 'X-CSRF': '1' } as const

// ---------------------------------------------------------------------------------------------
// Low-level send: turns "the network failed" into an ApiError the screens can show.
// ---------------------------------------------------------------------------------------------

export async function send(path: string, init: RequestInit): Promise<Response> {
  try {
    // "same-origin": the refresh cookie is sent to our own site (through the proxy) and nowhere else.
    return await fetch(API_BASE_URL + path, { credentials: 'same-origin', ...init })
  } catch (error) {
    if (error instanceof DOMException && error.name === 'AbortError') {
      throw error // the screen cancelled this request on purpose: let it handle that
    }
    throw new ApiError(0, 'No connection', defaultMessage(0))
  }
}

// ---------------------------------------------------------------------------------------------
// "The session ended" notification. The auth provider registers a function here so that the screen
// goes back to the login page when the server says the login is no longer valid.
// ---------------------------------------------------------------------------------------------

let sessionLostHandler: (() => void) | null = null

export function setSessionLostHandler(handler: (() => void) | null): void {
  sessionLostHandler = handler
}

function sessionLost(): void {
  tokenStore.clear()
  sessionLostHandler?.()
}

// ---------------------------------------------------------------------------------------------
// Silent refresh: trade the HttpOnly cookie for a new access token.
// ---------------------------------------------------------------------------------------------

let refreshInFlight: Promise<LoginResponse | null> | null = null

/**
 * Gets a new access token. Returns the session, or null when the cookie is missing, expired or revoked
 * (= the user must log in again). Throws ApiError for network or server problems, which do NOT mean
 * the user is logged out.
 *
 * Only ONE refresh runs at a time. This matters: the server rotates the refresh token on every refresh
 * and treats a second use of the same old token as theft (it then logs the user out everywhere).
 * Without this, React's development double-render, or two requests failing at the same moment,
 * would send two refreshes with the same cookie.
 */
export function refreshSession(): Promise<LoginResponse | null> {
  refreshInFlight ??= runExclusivelyAcrossTabs(refreshOnce).finally(() => {
    refreshInFlight = null
  })
  return refreshInFlight
}

/** Several browser tabs share one cookie, so they take turns too (Web Locks). Falls back to "no lock". */
function runExclusivelyAcrossTabs<T>(task: () => Promise<T>): Promise<T> {
  const locks = typeof navigator === 'undefined' ? undefined : navigator.locks
  return locks ? locks.request('furniture-khata-refresh', task) : task()
}

async function refreshOnce(): Promise<LoginResponse | null> {
  const response = await send('/api/v1/auth/refresh', {
    method: 'POST',
    headers: { Accept: 'application/json', ...CSRF_HEADERS },
  })

  if (response.ok) {
    const session = (await response.json()) as LoginResponse
    tokenStore.set(session.accessToken)
    return session
  }
  if (response.status === 401 || response.status === 400) {
    tokenStore.clear()
    return null
  }
  throw await readApiError(response)
}

// ---------------------------------------------------------------------------------------------
// apiRequest: every call to a protected endpoint goes through here.
// ---------------------------------------------------------------------------------------------

export interface RequestOptions {
  method?: 'GET' | 'POST' | 'PUT' | 'DELETE'
  /** Sent as JSON. */
  body?: unknown
  /** Lets a screen cancel the request when it goes away. */
  signal?: AbortSignal
  /** What the answer should be. JSON unless a file (CSV) is downloaded. */
  accept?: string
}

function buildInit(options: RequestOptions): RequestInit {
  const headers: Record<string, string> = { Accept: options.accept ?? 'application/json' }
  if (options.body !== undefined) {
    headers['Content-Type'] = 'application/json'
  }
  const token = tokenStore.get()
  if (token) {
    headers.Authorization = `Bearer ${token}`
  }
  return {
    method: options.method ?? 'GET',
    headers,
    body: options.body === undefined ? undefined : JSON.stringify(options.body),
    signal: options.signal ?? null,
  }
}

/**
 * Calls a protected endpoint with the access token. If the token has expired (401) it refreshes once and
 * repeats the call. If the session is really over, the app goes back to the login page. A failed call is
 * thrown as ApiError; a successful Response is returned for the caller to read.
 */
async function sendAuthorized(path: string, options: RequestOptions): Promise<Response> {
  let response = await send(path, buildInit(options))

  if (response.status === 401) {
    const session = await refreshSession()
    if (!session) {
      sessionLost()
      throw await readApiError(response)
    }
    response = await send(path, buildInit(options))
    if (response.status === 401) {
      sessionLost() // a brand-new token was refused too: the account must have been disabled
    }
  }

  if (!response.ok) {
    throw await readApiError(response)
  }
  return response
}

/** Calls a protected endpoint and returns the JSON result. Errors are thrown as ApiError. */
export async function apiRequest<T>(path: string, options: RequestOptions = {}): Promise<T> {
  const response = await sendAuthorized(path, options)
  if (response.status === 204) {
    return undefined as T
  }
  return (await response.json()) as T
}

export interface DownloadedFile {
  blob: Blob
  fileName: string
}

/**
 * Downloads a file (the CSV reports). A plain link cannot be used for this, because the browser would not
 * send the access token with it; so the file is fetched here and then saved by the screen (see saveFile).
 */
export async function apiDownload(
  path: string,
  options: Omit<RequestOptions, 'body'> & { fallbackName?: string } = {},
): Promise<DownloadedFile> {
  const { fallbackName, ...request } = options
  // Errors still come back as JSON problem details, so that kind of answer is accepted too.
  const accept = `${request.accept ?? 'text/csv'}, application/problem+json`
  const response = await sendAuthorized(path, { ...request, accept })
  const blob = await response.blob()
  return { blob, fileName: fileNameFrom(response.headers.get('content-disposition'), fallbackName) }
}

/**
 * Fetches a protected image (the business logo) as a Blob. Like the CSV download, a plain <img src> cannot be
 * used because the browser would not send the access token; the screen turns the Blob into an object URL.
 */
export async function apiImage(path: string, options: Omit<RequestOptions, 'accept' | 'body'> = {}): Promise<Blob> {
  const response = await sendAuthorized(path, { ...options, accept: 'image/*' })
  return response.blob()
}

/** The file name the server suggests in Content-Disposition, made safe to use as a file name. */
export function fileNameFrom(header: string | null, fallback = 'report.csv'): string {
  if (!header) {
    return fallback
  }
  const encoded = /filename\*\s*=\s*UTF-8''([^;]+)/i.exec(header)?.[1]
  const plain = /filename\s*=\s*"?([^";]+)"?/i.exec(header)?.[1]
  let name = plain ?? fallback
  if (encoded) {
    try {
      name = decodeURIComponent(encoded)
    } catch {
      // keep the plain name
    }
  }
  // Never let a server-suggested name contain a folder part or odd characters.
  const printable = Array.from(name).filter((char) => char.charCodeAt(0) >= 32).join('')
  const safe = printable.replace(/[\\/:*?"<>|]+/g, '_').trim()
  return safe === '' || safe === '.' || safe === '..' ? fallback : safe
}
