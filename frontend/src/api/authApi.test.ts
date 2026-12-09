import { describe, expect, it } from 'vitest'
import { ApiError } from './ApiError'
import { login, logout } from './authApi'
import { tokenStore } from './tokenStore'
import { installFakeApi, jsonResponse, problem, sampleSession } from '../test/fakeApi'

describe('login', () => {
  it('posts the credentials as JSON, keeps the token in memory only and returns the user', async () => {
    const api = installFakeApi({ 'POST /api/v1/auth/login': () => jsonResponse(200, sampleSession('fresh-token')) })

    const session = await login('owner', 'Correct-Horse-1')

    expect(api.calls[0]?.body).toEqual({ userName: 'owner', password: 'Correct-Horse-1' })
    expect(session.user.fullName).toBe('Shop Owner')
    expect(tokenStore.get()).toBe('fresh-token')
    expect(window.localStorage.length + window.sessionStorage.length).toBe(0)
  })

  it('throws the server message for a wrong password and stores no token', async () => {
    installFakeApi({ 'POST /api/v1/auth/login': () => problem(401, 'Login failed', 'Invalid user name or password.') })

    const error = (await login('owner', 'wrong').catch((caught: unknown) => caught)) as ApiError

    expect(error).toBeInstanceOf(ApiError)
    expect(error.status).toBe(401)
    expect(error.message).toBe('Invalid user name or password.')
    expect(tokenStore.get()).toBeNull()
  })

  it('gives a friendly message when the login is rate-limited', async () => {
    installFakeApi({ 'POST /api/v1/auth/login': () => new Response(null, { status: 429 }) })

    const error = (await login('owner', 'x').catch((caught: unknown) => caught)) as ApiError

    expect(error.status).toBe(429)
    expect(error.message).toMatch(/wait a minute/i)
  })

  it('does not try to refresh and retry on a 401 (that would hide a wrong password)', async () => {
    const api = installFakeApi({
      'POST /api/v1/auth/login': () => problem(401, 'Login failed', 'Invalid user name or password.'),
      'POST /api/v1/auth/refresh': () => jsonResponse(200, sampleSession('should-not-happen')),
    })

    await login('owner', 'wrong').catch(() => undefined)

    expect(api.count('POST /api/v1/auth/refresh')).toBe(0)
    expect(api.count('POST /api/v1/auth/login')).toBe(1)
  })
})

describe('logout', () => {
  it('calls the server with the X-CSRF header and drops the token', async () => {
    tokenStore.set('abc')
    const api = installFakeApi({ 'POST /api/v1/auth/logout': () => jsonResponse(204) })

    await logout()

    expect(api.calls[0]?.headers.get('X-CSRF')).toBe('1')
    expect(tokenStore.get()).toBeNull()
  })

  it('still drops the token when the server cannot be reached', async () => {
    tokenStore.set('abc')
    const api = installFakeApi({})
    api.fetchMock.mockRejectedValue(new TypeError('Failed to fetch'))

    await expect(logout()).rejects.toBeInstanceOf(ApiError)

    expect(tokenStore.get()).toBeNull()
  })
})
