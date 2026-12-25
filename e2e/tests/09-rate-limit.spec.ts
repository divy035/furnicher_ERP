import { BUSINESS, apiClient, expect, test, unique, adminUser, adminPassword } from './support'

/**
 * Runs ONLY against a server that uses the real default limits (run-e2e.ps1 restarts the server for this file):
 *   login: 10 tries per minute per IP address,  everything sensitive (refresh, reports, CSV...): 30 per minute.
 * This file must be the first thing that talks to that fresh server, so the counters start at zero.
 */
test.describe('rate limits (real defaults)', () => {
  test('the 11th login attempt within a minute is refused with 429 and a Retry-After, and the web page explains it', async ({ request, page }) => {
    const anonymous = apiClient(request)
    const statuses: number[] = []
    for (let attempt = 1; attempt <= 10; attempt++) {
      statuses.push((await anonymous.post('/api/v1/auth/login', { tenantCode: BUSINESS, userName: 'nobody' + unique(), password: 'Wrong-Password-1' })).status)
    }
    expect(statuses).toEqual(Array(10).fill(401)) // the first ten are simply wrong passwords

    const eleventh = await anonymous.post('/api/v1/auth/login', { tenantCode: BUSINESS, userName: adminUser(), password: adminPassword() })
    expect(eleventh.status).toBe(429)
    expect(eleventh.headers['retry-after']).toBe('60')
    expect(eleventh.headers['content-type']).toContain('application/problem+json')
    expect(eleventh.text).not.toContain('accessToken') // even the right password gets nothing while blocked

    // what a person sees in the browser
    await page.goto('/login')
    await page.getByLabel('Business code').fill(BUSINESS)
    await page.getByLabel('User name').fill(adminUser())
    await page.getByLabel('Password').fill(adminPassword())
    await page.getByRole('button', { name: 'Log in' }).click()
    await expect(page.getByRole('alert')).toContainText(/too many|wait a minute/i)
    expect(page.url()).toContain('/login')
  })

  test('refresh, report and other sensitive calls are limited to 30 a minute', async ({ playwright }) => {
    const fresh = await playwright.request.newContext({ baseURL: process.env.E2E_BASE_URL, ignoreHTTPSErrors: true })
    // (the previous test's browser page already used a call or two of the same 30-a-minute allowance)
    const statuses: number[] = []
    for (let attempt = 1; attempt <= 32; attempt++) {
      const response = await fresh.post('/api/v1/auth/refresh', { headers: { 'X-CSRF': '1' } })
      statuses.push(response.status())
      if (response.status() === 429) {
        expect(response.headers()['retry-after']).toBe('60')
        break
      }
    }
    const blockedAt = statuses.indexOf(429) + 1
    expect(blockedAt, 'a 429 must appear').toBeGreaterThan(0)
    expect(blockedAt).toBeGreaterThanOrEqual(25) // about 30 calls were allowed first...
    expect(blockedAt).toBeLessThanOrEqual(31) // ...and then it stopped
    expect(statuses.slice(0, blockedAt - 1).every((s) => s === 401)).toBe(true) // no cookie: "session expired", but counted    await fresh.dispose()
  })

  test('being rate limited on login does not break the rest of the site', async ({ request }) => {
    // the limiter for login is separate: the health check and the web app itself keep working
    expect((await apiClient(request).get('/api/v1/health')).status).toBe(200)
    expect((await request.get('/login')).status()).toBe(200)
  })})
