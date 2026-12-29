import { screen, waitFor, within } from '@testing-library/react'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import type { UserSummary } from '../api/types'
import { installFakeApi, jsonResponse, problem, queryOf, type FakeHandler } from '../test/fakeApi'
import { CUSTOMER_ID, SALE_ID, customer, paged, saleResponse, saleRow } from '../test/fixtures'
import { findHeading, renderApp, sessionHandlers, staffUser } from '../test/renderApp'

const XLSX = 'application/vnd.openxmlformats-officedocument.spreadsheetml.sheet'
const INVOICE_XLSX = `GET /api/v1/sales/${SALE_ID}/export.xlsx`
const INVOICE_PDF = `GET /api/v1/sales/${SALE_ID}/export.pdf`
const LIST_XLSX = 'GET /api/v1/sales/export.xlsx'
const LIST_PDF = 'GET /api/v1/sales/export.pdf'

const file = (type: string, name?: string) =>
  new Response('file-bytes', {
    status: 200,
    headers: { 'Content-Type': type, ...(name ? { 'Content-Disposition': `attachment; filename=${name}` } : {}) },
  })

function server(extra: Record<string, FakeHandler> = {}, user?: UserSummary) {
  return installFakeApi({
    ...sessionHandlers(user),
    [`GET /api/v1/sales/${SALE_ID}`]: () => jsonResponse(200, saleResponse()),
    'GET /api/v1/sales': () => jsonResponse(200, paged([saleRow()])),
    [`GET /api/v1/customers/${CUSTOMER_ID}`]: () => jsonResponse(200, customer()),
    ...extra,
  })
}

// Saving a downloaded file: the browser's "download" is replaced by a recorder.
const downloads: Array<{ href: string; download: string }> = []

beforeEach(() => {
  downloads.length = 0
  Object.defineProperty(URL, 'createObjectURL', { value: vi.fn(() => 'blob:fake-url'), configurable: true, writable: true })
  Object.defineProperty(URL, 'revokeObjectURL', { value: vi.fn(), configurable: true, writable: true })
  vi.spyOn(HTMLAnchorElement.prototype, 'click').mockImplementation(function (this: HTMLAnchorElement) {
    downloads.push({ href: this.href, download: this.download })
  })
})

afterEach(() => {
  vi.restoreAllMocks()
  Reflect.deleteProperty(URL, 'createObjectURL')
  Reflect.deleteProperty(URL, 'revokeObjectURL')
})

describe('Excel / PDF downloads', () => {
  it('Staff can download one invoice as Excel, sent with the token and named as the server suggests', async () => {
    const api = server({ [INVOICE_XLSX]: () => file(XLSX, 'INV-000012.xlsx') }, staffUser)
    const user = renderApp([`/sales/${SALE_ID}`])
    await findHeading('Invoice INV-000012')

    await user.click(screen.getByRole('button', { name: 'Download Excel file' }))

    await waitFor(() => expect(downloads).toHaveLength(1))
    expect(downloads[0]).toEqual({ href: 'blob:fake-url', download: 'INV-000012.xlsx' })
    const call = api.lastCall(INVOICE_XLSX)
    expect(call.headers.get('Authorization')).toMatch(/^Bearer /)
    expect(call.headers.get('Accept')).toBe(`${XLSX}, application/problem+json`)
  })

  it('downloads the PDF too, and uses a sensible name if the server sends none', async () => {
    server({ [INVOICE_PDF]: () => file('application/pdf') })
    const user = renderApp([`/sales/${SALE_ID}`])
    await findHeading('Invoice INV-000012')

    await user.click(screen.getByRole('button', { name: 'Download PDF file' }))

    await waitFor(() => expect(downloads).toHaveLength(1))
    expect(downloads[0]?.download).toBe('invoice-INV-000012.pdf')
  })

  it('shows the server message when a download is refused, and saves nothing', async () => {
    server({ [INVOICE_PDF]: () => problem(429, 'Too many requests', 'Too many requests. Please wait a minute and try again.') })
    const user = renderApp([`/sales/${SALE_ID}`])
    await findHeading('Invoice INV-000012')

    await user.click(screen.getByRole('button', { name: 'Download PDF file' }))

    expect(await screen.findByRole('alert')).toHaveTextContent('Please wait a minute')
    expect(downloads).toHaveLength(0)
  })

  it('an Admin downloads the whole invoice list with the same filters as the screen, without paging', async () => {
    const api = server({ [LIST_XLSX]: () => file(XLSX, 'invoices.xlsx') })
    const user = renderApp(['/sales?status=Active&search=ram&page=2'])
    await screen.findByRole('table', { name: 'Invoices' })

    const group = screen.getByRole('group', { name: 'Download as a file' })
    await user.click(within(group).getByRole('button', { name: 'Download Excel file' }))

    await waitFor(() => expect(downloads).toHaveLength(1))
    const query = queryOf(api.lastCall(LIST_XLSX))
    expect(query.get('status')).toBe('Active')
    expect(query.get('search')).toBe('ram')
    expect(query.get('sortBy')).toBe('InvoiceDate')
    expect(query.has('page')).toBe(false)
    expect(query.has('pageSize')).toBe(false)
  })

  it('the list download searches every field, like the screen (an old searchIn in the address is ignored)', async () => {
    const api = server({ [LIST_XLSX]: () => file(XLSX, 'invoices.xlsx') })
    const user = renderApp(['/sales?search=ram&searchIn=CustomerName'])
    await screen.findByRole('table', { name: 'Invoices' })

    const group = screen.getByRole('group', { name: 'Download as a file' })
    await user.click(within(group).getByRole('button', { name: 'Download Excel file' }))

    await waitFor(() => expect(downloads).toHaveLength(1))
    const query = queryOf(api.lastCall(LIST_XLSX))
    expect(query.get('search')).toBe('ram')
    expect(query.has('searchIn')).toBe(false)
  })

  it('Staff do not see the whole-list download (only an Admin may export lists)', async () => {
    const api = server({}, staffUser)
    renderApp(['/sales'])
    await screen.findByRole('table', { name: 'Invoices' })

    expect(screen.queryByRole('button', { name: 'Download Excel file' })).not.toBeInTheDocument()
    expect(screen.queryByRole('button', { name: 'Download PDF file' })).not.toBeInTheDocument()
    expect(api.calls.some((call) => call.path.includes('/export.'))).toBe(false)
  })

  it('is busy while the file is prepared, so a double click downloads once', async () => {
    let release: (value: Response) => void = () => {}
    const api = server({ [LIST_PDF]: () => new Promise<Response>((resolve) => (release = resolve)) })
    const user = renderApp(['/sales'])
    await screen.findByRole('table', { name: 'Invoices' })

    const pdf = screen.getByRole('button', { name: 'Download PDF file' })
    await user.click(pdf)
    expect(pdf).toBeDisabled()
    expect(screen.getByRole('button', { name: 'Download Excel file' })).toBeDisabled()
    await user.click(pdf)
    release(file('application/pdf', 'invoices.pdf'))

    await waitFor(() => expect(downloads).toHaveLength(1))
    expect(api.calls.filter((call) => call.path.includes('/export.pdf'))).toHaveLength(1)
  })

  it('the button labels follow the chosen language; the file itself stays English (made by the server)', async () => {
    localStorage.setItem('furniture-khata-language', 'hi')
    server(undefined, staffUser)
    renderApp([`/sales/${SALE_ID}`])

    expect(await screen.findByRole('button', { name: 'Excel फ़ाइल डाउनलोड करें' })).toBeInTheDocument()
    expect(screen.getByRole('button', { name: 'PDF फ़ाइल डाउनलोड करें' })).toBeInTheDocument()
    localStorage.removeItem('furniture-khata-language')
  })
})
