import type { PaymentMode } from '../api/types'

/** The ways a customer can pay, in the order they are offered. The value is what the API uses. */
export const PAYMENT_MODE_OPTIONS: ReadonlyArray<{ value: PaymentMode; label: string }> = [
  { value: 'Cash', label: 'Cash' },
  { value: 'Upi', label: 'UPI' },
  { value: 'BankTransfer', label: 'Bank transfer' },
  { value: 'Cheque', label: 'Cheque' },
  { value: 'Card', label: 'Card' },
  { value: 'Other', label: 'Other' },
]

export function modeLabel(mode: PaymentMode): string {
  return PAYMENT_MODE_OPTIONS.find((option) => option.value === mode)?.label ?? mode
}
