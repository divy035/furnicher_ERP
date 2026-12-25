import { randomUUID } from 'node:crypto'
import {
  adminToken, apiClient, createCustomer, createItem, expect, paymentBody, saleBody, test, todayIst, uiLogin, unique, adminUser, adminPassword,
} from './support'

const LEAKS = ['StackTrace', '   at ', 'Furniture.', 'System.', 'Microsoft.', 'SELECT ', 'Exception', '.cs:line', 'C:\\']

test.describe('validation and error handling: through the API', () => {
  test('every refusal is a clean 4xx problem+json that leaks nothing', async ({ request }) => {
    const admin = apiClient(request, await adminToken(request))
    const customer = await createCustomer(admin)
    const item = await createItem(admin, { stock: 3 })

    const cases: Array<[string, () => Promise<{ status: number; text: string; headers: Record<string, string> }>, number]> = [
      ['customer without a name', () => admin.post('/api/v1/customers', { name: '', phone: '9876543210' }), 400],
      ['customer with a letter-only phone', () => admin.post('/api/v1/customers', { name: 'X', phone: 'abcdefghij' }), 400],
      ['unknown customer', () => admin.get(`/api/v1/customers/${randomUUID()}`), 404],
      ['customer id that is not a GUID', () => admin.get('/api/v1/customers/not-a-guid'), 404],
      ['sale without lines', () => admin.post('/api/v1/sales', { customerId: customer.id, lines: [] }), 400],
      ['sale with quantity 0', () => admin.post('/api/v1/sales', saleBody(customer.id, item.id, 0)), 400],
      ['sale with negative quantity', () => admin.post('/api/v1/sales', saleBody(customer.id, item.id, -1)), 400],
      ['sale for an unknown customer', () => admin.post('/api/v1/sales', saleBody(randomUUID(), item.id, 1)), 400],
      ['sale of an unknown item', () => admin.post('/api/v1/sales', saleBody(customer.id, randomUUID(), 1)), 400],
      ['sale with more than the stock (3)', () => admin.post('/api/v1/sales', saleBody(customer.id, item.id, 4)), 400],
      ['sale with a discount above the price', () => admin.post('/api/v1/sales', { customerId: customer.id, lines: [{ itemId: item.id, quantity: 1, discountAmount: 999999 }] }), 400],
      ['payment of 0', () => admin.post('/api/v1/payments', paymentBody(customer.id, 0)), 400],
      ['negative payment', () => admin.post('/api/v1/payments', paymentBody(customer.id, -5)), 400],
      ['payment with 3 decimals', () => admin.post('/api/v1/payments', paymentBody(customer.id, 10.123)), 400],
      ['payment dated in the future', () => admin.post('/api/v1/payments', paymentBody(customer.id, 10, { paymentDate: '2099-01-01' })), 400],
      ['payment for an unknown customer', () => admin.post('/api/v1/payments', paymentBody(randomUUID(), 10)), 400],
      ['cancel without a reason', async () => {
        const sale = await admin.post('/api/v1/sales', saleBody(customer.id, item.id, 1))
        return admin.post(`/api/v1/sales/${sale.json.id}/cancel`, { reason: '' })
      }, 400],
      ['adjustment of 0', () => admin.post(`/api/v1/customers/${customer.id}/ledger/adjustments`, { direction: 'Debit', amount: 0, reason: 'Nothing to adjust', entryDate: todayIst() }), 400],
      ['item with a negative price', () => admin.post('/api/v1/items', { code: 'NEG-' + unique(), name: 'Negative', unit: 'pcs', sellingPrice: -1, tracksStock: false, openingStock: 0 }), 400],
      ['page size far too large', () => admin.get('/api/v1/customers?pageSize=100000'), 400],
      ['page number 0', () => admin.get('/api/v1/customers?page=0'), 400],
    ]

    for (const [label, call, expected] of cases) {
      const result = await call()
      expect(result.status, `${label}: ${result.text}`).toBe(expected)
      expect(result.headers['content-type'], label).toContain('application/problem+json')
      for (const leak of LEAKS) expect(result.text, `${label} must not contain "${leak}"`).not.toContain(leak)
    }

    // and none of those refusals changed anything: the 3 pieces of stock are still all there
    expect((await admin.get(`/api/v1/items/${item.id}`)).json.currentStock).toBe(3 - 1) // only the one valid sale of the "cancel" case
  })

  test('validation errors name the field, in camelCase, with a human sentence', async ({ request }) => {
    const admin = apiClient(request, await adminToken(request))
    const result = await admin.post('/api/v1/customers', { name: '', phone: '' })
    expect(result.status).toBe(400)
    expect(Object.keys(result.json.errors)).toEqual(expect.arrayContaining(['name', 'phone']))
    expect(result.json.errors.name[0]).toMatch(/name/i)
  })

  test('the same clientRequestId never creates two invoices or two receipts (double click / retry safe)', async ({ request }) => {
    const admin = apiClient(request, await adminToken(request))
    const customer = await createCustomer(admin)
    const item = await createItem(admin, { stock: 10, price: 100 })

    const saleRequest = saleBody(customer.id, item.id, 2)
    const first = await admin.post('/api/v1/sales', saleRequest)
    const second = await admin.post('/api/v1/sales', saleRequest)
    expect(first.status).toBe(201)
    expect(second.status).toBe(200) // the original invoice again
    expect(second.json.id).toBe(first.json.id)
    expect(second.json.invoiceNumber).toBe(first.json.invoiceNumber)
    // the same id used for a DIFFERENT invoice is a client bug and is refused
    const different = await admin.post('/api/v1/sales', { ...saleRequest, lines: [{ itemId: item.id, quantity: 5, discountAmount: 0 }] })
    expect(different.status).toBe(409)

    const paymentRequest = paymentBody(customer.id, 50)
    const p1 = await admin.post('/api/v1/payments', paymentRequest)
    const p2 = await admin.post('/api/v1/payments', paymentRequest)
    expect(p1.status).toBe(201)
    expect(p2.status).toBe(200)
    expect(p2.json.receiptNumber).toBe(p1.json.receiptNumber)

    // exactly one sale and one payment exist: stock went down by 2 once, balance is 200 - 50
    expect((await admin.get(`/api/v1/items/${item.id}`)).json.currentStock).toBe(8)
    const ledger = (await admin.get(`/api/v1/customers/${customer.id}/ledger?page=1&pageSize=50`)).json
    expect(ledger.entries.items).toHaveLength(2)
    expect(ledger.summary.balance).toBe(150)
  })

  test('two people editing the same customer: the second save is refused (409) instead of silently overwriting', async ({ request }) => {
    const admin = apiClient(request, await adminToken(request))
    const customer = await createCustomer(admin, { name: 'Original ' + unique() })
    const loaded = (await admin.get(`/api/v1/customers/${customer.id}`)).json

    const save = (name: string) => admin.put(`/api/v1/customers/${customer.id}`, {
      name, phone: loaded.phone, email: null, address: null, notes: null, rowVersion: loaded.rowVersion, allowDuplicatePhone: true,
    })
    expect((await save('First editor')).status).toBe(200)
    const stale = await save('Second editor')
    expect(stale.status).toBe(409)
    expect((await admin.get(`/api/v1/customers/${customer.id}`)).json.name).toBe('First editor')
  })

  test('an inactive customer or item cannot be used for a new sale', async ({ request }) => {
    const admin = apiClient(request, await adminToken(request))
    const customer = await createCustomer(admin)
    const item = await createItem(admin, { stock: 5 })

    expect((await admin.post(`/api/v1/items/${item.id}/deactivate`)).status).toBeLessThan(300)
    expect((await admin.post('/api/v1/sales', saleBody(customer.id, item.id, 1))).status).toBe(400)
    await admin.post(`/api/v1/items/${item.id}/activate`)

    expect((await admin.post(`/api/v1/customers/${customer.id}/deactivate`)).status).toBeLessThan(300)
    expect((await admin.post('/api/v1/sales', saleBody(customer.id, item.id, 1))).status).toBe(400)
    expect((await admin.post('/api/v1/payments', paymentBody(customer.id, 10))).status).toBe(400)
    await admin.post(`/api/v1/customers/${customer.id}/activate`)
    expect((await admin.post('/api/v1/sales', saleBody(customer.id, item.id, 1))).status).toBe(201)
  })

  test('requests with the wrong content type or an oversized body are refused cleanly', async ({ request }) => {
    const admin = apiClient(request, await adminToken(request))

    const wrongType = await admin.call('POST', '/api/v1/customers', 'name=x&phone=1', { 'Content-Type': 'application/x-www-form-urlencoded' })
    expect(wrongType.status).toBe(415)
    for (const leak of LEAKS) expect(wrongType.text).not.toContain(leak)

    const tooBig = await admin.call('POST', '/api/v1/customers', JSON.stringify({ name: 'x'.repeat(2_000_000), phone: '9876543210' }), { 'Content-Type': 'application/json' })
    expect([400, 413]).toContain(tooBig.status)
    expect((await admin.get('/api/v1/health')).status).toBe(200) // the server is fine afterwards
  })

  test('search boxes treat SQL and HTML as plain text', async ({ request }) => {
    const admin = apiClient(request, await adminToken(request))
    for (const path of ['customers', 'items', 'sales', 'payments']) {
      for (const search of ["'; DROP TABLE Customers; --", "' OR '1'='1", '<script>alert(1)</script>', '%', '_', '\\', 'x'.repeat(500)]) {
        const result = await admin.get(`/api/v1/${path}?search=${encodeURIComponent(search)}`)
        expect([200, 400], `${path}?search=${search.slice(0, 20)}`).toContain(result.status)
        for (const leak of LEAKS) expect(result.text).not.toContain(leak)
      }
    }
    expect((await admin.get('/api/v1/customers?page=1&pageSize=1')).status).toBe(200) // the tables are all still there
  })
})

test.describe('validation and error handling: through the screens', () => {
  test('a name with HTML in it is shown as plain text and never runs (strict CSP + React escaping)', async ({ page, request }) => {
    const admin = apiClient(request, await adminToken(request))
    const evil = `<img src=x onerror="document.title='HACKED'"> ${unique()}`
    const customer = await createCustomer(admin, { name: evil })

    let dialogOpened = false
    page.on('dialog', (dialog) => { dialogOpened = true; void dialog.dismiss() })
    await uiLogin(page, adminUser(), adminPassword())
    await page.goto(`/customers/${customer.id}`)
    await expect(page.getByRole('heading', { level: 1 })).toContainText('<img src=x onerror=')
    await page.goto('/customers')
    await page.getByLabel(/Search/i).first().fill(evil.slice(-8))
    await expect(page.getByRole('link', { name: new RegExp(evil.slice(-8)) })).toBeVisible()
    expect(await page.title()).not.toBe('HACKED')
    expect(await page.locator('img[src="x"]').count()).toBe(0) // no <img> element was ever created from the name
    expect(dialogOpened).toBe(false)
  })

  test('empty forms are refused on screen with plain sentences, and nothing is sent to the server', async ({ page, request }) => {
    const admin = apiClient(request, await adminToken(request))
    const customer = await createCustomer(admin)
    const item = await createItem(admin, { stock: 5 })
    await uiLogin(page, adminUser(), adminPassword())

    let writes = 0
    page.on('request', (r) => { if (r.method() === 'POST' && r.url().includes('/api/v1/') && !r.url().includes('/auth/')) writes++ })

    await page.goto('/customers/new')
    await page.getByRole('button', { name: 'Save customer' }).click()
    await expect(page.getByText('Enter the customer name.')).toBeVisible()
    await expect(page.getByText('Enter a phone number, for example 98765 43210.')).toBeVisible()

    await page.goto('/items/new')
    await page.getByRole('button', { name: 'Save item' }).click()
    await expect(page.getByText('Enter the item name.')).toBeVisible()

    await page.goto(`/customers/${customer.id}/payment`)
    await page.getByRole('button', { name: 'Save payment' }).click()
    await expect(page.getByText('Enter the amount received, like 5000 or 5000.50.')).toBeVisible()

    await page.goto(`/customers/${customer.id}/sale`)
    await page.getByRole('button', { name: 'Create invoice' }).click()
    await expect(page.getByText('Choose an item.')).toBeVisible()

    await page.goto(`/items/${item.id}`)
    await page.getByRole('button', { name: '+ Receive stock' }).click()
    await page.getByLabel(/Quantity received/).fill('0')
    await page.getByRole('button', { name: 'Add to stock' }).click()
    await expect(page.getByText(/Enter the quantity received/).first()).toBeVisible()

    expect(writes).toBe(0)
  })

  test('selling more than the stock shows the server\'s refusal, keeps the form, and creates nothing', async ({ page, request }) => {
    const admin = apiClient(request, await adminToken(request))
    const customer = await createCustomer(admin)
    const item = await createItem(admin, { stock: 2, name: 'Scarce Chair ' + unique() })
    await uiLogin(page, adminUser(), adminPassword())

    await page.goto(`/customers/${customer.id}/sale`)
    await page.getByRole('combobox').fill(item.name)
    await page.getByRole('option', { name: new RegExp(item.name) }).first().click()
    await page.getByLabel('Quantity').fill('3')
    await page.getByRole('button', { name: 'Create invoice' }).click()
    await expect(page.getByRole('alert')).toBeVisible()
    expect(page.url()).toContain('/sale')

    expect((await admin.get(`/api/v1/items/${item.id}`)).json.currentStock).toBe(2)
    expect((await admin.get(`/api/v1/sales?customerId=${customer.id}&page=1&pageSize=10`)).json.items).toHaveLength(0)
  })

  test('a page that does not exist and a record that does not exist both show a friendly screen, not a crash', async ({ page }) => {
    await uiLogin(page, adminUser(), adminPassword())
    await page.goto('/this/page/does/not/exist')
    await expect(page.getByRole('heading', { level: 1 })).toBeVisible()
    expect(await page.locator('body').innerText()).not.toMatch(/Exception|stack|undefined|\[object Object\]/i)

    await page.goto(`/customers/${randomUUID()}`)
    await expect(page.getByText(/not found|could not be found|no such/i).first()).toBeVisible()
    expect(await page.locator('body').innerText()).not.toMatch(/Exception|StackTrace|\[object Object\]/i)
  })
})
