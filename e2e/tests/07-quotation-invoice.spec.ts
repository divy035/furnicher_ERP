import { adminPassword, adminToken, adminUser, apiClient, choose, expect, idFromUrl, test, uiLogin, unique } from './support'

/**
 * Quotation -> invoice, through the real screens of the production server:
 * the quotation is typed in, then turned into an invoice for a NEW customer (filled in from the quotation),
 * billed as a no-stock "work" item. The invoice must carry the same lines and the same total, go into the khata,
 * leave stock alone, and lock the quotation until that invoice is cancelled.
 *
 * Hand-worked numbers (the server rounds Sq. Ft. to 2 places and each amount to whole rupees):
 *   Working Table 154 x 30 x 24 in, 1 nang:  154*30*24/1728 = 64.17 sq.ft x 850 = 54,544.50 -> 54,545
 *   Glass shutter 24 x 18 in, 4 nangs:       24*18/144*4    = 12.00 sq.ft x 300 = 3,600
 *   Grand total                                                                    58,145
 */
test.describe.serial('quotation -> invoice (Admin, through the screens)', () => {
  const tag = unique()
  const party = `Eureka Lab ${tag}`
  const phone = `9${Math.floor(Math.random() * 1e9).toString().padStart(9, '0')}`
  const workName = `Furniture work ${tag}`
  const state: { quotationId?: string; quotationNumber?: string; saleId?: string; customerId?: string; workId?: string } = {}

  test('a quotation typed in on the screen: ₹58,145.00', async ({ page, request }) => {
    const admin = apiClient(request, await adminToken(request))
    const work = await admin.post('/api/v1/items', { code: `WORK-${tag}`.toUpperCase(), name: workName, unit: 'job', sellingPrice: 1, tracksStock: false, openingStock: 0 })
    expect(work.status).toBe(201)
    state.workId = work.json.id

    await uiLogin(page, adminUser(), adminPassword())
    await page.locator('.main-nav').getByRole('link', { name: 'Quotations', exact: true }).click()
    await page.getByRole('heading', { level: 1, name: 'Quotations' }).waitFor()
    await page.getByRole('link', { name: /\+ New/ }).first().click()

    await page.getByLabel('To (party name)').fill(party)
    await page.getByLabel('Party mobile (optional)').fill(phone)
    await page.getByLabel('Item description, item 1').fill('Working Table')
    await page.getByLabel('Length, item 1').fill('154')
    await page.getByLabel('Width, item 1').fill('30')
    await page.getByLabel('Depth, item 1').fill('24')
    await page.getByLabel('Nangs, item 1').fill('1')
    await page.getByLabel('Rate, item 1').fill('850')
    await page.getByRole('button', { name: '+ Add item' }).click()
    await page.getByLabel('Item description, item 2').fill('Glass shutter')
    await page.getByLabel('Length, item 2').fill('24')
    await page.getByLabel('Width, item 2').fill('18')
    await page.getByLabel('Nangs, item 2').fill('4')
    await page.getByLabel('Rate, item 2').fill('300')
    await page.getByRole('button', { name: 'Save quotation' }).click()

    await page.waitForURL(/\/quotations\/[0-9a-f-]{36}$/)
    state.quotationId = idFromUrl(page, 'quotations')
    await expect(page.getByText(/Quotation QT-\d+ saved\. Grand total ₹58,145\./)).toBeVisible() // quotations use whole rupees
    const quotation = (await admin.get(`/api/v1/quotations/${state.quotationId}`)).json
    expect(quotation.grandTotal).toBe(58145)
    expect(quotation.invoice).toBeNull()
    state.quotationNumber = quotation.quotationNumber
  })

  test('make invoice: a new customer from the quotation, same lines, same total, into the khata, no stock moved', async ({ page, request }) => {
    const admin = apiClient(request, await adminToken(request))
    await uiLogin(page, adminUser(), adminPassword())
    await page.goto(`/quotations/${state.quotationId}`)
    await page.getByRole('link', { name: /Make invoice/ }).click()
    await page.waitForURL(/\/quotations\/[0-9a-f-]{36}\/invoice$/)

    // nobody has this phone yet: the screen offers to add the party as a new customer, filled in from the quotation
    await page.getByRole('link', { name: new RegExp(`Add ${party} as a new customer`) }).click()
    await page.waitForURL(/\/customers\/new\?/)
    await expect(page.getByLabel('Name', { exact: true })).toHaveValue(party)
    await expect(page.getByLabel('Phone', { exact: true })).toHaveValue(phone)
    await page.getByRole('button', { name: 'Save customer' }).click()

    // back on the invoice screen with that customer already chosen
    await page.waitForURL(/\/quotations\/[0-9a-f-]{36}\/invoice\?customerId=/)
    state.customerId = new URL(page.url()).searchParams.get('customerId') ?? undefined
    await expect(page.getByText(new RegExp(`Invoice for ${party}`))).toBeVisible()
    await choose(page, 'Work item', new RegExp(workName))
    const preview = page.getByRole('table', { name: 'The invoice will have these lines' })
    await expect(preview).toContainText('Working Table — 154×30×24 in, 1 nang, 64.17 sq.ft @ ₹850.00')
    await expect(preview).toContainText('₹58,145.00')
    await page.getByRole('button', { name: 'Make invoice' }).click()

    await page.waitForURL(/\/sales\/[0-9a-f-]{36}$/)
    state.saleId = idFromUrl(page, 'sales')
    await expect(page.getByText(new RegExp(`Invoice INV-\\d+ made from quotation ${state.quotationNumber} for ₹58,145\\.00\\.`))).toBeVisible()
    await expect(page.getByRole('link', { name: state.quotationNumber! })).toBeVisible()

    const sale = (await admin.get(`/api/v1/sales/${state.saleId}`)).json
    expect(sale.grandTotal).toBe(58145)
    expect(sale.quotation).toMatchObject({ id: state.quotationId, quotationNumber: state.quotationNumber })
    expect(sale.lines).toHaveLength(2)
    expect(sale.lines.map((l: { lineTotal: number }) => l.lineTotal)).toEqual([54545, 3600])
    const ledger = (await admin.get(`/api/v1/customers/${state.customerId}/ledger?page=1&pageSize=50`)).json
    expect(ledger.summary.balance).toBe(58145)
    expect((await admin.get(`/api/v1/items/${state.workId}`)).json.currentStock ?? 0).toBe(0) // a work item keeps no stock
  })

  test('an invoiced quotation is locked: no edit, no second invoice; cancelling the invoice frees it', async ({ page, request }) => {
    const admin = apiClient(request, await adminToken(request))
    const quotation = (await admin.get(`/api/v1/quotations/${state.quotationId}`)).json
    expect(quotation.invoice).toMatchObject({ id: state.saleId })

    // the screens: the quotation says where it went, and its edit page refuses
    await uiLogin(page, adminUser(), adminPassword())
    await page.goto(`/quotations/${state.quotationId}`)
    await expect(page.getByText(/Invoiced as INV-\d+/)).toBeVisible()
    await expect(page.getByRole('link', { name: /Make invoice/ })).toHaveCount(0)
    await page.goto(`/quotations/${state.quotationId}/edit`)
    await expect(page.getByText(/An invoiced quotation cannot be changed/)).toBeVisible()

    // the API: a second invoice and an edit are both refused with a clear code
    const body = { customerId: state.customerId, itemId: state.workId }
    const second = await admin.post(`/api/v1/quotations/${state.quotationId}/invoice`, body)
    expect(second.status).toBe(409)
    expect(second.json.code).toBe('already_invoiced')
    type Line = { description: string; lengthInch: number; widthInch: number; depthInch: number | null; nangs: number; rate: number }
    const edit = await admin.put(`/api/v1/quotations/${state.quotationId}`, {
      quotationDate: quotation.quotationDate,
      toName: 'Changed',
      toPhone: quotation.toPhone,
      lines: quotation.lines.map((l: Line) => ({ description: l.description, lengthInch: l.lengthInch, widthInch: l.widthInch, depthInch: l.depthInch, nangs: l.nangs, rate: l.rate })),
    })
    expect(edit.status).toBe(409)
    expect(edit.json.code).toBe('already_invoiced')

    // cancel the invoice -> the khata goes back to zero and the quotation may be invoiced again
    expect((await admin.post(`/api/v1/sales/${state.saleId}/cancel`, { reason: 'Party changed the order' })).status).toBe(200)
    expect((await admin.get(`/api/v1/customers/${state.customerId}/ledger?page=1&pageSize=50`)).json.summary.balance).toBe(0)
    expect((await admin.get(`/api/v1/quotations/${state.quotationId}`)).json.invoice).toBeNull()
    const again = await admin.post(`/api/v1/quotations/${state.quotationId}/invoice`, body)
    expect(again.status).toBe(201)
    expect(again.json.grandTotal).toBe(58145)
  })
})
