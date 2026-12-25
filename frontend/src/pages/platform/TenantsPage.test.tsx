import { screen, waitFor, within } from '@testing-library/react'
import { describe, expect, it } from 'vitest'
import type { TenantResponse } from '../../api/types'
import { installFakeApi, jsonResponse, problem, superAdminUser } from '../../test/fakeApi'
import { customerRow, paged } from '../../test/fixtures'
import { currentPath, findHeading, renderApp, sessionHandlers, staffUser } from '../../test/renderApp'

const TENANT_ID = '1c0b5a2e-4d3f-4a6b-9c8d-7e6f5a4b3c21'

function tenant(over: Partial<TenantResponse> = {}): TenantResponse {
  return {
    id: TENANT_ID,
    code: 'main',
    name: 'Sharma Furniture',
    isActive: true,
    userCount: 3,
    createdAtUtc: '2026-12-17T06:00:00Z',
    ...over,
  }
}

function superAdminServer(extra: Parameters<typeof installFakeApi>[0] = {}) {
  return installFakeApi({
    ...sessionHandlers(superAdminUser),
    'GET /api/v1/tenants': () => jsonResponse(200, [tenant()]),
    ...extra,
  })
}

describe('the Super Admin', () => {
  it('lands on the business list and sees only the "Businesses" menu, no business data', async () => {
    const api = superAdminServer()

    renderApp(['/'])

    expect(await findHeading('Businesses')).toBeInTheDocument()
    expect(currentPath()).toBe('/platform/tenants')
    const menu = within(screen.getByRole('navigation', { name: 'Main' }))
    expect(menu.getAllByRole('link').map((link) => link.textContent)).toEqual(['Businesses'])
    const row = (await screen.findByText('Sharma Furniture')).closest('tr')!
    expect(within(row).getByText('main')).toBeInTheDocument()
    expect(within(row).getByText('3')).toBeInTheDocument()
    expect(api.calls.some((call) => call.path.startsWith('/api/v1/customers'))).toBe(false)
  })

  it('is sent from a business screen to the business list', async () => {
    const api = superAdminServer()

    renderApp(['/customers'])

    expect(await findHeading('Businesses')).toBeInTheDocument()
    expect(api.calls.some((call) => call.path.startsWith('/api/v1/customers'))).toBe(false)
  })

  it('creates a business with its first Admin and shows the login code to share', async () => {
    let tenants = [tenant()]
    const api = superAdminServer({
      'GET /api/v1/tenants': () => jsonResponse(200, tenants),
      'POST /api/v1/tenants': () => {
        const created = tenant({ id: 'b1b2b3b4-0000-4000-8000-000000000002', code: 'om-interior', name: 'OM INTERIOR', userCount: 1 })
        tenants = [...tenants, created]
        return jsonResponse(201, created)
      },
    })
    const user = renderApp(['/platform/tenants'])
    await findHeading('Businesses')

    await user.click(screen.getByRole('button', { name: 'New business' }))
    const form = within(screen.getByRole('form', { name: 'New business' }))
    await user.type(form.getByLabelText('Business name'), 'OM INTERIOR')
    await user.type(form.getByLabelText('Business code (for login)'), ' OM-Interior ')
    await user.type(form.getByLabelText('Full name'), 'Om Prakash')
    await user.type(form.getByLabelText('User name'), 'om')
    await user.type(form.getByLabelText('Password'), 'Strong-Passw0rd-1')
    await user.click(form.getByRole('button', { name: 'Create business' }))

    expect(await screen.findByRole('status')).toHaveTextContent('Business “OM INTERIOR” created')
    expect(screen.getByRole('status')).toHaveTextContent('om-interior')
    expect(api.calls.find((call) => call.path === '/api/v1/tenants' && call.method === 'POST')?.body).toEqual({
      code: 'om-interior',
      name: 'OM INTERIOR',
      adminUserName: 'om',
      adminFullName: 'Om Prakash',
      adminPassword: 'Strong-Passw0rd-1',
    })
    expect(await screen.findByText('OM INTERIOR')).toBeInTheDocument()
    expect(screen.queryByRole('form', { name: 'New business' })).not.toBeInTheDocument()
  })

  it('refuses an incomplete form without calling the server', async () => {
    const api = superAdminServer()
    const user = renderApp(['/platform/tenants'])
    await findHeading('Businesses')

    await user.click(screen.getByRole('button', { name: 'New business' }))
    await user.click(screen.getByRole('button', { name: 'Create business' }))

    expect(screen.getAllByText('This is required.')).toHaveLength(5)
    expect(api.count('POST /api/v1/tenants')).toBe(0)
  })

  it('shows the server message next to the code and clears the password when the code is taken', async () => {
    superAdminServer({
      'POST /api/v1/tenants': () =>
        problem(400, 'Validation failed', 'Please correct the errors.', {
          errors: { code: ["The business code 'main' is already used. Choose another."] },
        }),
    })
    const user = renderApp(['/platform/tenants'])
    await findHeading('Businesses')

    await user.click(screen.getByRole('button', { name: 'New business' }))
    const form = within(screen.getByRole('form', { name: 'New business' }))
    await user.type(form.getByLabelText('Business name'), 'Copy')
    await user.type(form.getByLabelText('Business code (for login)'), 'main')
    await user.type(form.getByLabelText('Full name'), 'X')
    await user.type(form.getByLabelText('User name'), 'x')
    await user.type(form.getByLabelText('Password'), 'Strong-Passw0rd-1')
    await user.click(form.getByRole('button', { name: 'Create business' }))

    expect(await form.findByText(/already used/)).toBeInTheDocument()
    expect(form.getByLabelText('Password')).toHaveValue('')
  })

  it('asks before deactivating a business, then sends isActive: false', async () => {
    const api = superAdminServer({
      'PUT /api/v1/tenants/1c0b5a2e-4d3f-4a6b-9c8d-7e6f5a4b3c21': () => jsonResponse(200, tenant({ isActive: false })),
    })
    const user = renderApp(['/platform/tenants'])
    await screen.findByText('Sharma Furniture')

    await user.click(screen.getByRole('button', { name: 'Deactivate' }))
    expect(api.calls.filter((call) => call.method === 'PUT')).toHaveLength(0)
    await user.click(screen.getByRole('button', { name: 'Yes, deactivate' }))

    await waitFor(() =>
      expect(api.calls.find((call) => call.method === 'PUT')?.body).toEqual({ code: 'main', name: 'Sharma Furniture', isActive: false }),
    )
  })
})

describe('a business user', () => {
  it.each([
    ['an Admin', undefined],
    ['a Staff user', staffUser],
  ])('(%s) never sees the business list', async (_who, who) => {
    const api = installFakeApi({
      ...sessionHandlers(who),
      'GET /api/v1/customers': () => jsonResponse(200, paged([customerRow()])),
    })

    renderApp(['/platform/tenants'])

    expect(await findHeading('Page not found')).toBeInTheDocument()
    expect(api.count('GET /api/v1/tenants')).toBe(0)
    const menu = within(screen.getByRole('navigation', { name: 'Main' }))
    expect(menu.queryByRole('link', { name: 'Businesses' })).not.toBeInTheDocument()
  })
})
