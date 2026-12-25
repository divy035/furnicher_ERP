import { describe, expect, it } from 'vitest'
import { estimateQuotationLine, formatHundredths } from './quotationMath'

// The lines of the business's own OM INTERIOR quotation: the preview must match the printed PDF exactly.
describe('estimateQuotationLine', () => {
  it.each([
    ['154', '30', '24', '1', '850', 6417n, 54_545n], // 64.17 × 850 = 54,544.50 → 54,545
    ['154', '30', '48', '1', '850', 12_833n, 109_081n],
    ['84', '84', '18', '1', '850', 7350n, 62_475n],
    ['14.5', '39', '', '8', '300', 3142n, 9426n], // no depth → ÷ 144
  ])('L %s × W %s × D "%s", %s nangs @ %s', (l, w, d, n, r, sqFt, amount) => {
    expect(estimateQuotationLine(l, w, d, n, r)).toEqual({ sqFtHundredths: sqFt, amountRupees: amount })
  })

  it('does not round the per-piece size before multiplying by nangs', () => {
    // 14.5 × 39 ÷ 144 = 3.927…; rounding first would give 3.93 × 8 = 31.44.
    expect(formatHundredths(estimateQuotationLine('14.5', '39', '', '8', '300')!.sqFtHundredths)).toBe('31.42')
  })

  it('uses 1728 with depth and 144 without', () => {
    expect(estimateQuotationLine('12', '12', '12', '1', '100')).toEqual({ sqFtHundredths: 100n, amountRupees: 100n })
    expect(estimateQuotationLine('12', '12', '', '1', '100')).toEqual({ sqFtHundredths: 100n, amountRupees: 100n })
  })

  it('returns null for anything that is not a plain number', () => {
    expect(estimateQuotationLine('', '30', '', '1', '850')).toBeNull()
    expect(estimateQuotationLine('1,54', '30', '', '1', '850')).toBeNull()
    expect(estimateQuotationLine('154', '30', '', '1.5', '850')).toBeNull() // nangs are whole pieces
    expect(estimateQuotationLine('154.125', '30', '', '1', '850')).toBeNull() // max 2 decimals
    expect(estimateQuotationLine('154', '30', '-2', '1', '850')).toBeNull()
  })
})

describe('formatHundredths', () => {
  it('shows two decimals', () => {
    expect(formatHundredths(6417n)).toBe('64.17')
    expect(formatHundredths(7350n)).toBe('73.50')
    expect(formatHundredths(5n)).toBe('0.05')
  })
})
