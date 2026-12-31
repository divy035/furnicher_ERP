/**
 * Any failed API call. The API reports every error in the standard "problem details" format
 * (title, detail, status, errors, traceId); this class carries those fields to the screen.
 *
 * status 0 means the server could not be reached at all (network down, API not running).
 */
export class ApiError extends Error {
  readonly status: number
  readonly title: string
  /** Field name -> messages, for 400 validation errors. Field names are camelCase, e.g. "lines[0].quantity". */
  readonly errors: Record<string, string[]>
  /** Give this to the administrator: it finds the exact line in the server log. */
  readonly traceId: string | undefined
  /**
   * Machine-readable reason for a few specific cases, for example "duplicate_phone" or "stale_data"
   * (record changed by someone else). Lets a screen react without reading the message text.
   */
  readonly code: string | undefined

  constructor(
    status: number,
    title: string,
    detail: string,
    errors: Record<string, string[]> = {},
    traceId?: string,
    code?: string,
  ) {
    super(detail || title)
    this.name = 'ApiError'
    this.status = status
    this.title = title
    this.errors = errors
    this.traceId = traceId
    this.code = code
  }

  get isNetworkError(): boolean {
    return this.status === 0
  }
}

/** Reads a failed response into an ApiError. Never throws, even when the body is empty or not JSON. */
export async function readApiError(response: Response): Promise<ApiError> {
  let title = ''
  let detail = ''
  let errors: Record<string, string[]> = {}
  let traceId: string | undefined
  let code: string | undefined

  const contentType = response.headers.get('content-type') ?? ''
  if (contentType.includes('json')) {
    try {
      const body: unknown = await response.json()
      if (body !== null && typeof body === 'object') {
        const problem = body as Record<string, unknown>
        title = typeof problem.title === 'string' ? problem.title : ''
        detail = typeof problem.detail === 'string' ? problem.detail : ''
        traceId = typeof problem.traceId === 'string' ? problem.traceId : undefined
        code = typeof problem.code === 'string' ? problem.code : undefined
        if (problem.errors !== null && typeof problem.errors === 'object') {
          errors = problem.errors as Record<string, string[]>
        }
      }
    } catch {
      // Not valid JSON after all: fall back to the generic message below.
    }
  }

  if (!title) {
    title = defaultTitle(response.status)
  }
  return new ApiError(response.status, title, detail || defaultMessage(response.status), errors, traceId, code)
}

/** First message for a field, or undefined. Tries each key in turn (the API names fields in camelCase). */
export function fieldError(error: ApiError | null | undefined, ...keys: string[]): string | undefined {
  if (!error) {
    return undefined
  }
  for (const key of keys) {
    const messages = error.errors[key]
    if (messages && messages.length > 0) {
      return messages[0]
    }
  }
  return undefined
}

function defaultTitle(status: number): string {
  switch (status) {
    case 401:
      return 'Not logged in'
    case 403:
      return 'Not allowed'
    case 404:
      return 'Not found'
    case 413:
      return 'Request too large'
    case 429:
      return 'Too many requests'
    default:
      return status >= 500 ? 'Server error' : 'Request failed'
  }
}

/** Friendly text shown when the server did not send one. */
export function defaultMessage(status: number): string {
  switch (status) {
    case 0:
      return 'Cannot reach the server. Check your internet connection and that the API is running, then try again.'
    case 401:
      return 'Your session has ended. Please log in again.'
    case 403:
      return 'You do not have permission to do this.'
    case 404:
      return 'This record was not found.'
    case 413:
      return 'The request is too large.'
    case 429:
      return 'Too many attempts. Please wait a minute and try again.'
    // A gateway (the dev proxy, IIS, a load balancer) answered for the API: it is stopped, starting or restarting.
    // Not a bug in what the user did, so say so instead of "something went wrong".
    case 502:
    case 503:
    case 504:
      return 'The server is not reachable right now: it may be stopped or restarting. Please try again in a minute. If it continues, tell the administrator.'
    default:
      return status >= 500
        ? 'Something went wrong on the server. Please try again. If it continues, tell the administrator.'
        : 'The request could not be completed.'
  }
}
