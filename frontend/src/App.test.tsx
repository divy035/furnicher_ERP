import { screen, waitFor, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { describe, expect, it, vi } from 'vitest'
import { installFakeApi, jsonResponse, problem, sampleSession, sampleUser, superAdminUser, type FakeHandler } from './test/fakeApi'
import { customerRow, paged } from './test/fixtures'
import { currentPath, renderApp, sessionHandlers, staffUser } from './test/renderApp'

// These tests run the whole app (routes, login, protected pages, layout) against a FAKE server,
// inside React.StrictMode exactly like main.tsx. The real backend is covered by the manual/browser check.
// The customer, ledger and form screens have their own test files under src/pages/customers.

const customersPage = (count: number): FakeHandler => () =>
  jsonResponse(
    200,
    paged(Array.from({ length: count }, (_, i) => customerRow({ id: `3f2b6c1e-8a44-4d57-9b0e-5c1d2a7e9f${String(i).padStart(2, '0')}`, name: `Customer ${i + 1}` }))),
  )

const outstandingReport: FakeHandler = () =>
  jsonResponse(200, { summary: { customerCount: 7, totalDue: 9000, totalAdvance: 500, netBalance: 8500 }, customers: paged([]) })

/** What the Dashboard (the first page after login) asks for. */
const dashboardHandlers: Record<string, FakeHandler> = {
  'GET /api/v1/reports/sales': () =>
    jsonResponse(200, {
      from: '2026-12-01',
      to: '2026-12-29',
      groupBy: 'Day',
      summary: { invoiceCount: 2, subTotal: 12000, discountTotal: 0, grandTotal: 12000, cancelledInvoiceCount: 0, cancelledTotal: 0 },
      rows: [],
    }),
  'GET /api/v1/reports/receipts': () =>
    jsonResponse(200, {
      from: '2026-12-29',
      to: '2026-12-29',
      groupBy: 'Day',
      summary: { paymentCount: 1, totalReceived: 5000, reversedPaymentCount: 0, reversedTotal: 0, byMode: [] },
      rows: [],
    }),
  'GET /api/v1/items': () => jsonResponse(200, paged([])),
  'GET /api/v1/sales': () => jsonResponse(200, paged([])),
  'GET /api/v1/quotations': () => jsonResponse(200, paged([])),
}

/** A server where a valid session cookie exists. */
function serverWithSession(extra: Record<string, FakeHandler> = {}) {
  return installFakeApi({
    ...sessionHandlers(),
    'GET /api/v1/customers': customersPage(7),
    'GET /api/v1/reports/outstanding': outstandingReport,
    ...dashboardHandlers,
    ...extra,
  })
}

/** A server where nobody is logged in; login works with any credentials unless overridden. */
function serverWithoutSession(extra: Record<string, FakeHandler> = {}) {
  return installFakeApi({
    'POST /api/v1/auth/refresh': () => problem(401, 'Unauthorized', 'Please log in again.'),
    'POST /api/v1/auth/login': () => jsonResponse(200, sampleSession('t2')),
    'GET /api/v1/customers': customersPage(3),
    'GET /api/v1/reports/outstanding': outstandingReport,
    ...dashboardHandlers,
    'POST /api/v1/auth/logout': () => jsonResponse(204),
    ...extra,
  })
}

async function fillLogin(user: ReturnType<typeof userEvent.setup>, userName: string, password: string, business = 'main') {
  if (business) {
    await user.type(await screen.findByLabelText('Business code'), business)
  }
  await user.type(await screen.findByLabelText('User name'), userName)
  await user.type(screen.getByLabelText('Password'), password)
}

const logInButton = () => screen.getByRole('button', { name: /log in|logging in/i })

describe('when nobody is logged in', () => {
  it('sends the visitor to the login page and never asks the API for protected data', async () => {
    const api = serverWithoutSession()

    renderApp(['/customers'])

    expect(await screen.findByRole('heading', { level: 1, name: 'Welcome back' })).toBeInTheDocument()
    expect(screen.getByLabelText('User name')).toBeInTheDocument()
    expect(currentPath()).toBe('/login')
    expect(api.count('GET /api/v1/customers')).toBe(0)
  })

  it.each(['/items', '/items/new', '/items/categories', '/sales', '/payments', '/reports/sales', '/reports/outstanding'])(
    'sends a visitor who is not logged in from %s to the login page, without asking for any data',
    async (path) => {
      const api = serverWithoutSession()

      renderApp([path])

      expect(await screen.findByLabelText('User name')).toBeInTheDocument()
      expect(currentPath()).toBe('/login')
      expect(api.calls.filter((call) => call.path.startsWith('/api/v1/') && !call.path.includes('/auth/'))).toHaveLength(0)
    },
  )

  it('also sends unknown URLs to the login page', async () => {
    serverWithoutSession()

    renderApp(['/no/such/page'])

    expect(await screen.findByLabelText('User name')).toBeInTheDocument()
    expect(currentPath()).toBe('/login')
  })

  it('asks the server whether a session exists only ONCE when the page opens, even in StrictMode', async () => {
    const api = serverWithoutSession()

    renderApp(['/login'])
    await screen.findByLabelText('User name')

    expect(api.count('POST /api/v1/auth/refresh')).toBe(1)
  })

  it('shows the login page (not an error screen) when the server is unreachable at start', async () => {
    const api = serverWithoutSession()
    api.fetchMock.mockRejectedValue(new TypeError('Failed to fetch'))

    renderApp(['/customers'])

    expect(await screen.findByLabelText('User name')).toBeInTheDocument()
  })

  describe('the login form', () => {
    it('refuses an empty form with a clear message and sends nothing', async () => {
      const api = serverWithoutSession()
      const user = renderApp(['/login'])
      await screen.findByLabelText('User name')

      await user.click(logInButton())

      expect(screen.getByRole('alert')).toHaveTextContent('Enter your user name and password.')
      expect(screen.getByLabelText('User name')).toHaveAttribute('aria-invalid', 'true')
      expect(api.count('POST /api/v1/auth/login')).toBe(0)
    })

    it('logs in, shows the Dashboard, and trims the user name and business code', async () => {
      const api = serverWithoutSession()
      const user = renderApp(['/login'])

      await fillLogin(user, '  owner  ', 'Correct-Horse-1', ' OM-Interior ')
      await user.click(logInButton())

      expect(await screen.findByRole('heading', { level: 1, name: 'Dashboard' })).toBeInTheDocument()
      expect(currentPath()).toBe('/dashboard')
      expect(api.calls.find((call) => call.path === '/api/v1/auth/login')?.body).toEqual({
        tenantCode: 'om-interior',
        userName: 'owner',
        password: 'Correct-Horse-1',
      })
    })

    it('fills the business code from a bookmarked link (?business=...) and stores nothing in the browser', async () => {
      const api = serverWithoutSession()
      const user = renderApp(['/login?business=om-interior'])

      expect(await screen.findByLabelText('Business code')).toHaveValue('om-interior')
      await fillLogin(user, 'owner', 'Correct-Horse-1', '')
      await user.click(logInButton())

      await screen.findByRole('heading', { level: 1, name: 'Dashboard' })
      expect(api.calls.find((call) => call.path === '/api/v1/auth/login')?.body).toMatchObject({ tenantCode: 'om-interior' })
      expect(window.localStorage.length + window.sessionStorage.length).toBe(0)
    })

    it('leaves the business code out for the platform owner and opens the platform page (no business screen)', async () => {
      const api = serverWithoutSession({
        'POST /api/v1/auth/login': () => jsonResponse(200, sampleSession('t3', superAdminUser)),
      })
      const user = renderApp(['/login'])

      await fillLogin(user, 'platform', 'Correct-Horse-1', '')
      await user.click(logInButton())

      expect(await screen.findByRole('heading', { level: 1, name: 'Platform owner' })).toBeInTheDocument()
      expect(currentPath()).toBe('/platform')
      expect(screen.getByText('/api/v1/tenants')).toBeInTheDocument()
      // Businesses are managed through the API only: the app never calls the tenant endpoints.
      expect(api.calls.some((call) => call.path.startsWith('/api/v1/tenants'))).toBe(false)
      expect(screen.getByRole('navigation', { name: 'Main' })).toHaveTextContent(/^Platform$/)
      expect(api.calls.find((call) => call.path === '/api/v1/auth/login')?.body).toEqual({
        userName: 'platform',
        password: 'Correct-Horse-1',
      })
    })

    it('can switch the login page to Gujarati or Hindi before logging in, and the app opens in that language', async () => {
      serverWithoutSession()
      const user = renderApp(['/login'])
      await screen.findByLabelText('User name')

      expect(screen.getByRole('radio', { name: 'English' })).toHaveAttribute('aria-checked', 'true')
      await user.click(screen.getByRole('radio', { name: 'ગુજરાતી' }))

      expect(screen.getByRole('button', { name: 'લૉગ ઇન' })).toBeInTheDocument()
      expect(screen.getByLabelText('યુઝર નામ')).toBeInTheDocument()

      await user.click(screen.getByRole('radio', { name: 'हिन्दी' }))
      await user.type(screen.getByLabelText('यूज़र नाम'), 'owner')
      await user.click(screen.getByRole('button', { name: 'लॉग इन' }))
      // The business code and password are still empty: the browser check answers in Hindi too.
      expect(screen.getByRole('alert')).not.toHaveTextContent('Enter your user name and password.')
    })

    it('shows the OM INTERIOR logo on the login page', async () => {
      serverWithoutSession()
      renderApp(['/login'])

      const logo = await screen.findByRole('img', { name: /OM INTERIOR/ })
      expect(logo).toHaveAttribute('src', '/brand/om-interior-mark.svg')
    })

    it('can show the typed password and hide it again', async () => {
      serverWithoutSession()
      const user = renderApp(['/login'])
      const box = await screen.findByLabelText('Password')
      await user.type(box, 'Secret-123')
      expect(box).toHaveAttribute('type', 'password')

      await user.click(screen.getByRole('button', { name: 'Show password' }))
      expect(box).toHaveAttribute('type', 'text')
      expect(screen.getByRole('button', { name: 'Hide password' })).toHaveAttribute('aria-pressed', 'true')

      await user.click(screen.getByRole('button', { name: 'Hide password' }))
      expect(box).toHaveAttribute('type', 'password')
      expect(box).toHaveValue('Secret-123')
    })

    it('goes back to the page the visitor wanted, including its query', async () => {
      serverWithoutSession()
      const user = renderApp(['/customers?search=ramesh'])

      await fillLogin(user, 'owner', 'Correct-Horse-1')
      await user.click(logInButton())

      await screen.findByRole('heading', { level: 1, name: 'Customers / Khata' })
      expect(currentPath()).toBe('/customers?search=ramesh')
    })

    it.each(['//evil.example.com', 'https://evil.example.com', '/\\evil.example.com'])(
      'ignores a hostile "go back to" target %s',
      async (hostile) => {
        serverWithoutSession()
        const user = renderApp([{ pathname: '/login', state: { from: hostile } }])

        await fillLogin(user, 'owner', 'Correct-Horse-1')
        await user.click(logInButton())

        await screen.findByRole('heading', { level: 1, name: 'Dashboard' })
        expect(currentPath()).toBe('/dashboard')
      },
    )

    it('shows the server message for a wrong password, clears the password and allows another try', async () => {
      let attempt = 0
      serverWithoutSession({
        'POST /api/v1/auth/login': () =>
          ++attempt === 1 ? problem(401, 'Login failed', 'Invalid user name or password.') : jsonResponse(200, sampleSession('t2')),
      })
      const user = renderApp(['/login'])

      await fillLogin(user, 'owner', 'wrong-password')
      await user.click(logInButton())

      await waitFor(() => expect(screen.getByRole('alert')).toHaveTextContent('Invalid user name or password.'))
      expect(screen.getByLabelText('Password')).toHaveValue('')
      expect(screen.getByLabelText('User name')).toHaveValue('owner')
      expect(logInButton()).toBeEnabled()
      expect(currentPath()).toBe('/login')

      await user.type(screen.getByLabelText('Password'), 'Correct-Horse-1')
      await user.click(logInButton())
      expect(await screen.findByRole('heading', { level: 1, name: 'Dashboard' })).toBeInTheDocument()
    })

    it('disables the form while waiting, so a double click sends only one request', async () => {
      let release: () => void = () => undefined
      const gate = new Promise<void>((resolve) => {
        release = resolve
      })
      const api = serverWithoutSession({
        'POST /api/v1/auth/login': async () => {
          await gate
          return jsonResponse(200, sampleSession('t2'))
        },
      })
      const user = renderApp(['/login'])
      await fillLogin(user, 'owner', 'Correct-Horse-1')

      await user.dblClick(logInButton())

      expect(logInButton()).toBeDisabled()
      expect(logInButton()).toHaveTextContent('Logging in…')
      expect(screen.getByLabelText('User name')).toBeDisabled()
      expect(api.count('POST /api/v1/auth/login')).toBe(1)

      release()
      expect(await screen.findByRole('heading', { level: 1, name: 'Dashboard' })).toBeInTheDocument()
      expect(api.count('POST /api/v1/auth/login')).toBe(1)
    })

    it('explains clearly when the server cannot be reached', async () => {
      const api = serverWithoutSession()
      const user = renderApp(['/login'])
      await screen.findByLabelText('User name')
      api.fetchMock.mockRejectedValue(new TypeError('Failed to fetch'))

      await fillLogin(user, 'owner', 'Correct-Horse-1')
      await user.click(logInButton())

      await waitFor(() => expect(screen.getByRole('alert')).toHaveTextContent(/cannot reach the server/i))
      expect(logInButton()).toBeEnabled()
    })

    it('explains clearly when there were too many attempts', async () => {
      serverWithoutSession({ 'POST /api/v1/auth/login': () => new Response(null, { status: 429 }) })
      const user = renderApp(['/login'])

      await fillLogin(user, 'owner', 'Correct-Horse-1')
      await user.click(logInButton())

      await waitFor(() => expect(screen.getByRole('alert')).toHaveTextContent(/wait a minute/i))
    })

    it('masks the password and tells the browser it is a password field', async () => {
      serverWithoutSession()
      renderApp(['/login'])

      const password = await screen.findByLabelText('Password')

      expect(password).toHaveAttribute('type', 'password')
      expect(password).toHaveAttribute('autocomplete', 'current-password')
      expect(screen.getByLabelText('User name')).toHaveAttribute('autocomplete', 'username')
    })
  })
})

describe('when a session exists', () => {
  it('opens the Dashboard straight away, with real figures from the server and the 1 → 2 → 3 work steps', async () => {
    const api = serverWithSession()

    renderApp(['/'])

    expect(await screen.findByRole('heading', { level: 1, name: 'Dashboard' })).toBeInTheDocument()
    expect(currentPath()).toBe('/dashboard')

    const steps = within(screen.getByRole('navigation', { name: 'Start new work' }))
    expect(steps.getAllByRole('link').map((link) => link.getAttribute('href'))).toEqual(['/quotations/new', '/sales/new', '/payments/new'])

    const figures = within(screen.getByRole('group', { name: 'Figures' }))
    expect(await figures.findByText('₹5,000.00')).toBeInTheDocument() // received today, from /reports/receipts
    expect(figures.getByText('₹9,000.00')).toBeInTheDocument() // due from customers, from /reports/outstanding
    expect(figures.getAllByText('₹12,000.00')).toHaveLength(2) // sales today and this month, from /reports/sales

    // Today's figures ask the server for today only; every call carries the access token.
    const today = new URLSearchParams(api.calls.find((c) => c.path.startsWith('/api/v1/reports/receipts'))!.path.split('?')[1])
    expect(today.get('from')).toBe(today.get('to'))
    expect(api.calls.every((c) => c.path.startsWith('/api/v1/auth') || c.headers.get('Authorization') === 'Bearer t1')).toBe(true)
  })

  it('shows "try again" in one Dashboard panel when only that request fails, and the rest still works', async () => {
    serverWithSession({ 'GET /api/v1/sales': () => problem(500, 'Server error') })

    renderApp(['/dashboard'])

    expect(await screen.findByRole('alert')).toHaveTextContent(/something went wrong on the server/i)
    expect(await within(screen.getByRole('group', { name: 'Figures' })).findByText('₹5,000.00')).toBeInTheDocument()
  })

  it('shows who is logged in and their role', async () => {
    serverWithSession()

    renderApp(['/customers'])

    const banner = await screen.findByRole('banner')
    expect(within(banner).getByText('Shop Owner')).toBeInTheDocument()
    expect(within(banner).getByText(/Sharma Furniture/)).toBeInTheDocument()
    expect(within(banner).getByText('Admin')).toBeInTheDocument()
    expect(within(screen.getByRole('navigation', { name: 'Main' })).getByRole('link', { name: 'Customers / Khata' })).toBeInTheDocument()
  })

  describe('business logo', () => {
    function stubObjectUrls() {
      const created = vi.fn(() => 'blob:http://localhost/logo-1')
      const revoked = vi.fn()
      Object.defineProperty(URL, 'createObjectURL', { value: created, configurable: true, writable: true })
      Object.defineProperty(URL, 'revokeObjectURL', { value: revoked, configurable: true, writable: true })
      return { created, revoked }
    }

    it('shows the business logo next to the business name, fetched with the access token', async () => {
      stubObjectUrls()
      const withLogo = { ...sampleUser, tenant: { ...sampleUser.tenant!, hasLogo: true } }
      const api = serverWithSession({
        ...sessionHandlers(withLogo),
        'GET /api/v1/branding/logo': () => new Response(new Blob(['png'], { type: 'image/png' }), { status: 200, headers: { 'Content-Type': 'image/png' } }),
      })

      renderApp(['/customers'])

      const banner = await screen.findByRole('banner')
      const logo = await within(banner).findByRole('img', { name: 'Sharma Furniture logo' })
      expect(logo).toHaveAttribute('src', 'blob:http://localhost/logo-1')
      expect(api.lastCall('GET /api/v1/branding/logo').headers.get('Authorization')).toBe('Bearer t1')
      // The OM INTERIOR mark is always there too.
      expect(banner.querySelector('img.brand-mark')).toHaveAttribute('src', '/brand/om-interior-mark.svg')
    })

    it('does not ask for a logo when the business has none, and shows just the name', async () => {
      const api = serverWithSession()

      renderApp(['/customers'])

      const banner = await screen.findByRole('banner')
      expect(within(banner).getByText('Sharma Furniture')).toBeInTheDocument()
      await screen.findByRole('heading', { level: 1, name: 'Customers / Khata' })
      expect(within(banner).queryByRole('img', { name: /logo/ })).not.toBeInTheDocument()
      expect(api.count('GET /api/v1/branding/logo')).toBe(0)
    })

    it('still works when the logo cannot be loaded', async () => {
      stubObjectUrls()
      const withLogo = { ...sampleUser, tenant: { ...sampleUser.tenant!, hasLogo: true } }
      serverWithSession({ ...sessionHandlers(withLogo), 'GET /api/v1/branding/logo': () => problem(404, 'Not found') })

      renderApp(['/customers'])

      await screen.findByRole('heading', { level: 1, name: 'Customers / Khata' })
      const banner = screen.getByRole('banner')
      expect(within(banner).getByText('Sharma Furniture')).toBeInTheDocument()
      expect(within(banner).queryByRole('img', { name: /logo/ })).not.toBeInTheDocument()
      expect(screen.queryByRole('alert')).not.toBeInTheDocument()
    })
  })

  it.each([
    ['an Admin', undefined],
    ['a Staff user', staffUser],
  ])('shows %s the whole menu in work order: Dashboard, 1 Quotation → 2 Invoice → 3 Receipt, masters, reports', async (_who, user) => {
    serverWithSession(user ? sessionHandlers(user) : {})

    renderApp(['/customers'])
    await screen.findByRole('heading', { level: 1, name: 'Customers / Khata' })

    const nav = screen.getByRole('navigation', { name: 'Main' })
    const menu = within(nav)
    expect(menu.getAllByRole('link').map((link) => [link.textContent, link.getAttribute('href')])).toEqual([
      ['Dashboard', '/dashboard'],
      ['1Quotations', '/quotations'],
      ['2Invoices', '/sales'],
      ['3Receipts', '/payments'],
      ['Customers / Khata', '/customers'],
      ['Items', '/items'],
      ['Item categories', '/items/categories'],
      ['Who owes money', '/reports/outstanding'],
      ['Sales by period', '/reports/sales'],
      ['Money received', '/reports/receipts'],
    ])
    // The step numbers are decoration: the links are still called just "Quotations", "Invoices", "Receipts".
    expect(menu.getByRole('link', { name: 'Invoices' })).toHaveAttribute('href', '/sales')
    expect(nav).toHaveTextContent(/Sales.*Masters.*Reports/)
  })

  it('marks Items as the current page on an item, but Item categories (not Items) on the categories page', async () => {
    serverWithSession({ 'GET /api/v1/item-categories': () => jsonResponse(200, []) })

    renderApp(['/items/categories'])
    await screen.findByRole('heading', { level: 1, name: 'Item categories' })

    const menu = within(screen.getByRole('navigation', { name: 'Main' }))
    expect(menu.getByRole('link', { name: 'Item categories' })).toHaveAttribute('aria-current', 'page')
    expect(menu.getByRole('link', { name: 'Items' })).not.toHaveAttribute('aria-current')
  })

  it('opens the other sections from the menu and marks the current one', async () => {
    serverWithSession({
      'GET /api/v1/items': () => jsonResponse(200, paged([])),
      'GET /api/v1/item-categories': () => jsonResponse(200, []),
      'GET /api/v1/sales': () => jsonResponse(200, paged([])),
      'GET /api/v1/payments': () => jsonResponse(200, paged([])),
    })
    const user = renderApp(['/customers'])
    await screen.findByRole('heading', { level: 1, name: 'Customers / Khata' })
    const menu = within(screen.getByRole('navigation', { name: 'Main' }))

    await user.click(menu.getByRole('link', { name: 'Items' }))
    expect(await screen.findByRole('heading', { level: 1, name: 'Items & stock' })).toBeInTheDocument()
    expect(menu.getByRole('link', { name: 'Items' })).toHaveAttribute('aria-current', 'page')

    await user.click(menu.getByRole('link', { name: 'Invoices' }))
    expect(await screen.findByRole('heading', { level: 1, name: 'Invoices' })).toBeInTheDocument()

    await user.click(menu.getByRole('link', { name: 'Receipts' }))
    expect(await screen.findByRole('heading', { level: 1, name: 'Receipts' })).toBeInTheDocument()
  })

  it('shows real data from a protected API call, sent with the access token', async () => {
    const api = serverWithSession()

    renderApp(['/customers'])

    expect(await screen.findByRole('link', { name: 'Customer 1' })).toBeInTheDocument()
    expect(screen.getByRole('link', { name: 'Customer 7' })).toBeInTheDocument()
    const call = api.calls.find((c) => c.path.startsWith('/api/v1/customers'))
    expect(call?.headers.get('Authorization')).toBe('Bearer t1')
  })

  it('shows a clear message when the protected call fails', async () => {
    serverWithSession({ 'GET /api/v1/customers': () => problem(500, 'Server error') })

    renderApp(['/customers'])

    expect(await screen.findByRole('alert')).toHaveTextContent(/something went wrong on the server/i)
  })

  it('opens a page directly from its address (/customers/new)', async () => {
    serverWithSession()

    renderApp(['/customers/new'])

    expect(await screen.findByRole('heading', { level: 1, name: 'New customer' })).toBeInTheDocument()
  })

  it('shows "Page not found" for a customer address that is not a valid id', async () => {
    serverWithSession()

    renderApp(['/customers/not-an-id'])

    expect(await screen.findByRole('heading', { level: 1, name: 'Page not found' })).toBeInTheDocument()
  })

  it('moves a logged-in user away from the login page', async () => {
    serverWithSession()

    renderApp(['/login'])

    expect(await screen.findByRole('heading', { level: 1, name: 'Dashboard' })).toBeInTheDocument()
    expect(currentPath()).toBe('/dashboard')
  })

  it('shows "Page not found" inside the app frame for an unknown URL', async () => {
    serverWithSession()

    renderApp(['/nothing-here'])

    expect(await screen.findByRole('heading', { level: 1, name: 'Page not found' })).toBeInTheDocument()
    expect(screen.getByRole('link', { name: 'Go to the Dashboard' })).toHaveAttribute('href', '/')
    expect(screen.getByRole('banner')).toBeInTheDocument()
  })

  it('logs out: tells the server (with X-CSRF), then shows the login page', async () => {
    const api = serverWithSession()
    const user = renderApp(['/customers'])
    await screen.findByRole('heading', { level: 1, name: 'Customers / Khata' })

    await user.click(screen.getByRole('button', { name: 'Settings' }))
    await user.click(screen.getByRole('button', { name: 'Log out' }))

    expect(await screen.findByLabelText('User name')).toBeInTheDocument()
    expect(currentPath()).toBe('/login')
    expect(api.calls.find((call) => call.path === '/api/v1/auth/logout')?.headers.get('X-CSRF')).toBe('1')
  })

  it('logs out in this browser even if the server cannot be reached', async () => {
    const api = serverWithSession()
    const user = renderApp(['/customers'])
    await screen.findByRole('heading', { level: 1, name: 'Customers / Khata' })
    api.fetchMock.mockRejectedValue(new TypeError('Failed to fetch'))

    await user.click(screen.getByRole('button', { name: 'Settings' }))
    await user.click(screen.getByRole('button', { name: 'Log out' }))

    expect(await screen.findByLabelText('User name')).toBeInTheDocument()
  })

  describe('the ⚙ settings menu', () => {
    it('is closed at first; opens with Business details, the three languages and Log out; Escape closes it', async () => {
      serverWithSession()
      const user = renderApp(['/customers'])
      await screen.findByRole('heading', { level: 1, name: 'Customers / Khata' })

      const gear = screen.getByRole('button', { name: 'Settings' })
      expect(gear).toHaveAttribute('aria-expanded', 'false')
      expect(screen.queryByRole('button', { name: 'Log out' })).not.toBeInTheDocument()

      await user.click(gear)
      expect(gear).toHaveAttribute('aria-expanded', 'true')
      const panel = within(screen.getByRole('group', { name: 'Settings' }))
      expect(panel.getByRole('link', { name: 'Business details' })).toHaveAttribute('href', '/settings')
      expect(panel.getAllByRole('radio').map((radio) => [radio.textContent, radio.getAttribute('aria-checked')])).toEqual([
        ['English', 'true'],
        ['ગુજરાતી', 'false'],
        ['हिन्दी', 'false'],
      ])
      expect(panel.getByRole('button', { name: 'Log out' })).toBeInTheDocument()

      await user.keyboard('{Escape}')
      expect(screen.queryByRole('group', { name: 'Settings' })).not.toBeInTheDocument()
      expect(gear).toHaveFocus()
    })

    it('opens the business details page and closes itself', async () => {
      serverWithSession({
        'GET /api/v1/settings/business': () =>
          jsonResponse(200, { businessName: 'OM INTERIOR', ownerName: null, phone: null, tagline: null, email: null, address: null, gstNumber: null }),
      })
      const user = renderApp(['/customers'])
      await screen.findByRole('heading', { level: 1, name: 'Customers / Khata' })

      await user.click(screen.getByRole('button', { name: 'Settings' }))
      await user.click(screen.getByRole('link', { name: 'Business details' }))

      expect(await screen.findByRole('heading', { level: 1, name: 'Business details' })).toBeInTheDocument()
      expect(currentPath()).toBe('/settings')
      expect(screen.queryByRole('group', { name: 'Settings' })).not.toBeInTheDocument()
    })

    it('switches the whole app to Gujarati and Hindi, remembers it in this browser, and back to English', async () => {
      serverWithSession()
      const user = renderApp(['/customers'])
      await screen.findByRole('heading', { level: 1, name: 'Customers / Khata' })

      await user.click(screen.getByRole('button', { name: 'Settings' }))
      await user.click(screen.getByRole('radio', { name: 'ગુજરાતી' }))

      expect(await screen.findByRole('heading', { level: 1, name: 'ગ્રાહકો / ખાતું' })).toBeInTheDocument()
      expect(within(screen.getByRole('navigation', { name: 'મુખ્ય' })).getByRole('link', { name: 'વસ્તુઓ' })).toHaveAttribute('href', '/items')
      expect(screen.getByRole('radio', { name: 'ગુજરાતી' })).toHaveAttribute('aria-checked', 'true')
      expect(document.documentElement.lang).toBe('gu')
      // Only the language choice is stored: no token, password or business data.
      expect(window.localStorage.getItem('furniture-khata-language')).toBe('gu')
      expect(window.localStorage.length + window.sessionStorage.length).toBe(1)

      await user.click(screen.getByRole('radio', { name: 'हिन्दी' }))
      expect(await screen.findByRole('heading', { level: 1, name: 'ग्राहक / खाता' })).toBeInTheDocument()
      expect(document.documentElement.lang).toBe('hi')

      await user.click(screen.getByRole('radio', { name: 'English' }))
      expect(await screen.findByRole('heading', { level: 1, name: 'Customers / Khata' })).toBeInTheDocument()
      expect(window.localStorage.length).toBe(0)
      expect(document.documentElement.lang).toBe('en')
    })

    it('opens in the language chosen earlier in this browser', async () => {
      window.localStorage.setItem('furniture-khata-language', 'hi')
      serverWithSession()

      renderApp(['/customers'])

      expect(await screen.findByRole('heading', { level: 1, name: 'ग्राहक / खाता' })).toBeInTheDocument()
    })

    it('ignores a stored value that is not one of the three languages', async () => {
      window.localStorage.setItem('furniture-khata-language', '<script>')
      serverWithSession()

      renderApp(['/customers'])

      expect(await screen.findByRole('heading', { level: 1, name: 'Customers / Khata' })).toBeInTheDocument()
    })

    it('has no Business details for the platform owner (there is no business screen)', async () => {
      installFakeApi({ ...sessionHandlers(superAdminUser) })
      const user = renderApp(['/platform'])
      await screen.findByRole('heading', { level: 1, name: 'Platform owner' })

      await user.click(screen.getByRole('button', { name: 'Settings' }))

      const panel = within(screen.getByRole('group', { name: 'Settings' }))
      expect(panel.queryByRole('link', { name: 'Business details' })).not.toBeInTheDocument()
      expect(panel.getAllByRole('radio')).toHaveLength(3)
      expect(panel.getByRole('button', { name: 'Log out' })).toBeInTheDocument()
    })
  })

  it('returns to the login page when the session ends while the user is working', async () => {
    let refreshCalls = 0
    serverWithSession({
      // The first refresh (page open) works; every later one is refused, like an expired or revoked cookie.
      'POST /api/v1/auth/refresh': () =>
        ++refreshCalls === 1 ? jsonResponse(200, sampleSession('t1')) : problem(401, 'Unauthorized', 'Please log in again.'),
      'GET /api/v1/customers': () => problem(401, 'Unauthorized'),
    })

    renderApp(['/customers'])

    expect(await screen.findByLabelText('User name')).toBeInTheDocument()
    expect(currentPath()).toBe('/login')
  })
})
