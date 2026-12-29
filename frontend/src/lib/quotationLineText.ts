import type { QuotationLineResponse } from '../api/types'
import { formatMoney } from './money'

const inches = new Intl.NumberFormat('en-IN', { maximumFractionDigits: 2, useGrouping: false })
const sqFt = new Intl.NumberFormat('en-IN', { minimumFractionDigits: 2, maximumFractionDigits: 2, useGrouping: false })

/**
 * The text an invoice line gets when a quotation is invoiced, exactly as the server writes it
 * (SaleService.QuotationLineText): "Glass Division — 14.5×39 in, 8 nangs, 31.42 sq.ft @ ₹300.00".
 * Used for the preview only; the server's text is the one saved.
 */
export function quotationLineText(line: QuotationLineResponse): string {
  const size = [line.lengthInch, line.widthInch, line.depthInch]
    .filter((value): value is number => value !== null)
    .map((value) => inches.format(value))
    .join('×')
  return `${line.description} — ${size} in, ${line.nangs} ${line.nangs === 1 ? 'nang' : 'nangs'}, ${sqFt.format(line.sqFt)} sq.ft @ ${formatMoney(line.rate)}`
}
