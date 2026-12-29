import { screen, waitFor, within } from '@testing-library/react'
import { describe, expect, it } from 'vitest'
import type { BusinessProfile, QuotationResponse } from '../../api/types'
import { bodyOf, installFakeApi, jsonResponse, problem } from '../../test/fakeApi'
import { currentPath, findHeading, renderApp, sessionHandlers, type User } from '../../test/renderApp'

const QUOTATION_ID = 'd0000000-0000-4000-8000-000000000001'

const omInterior: BusinessProfile = {
  businessName: 'OM INTERIOR',
  ownerName: 'Pinkal Mewada',
  tagline: 'Furniture & Interior Works',
  phone: '9898417939',
  email: null,
  address: null,
  gstNumber: null,
  updatedAtUtc: '2026-12-17T05:00:00Z',
}

/** The business's own quotation for EUREKA LAB, as the server returns it. */
const eurekaLab: QuotationResponse = {
  id: QUOTATION_ID,
  quotationNumber: 'QT-000001',
  quotationDate: '2026-12-14',
  toName: 'EUREKA LAB',
  toAddress: 'Unjha Branch',
  toPhone: null,
  lines: [
    { lineNumber: 1, description: 'Working Table', lengthInch: 154, widthInch: 30, depthInch: 24, nangs: 1, sqFt: 64.17, rate: 850, amount: 54545 },
    { lineNumber: 2, description: 'Working Table', lengthInch: 154, widthInch: 30, depthInch: 48, nangs: 1, sqFt: 128.33, rate: 850, amount: 109081 },
    { lineNumber: 3, description: 'Storage', lengthInch: 84, widthInch: 84, depthInch: 18, nangs: 1, sqFt: 73.5, rate: 850, amount: 62475 },
    { lineNumber: 4, description: 'Glass Division', lengthInch: 14.5, widthInch: 39, depthInch: null, nangs: 8, sqFt: 31.42, rate: 300, amount: 9426 },
  ],
  grandTotal: 235527,
  terms: 'Final billing as per actual measurement on site.',
  createdAtUtc: '2026-12-14T06:00:00Z',
  createdBy: 'admin',
  updatedAtUtc: null,
  updatedBy: null,
  invoice: null,
}

function server() {
  return installFakeApi({
    ...sessionHandlers(),
    'GET /api/v1/settings/business': () => jsonResponse(200, omInterior),
    [`GET /api/v1/quotations/${QUOTATION_ID}`]: () => jsonResponse(200, eurekaLab),
    'POST /api/v1/quotations': () => jsonResponse(201, eurekaLab),
  })
}

async function type(user: User, label: string, text: string, row = 0) {
  const box = screen.getAllByLabelText(new RegExp(`^${label}, item ${row + 1}$`))[0]
  if (!box) {
    throw new Error(`No box ${label} on row ${row + 1}`)
  }
  await user.clear(box)
  await user.type(box, text)
}

describe('New quotation', () => {
  it('works out Sq. Ft. and amount while typing, exactly like the printed quotation', async () => {
    server()
    const user = renderApp(['/quotations/new'])
    await findHeading('New quotation')

    await type(user, 'Item description', 'Working Table')
    await type(user, 'Length', '154')
    await type(user, 'Width', '30')
    await type(user, 'Depth', '24')
    await type(user, 'Rate', '850')
    const row1 = screen.getAllByRole('row')[1]!
    expect(within(row1).getByText('64.17')).toBeInTheDocument()
    expect(within(row1).getByText('54,545')).toBeInTheDocument()

    await user.click(screen.getByRole('button', { name: '+ Add item' }))
    await type(user, 'Item description', 'Glass Division', 1)
    await type(user, 'Length', '14.5', 1)
    await type(user, 'Width', '39', 1)
    await type(user, 'Nangs', '8', 1)
    await type(user, 'Rate', '300', 1)
    const row2 = screen.getAllByRole('row')[2]!
    expect(within(row2).getByText('31.42')).toBeInTheDocument() // no depth → ÷ 144
    expect(within(row2).getByText('9,426')).toBeInTheDocument()
    expect(screen.getByText('₹63,971')).toBeInTheDocument()
  })

  it('checks the boxes before sending, then saves and opens the quotation', async () => {
    const api = server()
    const user = renderApp(['/quotations/new'])
    await findHeading('New quotation')

    await user.click(screen.getByRole('button', { name: 'Save quotation' }))
    expect(screen.getByText('Enter the party name.')).toBeInTheDocument()
    expect(screen.getByText('Enter the item name.')).toBeInTheDocument()
    expect(api.count('POST /api/v1/quotations')).toBe(0)

    await user.type(screen.getByLabelText('To (party name)'), 'EUREKA LAB')
    await type(user, 'Item description', 'Glass Division')
    await type(user, 'Length', '14.5')
    await type(user, 'Width', '39')
    await type(user, 'Nangs', '8')
    await type(user, 'Rate', '300')
    await user.click(screen.getByRole('button', { name: 'Save quotation' }))

    await waitFor(() => expect(currentPath()).toBe(`/quotations/${QUOTATION_ID}`))
    expect(bodyOf(api.lastCall('POST /api/v1/quotations'))).toMatchObject({
      toName: 'EUREKA LAB',
      terms: 'Final billing as per actual measurement on site.',
      lines: [{ description: 'Glass Division', lengthInch: 14.5, widthInch: 39, depthInch: null, nangs: 8, rate: 300 }],
    })
  })

  it('shows the server’s message next to the right box', async () => {
    installFakeApi({
      ...sessionHandlers(),
      'POST /api/v1/quotations': () =>
        problem(400, 'Validation failed', 'Please fix the highlighted fields.', { errors: { 'lines[0].rate': ['Rate cannot be negative.'] } }),
    })
    const user = renderApp(['/quotations/new'])
    await findHeading('New quotation')
    await user.type(screen.getByLabelText('To (party name)'), 'Party')
    await type(user, 'Item description', 'Table')
    await type(user, 'Length', '10')
    await type(user, 'Width', '10')
    await type(user, 'Rate', '5')
    await user.click(screen.getByRole('button', { name: 'Save quotation' }))
    expect(await screen.findByText('Rate cannot be negative.')).toBeInTheDocument()
  })
})

describe('Quotation sheet', () => {
  it('prints the letterhead, the lines, the grand total and the amount in words', async () => {
    server()
    renderApp([`/quotations/${QUOTATION_ID}`])

    expect(await screen.findByRole('heading', { level: 1, name: 'OM INTERIOR' })).toBeInTheDocument()
    expect(screen.getByText('Pinkal Mewada | Mobile: 9898417939')).toBeInTheDocument()
    expect(screen.getByText('Furniture & Interior Works')).toBeInTheDocument()
    expect(screen.getByText('QUOTATION')).toBeInTheDocument()
    expect(screen.getByText('EUREKA LAB')).toBeInTheDocument()
    expect(screen.getByText('Unjha Branch')).toBeInTheDocument()
    expect(screen.getByText('14-12-2026')).toBeInTheDocument()
    expect(screen.getAllByText('154 × 30 × 24')).toHaveLength(1)
    expect(screen.getByText('14.5 × 39')).toBeInTheDocument()
    expect(screen.getByText('1,09,081')).toBeInTheDocument()
    expect(screen.getByText('₹ 2,35,527')).toBeInTheDocument()
    expect(screen.getByText(/Rupees Two Lakh Thirty Five Thousand Five Hundred Twenty Seven Only/)).toBeInTheDocument()
    expect(screen.getByText('Final billing as per actual measurement on site.')).toBeInTheDocument()
    expect(screen.getByText('For OM INTERIOR')).toBeInTheDocument()
    expect(screen.getByText('Authorised Signatory')).toBeInTheDocument()
    expect(screen.getByRole('link', { name: 'Edit' })).toHaveAttribute('href', `/quotations/${QUOTATION_ID}/edit`)
  })

  it('always prints in English, even when the screens are in Gujarati (only the buttons follow the language)', async () => {
    window.localStorage.setItem('furniture-khata-language', 'gu')
    server()
    renderApp([`/quotations/${QUOTATION_ID}`])

    expect(await screen.findByRole('heading', { level: 1, name: 'OM INTERIOR' })).toBeInTheDocument()
    expect(screen.getByText('QUOTATION')).toBeInTheDocument()
    expect(screen.getByText('Pinkal Mewada | Mobile: 9898417939')).toBeInTheDocument()
    expect(screen.getByRole('columnheader', { name: 'Item Description' })).toBeInTheDocument()
    expect(screen.getByText('Grand Total')).toBeInTheDocument()
    expect(screen.getByText('For OM INTERIOR')).toBeInTheDocument()
    expect(screen.getByText('Authorised Signatory')).toBeInTheDocument()
    expect(screen.getByText('QUOTATION').closest('[lang]')).toHaveAttribute('lang', 'en')
    // The screen buttons around the sheet are in Gujarati.
    expect(screen.getByRole('button', { name: 'પ્રિન્ટ / PDF તરીકે સાચવો' })).toBeInTheDocument()
  })
})
