/**
 * A PREVIEW of a quotation line while typing. The server recalculates every line when the quotation is
 * saved, and the saved numbers are the ones printed. The rules copy the server's QuotationMath exactly:
 *
 *   Sq. Ft. = L × W × D ÷ 1728 × Nangs   (with depth)      rounded to 2 decimals, .5 away from zero
 *           = L × W ÷ 144 × Nangs        (without depth)
 *   Amount  = Sq. Ft. (rounded) × Rate, rounded to the whole rupee
 *
 * Whole numbers (BigInt) are used so there is no floating-point drift: 64.17 × 850 must give 54,545.
 */

/** "14.5" with 2 decimals -> 1450n. Null if not a plain non-negative number or too many decimals. */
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

/** numerator ÷ denominator rounded half away from zero (both non-negative). */
function divideRounded(numerator: bigint, denominator: bigint): bigint {
  return (numerator * 2n + denominator) / (denominator * 2n)
}

export interface QuotationLineEstimate {
  /** Sq. Ft. in hundredths: 6417n = 64.17. */
  sqFtHundredths: bigint
  /** Whole rupees. */
  amountRupees: bigint
}

/**
 * Returns null while a box holds something that is not a valid number. A blank depth means "no depth" (÷ 144).
 * Sizes and rate allow 2 decimals; nangs is a whole number.
 */
export function estimateQuotationLine(
  length: string,
  width: string,
  depth: string,
  nangs: string,
  rate: string,
): QuotationLineEstimate | null {
  const l = toScaled(length, 2)
  const w = toScaled(width, 2)
  const d = depth.trim() === '' ? undefined : toScaled(depth, 2)
  const n = toScaled(nangs, 0)
  const r = toScaled(rate, 2)
  if (l === null || w === null || d === null || n === null || r === null) {
    return null
  }
  // Each size is ×100. Sq. Ft. is wanted ×100 too.
  const sqFtHundredths =
    d === undefined
      ? divideRounded(l * w * n, 100n * 144n) //          (l·w/10⁴)·n/144 ×100
      : divideRounded(l * w * d * n, 10_000n * 1728n) //  (l·w·d/10⁶)·n/1728 ×100
  // (sqFt/100) × (rate/100) rupees, to the whole rupee.
  const amountRupees = divideRounded(sqFtHundredths * r, 10_000n)
  return { sqFtHundredths, amountRupees }
}

/** 6417n -> "64.17" */
export function formatHundredths(value: bigint): string {
  const whole = value / 100n
  const fraction = (value % 100n).toString().padStart(2, '0')
  return `${whole}.${fraction}`
}
