import { within } from '@testing-library/react'
import type { UserEvent } from '@testing-library/user-event'

function listOf(button: HTMLElement): HTMLElement {
  const list = document.getElementById(button.getAttribute('aria-controls') ?? '')
  if (!list) {
    throw new Error(`The dropdown "${button.textContent ?? ''}" did not open`)
  }
  return list
}

/**
 * Opens a Dropdown (components/Dropdown.tsx) and clicks a choice, found by its value or by its shown text,
 * the way user.selectOptions did for a native <select>.
 */
export async function chooseOption(user: UserEvent, button: HTMLElement, choice: string) {
  if (button.getAttribute('aria-expanded') !== 'true') {
    await user.click(button)
  }
  const options = within(listOf(button)).getAllByRole('option')
  const option = options.find((o) => o.dataset.value === choice || o.textContent === choice)
  if (!option) {
    throw new Error(`No choice "${choice}"; there are: ${options.map((o) => `${o.dataset.value ?? ''} (${o.textContent ?? ''})`).join(', ')}`)
  }
  await user.click(option)
}

/** Opens a Dropdown, reads its choices as [value, shown text], and closes it again with Escape. */
export async function readOptions(user: UserEvent, button: HTMLElement): Promise<Array<[string, string]>> {
  await user.click(button)
  const result = within(listOf(button))
    .getAllByRole('option')
    .map((o): [string, string] => [o.dataset.value ?? '', o.textContent ?? ''])
  await user.keyboard('{Escape}')
  return result
}
