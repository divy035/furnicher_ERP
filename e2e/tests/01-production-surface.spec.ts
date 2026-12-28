import { BUSINESS, apiClient, apiLogin, expect, httpOrigin, httpsOrigin, test, uiLogin, createUser, adminUser, adminPassword } from './support'

/**
 * What a visitor / attacker can see of the PRODUCTION server: HTTPS only, strict headers,
 * a locked-down refresh cookie, no CORS, no Swagger, no stack traces, and the web app and the API on one site.
 */
test.describe('production surface', () => {
  test('plain http is redirected to https, for pages and for the API', async ({ playwright }) => {
    const plain = await playwright.request.newContext({ ignoreHTTPSErrors: true })
    for (const path of ['/', '/customers', '/api/v1/health']) {
      const response = await plain.get(httpOrigin() + path, { maxRedirects: 0 })
      expect(response.status(), path).toBe(307)
      expect(response.headers()['location'], path).toBe(httpsOrigin() + path)
    }
    await plain.dispose()
  })

  test('the web app opens without login, with a strict Content-Security-Policy, and runs without any CSP violation', async ({
    page,
  }) => {
    const response = await page.goto('/login')
    expect(response?.status()).toBe(200)
    const headers = response!.headers()
    expect(headers['content-type']).toContain('text/html')
    expect(headers['content-security-policy']).toBe(
      "default-src 'self'; script-src 'self'; style-src 'self'; img-src 'self' data: blob:; font-src 'self'; connect-src 'self'; object-src 'none'; base-uri 'self'; form-action 'self'; frame-ancestors 'none'",
    )
    expect(headers['x-content-type-options']).toBe('nosniff')
    expect(headers['x-frame-options']).toBe('DENY')
    expect(headers['referrer-policy']).toBe('no-referrer')
    expect(headers['cache-control']).toBe('no-cache')
    expect(headers['server']).toBeUndefined()
    await expect(page.getByRole('heading', { level: 1, name: 'Furniture Khata' })).toBeVisible()

    // Inline scripts and <style> blocks would be blocked by that policy: make sure the app has none.
    expect(await page.locator('script:not([src])').count()).toBe(0)
    expect(await page.locator('style').count()).toBe(0)
    // (a CSP violation would show up as a console error, and the shared test fixture fails the test on it)
  })

  test('hashed asset files are cached for a year; unknown files are not the web app', async ({ page, request }) => {
    await page.goto('/login')
    const scriptUrl = await page.locator('script[src]').first().getAttribute('src')
    expect(scriptUrl).toMatch(/^\/assets\/.+-.+\.js$/)

    const asset = await request.get(scriptUrl!)
    expect(asset.status()).toBe(200)
    expect(asset.headers()['cache-control']).toBe('public, max-age=31536000, immutable')
    expect(asset.headers()['content-type']).toContain('javascript')
    expect(asset.headers()['x-content-type-options']).toBe('nosniff')

    const missing = await request.get('/assets/does-not-exist-123.js')
    expect(missing.status()).not.toBe(200)
    expect(await missing.text()).not.toContain('<div id="root">')
  })

  test('a deep link opens the web app (the page itself, not an error)', async ({ request }) => {
    for (const path of ['/customers', '/customers/3f2a1b00-0000-0000-0000-000000000000', '/reports/sales']) {
      const response = await request.get(path)
      expect(response.status(), path).toBe(200)
      expect(response.headers()['content-type']).toContain('text/html')
      expect(await response.text()).toContain('<div id="root">')
    }
  })

  test('API answers are never the web app, are never cached and carry the locked-down policy', async ({ request }) => {
    for (const path of ['/api/v1/health', '/api/v1/customers', '/api/v1/does-not-exist']) {
      const response = await request.get(path)
      const headers = response.headers()
      expect(headers['content-security-policy'], path).toBe("default-src 'none'; frame-ancestors 'none'")
      expect(headers['cache-control'], path).toContain('no-store')
      expect(headers['x-content-type-options'], path).toBe('nosniff')
      expect(headers['x-frame-options'], path).toBe('DENY')
      expect(headers['content-type'], path).not.toContain('text/html')
    }
  })

  test('health reports the database as healthy', async ({ request }) => {
    const response = await request.get('/api/v1/health')
    expect(response.status()).toBe(200)
    expect((await response.json()).status).toBe('Healthy')
  })

  test('the login refresh cookie is HttpOnly, Secure, SameSite=Strict and limited to the auth endpoints; the body has no refresh token', async ({
    playwright,
  }) => {
    const fresh = await playwright.request.newContext({ baseURL: httpsOrigin(), ignoreHTTPSErrors: true })
    const response = await fresh.post('/api/v1/auth/login', { data: { tenantCode: BUSINESS, userName: adminUser(), password: adminPassword() } })
    expect(response.status()).toBe(200)

    const cookie = response.headersArray().find((h) => h.name.toLowerCase() === 'set-cookie' && h.value.startsWith('fb_refresh='))
    expect(cookie, 'a Set-Cookie header named fb_refresh').toBeDefined()
    const flags = cookie!.value.toLowerCase()
    expect(flags).toContain('httponly')
    expect(flags).toContain('secure')
    expect(flags).toContain('samesite=strict')
    expect(flags).toContain('path=/api/v1/auth')

    const body = await response.text()
    expect(body).not.toContain('refresh')
    expect(body).toContain('accessToken')
    await fresh.dispose()
  })

  test('in the browser the session token is invisible to scripts and nothing sensitive is stored', async ({ page, context, request }) => {
    const staff = await createUser(request, 'Staff')
    await uiLogin(page, staff.userName, staff.password)

    expect(await page.evaluate(() => document.cookie)).toBe('')
    const storage = await page.evaluate(() => JSON.stringify({ local: { ...localStorage }, session: { ...sessionStorage } }))
    expect(storage).not.toMatch(/eyJ/) // a JWT always starts with eyJ
    expect(storage).not.toContain(staff.password)

    const cookie = (await context.cookies()).find((c) => c.name === 'fb_refresh')
    expect(cookie).toBeDefined()
    expect(cookie).toMatchObject({ httpOnly: true, secure: true, sameSite: 'Strict', path: '/api/v1/auth' })
    expect(page.url()).not.toMatch(/eyJ/)
  })

  test('a website on another address gets no CORS permission (CORS is off on purpose)', async ({ playwright }) => {
    const ctx = await playwright.request.newContext({ baseURL: httpsOrigin(), ignoreHTTPSErrors: true })
    const get = await ctx.get('/api/v1/health', { headers: { Origin: 'https://evil.example' } })
    expect(get.headers()['access-control-allow-origin']).toBeUndefined()
    expect(get.headers()['access-control-allow-credentials']).toBeUndefined()

    const preflight = await ctx.fetch('/api/v1/customers', {
      method: 'OPTIONS',
      headers: { Origin: 'https://evil.example', 'Access-Control-Request-Method': 'GET', 'Access-Control-Request-Headers': 'authorization' },
    })
    expect(preflight.headers()['access-control-allow-origin']).toBeUndefined()
    await ctx.dispose()
  })

  test('Swagger and other development pages do not exist in production', async ({ request }) => {
    for (const path of ['/swagger', '/swagger/index.html', '/swagger/v1/swagger.json', '/api/swagger/v1/swagger.json']) {
      const response = await request.get(path)
      expect(response.status(), path).not.toBe(200)
      expect((await response.text()).toLowerCase(), path).not.toContain('openapi')
    }
  })

  test('errors are safe: problem+json with a trace id and no stack trace, file path or framework name', async ({ request }) => {
    const admin = apiClient(request, await apiLogin(request, adminUser(), adminPassword()))
    const unknown = await admin.get('/api/v1/customers/00000000-0000-0000-0000-000000000001')
    const malformed = await admin.call('POST', '/api/v1/customers', '{ "name": "x", ', { 'Content-Type': 'application/json' })
    const anonymous = await apiClient(request).get('/api/v1/customers')

    for (const [label, result, status] of [
      ['unknown customer', unknown, 404],
      ['malformed JSON', malformed, 400],
      ['anonymous', anonymous, 401],
    ] as const) {
      expect(result.status, label).toBe(status)
      expect(result.headers['content-type'], label).toContain('application/problem+json')
      expect(result.json.traceId, label).toBeTruthy()
      for (const leak of ['StackTrace', '   at ', 'Furniture.', 'System.', 'Microsoft.', 'SELECT ', 'Exception', '.cs:line', 'C:\\']) {
        expect(result.text, `${label} must not contain "${leak}"`).not.toContain(leak)
      }
    }
  })

  test('a request for another website name is refused (AllowedHosts)', async ({ playwright }) => {
    const ctx = await playwright.request.newContext({ baseURL: httpsOrigin(), ignoreHTTPSErrors: true })
    const response = await ctx.get('/api/v1/health', { headers: { Host: 'evil.example' } })
    expect(response.status()).toBe(400)
    await ctx.dispose()
  })
})
