/**
 * A PREVIEW of an invoice line, so staff can see roughly what the customer will be charged before saving.
 * It is NOT the real figure: the server recalculates every total when the invoice is saved, and the
 * saved invoice is what counts. The rules below copy the server's (amount = quantity x price, rounded
 * half away from zero to paise, minus the rupee discount), using whole numbers so there is no
 * floating-point drift.
 */

/** "2.5" with 3 decimals -> 2500n. Null if the text is not a plain non-negative number or has too many decimals. */
function toScaled(text: string, decimals: number): bigint | null {
  const trimmed = text.trim()
  if (!/^\d+(\.\d+)?$/.test(trimmed)) {
    return null
  }
  const [whole = '', fraction = ''] = trimmed.split('.')
  if (fraction.length > decimals) {
    return null
  }
  return BigInt(whole + fraction.padEnd(decimals, '0'))
}

export interface LineEstimate {
  /** quantity x price, in paise. */
  grossPaise: bigint
  /** gross minus discount, in paise. Negative means the discount is larger than the amount. */
  totalPaise: bigint
}

/** Returns null while any of the three boxes holds something that is not a valid number. A blank discount means 0. */
export function estimateLine(quantity: string, unitPrice: string, discount: string): LineEstimate | null {
  const quantityMilli = toScaled(quantity, 3)
  const pricePaise = toScaled(unitPrice, 2)
  const discountPaise = discount.trim() === '' ? 0n : toScaled(discount, 2)
  if (quantityMilli === null || pricePaise === null || discountPaise === null) {
    return null
  }
  // quantity (1/1000) x price (1/100) = 1/100000 of a rupee; divide by 1000 to reach paise, rounding .5 up.
  const grossPaise = (quantityMilli * pricePaise + 500n) / 1000n
  return { grossPaise, totalPaise: grossPaise - discountPaise }
}

/** Paise -> rupees as a number for display. */
export function paiseToRupees(paise: bigint): number {
  return Number(paise) / 100
}
