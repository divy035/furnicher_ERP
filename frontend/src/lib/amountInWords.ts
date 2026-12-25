/**
 * Rupees in words the Indian way (thousand, lakh, crore), as printed on a quotation:
 *   235527 -> "Rupees Two Lakh Thirty Five Thousand Five Hundred Twenty Seven Only"
 * Paise are added when there are any: 10.50 -> "Rupees Ten and Fifty Paise Only".
 */

const ONES = [
  '', 'One', 'Two', 'Three', 'Four', 'Five', 'Six', 'Seven', 'Eight', 'Nine', 'Ten',
  'Eleven', 'Twelve', 'Thirteen', 'Fourteen', 'Fifteen', 'Sixteen', 'Seventeen', 'Eighteen', 'Nineteen',
]
const TENS = ['', '', 'Twenty', 'Thirty', 'Forty', 'Fifty', 'Sixty', 'Seventy', 'Eighty', 'Ninety']

/** 0-99 */
function twoDigits(n: number): string {
  if (n < 20) {
    return ONES[n] ?? ''
  }
  const tens = TENS[Math.floor(n / 10)] ?? ''
  const ones = ONES[n % 10] ?? ''
  return ones ? `${tens} ${ones}` : tens
}

/** 0-999 */
function threeDigits(n: number): string {
  const hundred = Math.floor(n / 100)
  const rest = n % 100
  return [hundred > 0 ? `${ONES[hundred]} Hundred` : '', rest > 0 ? twoDigits(rest) : ''].filter(Boolean).join(' ')
}

/** Whole number in words, Indian grouping. 0 -> "Zero". */
export function numberInWords(value: number): string {
  let n = Math.floor(Math.abs(value))
  if (n === 0) {
    return 'Zero'
  }
  const parts: string[] = []
  const crore = Math.floor(n / 10_000_000)
  n %= 10_000_000
  const lakh = Math.floor(n / 100_000)
  n %= 100_000
  const thousand = Math.floor(n / 1000)
  n %= 1000

  if (crore > 0) {
    parts.push(`${numberInWords(crore)} Crore`) // above 99 crore the crore part itself uses lakh/thousand
  }
  if (lakh > 0) {
    parts.push(`${twoDigits(lakh)} Lakh`)
  }
  if (thousand > 0) {
    parts.push(`${twoDigits(thousand)} Thousand`)
  }
  if (n > 0) {
    parts.push(threeDigits(n))
  }
  return parts.join(' ')
}

export function rupeesInWords(amount: number): string {
  const totalPaise = Math.round(Math.abs(amount) * 100)
  const rupees = Math.floor(totalPaise / 100)
  const paise = totalPaise % 100
  const paiseText = paise > 0 ? ` and ${twoDigits(paise)} Paise` : ''
  return `Rupees ${numberInWords(rupees)}${paiseText} Only`
}
