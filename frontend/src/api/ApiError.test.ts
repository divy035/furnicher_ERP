import { describe, expect, it } from 'vitest'
import { ApiError, fieldError, readApiError } from './ApiError'

function problemResponse(status: number, body: unknown): Response {
  return new Response(JSON.stringify(body), { status, headers: { 'Content-Type': 'application/problem+json' } })
}

describe('readApiError', () => {
  it('reads the machine-readable code the server sends for a few special cases', async () => {
    const error = await readApiError(
      problemResponse(409, { status: 409, title: 'Conflict', detail: 'A customer with this phone number already exists.', code: 'duplicate_phone', traceId: 't-1' }),
    )

    expect(error.status).toBe(409)
    expect(error.code).toBe('duplicate_phone')
    expect(error.message).toBe('A customer with this phone number already exists.')
    expect(error.traceId).toBe('t-1')
  })

  it('has no code when the server sends none, or sends something that is not text', async () => {
    expect((await readApiError(problemResponse(409, { title: 'Conflict', detail: 'x' }))).code).toBeUndefined()
    expect((await readApiError(problemResponse(409, { title: 'Conflict', detail: 'x', code: 42 }))).code).toBeUndefined()
  })

  it('keeps the field errors of a 400', async () => {
    const error = await readApiError(problemResponse(400, { title: 'Validation failed', errors: { name: ['Name is required.'] } }))

    expect(error.errors).toEqual({ name: ['Name is required.'] })
  })

  it('never throws on an empty or non-JSON body and falls back to a friendly message', async () => {
    const html = await readApiError(new Response('<html>Bad gateway</html>', { status: 502, headers: { 'Content-Type': 'text/html' } }))
    const empty = await readApiError(new Response(null, { status: 404 }))
    const brokenJson = await readApiError(new Response('{not json', { status: 500, headers: { 'Content-Type': 'application/json' } }))

    expect(html.message).toMatch(/not reachable right now/) // a gateway page: the server is stopped or restarting
    expect(empty.message).toBe('This record was not found.')
    expect(brokenJson.status).toBe(500)
    expect(html.code).toBeUndefined()
  })
})

describe('fieldError', () => {
  const error = new ApiError(400, 'Validation failed', 'Invalid', { 'lines[0].quantity': ['Must be above 0.', 'Second message'], name: [], phone: ['Required'] })

  it('returns the first message for a field', () => {
    expect(fieldError(error, 'lines[0].quantity')).toBe('Must be above 0.')
  })

  it('tries the keys in the order given', () => {
    expect(fieldError(error, 'missing', 'phone')).toBe('Required')
    expect(fieldError(error, 'phone', 'lines[0].quantity')).toBe('Required')
  })

  it('treats an empty list like no error', () => {
    expect(fieldError(error, 'name')).toBeUndefined()
  })

  it('gives nothing when there is no error, or no key matches', () => {
    expect(fieldError(null, 'name')).toBeUndefined()
    expect(fieldError(undefined, 'name')).toBeUndefined()
    expect(fieldError(error, 'unknown')).toBeUndefined()
    expect(fieldError(error)).toBeUndefined()
  })
})
