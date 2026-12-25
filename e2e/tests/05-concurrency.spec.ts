import { randomUUID } from 'node:crypto'
import { adminToken, apiClient, createCustomer, createItem, expect, paymentBody, saleBody, test, unique } from './support'

/**
 * Many people using the shop at the same moment, on the REAL server (real threads, real SQL Server).
 * Invoice and receipt numbers must never repeat and never skip, stock must never go below zero,
 * and the khata must always equal the sum of what really happened.
 */
const number = (value: string) => Number(value.split('-')[1])
const sorted = (values: number[]) => [...values].sort((a, b) => a - b)

test.describe('concurrency on the real server', () => {
  test('25 invoices created at the same moment get 25 different, gap-free numbers; stock and khata add up', async ({ request }) => {
    const admin = apiClient(request, await adminToken(request))
    const customer = await createCustomer(admin)
    const item = await createItem(admin, { stock: 100, price: 200 })

    const results = await Promise.all(Array.from({ length: 25 }, () => admin.post('/api/v1/sales', saleBody(customer.id, item.id, 1))))

    expect(results.map((r) => r.status)).toEqual(Array(25).fill(201))
    const numbers = sorted(results.map((r) => number(r.json.invoiceNumber)))
    expect(new Set(numbers).size).toBe(25) // all different
    expect(numbers[24] - numbers[0]).toBe(24) // and no number skipped: one continuous series
    expect((await admin.get(`/api/v1/items/${item.id}`)).json.currentStock).toBe(75)
    const ledger = (await admin.get(`/api/v1/customers/${customer.id}/ledger?page=1&pageSize=100`)).json
    expect(ledger.entries.items).toHaveLength(25)
    expect(ledger.summary.balance).toBe(25 * 200)
  })

  test('25 receipts recorded at the same moment get 25 different, gap-free numbers and the balance is exact', async ({ request }) => {
    const admin = apiClient(request, await adminToken(request))
    const customer = await createCustomer(admin, { openingBalance: { amount: 1000, type: 'Due' } })

    const results = await Promise.all(Array.from({ length: 25 }, () => admin.post('/api/v1/payments', paymentBody(customer.id, 10))))

    expect(results.map((r) => r.status)).toEqual(Array(25).fill(201))
    const numbers = sorted(results.map((r) => number(r.json.receiptNumber)))
    expect(new Set(numbers).size).toBe(25)
    expect(numbers[24] - numbers[0]).toBe(24)
    const ledger = (await admin.get(`/api/v1/customers/${customer.id}/ledger?page=1&pageSize=100`)).json
    expect(ledger.summary.balance).toBe(1000 - 25 * 10)
    expect(ledger.entries.items).toHaveLength(26)
  })

  test('invoices and receipts racing on the SAME customer: every entry is saved and the running balance is consistent', async ({ request }) => {
    const admin = apiClient(request, await adminToken(request))
    const customer = await createCustomer(admin)
    const item = await createItem(admin, { stock: 100, price: 300 })

    const jobs = [
      ...Array.from({ length: 10 }, () => admin.post('/api/v1/sales', saleBody(customer.id, item.id, 1))),
      ...Array.from({ length: 10 }, () => admin.post('/api/v1/payments', paymentBody(customer.id, 100))),
    ]
    const results = await Promise.all(jobs)
    expect(results.every((r) => r.status === 201)).toBe(true)

    const ledger = (await admin.get(`/api/v1/customers/${customer.id}/ledger?page=1&pageSize=100`)).json
    expect(ledger.entries.items).toHaveLength(20)
    expect(ledger.summary.balance).toBe(10 * 300 - 10 * 100)
    // each row's running balance = the previous row's balance + its debit - its credit
    let running = 0
    for (const entry of ledger.entries.items as Array<{ debit: number; credit: number; balance: number }>) {
      running += entry.debit - entry.credit
      expect(entry.balance).toBeCloseTo(running, 2)
    }
    // entry numbers are unique and ordered
    const entryNumbers = (ledger.entries.items as Array<{ entryNumber: number }>).map((e) => e.entryNumber)
    expect(new Set(entryNumbers).size).toBe(20)
  })

  test('10 identical requests (same clientRequestId) sent at once create exactly ONE invoice', async ({ request }) => {
    const admin = apiClient(request, await adminToken(request))
    const customer = await createCustomer(admin)
    const item = await createItem(admin, { stock: 10, price: 500 })
    const body = saleBody(customer.id, item.id, 1)

    const results = await Promise.all(Array.from({ length: 10 }, () => admin.post('/api/v1/sales', body)))

    const created = results.filter((r) => r.status === 201)
    const repeated = results.filter((r) => r.status === 200)
    expect(created).toHaveLength(1)
    expect(repeated).toHaveLength(9)
    expect(new Set(results.map((r) => r.json.id)).size).toBe(1)
    expect((await admin.get(`/api/v1/items/${item.id}`)).json.currentStock).toBe(9)
    const ledger = (await admin.get(`/api/v1/customers/${customer.id}/ledger?page=1&pageSize=50`)).json
    expect(ledger.entries.items).toHaveLength(1)
  })

  test('10 identical payment requests sent at once record exactly ONE receipt', async ({ request }) => {
    const admin = apiClient(request, await adminToken(request))
    const customer = await createCustomer(admin)
    const body = paymentBody(customer.id, 75)

    const results = await Promise.all(Array.from({ length: 10 }, () => admin.post('/api/v1/payments', body)))

    expect(results.filter((r) => r.status === 201)).toHaveLength(1)
    expect(results.filter((r) => r.status === 200)).toHaveLength(9)
    expect(new Set(results.map((r) => r.json.receiptNumber)).size).toBe(1)
    expect((await admin.get(`/api/v1/customers/${customer.id}/ledger?page=1&pageSize=50`)).json.summary.balance).toBe(-75)
  })

  test('selling the last pieces: 12 buyers want 1 each of 5 in stock -> exactly 5 succeed, stock ends at 0, never negative', async ({ request }) => {
    const admin = apiClient(request, await adminToken(request))
    const item = await createItem(admin, { stock: 5, price: 100, name: 'Last pieces ' + unique() })
    const customers = await Promise.all(Array.from({ length: 12 }, () => createCustomer(admin)))

    const results = await Promise.all(customers.map((c) => admin.post('/api/v1/sales', saleBody(c.id, item.id, 1))))

    expect(results.filter((r) => r.status === 201)).toHaveLength(5)
    expect(results.filter((r) => r.status === 400)).toHaveLength(7) // "not enough stock"
    expect((await admin.get(`/api/v1/items/${item.id}`)).json.currentStock).toBe(0)
    // the refused buyers owe nothing and have no invoice
    for (let i = 0; i < customers.length; i++) {
      const balance = (await admin.get(`/api/v1/customers/${customers[i].id}/ledger?page=1&pageSize=5`)).json.summary.balance
      expect(balance).toBe(results[i].status === 201 ? 100 : 0)
    }
  })

  test('two cancellations of the same invoice at once: one wins (200), one is refused (409); stock returns once', async ({ request }) => {
    const admin = apiClient(request, await adminToken(request))
    const customer = await createCustomer(admin)
    const item = await createItem(admin, { stock: 10, price: 100 })
    const sale = (await admin.post('/api/v1/sales', saleBody(customer.id, item.id, 3))).json

    const results = await Promise.all([
      admin.post(`/api/v1/sales/${sale.id}/cancel`, { reason: 'First clerk' }),
      admin.post(`/api/v1/sales/${sale.id}/cancel`, { reason: 'Second clerk' }),
    ])

    expect(results.map((r) => r.status).sort()).toEqual([200, 409])
    expect((await admin.get(`/api/v1/items/${item.id}`)).json.currentStock).toBe(10) // 3 came back once, not twice
    expect((await admin.get(`/api/v1/customers/${customer.id}/ledger?page=1&pageSize=20`)).json.summary.balance).toBe(0)
  })

  test('two reversals of the same payment at once: one wins, one is refused; the balance moves once', async ({ request }) => {
    const admin = apiClient(request, await adminToken(request))
    const customer = await createCustomer(admin)
    const payment = (await admin.post('/api/v1/payments', paymentBody(customer.id, 400))).json

    const results = await Promise.all([
      admin.post(`/api/v1/payments/${payment.id}/reverse`, { reason: 'Bounced (clerk 1)' }),
      admin.post(`/api/v1/payments/${payment.id}/reverse`, { reason: 'Bounced (clerk 2)' }),
    ])

    expect(results.map((r) => r.status).sort()).toEqual([200, 409])
    expect((await admin.get(`/api/v1/customers/${customer.id}/ledger?page=1&pageSize=20`)).json.summary.balance).toBe(0)
  })

  test('two clerks changing the same item at once: one save wins, the other gets 409', async ({ request }) => {
    const admin = apiClient(request, await adminToken(request))
    const item = await createItem(admin, { stock: 1 })
    const current = (await admin.get(`/api/v1/items/${item.id}`)).json
    const edit = (name: string) => admin.put(`/api/v1/items/${item.id}`, {
      name, categoryId: current.categoryId, description: null, unit: 'pcs', sellingPrice: 111, costPrice: 50, rowVersion: current.rowVersion,
    })

    const results = await Promise.all([edit('Clerk A ' + randomUUID().slice(0, 4)), edit('Clerk B ' + randomUUID().slice(0, 4))])

    expect(results.map((r) => r.status).sort()).toEqual([200, 409])
  })
})
