import fs from 'node:fs'
import {
  adminToken, apiClient, createCustomer, expect, idFromUrl, paymentBody, plain, rupees, squash, summaryText, test, todayIst,
  unique, uiLogin, adminUser, adminPassword,
} from './support'

/**
 * The whole business day, done through the real screens of the production server by an Admin:
 * stock in -> customer with an old balance -> invoices -> payment -> khata -> cancel / reverse / adjust -> reports and CSV.
 * Every number on the screen is also checked against the API, and the accounting is worked out by hand in the comments.
 */
test.describe.serial('business flow (Admin, through the screens)', () => {
  const tag = unique()
  const state: {
    sofaId?: string; deliveryId?: string; customerId?: string; customerName?: string
    sale1?: { id: string; invoiceNumber: string }; sale2?: { id: string; invoiceNumber: string }
    payment?: { id: string; receiptNumber: string }; token?: string
  } = {}
  const sofaName = `Teak Sofa ${tag}`
  const deliveryName = `Home Delivery ${tag}`

  test('set-up: a category, a stock item (10 pcs) and a service item', async ({ page, request }) => {
    state.token = await adminToken(request)
    const admin = apiClient(request, state.token)
    await uiLogin(page, adminUser(), adminPassword())

    // category through the screen, and the duplicate (different case) is refused by the server
    await page.getByRole('link', { name: 'Items', exact: true }).click()
    await page.getByRole('link', { name: 'Categories', exact: true }).click()
    await page.getByRole('heading', { level: 1, name: 'Item categories' }).waitFor()
    await page.getByLabel('New category').fill(`Furniture ${tag}`)
    await page.getByRole('button', { name: 'Add category' }).click()
    await expect(page.getByRole('table', { name: 'Item categories' }).getByText(`Furniture ${tag}`)).toBeVisible()
    await page.getByLabel('New category').fill(`furniture ${tag}`.toLowerCase())
    await page.getByRole('button', { name: 'Add category' }).click()
    await expect(page.getByText(/already/i).first()).toBeVisible()

    // an item through the screen
    await page.goto('/items/new')
    await page.getByLabel('Item code').fill(`SOFA-${tag}`.toUpperCase())
    await page.getByLabel('Name', { exact: true }).fill(sofaName)
    await page.getByLabel('Unit').fill('pcs')
    await page.getByLabel('Category (optional)').selectOption({ label: `Furniture ${tag}` })
    await page.getByLabel('Selling price (₹)').fill('24999')
    await page.getByLabel('Cost price (₹, optional)').fill('15000')
    await page.getByLabel('Quantity in stock now').fill('10')
    await page.getByRole('button', { name: 'Save item' }).click()
    await page.waitForURL(/\/items\/[0-9a-f-]{36}$/)
    state.sofaId = idFromUrl(page, 'items')
    const sofa = await admin.get(`/api/v1/items/${state.sofaId}`)
    expect(sofa.json).toMatchObject({ sellingPrice: 24999, costPrice: 15000, currentStock: 10, categoryName: `Furniture ${tag}` })
    await expect(page.getByLabel('Item summary')).toContainText('₹24,999.00')

    // a service (no stock) through the API
    const delivery = await admin.post('/api/v1/items', { code: `SVC-${tag}`.toUpperCase(), name: deliveryName, unit: 'job', sellingPrice: 500, tracksStock: false, openingStock: 0 })
    expect(delivery.status).toBe(201)
    state.deliveryId = delivery.json.id
  })

  test('a customer who already owes ₹2,000 from the old khata book', async ({ page }) => {
    state.customerName = `Ramesh Kumar ${tag}`
    await uiLogin(page, adminUser(), adminPassword())
    await page.goto('/customers/new')
    await page.getByLabel('Name', { exact: true }).fill(state.customerName)
    await page.getByLabel('Phone', { exact: true }).fill('98765 43210')
    await page.getByLabel('Amount (₹)').fill('2000')
    await page.getByLabel('Note (optional)', { exact: true }).fill('Old khata book')
    await page.getByRole('button', { name: 'Save customer' }).click()
    await page.waitForURL(/\/customers\/[0-9a-f-]{36}$/)
    state.customerId = idFromUrl(page, 'customers')
    expect(await summaryText(page, 'Balance summary')).toContain('₹2,000.00 Due')
  })

  test('two invoices and a ₹20,000 UPI payment: 2,000 + 49,498 + 500 - 20,000 = ₹31,998.00 Due, stock 10 -> 8', async ({ page }) => {
    await uiLogin(page, adminUser(), adminPassword())
    await page.goto(`/customers/${state.customerId}`)

    // invoice 1: two sofas, ₹500 off  =>  2 x 24,999 - 500 = 49,498
    await page.getByRole('link', { name: '+ Add sale' }).click()
    await page.getByRole('combobox').fill(tag)
    await page.getByRole('option', { name: new RegExp(sofaName) }).click() // both test items carry the tag, so pick the sofa by name
    await page.getByLabel('Quantity').fill('2')
    await page.getByLabel('Discount (₹, optional)').fill('500')
    await page.getByRole('button', { name: 'Create invoice' }).click()
    await page.waitForURL(/\/customers\/[0-9a-f-]{36}$/)
    await expect(page.getByText(/Invoice INV-\d+ created for ₹49,498\.00\./)).toBeVisible()

    // invoice 2: the delivery service, ₹500
    await page.getByRole('link', { name: '+ Add sale' }).click()
    await page.getByRole('combobox').fill(tag)
    await page.getByRole('option', { name: new RegExp(deliveryName) }).click()
    await page.getByRole('button', { name: 'Create invoice' }).click()
    await page.waitForURL(/\/customers\/[0-9a-f-]{36}$/)
    await expect(page.getByText(/Invoice INV-\d+ created for ₹500\.00\./)).toBeVisible()

    // payment: ₹20,000 by UPI
    await page.getByRole('link', { name: '+ Record payment' }).click()
    await page.getByLabel('Payment mode').selectOption('Upi')
    await page.getByLabel('Amount received (₹)').fill('20000')
    await page.getByLabel('Reference or transaction ID (optional)').fill('UTR12345')
    await page.getByRole('button', { name: 'Save payment' }).click()
    await page.waitForURL(/\/customers\/[0-9a-f-]{36}$/)
    await expect(page.getByText(/Receipt RCPT-\d+: ₹20,000\.00 received\./)).toBeVisible()
    expect(await summaryText(page, 'Balance summary')).toContain('₹31,998.00 Due')

    const admin = apiClient(page.request, state.token)
    const sales = (await admin.get(`/api/v1/sales?customerId=${state.customerId}&page=1&pageSize=50`)).json.items
    const payments = (await admin.get(`/api/v1/payments?customerId=${state.customerId}&page=1&pageSize=50`)).json.items
    state.sale1 = sales.find((s: { grandTotal: number }) => s.grandTotal === 49498)
    state.sale2 = sales.find((s: { grandTotal: number }) => s.grandTotal === 500)
    state.payment = payments[0]
    expect(sales).toHaveLength(2)
    expect(payments).toHaveLength(1)
    expect(state.sale1!.invoiceNumber).toMatch(/^INV-\d{6,}$/)
    expect(state.payment!.receiptNumber).toMatch(/^RCPT-\d{6,}$/)
    expect((await admin.get(`/api/v1/items/${state.sofaId}`)).json.currentStock).toBe(8)
    expect((await admin.get(`/api/v1/items/${state.deliveryId}`)).json.currentStock ?? 0).toBe(0) // a service never has stock
  })

  test('the khata on screen equals the API, row by row, and the invoice and receipt pages show the right totals', async ({ page }) => {
    await uiLogin(page, adminUser(), adminPassword())
    const admin = apiClient(page.request, state.token)

    await page.goto(`/customers/${state.customerId}`)
    const ledger = page.getByRole('table', { name: 'Ledger entries with running balance' })
    await page.waitForFunction(() => document.querySelectorAll('table.ledger-table tbody tr').length === 4)
    const api = (await admin.get(`/api/v1/customers/${state.customerId}/ledger?page=1&pageSize=100`)).json
    const onScreen = (await ledger.locator('tbody tr td[data-label="Balance"]').allInnerTexts()).map(plain)
    const fromApi = api.entries.items.map((e: { balance: number }) => plain(`${rupees(e.balance)} ${e.balance > 0 ? 'Due' : e.balance < 0 ? 'Advance' : 'Settled'}`))
    expect(onScreen).toEqual(fromApi)
    expect(api.summary.balance).toBe(31998)
    // debit/credit sanity: debits = 2,000 + 49,498 + 500, credits = 20,000
    expect(api.entries.items.reduce((sum: number, e: { debit: number }) => sum + e.debit, 0)).toBe(51998)
    expect(api.entries.items.reduce((sum: number, e: { credit: number }) => sum + e.credit, 0)).toBe(20000)

    await page.goto(`/sales/${state.sale1!.id}`)
    await expect(page.getByRole('heading', { level: 1, name: `Invoice ${state.sale1!.invoiceNumber}` })).toBeVisible()
    const totals = await summaryText(page, 'Invoice totals')
    expect(totals).toContain('₹49,998.00') // sub-total
    expect(totals).toContain('₹500.00') // discount
    expect(totals).toContain('₹49,498.00') // total
    await expect(page.getByRole('button', { name: 'Print' })).toBeVisible()

    await page.goto(`/payments/${state.payment!.id}`)
    await expect(page.getByRole('heading', { level: 1, name: `Receipt ${state.payment!.receiptNumber}` })).toBeVisible()
    const receipt = await summaryText(page, 'Receipt summary')
    expect(receipt).toContain('₹20,000.00')
    expect(receipt).toContain('₹31,998.00')

    // the lists
    await page.locator('.main-nav').getByRole('link', { name: 'Invoices', exact: true }).click()
    await page.getByLabel('Search invoices').fill(state.sale1!.invoiceNumber)
    await page.waitForFunction(() => document.querySelectorAll('table tbody tr').length === 1)
    expect(squash(await page.locator('table tbody tr').first().innerText())).toContain('₹49,498.00')
  })

  test('cancel an invoice, reverse the payment, adjust, reverse the adjustment: nothing is deleted, balance ends at ₹2,500.00 Due', async ({ page }) => {
    await uiLogin(page, adminUser(), adminPassword())
    const admin = apiClient(page.request, state.token)
    const balance = async () => (await admin.get(`/api/v1/customers/${state.customerId}/ledger?page=1&pageSize=100`)).json.summary.balance as number

    // cancel invoice 1 (needs a reason of at least 5 characters)
    await page.goto(`/sales/${state.sale1!.id}`)
    await page.getByRole('button', { name: 'Cancel invoice' }).click()
    await page.getByRole('button', { name: 'Yes, cancel invoice' }).click()
    await expect(page.getByText(/Write a reason of at least 5 characters/)).toBeVisible()
    await page.getByLabel('Reason').fill('abc')
    await page.getByRole('button', { name: 'Yes, cancel invoice' }).click()
    await expect(page.getByText(/Write a reason of at least 5 characters/)).toBeVisible()
    await page.getByLabel('Reason').fill('Customer changed mind')
    await page.getByRole('button', { name: 'Yes, cancel invoice' }).click()
    await expect(page.getByText("This invoice was cancelled.")).toBeVisible()
    expect(await balance()).toBe(31998 - 49498) // -17,500 = advance
    expect((await admin.get(`/api/v1/items/${state.sofaId}`)).json.currentStock).toBe(10) // the two sofas are back
    expect((await admin.post(`/api/v1/sales/${state.sale1!.id}/cancel`, { reason: 'Second try' })).status).toBe(409)

    // reverse the payment
    await page.goto(`/payments/${state.payment!.id}`)
    await page.getByRole('button', { name: 'Reverse payment' }).click()
    await page.getByLabel('Reason').fill('Cheque bounced')
    await page.getByRole('button', { name: 'Yes, reverse payment' }).click()
    await expect(page.getByText('This payment was reversed.')).toBeVisible()
    expect(await balance()).toBe(2500) // -17,500 + 20,000
    expect((await admin.post(`/api/v1/payments/${state.payment!.id}/reverse`, { reason: 'Second try' })).status).toBe(409)

    // adjustment +300, then undo it
    await page.goto(`/customers/${state.customerId}`)
    await page.getByRole('link', { name: 'Add adjustment' }).click()
    await page.getByLabel('Amount (₹)').fill('0')
    await page.getByLabel('Reason').fill('Old bill correction')
    await page.getByRole('button', { name: 'Save adjustment' }).click()
    await expect(page.getByText(/Enter the amount above 0/)).toBeVisible()
    await page.getByLabel('Amount (₹)').fill('300')
    await page.getByRole('button', { name: 'Save adjustment' }).click()
    await page.waitForURL(/\/customers\/[0-9a-f-]{36}$/)
    await expect(page.getByText(/Adjustment .* added\. Balance now: ₹2,800\.00 due\./)).toBeVisible()

    const ledger = page.getByRole('table', { name: 'Ledger entries with running balance' })
    await page.waitForFunction(() => document.querySelectorAll('table.ledger-table tbody tr').length >= 7)
    await ledger.locator('tbody tr', { hasText: 'Old bill correction' }).first().getByRole('button', { name: 'Reverse this entry' }).click()
    await page.getByLabel('Reason').fill('Entered by mistake')
    await page.getByRole('button', { name: 'Yes, reverse entry' }).click()
    await expect(page.getByText(/reversed\. The khata now has a matching entry; nothing was deleted\./)).toBeVisible()
    expect(await balance()).toBe(2500)
    expect(await summaryText(page, 'Balance summary')).toContain('₹2,500.00 Due')

    // nothing was deleted: 4 original rows + invoice cancel + payment reversal + adjustment + its reversal = 8
    await page.waitForFunction(() => document.querySelectorAll('table.ledger-table tbody tr').length === 8)
    const entries = (await admin.get(`/api/v1/customers/${state.customerId}/ledger?page=1&pageSize=100`)).json.entries.items
    expect(entries).toHaveLength(8)
    expect(entries.filter((e: { reversesEntryId: string | null }) => e.reversesEntryId).length).toBeGreaterThanOrEqual(1)
    // the screen and the API agree on every running balance
    const onScreen = (await ledger.locator('tbody tr td[data-label="Balance"]').allInnerTexts()).map(plain)
    const fromApi = entries.map((e: { balance: number }) => plain(`${rupees(e.balance)} ${e.balance > 0 ? 'Due' : e.balance < 0 ? 'Advance' : 'Settled'}`))
    expect(onScreen).toEqual(fromApi)
  })

  test('the history cannot be rewritten: ledger entries have no edit or delete in the API', async ({ request }) => {
    const admin = apiClient(request, await adminToken(request))
    const entries = (await admin.get(`/api/v1/customers/${state.customerId}/ledger?page=1&pageSize=100`)).json.entries.items
    const entryId = entries[0].id
    for (const method of ['DELETE', 'PUT', 'PATCH']) {
      const result = await admin.call(method, `/api/v1/customers/${state.customerId}/ledger/${entryId}`, method === 'DELETE' ? undefined : { description: 'changed' })
      expect([404, 405], `${method} on a ledger entry`).toContain(result.status)
    }
    for (const method of ['DELETE', 'PUT', 'PATCH']) {
      const result = await admin.call(method, `/api/v1/sales/${state.sale1!.id}`, method === 'DELETE' ? undefined : { notes: 'changed' })
      expect([404, 405], `${method} on a sale`).toContain(result.status)
      const payment = await admin.call(method, `/api/v1/payments/${state.payment!.id}`, method === 'DELETE' ? undefined : { amount: 1 })
      expect([404, 405], `${method} on a payment`).toContain(payment.status)
    }
    // still exactly the same history afterwards
    const after = (await admin.get(`/api/v1/customers/${state.customerId}/ledger?page=1&pageSize=100`)).json.entries.items
    expect(after).toHaveLength(8)
  })

  test('reports on screen equal the API; CSV files download with the same numbers', async ({ page, request }) => {
    const admin = apiClient(request, await adminToken(request))
    // an advance-paying customer, to see both sides in "outstanding"
    const sunita = await createCustomer(admin, { name: `Sunita Devi ${tag}` })
    expect((await admin.post('/api/v1/payments', paymentBody(sunita.id, 500))).status).toBe(201)

    await uiLogin(page, adminUser(), adminPassword())
    await page.locator('.main-nav').getByRole('link', { name: 'Reports', exact: true }).click()
    await page.waitForURL('**/reports/outstanding')
    await page.getByRole('heading', { level: 2, name: 'Who owes (outstanding)' }).waitFor()

    // default view = customers who owe
    await page.getByRole('link', { name: state.customerName! }).waitFor()
    const due = (await admin.get('/api/v1/reports/outstanding?type=Due&page=1&pageSize=50')).json
    const dueSummary = await summaryText(page, 'Outstanding summary')
    expect(dueSummary).toContain(rupees(due.summary.totalDue))
    expect(dueSummary).toContain(rupees(due.summary.netBalance))
    expect(await page.getByRole('link', { name: `Sunita Devi ${tag}` }).count()).toBe(0) // advance customers are not "who owes"
    expect(plain(await page.locator('table tbody tr', { hasText: state.customerName! }).innerText())).toContain('₹2,500.00 Due')

    // "Both" shows the advance customer too
    await page.getByLabel('Show').selectOption('All')
    await page.getByRole('link', { name: `Sunita Devi ${tag}` }).waitFor()
    expect(plain(await page.locator('table tbody tr', { hasText: `Sunita Devi ${tag}` }).innerText())).toContain('₹500.00 Advance')
    const both = (await admin.get('/api/v1/reports/outstanding?type=All&page=1&pageSize=50')).json
    const bothSummary = await summaryText(page, 'Outstanding summary')
    for (const value of [both.summary.totalDue, both.summary.totalAdvance, both.summary.netBalance]) expect(bothSummary).toContain(rupees(value))

    const [csv1] = await Promise.all([page.waitForEvent('download'), page.getByRole('button', { name: /Download CSV/ }).click()])
    const csv1Path = test.info().outputPath(csv1.suggestedFilename())
    await csv1.saveAs(csv1Path)
    const bytes = fs.readFileSync(csv1Path)
    expect([bytes[0], bytes[1], bytes[2]]).toEqual([0xef, 0xbb, 0xbf]) // UTF-8 BOM so Excel shows ₹/names right
    const text = bytes.toString('utf8')
    expect(csv1.suggestedFilename()).toMatch(/^outstanding.*\.csv$/)
    expect(text.split(/\r?\n/).filter(Boolean).length).toBe(1 + both.summary.customerCount)
    expect(text).toContain(state.customerName!)
    expect(text).toContain('2500.00')
    expect(text).toContain('-500.00') // advance is negative in the file

    // sales report: only the live ₹500 invoice counts; the cancelled ₹49,498 one is listed separately
    await page.getByRole('link', { name: 'Sales report' }).click()
    await page.getByRole('heading', { level: 2, name: 'Sales report' }).waitFor()
    await page.getByText(/Invoices dated/).waitFor()
    const salesApi = (await admin.get('/api/v1/reports/sales')).json
    const salesSummary = await summaryText(page, 'Sales summary')
    expect(salesSummary).toContain(rupees(salesApi.summary.grandTotal))
    expect(salesApi.summary.cancelledInvoiceCount).toBeGreaterThanOrEqual(1)
    await expect(page.getByText(/Not counted above: \d+ cancelled invoices? worth ₹[\d,]+\.\d\d\./)).toBeVisible()
    const today = todayIst()
    await page.getByLabel('Invoice date from').fill(today)
    await page.getByLabel('Invoice date to').fill(today)
    await page.getByText(/Invoices dated/).waitFor()
    const [csv2] = await Promise.all([page.waitForEvent('download'), page.getByRole('button', { name: /Download CSV/ }).click()])
    expect(csv2.suggestedFilename()).toMatch(/^sales.*\.csv$/)
    const csv2Path = test.info().outputPath(csv2.suggestedFilename())
    await csv2.saveAs(csv2Path)
    expect(fs.readFileSync(csv2Path, 'utf8')).toContain(state.sale2!.invoiceNumber)

    // receipts report: the reversed ₹20,000 is shown separately and not counted
    await page.getByRole('link', { name: 'Receipts report' }).click()
    await page.getByRole('heading', { level: 2, name: 'Receipts report' }).waitFor()
    const receiptsApi = (await admin.get('/api/v1/reports/receipts')).json
    expect(receiptsApi.summary.reversedPaymentCount).toBeGreaterThanOrEqual(1)
    await expect(page.getByLabel('Receipts summary')).toContainText(rupees(receiptsApi.summary.totalReceived))
    await expect(page.getByText(/Not counted above: \d+ reversed payments?/)).toBeVisible()
    const [csv3] = await Promise.all([page.waitForEvent('download'), page.getByRole('button', { name: /Download CSV/ }).click()])
    expect(csv3.suggestedFilename()).toMatch(/^receipts.*\.csv$/)
  })

  test('every date in the data is the business date (India), not a shifted UTC date', async ({ request }) => {
    const admin = apiClient(request, await adminToken(request))
    const sale = (await admin.get(`/api/v1/sales/${state.sale2!.id}`)).json
    expect(sale.invoiceDate).toBe(todayIst())
  })
})
