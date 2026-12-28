import { randomUUID } from 'node:crypto'
import {
  BUSINESS, adminToken, apiClient, apiLogin, createCustomer, createItem, createUser, expect, newApiContext, paymentBody, saleBody, test, uiLogin, unique,
} from './support'

const NO_ID = '00000000-0000-0000-0000-000000000001'

test.describe('login, logout, sessions', () => {
  test('a wrong password shows one plain message and never says whether the user exists', async ({ page, request }) => {
    const staff = await createUser(request)
    const alert = page.getByRole('alert')

    await page.goto('/login')
    await page.getByLabel('Business code').fill(BUSINESS)
    await page.getByLabel('User name').fill(staff.userName)
    await page.getByLabel('Password').fill('Wrong-Password-1')
    await page.getByRole('button', { name: 'Log in' }).click()
    await expect(alert).toContainText('Invalid user name or password')
    const wrongPasswordMessage = (await alert.innerText()).trim()

    await page.getByLabel('Business code').fill(BUSINESS)
    await page.getByLabel('User name').fill('nobody' + unique())
    await page.getByLabel('Password').fill('Wrong-Password-1')
    await page.getByRole('button', { name: 'Log in' }).click()
    await expect(alert).toContainText('Invalid user name or password')
    expect((await alert.innerText()).trim()).toBe(wrongPasswordMessage) // same words for "no such user"
    expect(page.url()).toContain('/login')
    await expect(page.getByLabel('Password')).toHaveValue('') // a wrong password is never kept in the box
  })
  test('empty fields are refused before anything is sent', async ({ page }) => {
    await page.goto('/login')
    await page.getByRole('button', { name: 'Log in' }).click()
    await expect(page.getByText('Enter your user name and password.')).toBeVisible()
  })

  test('after five wrong passwords the account is locked, even for the right password', async ({ request }) => {
    const staff = await createUser(request)
    const anonymous = apiClient(request)

    for (let attempt = 1; attempt <= 5; attempt++) {
      const wrong = await anonymous.post('/api/v1/auth/login', { tenantCode: BUSINESS, userName: staff.userName, password: 'Wrong-Password-' + attempt })
      expect(wrong.status).toBe(401)
    }
    const right = await anonymous.post('/api/v1/auth/login', { tenantCode: BUSINESS, userName: staff.userName, password: staff.password })
    expect(right.status).toBe(401)
    expect(right.headers['content-type']).toContain('application/problem+json')
    // ...and it is word-for-word the answer of an ordinary wrong password, so it does not reveal WHICH accounts are locked
    const ordinary = await anonymous.post('/api/v1/auth/login', { tenantCode: BUSINESS, userName: 'nobody' + unique(), password: 'Wrong-Password-1' })
    expect(right.json.detail).toBe(ordinary.json.detail)
    expect(right.json.title).toBe(ordinary.json.title)
  })

  test('login, reload keeps the session, logout ends it and protected pages need a new login', async ({ page, context, request }) => {
    const staff = await createUser(request)

    await uiLogin(page, staff.userName, staff.password)
    await page.reload() // the access token lives only in memory; the cookie brings the session back
    await expect(page.getByRole('heading', { level: 1, name: 'Customers / Khata' })).toBeVisible()
    await expect(page.url()).toContain('/customers')

    await page.getByRole('button', { name: 'Settings' }).click() // Log out lives in the ⚙ menu
    await page.getByRole('button', { name: 'Log out' }).click()
    await page.waitForURL('**/login')
    expect((await context.cookies()).find((c) => c.name === 'fb_refresh' && c.value !== '')).toBeUndefined()

    await page.goto('/customers')
    await page.waitForURL('**/login**')
    await expect(page.getByRole('heading', { level: 1, name: 'Furniture Khata' })).toBeVisible()
    await page.goBack()
    await expect(page.getByRole('heading', { level: 1, name: 'Customers / Khata' })).toHaveCount(0)
  })

  test('a refresh cookie that was used for logout can never be used again', async ({ playwright }) => {
    const fresh = await newApiContext(playwright)
    const staff = await createUser(fresh)
    const loginResponse = await fresh.post('/api/v1/auth/login', { data: { tenantCode: BUSINESS, userName: staff.userName, password: staff.password } })
    const cookie = loginResponse.headersArray().find((h) => h.name.toLowerCase() === 'set-cookie' && h.value.startsWith('fb_refresh='))!.value.split(';')[0]

    const refreshed = await fresh.post('/api/v1/auth/refresh', { headers: { 'X-CSRF': '1' } })
    expect(refreshed.status()).toBe(200)

    // The old cookie value was "rotated away" by that refresh: presenting it again is theft-like behaviour.
    const replay = await newApiContext(playwright, { extraHTTPHeaders: { Cookie: cookie, 'X-CSRF': '1' } })
    const replayed = await replay.post('/api/v1/auth/refresh')
    expect(replayed.status()).toBe(401)

    // ...and the whole login family was revoked, so the legitimate newest cookie stops working too.
    const afterTheft = await fresh.post('/api/v1/auth/refresh', { headers: { 'X-CSRF': '1' } })
    expect(afterTheft.status()).toBe(401)
    await fresh.dispose()
    await replay.dispose()
  })

  test('refresh without the X-CSRF header is refused', async ({ playwright }) => {
    const fresh = await newApiContext(playwright)
    const staff = await createUser(fresh)
    await fresh.post('/api/v1/auth/login', { data: { tenantCode: BUSINESS, userName: staff.userName, password: staff.password } })

    const refused = await fresh.post('/api/v1/auth/refresh') // cookie is sent, header is missing
    expect(refused.status()).toBe(400)
    await fresh.dispose()
  })

  test('tampered, unsigned, garbage and missing tokens are all refused', async ({ request }) => {
    const token = await adminToken(request)
    const [header, payload, signature] = token.split('.')
    const forgedPayload = Buffer.from(JSON.stringify({ ...JSON.parse(Buffer.from(payload, 'base64url').toString()), role: 'Admin', sub: randomUUID() })).toString('base64url')
    const unsigned = `${Buffer.from('{"alg":"none","typ":"JWT"}').toString('base64url')}.${payload}.`

    for (const [label, bad] of [
      ['payload changed, old signature', `${header}.${forgedPayload}.${signature}`],
      ['alg none', unsigned],
      ['garbage', 'not-a-token'],
      ['signature removed', `${header}.${payload}.`],
    ] as const) {
      const result = await apiClient(request, bad).get('/api/v1/customers')
      expect(result.status, label).toBe(401)
    }
    expect((await apiClient(request).get('/api/v1/customers')).status).toBe(401)
  })

  test('changing the password signs out the old token at once, and the old password stops working', async ({ request }) => {
    const user = await createUser(request)
    const token = await apiLogin(request, user.userName, user.password)
    const api = apiClient(request, token)
    expect((await api.get('/api/v1/customers')).status).toBe(200)

    const newPassword = 'Bb2-' + unique() + 'zzzz'
    const changed = await api.post('/api/v1/auth/change-password', { currentPassword: user.password, newPassword })
    expect(changed.status).toBe(204)

    expect((await api.get('/api/v1/customers')).status).toBe(401) // old access token is dead immediately
    expect((await apiClient(request).post('/api/v1/auth/login', { tenantCode: BUSINESS, userName: user.userName, password: user.password })).status).toBe(401)
    expect((await apiClient(request).post('/api/v1/auth/login', { tenantCode: BUSINESS, userName: user.userName, password: newPassword })).status).toBe(200)
  })

  test('deactivating a user ends their session at once and blocks new logins', async ({ request }) => {
    const user = await createUser(request)
    const userApi = apiClient(request, await apiLogin(request, user.userName, user.password))
    expect((await userApi.get('/api/v1/customers')).status).toBe(200)

    const admin = apiClient(request, await adminToken(request))
    expect((await admin.post(`/api/v1/users/${user.id}/deactivate`)).status).toBeLessThan(300)

    expect((await userApi.get('/api/v1/customers')).status).toBe(401)
    expect((await apiClient(request).post('/api/v1/auth/login', { tenantCode: BUSINESS, userName: user.userName, password: user.password })).status).toBe(401)

    expect((await admin.post(`/api/v1/users/${user.id}/activate`)).status).toBeLessThan(300)
    expect((await apiClient(request).post('/api/v1/auth/login', { tenantCode: BUSINESS, userName: user.userName, password: user.password })).status).toBe(200)
  })

  test('nobody can lock the business out: an Admin cannot deactivate themselves or demote the last Admin', async ({ request }) => {
    // No spec creates a second Admin, so e2eadmin is the only one.
    const admin = apiClient(request, await adminToken(request))
    const me = (await admin.get('/api/v1/auth/me')).json

    const deactivate = await admin.post(`/api/v1/users/${me.id}/deactivate`)
    expect(deactivate.status).toBe(400)
    expect(deactivate.text).toContain('cannot deactivate your own account')

    const demote = await admin.put(`/api/v1/users/${me.id}`, { fullName: me.fullName, email: null, role: 'Staff' })
    expect(demote.status).toBe(400)
    expect(demote.text).toMatch(/last active Admin/)
    expect((await admin.get('/api/v1/users')).status).toBe(200) // still an Admin
  })
})
test.describe('permissions: Staff can work, but cannot do Admin-only things', () => {
  test('Staff does not even see the Admin buttons', async ({ page, request }) => {
    const admin = apiClient(request, await adminToken(request))
    const staff = await createUser(request, 'Staff')
    const customer = await createCustomer(admin)
    const item = await createItem(admin, { stock: 10 })
    const sale = await admin.post('/api/v1/sales', saleBody(customer.id, item.id, 1))
    const payment = await admin.post('/api/v1/payments', paymentBody(customer.id, 100))
    expect(sale.status).toBe(201)
    expect(payment.status).toBe(201)

    await uiLogin(page, staff.userName, staff.password)

    await page.goto(`/items/${item.id}`)
    await expect(page.getByRole('heading', { level: 1, name: item.name })).toBeVisible()
    await expect(page.getByRole('button', { name: '+ Receive stock' })).toBeVisible() // Staff may receive stock
    await expect(page.getByRole('button', { name: 'Adjust stock' })).toHaveCount(0)
    await expect(page.getByRole('button', { name: 'Deactivate item' })).toHaveCount(0)

    await page.goto(`/sales/${sale.json.id}`)
    await expect(page.getByRole('heading', { level: 1, name: `Invoice ${sale.json.invoiceNumber}` })).toBeVisible()
    await expect(page.getByRole('button', { name: 'Cancel invoice' })).toHaveCount(0)

    await page.goto(`/payments/${payment.json.id}`)
    await expect(page.getByRole('heading', { level: 1, name: `Receipt ${payment.json.receiptNumber}` })).toBeVisible()
    await expect(page.getByRole('button', { name: 'Reverse payment' })).toHaveCount(0)

    await page.goto(`/customers/${customer.id}`)
    await expect(page.getByRole('heading', { level: 1, name: customer.name })).toBeVisible()
    await expect(page.getByRole('link', { name: 'Add adjustment' })).toHaveCount(0)
    await expect(page.getByRole('button', { name: 'Reverse this entry' })).toHaveCount(0)

    await page.goto(`/customers/${customer.id}/adjustment`)
    await expect(page.getByRole('heading', { level: 1, name: 'Only an Admin can add an adjustment' })).toBeVisible()

    await page.goto('/reports/sales')
    await expect(page.getByRole('heading', { level: 2, name: 'Sales report' })).toBeVisible()
    await expect(page.getByRole('button', { name: /Download CSV/ })).toHaveCount(0)
  })

  test('the server itself refuses every Admin-only call from Staff with 403 (hiding buttons is not security)', async ({ request }) => {
    const staff = await createUser(request, 'Staff')
    const api = apiClient(request, await apiLogin(request, staff.userName, staff.password))
    const body = { reason: 'Trying as staff', amount: 10, quantity: 1, type: 'Debit' }

    const adminOnly: Array<[string, string]> = [
      ['GET', '/api/v1/users'],
      ['POST', '/api/v1/users'],
      ['POST', `/api/v1/users/${NO_ID}/reset-password`],
      ['POST', `/api/v1/users/${NO_ID}/deactivate`],
      ['GET', '/api/v1/reports/outstanding.csv'],
      ['GET', '/api/v1/reports/sales.csv'],
      ['GET', '/api/v1/reports/receipts.csv'],
      ['POST', `/api/v1/customers/${NO_ID}/deactivate`],
      ['POST', `/api/v1/customers/${NO_ID}/activate`],
      ['POST', `/api/v1/customers/${NO_ID}/ledger/adjustments`],
      ['POST', `/api/v1/customers/${NO_ID}/ledger/${NO_ID}/reverse`],
      ['POST', `/api/v1/items/${NO_ID}/deactivate`],
      ['POST', `/api/v1/items/${NO_ID}/activate`],
      ['POST', `/api/v1/items/${NO_ID}/stock/adjust`],
      ['PUT', `/api/v1/item-categories/${NO_ID}`],
      ['POST', `/api/v1/item-categories/${NO_ID}/deactivate`],
      ['POST', `/api/v1/payments/${NO_ID}/reverse`],
      ['POST', `/api/v1/sales/${NO_ID}/cancel`],
    ]
    for (const [method, path] of adminOnly) {
      const result = await api.call(method, path, method === 'GET' ? undefined : body)
      expect(result.status, `${method} ${path}`).toBe(403)
      expect(result.headers['content-type'], `${method} ${path}`).toContain('application/problem+json')
    }

    // ...while the everyday work is allowed.
    for (const path of ['/api/v1/customers', '/api/v1/items', '/api/v1/sales', '/api/v1/payments', '/api/v1/reports/outstanding', '/api/v1/reports/sales', '/api/v1/reports/receipts']) {
      expect((await api.get(path)).status, path).toBe(200)
    }
  })

  test('Staff can do the daily work: add a customer, sell, take a payment', async ({ request }) => {
    const admin = apiClient(request, await adminToken(request))
    const staff = await createUser(request, 'Staff')
    const staffApi = apiClient(request, await apiLogin(request, staff.userName, staff.password))
    const item = await createItem(admin, { stock: 5, price: 700 })

    const customer = await createCustomer(staffApi)
    const sale = await staffApi.post('/api/v1/sales', saleBody(customer.id, item.id, 2))
    expect(sale.status).toBe(201)
    expect(sale.json.grandTotal).toBe(1400)
    const payment = await staffApi.post('/api/v1/payments', paymentBody(customer.id, 400))
    expect(payment.status).toBe(201)

    const balance = await staffApi.get(`/api/v1/customers/${customer.id}/balance`)
    expect(balance.status).toBe(200)
    expect(JSON.stringify(balance.json)).toContain('1000')
  })

  test('only an Admin can create users; passwords that are too weak are refused', async ({ request }) => {
    const admin = apiClient(request, await adminToken(request))
    const weak = await admin.post('/api/v1/users', { userName: 'weak' + unique(), fullName: 'Weak', password: 'short', role: 'Staff' })
    expect(weak.status).toBe(400)
    expect(JSON.stringify(weak.json.errors)).toMatch(/password/i)
    const noRole = await admin.post('/api/v1/users', { userName: 'norole' + unique(), fullName: 'No Role', password: 'Aa1-' + unique() + 'xyz', role: 'Owner' })
    expect(noRole.status).toBe(400)
  })
})
