import { screen, waitFor, within } from '@testing-library/react'
import { describe, expect, it } from 'vitest'
import type { BusinessProfile, QuotationResponse } from '../../api/types'
import { bodyOf, installFakeApi, jsonResponse, problem, queryOf, type FakeHandler } from '../../test/fakeApi'
import { CUSTOMER_ID, SALE_ID, customer, customerRow, itemResponse, itemRow, paged, saleResponse } from '../../test/fixtures'
import { currentPath, findHeading, renderApp, sessionHandlers } from '../../test/renderApp'

const QUOTATION_ID = 'd0000000-0000-4000-8000-000000000009'
const WORK_ID = 'a1000000-0000-4000-8000-000000000099'
const CONVERT = `POST /api/v1/quotations/${QUOTATION_ID}/invoice`
const QUOTATION = `GET /api/v1/quotations/${QUOTATION_ID}`

const quotation = (over: Partial<QuotationResponse> = {}): QuotationResponse => ({
  id: QUOTATION_ID,
  quotationNumber: 'QT-000005',
  quotationDate: '2026-12-14',
  toName: 'EUREKA LAB',
  toAddress: 'Unjha Branch',
  toPhone: '9876543210',
  lines: [
    { lineNumber: 1, description: 'Working Table', lengthInch: 154, widthInch: 30, depthInch: 24, nangs: 1, sqFt: 64.17, rate: 850, amount: 54545 },
    { lineNumber: 2, description: 'Glass Division', lengthInch: 14.5, widthInch: 39, depthInch: null, nangs: 8, sqFt: 31.42, rate: 300, amount: 9426 },
  ],
  grandTotal: 63971,
  terms: null,
  createdAtUtc: '2026-12-14T06:00:00Z',
  createdBy: 'owner',
  updatedAtUtc: null,
  updatedBy: null,
  invoice: null,
  ...over,
})

const business: BusinessProfile = {
  businessName: 'OM INTERIOR',
  ownerName: 'Owner',
  tagline: null,
  phone: '9898417939',
  email: null,
  address: null,
  gstNumber: null,
  updatedAtUtc: null,
}

const work = itemRow({ id: WORK_ID, code: 'WORK', name: 'Furniture work', unit: 'job', sellingPrice: 1, tracksStock: false, currentStock: 0 })

function server(extra: Record<string, FakeHandler> = {}) {
  return installFakeApi({
    ...sessionHandlers(),
    [QUOTATION]: () => jsonResponse(200, quotation()),
    'GET /api/v1/settings/business': () => jsonResponse(200, business),
    'GET /api/v1/customers': () => jsonResponse(200, paged([customerRow()])),
    [`GET /api/v1/customers/${CUSTOMER_ID}`]: () => jsonResponse(200, customer()),
    'GET /api/v1/items': () => jsonResponse(200, paged([work])),
    [CONVERT]: () =>
      jsonResponse(201, saleResponse({ invoiceNumber: 'INV-000013', grandTotal: 63971, quotation: { id: QUOTATION_ID, quotationNumber: 'QT-000005' } })),
    [`GET /api/v1/sales/${SALE_ID}`]: () =>
      jsonResponse(200, saleResponse({ invoiceNumber: 'INV-000013', quotation: { id: QUOTATION_ID, quotationNumber: 'QT-000005' } })),
    ...extra,
  })
}

describe('Quotation → invoice', () => {
  it('the quotation page offers "Make invoice" (and Edit) while it is not invoiced', async () => {
    server()
    renderApp([`/quotations/${QUOTATION_ID}`])

    expect(await screen.findByRole('link', { name: 'Make invoice →' })).toHaveAttribute('href', `/quotations/${QUOTATION_ID}/invoice`)
    expect(screen.getByRole('link', { name: 'Edit' })).toBeInTheDocument()
  })

  it('an invoiced quotation links to its invoice and can no longer be edited', async () => {
    server({ [QUOTATION]: () => jsonResponse(200, quotation({ invoice: { id: SALE_ID, invoiceNumber: 'INV-000013' } })) })
    renderApp([`/quotations/${QUOTATION_ID}`])

    expect(await screen.findByRole('link', { name: 'INV-000013' })).toHaveAttribute('href', `/sales/${SALE_ID}`)
    expect(screen.queryByRole('link', { name: 'Make invoice →' })).not.toBeInTheDocument()
    expect(screen.queryByRole('link', { name: 'Edit' })).not.toBeInTheDocument()
  })

  it('the edit address of an invoiced quotation explains why it cannot change, without a form', async () => {
    server({ [QUOTATION]: () => jsonResponse(200, quotation({ invoice: { id: SALE_ID, invoiceNumber: 'INV-000013' } })) })
    renderApp([`/quotations/${QUOTATION_ID}/edit`])

    await findHeading('Edit quotation QT-000005')
    expect(screen.getByText(/cannot be changed/)).toBeInTheDocument()
    expect(screen.queryByRole('button', { name: /save/i })).not.toBeInTheDocument()
  })

  it('looks for the party among customers, shows the lines as they will be billed, and makes the invoice', async () => {
    const api = server()
    const user = renderApp([`/quotations/${QUOTATION_ID}/invoice`])
    await findHeading('Make invoice from QT-000005')

    // The party's phone is searched first; only active customers.
    await waitFor(() => expect(queryOf(api.lastCall('GET /api/v1/customers')).get('search')).toBe('9876543210'))
    expect(queryOf(api.lastCall('GET /api/v1/customers')).get('status')).toBe('Active')
    // Only items that keep no stock are offered.
    expect(queryOf(api.lastCall('GET /api/v1/items')).get('stock')).toBe('NotTracked')

    const preview = screen.getByRole('table', { name: 'The invoice will have these lines' })
    expect(preview).toHaveTextContent('Working Table — 154×30×24 in, 1 nang, 64.17 sq.ft @ ₹850.00')
    expect(preview).toHaveTextContent('Glass Division — 14.5×39 in, 8 nangs, 31.42 sq.ft @ ₹300.00')
    expect(preview).toHaveTextContent('₹63,971.00')

    await user.click(await screen.findByRole('button', { name: 'Choose Ramesh Kumar' }))
    expect(screen.getByText('Ramesh Kumar', { selector: 'strong' })).toBeInTheDocument()
    expect(screen.getByLabelText('Work item')).toHaveTextContent('Furniture work (WORK)')

    await user.click(screen.getByRole('button', { name: 'Make invoice' }))

    await findHeading(/Invoice INV-000013/)
    expect(currentPath()).toBe(`/sales/${SALE_ID}`)
    expect(screen.getByText('Invoice INV-000013 made from quotation QT-000005 for ₹63,971.00.')).toBeInTheDocument()
    expect(screen.getByRole('link', { name: 'QT-000005' })).toHaveAttribute('href', `/quotations/${QUOTATION_ID}`)

    const call = api.lastCall(CONVERT)
    expect(bodyOf(call)).toEqual({ customerId: CUSTOMER_ID, itemId: WORK_ID, invoiceDate: expect.stringMatching(/^\d{4}-\d{2}-\d{2}$/) })
    expect(call.headers.get('Authorization')).toMatch(/^Bearer /)
  })

  it('does not send anything until a customer is chosen', async () => {
    const api = server()
    const user = renderApp([`/quotations/${QUOTATION_ID}/invoice`])
    await findHeading('Make invoice from QT-000005')
    await screen.findByLabelText('Work item')

    await user.click(screen.getByRole('button', { name: 'Make invoice' }))

    expect(await screen.findByText('Choose the customer whose khata gets this invoice.')).toBeInTheDocument()
    expect(api.count(CONVERT)).toBe(0)
  })

  it('without a work item it offers to create one (no stock), then uses it', async () => {
    let items = [] as ReturnType<typeof itemRow>[]
    const api = server({
      'GET /api/v1/items': () => jsonResponse(200, paged(items)),
      'POST /api/v1/items': () => {
        items = [work]
        return jsonResponse(201, itemResponse({ ...work }))
      },
    })
    const user = renderApp([`/quotations/${QUOTATION_ID}/invoice`])
    await findHeading('Make invoice from QT-000005')

    await user.click(await screen.findByRole('button', { name: 'Create the “Furniture work” item' }))

    expect(await screen.findByLabelText('Work item')).toHaveTextContent('Furniture work (WORK)')
    expect(bodyOf(api.lastCall('POST /api/v1/items'))).toMatchObject({ code: 'WORK', name: 'Furniture work', tracksStock: false, unit: 'job' })
  })

  it('if someone else already invoiced it, says so and shows that invoice', async () => {
    let invoiced = false
    server({
      [QUOTATION]: () => jsonResponse(200, quotation(invoiced ? { invoice: { id: SALE_ID, invoiceNumber: 'INV-000014' } } : {})),
      [CONVERT]: () => {
        invoiced = true
        return problem(409, 'Conflict', 'Quotation QT-000005 is already invoiced as INV-000014.', { code: 'already_invoiced' })
      },
    })
    const user = renderApp([`/quotations/${QUOTATION_ID}/invoice`])
    await user.click(await screen.findByRole('button', { name: 'Choose Ramesh Kumar' }))
    await screen.findByLabelText('Work item')
    await user.click(screen.getByRole('button', { name: 'Make invoice' }))

    expect(await screen.findByRole('link', { name: 'INV-000014' })).toHaveAttribute('href', `/sales/${SALE_ID}`)
    expect(screen.getByText(/already invoiced as/)).toBeInTheDocument()
  })

  it('"+ Add as a new customer" opens the customer form filled with the party, and comes back with that customer chosen', async () => {
    const api = server({
      'GET /api/v1/customers': () => jsonResponse(200, paged([])),
      'POST /api/v1/customers': () => jsonResponse(201, customer({ name: 'EUREKA LAB', phone: '98765 43210' })),
      [`GET /api/v1/customers/${CUSTOMER_ID}`]: () => jsonResponse(200, customer({ name: 'EUREKA LAB', phone: '98765 43210' })),
    })
    const user = renderApp([`/quotations/${QUOTATION_ID}/invoice`])
    await findHeading('Make invoice from QT-000005')

    await user.click(await screen.findByRole('link', { name: '+ Add EUREKA LAB as a new customer' }))
    await findHeading('New customer')
    expect(screen.getByLabelText('Name')).toHaveValue('EUREKA LAB')
    expect(screen.getByLabelText('Phone')).toHaveValue('9876543210')
    expect(screen.getByLabelText('Address (optional)')).toHaveValue('Unjha Branch')

    await user.click(screen.getByRole('button', { name: /save|add customer/i }))

    await findHeading('Make invoice from QT-000005')
    expect(currentPath()).toBe(`/quotations/${QUOTATION_ID}/invoice?customerId=${CUSTOMER_ID}`)
    expect((await screen.findByText(/Invoice for/)).closest('p')).toHaveTextContent('Invoice for EUREKA LAB (C-00012 · 98765 43210)')
    expect(bodyOf(api.lastCall('POST /api/v1/customers'))).toMatchObject({ name: 'EUREKA LAB', phone: '9876543210' })
  })

  it('a "New customer" address with a bad quotation id pre-fills nothing and returns to the customer', async () => {
    server()
    renderApp(['/customers/new?forQuotation=../../evil&name=X'])
    await findHeading('New customer')

    expect(screen.getByLabelText('Name')).toHaveValue('')
  })

  it('the quotation list tags invoiced quotations', async () => {
    server({
      'GET /api/v1/quotations': () =>
        jsonResponse(
          200,
          paged([
            { id: QUOTATION_ID, quotationNumber: 'QT-000005', quotationDate: '2026-12-14', toName: 'EUREKA LAB', toAddress: null, lineCount: 2, grandTotal: 63971, invoiceNumber: 'INV-000013' },
          ]),
        ),
    })
    renderApp(['/quotations'])

    const table = await screen.findByRole('table', { name: 'Quotations' })
    expect(within(table).getByText('Invoiced INV-000013')).toBeInTheDocument()
  })
})
