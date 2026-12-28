import type { BalanceStatus } from '../api/types'
import { useT } from '../i18n/i18nContext'
import { formatMoney } from '../lib/money'

/**
 * An amount with the WORD that says what it means: "₹9,000.00 Due", "₹500.00 Advance" or "₹0.00 Settled".
 * Colour helps, but the word is always there, so nobody has to rely on colour (or a minus sign) alone.
 * `balance` is the signed balance from the API (positive = due, negative = advance); `status` is the API's label.
 */
export function BalanceAmount({ balance, status }: { balance: number; status: BalanceStatus }) {
  const t = useT()
  return (
    <span className={`balance balance-${status.toLowerCase()}`}>
      <span className="balance-amount">{formatMoney(Math.abs(balance))}</span>{' '}
      <span className="balance-tag">{t(status)}</span>
    </span>
  )
}
