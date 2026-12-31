import { randomUUID } from 'node:crypto'
import { expect, test as base, type APIRequestContext, type Page, type PlaywrightWorkerArgs } from '@playwright/test'

// ---------------------------------------------------------------------------------------------
// Settings that run-e2e.ps1 passes in. Nothing here is a real password: the admin is created fresh
// in the throw-away database for every run.
// ---------------------------------------------------------------------------------------------
function required(name: string): string {
  const value = process.env[name]
  if (!value) {
    throw new Error(`${name} is not set. Start the suite with run-e2e.ps1 - it prepares the server and the database.`)
  }
  return value
}

export const adminUser = () => required('E2E_ADMIN_USER')
export const adminPassword = () => required('E2E_ADMIN_PASSWORD')
export const httpsOrigin = () => process.env.E2E_BASE_URL ?? 'https://localhost:7443'
export const httpOrigin = () => required('E2E_HTTP_URL')

// ---------------------------------------------------------------------------------------------
// Small text helpers
// ---------------------------------------------------------------------------------------------
export const rupees = (n: number) =>
  '₹' + Math.abs(n).toLocaleString('en-IN', { minimumFractionDigits: 2, maximumFractionDigits: 2 })
export const squash = (s: string) => s.replace(/\s+/g, ' ').trim()
/** Balance words are shown in capitals by CSS, so innerText says DUE; the page text itself is "Due". */
export const plain = (s: string) =>
  squash(s).replace(/\b(DUE|ADVANCE|SETTLED)\b/g, (w) => w[0] + w.slice(1).toLowerCase())
/** Today's date in India (the business date), as yyyy-MM-dd. */
export const todayIst = () => new Date().toLocaleDateString('en-CA', { timeZone: 'Asia/Kolkata' })
/** A short random suffix so every run/test creates its own, never-colliding names. */
export const unique = () => randomUUID().replace(/-/g, '').slice(0, 8)

// ---------------------------------------------------------------------------------------------
// Talking to the API directly (the same calls the web app makes)
// ---------------------------------------------------------------------------------------------
export interface ApiResult {
  status: number
  // eslint-disable-next-line @typescript-eslint/no-explicit-any
  json: any
  text: string
  headers: Record<string, string>
}

export function apiClient(request: APIRequestContext, token?: string) {
  async function call(method: string, path: string, data?: unknown, headers: Record<string, string> = {}): Promise<ApiResult> {
    const response = await request.fetch(path, {
      method,
      data,
      headers: { ...(token ? { Authorization: `Bearer ${token}` } : {}), ...headers },
    })
    const text = await response.text()
    let json: unknown
    try {
      json = text ? JSON.parse(text) : undefined
    } catch {
      json = undefined
    }
    return { status: response.status(), json, text, headers: response.headers() }
  }
  return {
    call,
    get: (path: string) => call('GET', path),
    post: (path: string, data?: unknown, headers?: Record<string, string>) => call('POST', path, data ?? {}, headers),
    put: (path: string, data?: unknown) => call('PUT', path, data),
  }
}

/** A brand-new API client with its own (empty) cookie jar, talking to the test server. */
export function newApiContext(playwright: PlaywrightWorkerArgs['playwright'], extra: Parameters<PlaywrightWorkerArgs['playwright']['request']['newContext']>[0] = {}) {
  return playwright.request.newContext({ baseURL: httpsOrigin(), ignoreHTTPSErrors: true, ...extra })
}

/** Business code of the business that `create-admin` makes by default (see run-e2e.ps1). */
export const BUSINESS = 'main'

export async function apiLogin(request: APIRequestContext, userName: string, password: string): Promise<string> {
  const result = await apiClient(request).post('/api/v1/auth/login', { tenantCode: BUSINESS, userName, password })
  expect(result.status, `login of ${userName}`).toBe(200)
  return result.json.accessToken as string
}

let cachedAdminToken: { token: string; at: number } | undefined
/** One admin login is reused for ten minutes (access tokens last fifteen). */
export async function adminToken(request: APIRequestContext): Promise<string> {
  if (cachedAdminToken && Date.now() - cachedAdminToken.at < 10 * 60_000) {
    return cachedAdminToken.token
  }
  const token = await apiLogin(request, adminUser(), adminPassword())
  cachedAdminToken = { token, at: Date.now() }
  return token
}

export interface TestUser {
  id: string
  userName: string
  password: string
  role: 'Admin' | 'Staff'
}

/** Creates a user the way an Admin does (through the API) and returns its login. */
export async function createUser(request: APIRequestContext, role: 'Admin' | 'Staff' = 'Staff'): Promise<TestUser> {
  const admin = apiClient(request, await adminToken(request))
  const userName = `e2e${role.toLowerCase()}${unique()}`
  const password = `Aa1-${randomUUID().replace(/-/g, '').slice(0, 14)}`
  const result = await admin.post('/api/v1/users', { userName, fullName: `E2E ${role}`, password, role })
  expect(result.status, `create ${role} ${userName}: ${result.text}`).toBe(201)
  return { id: result.json.id as string, userName, password, role }
}

export async function createCustomer(
  api: ReturnType<typeof apiClient>,
  fields: { name?: string; phone?: string; openingBalance?: { amount: number; type: 'Due' | 'Advance' } } = {},
) {
  const suffix = unique()
  const result = await api.post('/api/v1/customers', {
    name: fields.name ?? `E2E Customer ${suffix}`,
    phone: fields.phone ?? `9${Math.floor(Math.random() * 1e9).toString().padStart(9, '0')}`,
    allowDuplicatePhone: true,
    openingBalance: fields.openingBalance
      ? { amount: fields.openingBalance.amount, type: fields.openingBalance.type, asOfDate: todayIst() }
      : undefined,
  })
  expect(result.status, `create customer: ${result.text}`).toBe(201)
  return result.json as { id: string; name: string; code: string; rowVersion: string }
}

export async function createItem(
  api: ReturnType<typeof apiClient>,
  fields: { name?: string; price?: number; cost?: number; stock?: number; tracksStock?: boolean } = {},
) {
  const suffix = unique().toUpperCase()
  const result = await api.post('/api/v1/items', {
    code: `E2E-${suffix}`,
    name: fields.name ?? `E2E Item ${suffix}`,
    unit: 'pcs',
    sellingPrice: fields.price ?? 1000,
    costPrice: fields.cost ?? 600,
    tracksStock: fields.tracksStock ?? true,
    openingStock: fields.stock ?? 100,
  })
  expect(result.status, `create item: ${result.text}`).toBe(201)
  return result.json as { id: string; code: string; name: string; rowVersion: string }
}

export const saleBody = (customerId: string, itemId: string, quantity = 1, extra: Record<string, unknown> = {}) => ({
  customerId,
  lines: [{ itemId, quantity, discountAmount: 0 }],
  clientRequestId: randomUUID(),
  ...extra,
})

export const paymentBody = (customerId: string, amount: number, extra: Record<string, unknown> = {}) => ({
  customerId,
  amount,
  mode: 'Cash',
  paymentDate: todayIst(),
  clientRequestId: randomUUID(),
  ...extra,
})

// ---------------------------------------------------------------------------------------------
// Browser helpers
// ---------------------------------------------------------------------------------------------
export async function uiLogin(page: Page, userName: string, password: string) {
  await page.goto('/login')
  await page.getByLabel('Business code').fill(BUSINESS)
  await page.getByLabel('User name').fill(userName)
  await page.getByLabel('Password').fill(password)
  await page.getByRole('button', { name: 'Log in' }).click()
  // A business user lands on the Dashboard (the Super Admin would land on /platform).
  await page.waitForURL('**/dashboard')
  await page.getByRole('heading', { level: 1, name: 'Dashboard' }).waitFor()
}

/**
 * Picks a choice in one of the app's dropdowns. They are not <select> elements (selectOption does not work):
 * a button with role "combobox" named by its label opens a list with a filter box and role "option" rows.
 */
export async function choose(page: Page, label: string, option: string | RegExp) {
  const box = dropdown(page, label)
  await box.click()
  const list = page.getByRole('listbox')
  await list.getByRole('option', { name: option, exact: typeof option === 'string' }).click()
  await expect(list).toHaveCount(0) // the list closes after a choice
  await expect(box).toContainText(option)
}

/** The dropdown button named by its label. A required field's label ends in a CSS "*", which browsers count in the name. */
export function dropdown(page: Page, label: string) {
  const escaped = label.replace(/[.*+?^${}()|[\]\\]/g, '\\$&')
  return page.getByRole('combobox', { name: new RegExp(`^${escaped}( \\*)?$`) })
}

/** The item picker of the invoice form: type, then click the matching suggestion. */
export async function pickItem(page: Page, typed: string, option: string | RegExp) {
  await page.getByPlaceholder('Type an item code or name').fill(typed)
  await page.getByRole('option', { name: option }).first().click()
}

export function idFromUrl(page: Page, what: string): string | undefined {
  return new RegExp(`/${what}/([0-9a-f-]{36})`).exec(page.url())?.[1]
}

export const summaryText = async (page: Page, name: string) => plain(await page.getByLabel(name).innerText())

/** Collects browser console errors, uncaught page errors and Content-Security-Policy violations. */
export function watchProblems(page: Page, problems: string[]) {
  page.on('console', (message) => {
    // "Failed to load resource: 401" lines are the browser's own log of expected API refusals.
    if (message.type() === 'error' && !message.text().startsWith('Failed to load resource')) {
      problems.push(message.text())
    }
  })
  page.on('pageerror', (error) => problems.push('PAGEERROR ' + error.message))
}

/**
 * Same as Playwright's own "test", except that the browser "page" it hands out is watched: the test fails if
 * that page printed a console error, threw an uncaught error or broke the Content-Security-Policy.
 * (Tests that only talk to the API never open a browser page.)
 */
export const test = base.extend({
  page: async ({ page }, use) => {
    const problems: string[] = []
    watchProblems(page, problems)
    await use(page)
    expect(problems, 'browser console errors / uncaught errors / CSP violations').toEqual([])
  },
})

export { expect }
