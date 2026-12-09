import { describe, expect, it } from 'vitest'
import { estimateLine, paiseToRupees } from './saleMath'

describe('estimateLine', () => {
  it('multiplies quantity by price and takes off the discount', () => {
    expect(estimateLine('2', '24000', '500')).toEqual({ grossPaise: 4_800_000n, totalPaise: 4_750_000n })
  })

  it('treats a blank discount as zero', () => {
    expect(estimateLine('1', '2500.50', '')).toEqual({ grossPaise: 250_050n, totalPaise: 250_050n })
    expect(estimateLine('1', '2500.50', '   ')?.totalPaise).toBe(250_050n)
  })

  it('works with fractional quantities', () => {
    expect(estimateLine('2.5', '100', '')?.grossPaise).toBe(25_000n)
    expect(estimateLine('0.001', '100', '')?.grossPaise).toBe(10n)
  })

  it('rounds half a paisa up, like the server (half away from zero)', () => {
    // 0.005 x 1.00 = 0.5 paise -> 1 paisa
    expect(estimateLine('0.005', '1.00', '')?.grossPaise).toBe(1n)
    // 0.004 x 1.00 = 0.4 paise -> 0
    expect(estimateLine('0.004', '1.00', '')?.grossPaise).toBe(0n)
    // 1.5 x 0.67 = 1.005 rupees = 100.5 paise -> 101
    expect(estimateLine('1.5', '0.67', '')?.grossPaise).toBe(101n)
  })

  it('has no floating point drift on awkward numbers', () => {
    // 0.1 + 0.2 style errors must not appear: 3 x 0.10 is exactly 30 paise.
    expect(estimateLine('3', '0.10', '')?.grossPaise).toBe(30n)
    expect(estimateLine('1.1', '1.10', '')?.grossPaise).toBe(121n)
    // 99999.999 x 99999.99 = 9,999,998,900.00001 rupees = 999,999,890,000.001 paise -> 999,999,890,000
    expect(estimateLine('99999.999', '99999.99', '')?.grossPaise).toBe(999_999_890_000n)
  })

  it('shows a negative total when the discount is larger than the amount', () => {
    expect(estimateLine('1', '100', '150')?.totalPaise).toBe(-5_000n)
  })

  it('returns null while a box holds something that is not a valid number', () => {
    expect(estimateLine('', '100', '')).toBeNull()
    expect(estimateLine('1', '', '')).toBeNull()
    expect(estimateLine('abc', '100', '')).toBeNull()
    expect(estimateLine('1', '100', 'x')).toBeNull()
    expect(estimateLine('1,5', '100', '')).toBeNull()
    expect(estimateLine('-1', '100', '')).toBeNull()
    expect(estimateLine('1.2345', '100', '')).toBeNull()
    expect(estimateLine('1', '100.123', '')).toBeNull()
    expect(estimateLine('1', '100', '1.234')).toBeNull()
  })
})

describe('paiseToRupees', () => {
  it('converts paise to rupees for display', () => {
    expect(paiseToRupees(4_750_000n)).toBe(47_500)
    expect(paiseToRupees(101n)).toBe(1.01)
    expect(paiseToRupees(-5_000n)).toBe(-50)
    expect(paiseToRupees(0n)).toBe(0)
  })
})
