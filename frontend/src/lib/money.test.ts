import { describe, expect, it } from 'vitest'
import { formatMoney, formatQuantity, parseDecimal } from './money'

describe('formatMoney', () => {
  it('writes rupees with the Indian digit grouping and two decimals', () => {
    expect(formatMoney(0)).toBe('₹0.00')
    expect(formatMoney(5)).toBe('₹5.00')
    expect(formatMoney(9000)).toBe('₹9,000.00')
    expect(formatMoney(125000)).toBe('₹1,25,000.00')
    expect(formatMoney(12345678.5)).toBe('₹1,23,45,678.50')
  })

  it('always shows paise, rounded to two decimals', () => {
    expect(formatMoney(2500.5)).toBe('₹2,500.50')
    expect(formatMoney(0.1 + 0.2)).toBe('₹0.30')
  })
})

describe('formatQuantity', () => {
  it('drops trailing zeros and keeps up to three decimals', () => {
    expect(formatQuantity(3)).toBe('3')
    expect(formatQuantity(12.375)).toBe('12.375')
    expect(formatQuantity(2.5)).toBe('2.5')
    expect(formatQuantity(1200)).toBe('1,200')
  })
})

describe('parseDecimal', () => {
  it('reads plain numbers', () => {
    expect(parseDecimal('2500', 2)).toBe(2500)
    expect(parseDecimal('2500.50', 2)).toBe(2500.5)
    expect(parseDecimal('0.005', 3)).toBe(0.005)
    expect(parseDecimal('  7  ', 2)).toBe(7)
    expect(parseDecimal('0', 2)).toBe(0)
  })

  it('rejects more decimals than allowed instead of rounding silently', () => {
    expect(parseDecimal('1.234', 2)).toBeNull()
    expect(parseDecimal('1.2345', 3)).toBeNull()
  })

  it.each(['', '   ', '-5', '+5', '5,000', '5 000', '1e3', 'abc', '5.', '.5', '5..5', '0x10', '₹500', '１２'])(
    'rejects "%s" so nothing is silently misread',
    (text) => {
      expect(parseDecimal(text, 2)).toBeNull()
    },
  )
})
