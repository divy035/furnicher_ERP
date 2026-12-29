import { render, screen, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { useState } from 'react'
import { describe, expect, it, vi } from 'vitest'
import { Dropdown } from './Dropdown'

const industries = [
  { value: '', label: '— Select industry —' },
  { value: 'mfg', label: 'Manufacturing' },
  { value: 'dist', label: 'Distribution / Wholesale' },
  { value: 'retail', label: 'Retail' },
  { value: 'trade', label: 'Trading' },
  { value: 'svc', label: 'Services' },
]

function Harness({ onSubmit = () => {} }: { onSubmit?: () => void }) {
  const [value, setValue] = useState('svc')
  return (
    <form
      onSubmit={(event) => {
        event.preventDefault()
        onSubmit()
      }}
    >
      <label id="industry-label" htmlFor="industry">
        Industry
      </label>
      <Dropdown id="industry" labelId="industry-label" options={industries} value={value} onChange={setValue} />
      <button type="button">Elsewhere</button>
    </form>
  )
}

const button = () => screen.getByRole('combobox', { name: 'Industry' })
const list = () => screen.getByRole('listbox', { name: 'Industry' })

describe('Dropdown', () => {
  it('shows the chosen value and opens with a search box inside, the current choice highlighted', async () => {
    const user = userEvent.setup()
    render(<Harness />)

    expect(button()).toHaveTextContent('Services')
    expect(button()).toHaveAttribute('aria-expanded', 'false')
    await user.click(button())

    expect(button()).toHaveAttribute('aria-expanded', 'true')
    expect(screen.getByRole('textbox', { name: 'Type to filter' })).toHaveFocus()
    expect(within(list()).getAllByRole('option')).toHaveLength(6)
    expect(within(list()).getByRole('option', { selected: true })).toHaveTextContent('Services')
    expect(screen.getByText('6 of 6')).toBeInTheDocument()
    expect(screen.getByText('↑↓ move · Enter select · Esc close')).toBeInTheDocument()
  })

  it('typing narrows the choices, and ↓ + Enter picks one and closes', async () => {
    const user = userEvent.setup()
    render(<Harness />)

    await user.click(button())
    await user.keyboard('d')
    expect(within(list()).getAllByRole('option').map((o) => o.textContent)).toEqual([
      '— Select industry —',
      'Distribution / Wholesale',
      'Trading',
    ])
    expect(screen.getByText('3 of 6')).toBeInTheDocument()

    await user.keyboard('{ArrowDown}{Enter}')
    expect(button()).toHaveTextContent('Distribution / Wholesale')
    expect(button()).toHaveAttribute('data-value', 'dist')
    expect(screen.queryByRole('listbox')).not.toBeInTheDocument()
    expect(button()).toHaveFocus()
  })

  it('a click on a choice picks it', async () => {
    const user = userEvent.setup()
    render(<Harness />)

    await user.click(button())
    await user.click(within(list()).getByRole('option', { name: 'Retail' }))

    expect(button()).toHaveTextContent('Retail')
  })

  it('Escape closes without changing the value; Enter inside the list never submits the form', async () => {
    const onSubmit = vi.fn()
    const user = userEvent.setup()
    render(<Harness onSubmit={onSubmit} />)

    await user.click(button())
    await user.keyboard('zzz')
    expect(screen.getByText('Nothing matches “zzz”.')).toBeInTheDocument()
    await user.keyboard('{Enter}')
    expect(onSubmit).not.toHaveBeenCalled()

    await user.keyboard('{Escape}')
    expect(screen.queryByRole('listbox')).not.toBeInTheDocument()
    expect(button()).toHaveTextContent('Services')
    expect(button()).toHaveFocus()
  })

  it('↓ on the closed button opens it; a click outside or the × closes it', async () => {
    const user = userEvent.setup()
    render(<Harness />)

    button().focus()
    await user.keyboard('{ArrowDown}')
    expect(list()).toBeInTheDocument()

    await user.click(screen.getByRole('button', { name: 'Elsewhere' }))
    expect(screen.queryByRole('listbox')).not.toBeInTheDocument()

    await user.click(button())
    await user.click(screen.getByRole('button', { name: 'Close the list' }))
    expect(screen.queryByRole('listbox')).not.toBeInTheDocument()
    expect(button()).toHaveTextContent('Services')
  })

  it('a click on its label opens it, and a disabled one does not open', async () => {
    const user = userEvent.setup()
    const { rerender } = render(<Harness />)

    await user.click(screen.getByText('Industry'))
    expect(list()).toBeInTheDocument()

    rerender(<Dropdown label="Mode" options={industries} value="svc" onChange={() => {}} disabled />)
    const disabled = screen.getByRole('combobox', { name: 'Mode' })
    await user.click(disabled)
    expect(disabled).toHaveAttribute('aria-expanded', 'false')
  })
})
