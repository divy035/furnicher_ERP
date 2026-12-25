import { describe, expect, it } from 'vitest'
import { numberInWords, rupeesInWords } from './amountInWords'

describe('rupeesInWords', () => {
  it('writes the grand total of the business quotation in lakh format', () => {
    expect(rupeesInWords(235_527)).toBe('Rupees Two Lakh Thirty Five Thousand Five Hundred Twenty Seven Only')
  })

  it('handles small, round and crore amounts', () => {
    expect(rupeesInWords(0)).toBe('Rupees Zero Only')
    expect(rupeesInWords(9426)).toBe('Rupees Nine Thousand Four Hundred Twenty Six Only')
    expect(rupeesInWords(100_000)).toBe('Rupees One Lakh Only')
    expect(rupeesInWords(1_09_081)).toBe('Rupees One Lakh Nine Thousand Eighty One Only')
    expect(rupeesInWords(12_34_56_789)).toBe(
      'Rupees Twelve Crore Thirty Four Lakh Fifty Six Thousand Seven Hundred Eighty Nine Only',
    )
  })

  it('adds paise when there are any', () => {
    expect(rupeesInWords(10.5)).toBe('Rupees Ten and Fifty Paise Only')
  })
})

describe('numberInWords', () => {
  it('handles teens and tens', () => {
    expect(numberInWords(13)).toBe('Thirteen')
    expect(numberInWords(40)).toBe('Forty')
    expect(numberInWords(115)).toBe('One Hundred Fifteen')
  })
})
