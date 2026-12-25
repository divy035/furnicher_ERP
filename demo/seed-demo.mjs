// Fills the DEMO database (FurnitureBusiness_Demo) through the real API, exactly the way the web app does.
// Started by run-demo.ps1; you do not need to run it yourself.
//
// Needs these environment variables (run-demo.ps1 sets them):
//   DEMO_BASE      e.g. https://localhost:7443
//   DEMO_USER      the demo administrator's user name
//   DEMO_PASSWORD  the demo administrator's password
//
// What it creates: 6 items (one is a service), 5 customers, 6 invoices, 5 receipts, one cancelled invoice and
// one reversed payment, so every screen has something to show: Due, Advance and Settled balances included.
import { randomUUID } from 'node:crypto'

const base = process.env.DEMO_BASE
const user = process.env.DEMO_USER
const pass = process.env.DEMO_PASSWORD
if (!base || !user || !pass) {
  console.error('DEMO_BASE, DEMO_USER and DEMO_PASSWORD must be set (run-demo.ps1 does this).')
  process.exit(1)
}
const today = new Date().toLocaleDateString('en-CA', { timeZone: 'Asia/Kolkata' }) // the business date (India)

let token
async function call(method, path, body) {
  const response = await fetch(base + path, {
    method,
    headers: { 'Content-Type': 'application/json', ...(token ? { Authorization: `Bearer ${token}` } : {}) },
    body: body === undefined ? undefined : JSON.stringify(body),
  })
  const text = await response.text()
  let json
  try {
    json = text ? JSON.parse(text) : undefined
  } catch {
    json = undefined
  }
  if (!response.ok) {
    console.error(`FAILED ${method} ${path} -> ${response.status}: ${text.slice(0, 300)}`)
    process.exit(1)
  }
  return json
}

token = (await call('POST', '/api/v1/auth/login', { tenantCode: 'main', userName: user, password: pass })).accessToken

// ---- items -------------------------------------------------------------------------------------------
const item = (code, name, price, cost, stock, tracksStock = true) =>
  call('POST', '/api/v1/items', {
    code,
    name,
    unit: 'pcs',
    sellingPrice: price,
    costPrice: cost,
    tracksStock,
    ...(tracksStock ? { openingStock: stock } : {}),
  })
const sofa = await item('SOFA-3S', '3-Seater Sofa (Fabric)', 28500, 19000, 12)
const table = await item('DT-6', 'Dining Table 6-Seater (Sheesham)', 32000, 22000, 6)
const bed = await item('BED-K', 'King Size Bed (Teak)', 41500, 29000, 5)
const wardrobe = await item('WARD-3', 'Wardrobe 3-Door', 24500, 16500, 8)
const chair = await item('CHAIR-O', 'Office Chair (Ergonomic)', 6800, 4200, 25)
const delivery = await item('SVC-DEL', 'Delivery & Fitting', 500, 0, 0, false)

// ---- customers ---------------------------------------------------------------------------------------
const customer = (name, phone, openingBalance) =>
  call('POST', '/api/v1/customers', {
    name,
    phone,
    allowDuplicatePhone: false,
    openingBalance: openingBalance ? { ...openingBalance, asOfDate: today } : undefined,
  })
const ramesh = await customer('Ramesh Patel', '9824012345', { amount: 5000, type: 'Due' }) // old khata book balance
const sunita = await customer('Sunita Sharma', '9898123456')
const mehta = await customer('Mehta Interiors', '9925011223')
const anil = await customer('Anil Kumar', '9712345678')
const kavita = await customer('Kavita Joshi', '9427001122')

// ---- invoices and receipts (each has its own clientRequestId, so a retry can never post twice) ----------
const sale = (customerId, lines) =>
  call('POST', '/api/v1/sales', {
    customerId,
    clientRequestId: randomUUID(),
    lines: lines.map(([line, quantity, discountAmount = 0]) => ({ itemId: line.id, quantity, discountAmount })),
  })
const pay = (customerId, amount, mode, extra = {}) =>
  call('POST', '/api/v1/payments', {
    customerId,
    amount,
    mode,
    paymentDate: today,
    clientRequestId: randomUUID(),
    ...extra,
  })

await sale(ramesh.id, [[sofa, 1], [delivery, 1]]) //            29,000   (+ 5,000 old balance)
await pay(ramesh.id, 20000, 'Upi', { referenceNumber: 'UPI-demo-4821' }) //  -> Due 14,000

await sale(sunita.id, [[table, 1, 1500], [chair, 6]]) //        30,500 + 40,800 = 71,300
await pay(sunita.id, 30000, 'Cash')
const bounced = await pay(sunita.id, 5000, 'Cheque', { referenceNumber: 'CHQ 000417' }) // reversed below

await sale(mehta.id, [[wardrobe, 2], [chair, 4]]) //            49,000 + 27,200 = 76,200
await pay(mehta.id, 76200, 'BankTransfer', { referenceNumber: 'NEFT-demo-9034' }) //  -> Settled

await sale(anil.id, [[bed, 1]]) //                              41,500, nothing paid yet -> Due
const wrong = await sale(anil.id, [[wardrobe, 1]]) //           entered by mistake, cancelled below

await sale(kavita.id, [[chair, 2]]) //                          13,600
await pay(kavita.id, 20000, 'Cash') //                          pays 6,400 more than due -> Advance

// Cancel and reverse never delete anything: the khata shows the original line and the reversal line.
await call('POST', `/api/v1/sales/${wrong.id}/cancel`, { reason: 'Customer changed the order' })
await call('POST', `/api/v1/payments/${bounced.id}/reverse`, { reason: 'Cheque bounced at the bank' })

const total = async (path) => (await call('GET', path)).totalCount
console.log(
  JSON.stringify({
    customers: await total('/api/v1/customers?status=All&page=1&pageSize=1'),
    items: await total('/api/v1/items?status=All&page=1&pageSize=1'),
    invoices: await total('/api/v1/sales?page=1&pageSize=1'),
    receipts: await total('/api/v1/payments?page=1&pageSize=1'),
    outstanding: (await call('GET', '/api/v1/reports/outstanding?type=All&page=1&pageSize=1')).summary,
  }),
)
