import { screen, waitFor, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { describe, expect, it } from 'vitest'
import { installFakeApi, jsonResponse, problem, sampleSession, superAdminUser, type FakeHandler } from './test/fakeApi'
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
  jsonResponse(200, { summary: { customerCount: 7, totalDue: 9000, totalAdvance: 500, netBalance: 8500 } })

/** A server where a valid session cookie exists. */
function serverWithSession(extra: Record<string, FakeHandler> = {}) {
  return installFakeApi({
    ...sessionHandlers(),
    'GET /api/v1/customers': customersPage(7),
    'GET /api/v1/reports/outstanding': outstandingReport,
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

    expect(await screen.findByRole('heading', { level: 1, name: 'Furniture Khata' })).toBeInTheDocument()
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

    it('logs in, shows the customers page, and trims the user name and business code', async () => {
      const api = serverWithoutSession()
      const user = renderApp(['/login'])

      await fillLogin(user, '  owner  ', 'Correct-Horse-1', ' OM-Interior ')
      await user.click(logInButton())

      expect(await screen.findByRole('heading', { level: 1, name: 'Customers / Khata' })).toBeInTheDocument()
      expect(currentPath()).toBe('/customers')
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

      await screen.findByRole('heading', { level: 1, name: 'Customers / Khata' })
      expect(api.calls.find((call) => call.path === '/api/v1/auth/login')?.body).toMatchObject({ tenantCode: 'om-interior' })
      expect(window.localStorage.length + window.sessionStorage.length).toBe(0)
    })

    it('leaves the business code out for the platform owner and opens the business list', async () => {
      const api = serverWithoutSession({
        'POST /api/v1/auth/login': () => jsonResponse(200, sampleSession('t3', superAdminUser)),
        'GET /api/v1/tenants': () => jsonResponse(200, []),
      })
      const user = renderApp(['/login'])

      await fillLogin(user, 'platform', 'Correct-Horse-1', '')
      await user.click(logInButton())

      expect(await screen.findByRole('heading', { level: 1, name: 'Businesses' })).toBeInTheDocument()
      expect(currentPath()).toBe('/platform/tenants')
      expect(api.calls.find((call) => call.path === '/api/v1/auth/login')?.body).toEqual({
        userName: 'platform',
        password: 'Correct-Horse-1',
      })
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

        await screen.findByRole('heading', { level: 1, name: 'Customers / Khata' })
        expect(currentPath()).toBe('/customers')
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
      expect(await screen.findByRole('heading', { level: 1, name: 'Customers / Khata' })).toBeInTheDocument()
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
      expect(await screen.findByRole('heading', { level: 1, name: 'Customers / Khata' })).toBeInTheDocument()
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
  it('opens Customers / Khata straight away, with no dashboard', async () => {
    serverWithSession()

    renderApp(['/'])

    expect(await screen.findByRole('heading', { level: 1, name: 'Customers / Khata' })).toBeInTheDocument()
    expect(currentPath()).toBe('/customers')
    expect(screen.queryByText(/dashboard/i)).not.toBeInTheDocument()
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

  it.each([
    ['an Admin', undefined],
    ['a Staff user', staffUser],
  ])('shows %s the whole menu: customers, items, invoices, receipts, quotations, reports and settings', async (_who, user) => {
    serverWithSession(user ? sessionHandlers(user) : {})

    renderApp(['/customers'])
    await screen.findByRole('heading', { level: 1, name: 'Customers / Khata' })

    const menu = within(screen.getByRole('navigation', { name: 'Main' }))
    expect(menu.getAllByRole('link').map((link) => [link.textContent, link.getAttribute('href')])).toEqual([
      ['Customers / Khata', '/customers'],
      ['Items', '/items'],
      ['Invoices', '/sales'],
      ['Receipts', '/payments'],
      ['Quotations', '/quotations'],
      ['Reports', '/reports'],
      ['Settings', '/settings'],
    ])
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

  it('is still reachable at /customers/new (no dashboard route exists)', async () => {
    serverWithSession()

    renderApp(['/customers/new'])

    expect(await screen.findByRole('heading', { level: 1, name: 'New customer' })).toBeInTheDocument()
    expect(screen.queryByText(/dashboard/i)).not.toBeInTheDocument()
  })

  it('shows "Page not found" for a customer address that is not a valid id', async () => {
    serverWithSession()

    renderApp(['/customers/not-an-id'])

    expect(await screen.findByRole('heading', { level: 1, name: 'Page not found' })).toBeInTheDocument()
  })

  it('moves a logged-in user away from the login page', async () => {
    serverWithSession()

    renderApp(['/login'])

    expect(await screen.findByRole('heading', { level: 1, name: 'Customers / Khata' })).toBeInTheDocument()
    expect(currentPath()).toBe('/customers')
  })

  it('shows "Page not found" inside the app frame for an unknown URL', async () => {
    serverWithSession()

    renderApp(['/nothing-here'])

    expect(await screen.findByRole('heading', { level: 1, name: 'Page not found' })).toBeInTheDocument()
    expect(screen.getByRole('link', { name: 'Go to Customers / Khata' })).toHaveAttribute('href', '/customers')
    expect(screen.getByRole('banner')).toBeInTheDocument()
  })

  it('logs out: tells the server (with X-CSRF), then shows the login page', async () => {
    const api = serverWithSession()
    const user = renderApp(['/customers'])
    await screen.findByRole('heading', { level: 1, name: 'Customers / Khata' })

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

    await user.click(screen.getByRole('button', { name: 'Log out' }))

    expect(await screen.findByLabelText('User name')).toBeInTheDocument()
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
