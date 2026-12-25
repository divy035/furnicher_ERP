// Prints what the business can see through the API: how many customers/items/invoices/receipts exist, and the totals of
// the three reports. run-e2e.ps1 runs this before a backup and again against the restored copy: identical text = identical data.
// Usage (settings come from the environment): E2E_BASE_URL, E2E_ADMIN_USER, E2E_ADMIN_PASSWORD
process.env.NODE_TLS_REJECT_UNAUTHORIZED = '0' // the throw-away test certificate is self-signed

const base = process.env.E2E_BASE_URL
const userName = process.env.E2E_ADMIN_USER
const password = process.env.E2E_ADMIN_PASSWORD
if (!base || !userName || !password) {
  console.error('E2E_BASE_URL, E2E_ADMIN_USER and E2E_ADMIN_PASSWORD must be set.')
  process.exit(2)
}

const login = await fetch(`${base}/api/v1/auth/login`, {
  method: 'POST',
  headers: { 'Content-Type': 'application/json' },
  // create-admin puts the first admin in business code "main" (the default), see run-e2e.ps1.
  body: JSON.stringify({ tenantCode: process.env.E2E_TENANT_CODE || 'main', userName, password }),
})
if (!login.ok) {
  console.error(`Login failed: HTTP ${login.status}`)
  process.exit(1)
}
const { accessToken } = await login.json()

async function get(path) {
  const response = await fetch(base + path, { headers: { Authorization: `Bearer ${accessToken}` } })
  if (!response.ok) {
    console.error(`GET ${path} -> HTTP ${response.status}`)
    process.exit(1)
  }
  return response.json()
}

const total = async (path) => (await get(path)).totalCount
const snapshot = {
  customers: await total('/api/v1/customers?status=All&page=1&pageSize=1'),
  items: await total('/api/v1/items?status=All&page=1&pageSize=1'),
  sales: await total('/api/v1/sales?page=1&pageSize=1'),
  payments: await total('/api/v1/payments?page=1&pageSize=1'),
  outstanding: (await get('/api/v1/reports/outstanding?type=All&page=1&pageSize=1')).summary,
  salesReport: (await get('/api/v1/reports/sales')).summary,
  receiptsReport: (await get('/api/v1/reports/receipts')).summary,
}
console.log(JSON.stringify(snapshot))
