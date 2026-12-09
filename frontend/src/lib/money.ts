const rupees = new Intl.NumberFormat('en-IN', {
  style: 'currency',
  currency: 'INR',
  minimumFractionDigits: 2,
  maximumFractionDigits: 2,
})

const quantity = new Intl.NumberFormat('en-IN', { maximumFractionDigits: 3 })

/**
 * "₹1,23,456.00" (Indian digit grouping). Pass the amount without its sign: whether it is due or
 * advance is shown as a WORD next to it (see BalanceAmount), never as a minus sign or colour alone.
 */
export function formatMoney(amount: number): string {
  return rupees.format(amount)
}

/** "12.375", "3", "1,200" (no trailing zeros). */
export function formatQuantity(value: number): string {
  return quantity.format(value)
}

/**
 * Reads a number the user typed. Only plain digits with an optional decimal part are accepted
 * ("2500", "2500.50"); commas, spaces, signs and letters are rejected so nothing is silently misread.
 * Returns null when the text is not valid or has more than `maxDecimals` decimals.
 */
export function parseDecimal(text: string, maxDecimals: number): number | null {
  const trimmed = text.trim()
  if (!/^\d+(\.\d+)?$/.test(trimmed)) {
    return null
  }
  const fraction = trimmed.split('.')[1] ?? ''
  if (fraction.length > maxDecimals) {
    return null
  }
  const value = Number(trimmed)
  return Number.isFinite(value) ? value : null
}
