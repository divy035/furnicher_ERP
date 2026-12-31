import { fireEvent, render, screen, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { useState } from 'react'
import { describe, expect, it, vi } from 'vitest'
import { addDays, formatDate, todayInIndia } from '../lib/dates'
import { TextField } from './FormFields'

function Harness({ start = '2026-03-15', max, required, onChange }: { start?: string; max?: string; required?: boolean; onChange?: (value: string) => void }) {
  const [value, setValue] = useState(start)
  return (
    <div>
      <TextField
        id="when"
        label="Payment date"
        type="date"
        value={value}
        max={max}
        required={required}
        onChange={(next) => {
          setValue(next)
          onChange?.(next)
        }}
      />
      <output data-testid="value">{value}</output>
      <button type="button">Elsewhere</button>
    </div>
  )
}

const box = () => screen.getByLabelText(/^Payment date/)
const calendar = () => screen.getByRole('dialog', { name: 'Choose a date' })
const opener = () => screen.getByRole('button', { name: 'Open the calendar' })

describe('DateField (the date box with its own calendar)', () => {
  it('shows the date the Indian way, "15 Mar 2026", with the weekday', () => {
    render(<Harness />)
    expect(box()).toHaveValue('15 Mar 2026')
    expect(screen.getByText('Sun')).toBeInTheDocument()
  })

  it('reads a typed date, day first, and also the yyyy-MM-dd form', () => {
    const onChange = vi.fn()
    render(<Harness onChange={onChange} />)
    fireEvent.change(box(), { target: { value: '01-04-2026' } })
    expect(onChange).toHaveBeenLastCalledWith('2026-04-01')
    fireEvent.change(box(), { target: { value: '2026-12-01' } })
    expect(onChange).toHaveBeenLastCalledWith('2026-12-01')
    fireEvent.blur(box())
    expect(box()).toHaveValue('01 Dec 2026')
  })

  it('marks a half-typed or impossible date, and goes back to the last good date when left', async () => {
    const onChange = vi.fn()
    render(<Harness onChange={onChange} />)
    fireEvent.change(box(), { target: { value: '31-02-2026' } })
    expect(onChange).not.toHaveBeenCalled()
    expect(box()).toHaveAttribute('aria-invalid', 'true')
    fireEvent.blur(box())
    expect(box()).toHaveValue('15 Mar 2026')
    expect(box()).not.toHaveAttribute('aria-invalid')
  })

  it('opens a calendar of the chosen month; a click picks the day and closes it', async () => {
    const user = userEvent.setup()
    render(<Harness />)
    await user.click(opener())

    expect(within(calendar()).getByRole('button', { name: /^March 2026/ })).toBeInTheDocument()
    const chosen = within(calendar()).getByRole('button', { name: 'Sunday, 15 March 2026' })
    expect(chosen).toHaveAttribute('aria-pressed', 'true')
    expect(chosen).toHaveFocus()

    await user.click(within(calendar()).getByRole('button', { name: 'Friday, 20 March 2026' }))
    expect(screen.queryByRole('dialog')).not.toBeInTheDocument()
    expect(screen.getByTestId('value')).toHaveTextContent('2026-03-20')
    expect(opener()).toHaveFocus()
  })

  it('moves with the keyboard: arrows a day or a week, Page Down a month, Enter picks', async () => {
    const user = userEvent.setup()
    render(<Harness />)
    await user.click(opener())
    await user.keyboard('{ArrowRight}{ArrowDown}')
    expect(within(calendar()).getByRole('button', { name: 'Monday, 23 March 2026' })).toHaveFocus()
    await user.keyboard('{PageDown}')
    expect(within(calendar()).getByRole('button', { name: /^April 2026/ })).toBeInTheDocument()
    expect(within(calendar()).getByRole('button', { name: 'Thursday, 23 April 2026' })).toHaveFocus()
    await user.keyboard('{Enter}')
    expect(screen.getByTestId('value')).toHaveTextContent('2026-04-23')
  })

  it('Escape closes the calendar without changing the date', async () => {
    const user = userEvent.setup()
    render(<Harness />)
    await user.click(opener())
    await user.keyboard('{ArrowRight}{Escape}')
    expect(screen.queryByRole('dialog')).not.toBeInTheDocument()
    expect(screen.getByTestId('value')).toHaveTextContent('2026-03-15')
  })

  it('the arrows change the month, and the month name opens a month-and-year view', async () => {
    const user = userEvent.setup()
    render(<Harness />)
    await user.click(opener())
    await user.click(screen.getByRole('button', { name: 'Previous month' }))
    expect(within(calendar()).getByRole('button', { name: /^February 2026/ })).toBeInTheDocument()

    await user.click(within(calendar()).getByRole('button', { name: /^February 2026/ }))
    await user.click(screen.getByRole('button', { name: 'Previous year' }))
    await user.click(within(calendar()).getByRole('button', { name: 'August' }))
    await user.click(within(calendar()).getByRole('button', { name: 'Sunday, 10 August 2025' }))
    expect(screen.getByTestId('value')).toHaveTextContent('2025-08-10')
  })

  it('a date after the latest allowed one cannot be picked, and Next month stops there', async () => {
    const user = userEvent.setup()
    const today = todayInIndia()
    render(<Harness start={today} max={today} />)
    await user.click(opener())
    expect(screen.getByRole('button', { name: 'Next month' })).toBeDisabled()
    const tomorrow = addDays(today, 1)
    const tomorrowButton = calendar().querySelector(`[data-date="${tomorrow}"]`)
    if (tomorrowButton) {
      expect(tomorrowButton).toBeDisabled()
    }
  })

  it('Today and Yesterday are one click; Clear only when the date is not required', async () => {
    const user = userEvent.setup()
    const { unmount } = render(<Harness start="2026-01-01" />)
    await user.click(opener())
    await user.click(within(calendar()).getByRole('button', { name: 'Yesterday' }))
    expect(screen.getByTestId('value')).toHaveTextContent(addDays(todayInIndia(), -1))
    expect(screen.getByText('Yesterday')).toBeInTheDocument() // the little tag in the box

    await user.click(opener())
    await user.click(within(calendar()).getByRole('button', { name: 'Today' }))
    expect(box()).toHaveValue(formatDate(todayInIndia()))

    await user.click(opener())
    await user.click(within(calendar()).getByRole('button', { name: 'Clear' }))
    expect(box()).toHaveValue('')
    unmount()

    render(<Harness required />)
    await user.click(opener())
    expect(within(calendar()).queryByRole('button', { name: 'Clear' })).not.toBeInTheDocument()
  })

  it('a click outside closes the calendar', async () => {
    const user = userEvent.setup()
    render(<Harness />)
    await user.click(opener())
    await user.click(screen.getByRole('button', { name: 'Elsewhere' }))
    expect(screen.queryByRole('dialog')).not.toBeInTheDocument()
  })

  it('when the screen clears the date itself, the box is empty (no leftover typed text)', () => {
    function Clearable() {
      const [value, setValue] = useState('')
      return (
        <>
          <TextField id="from" label="From date" type="date" value={value} onChange={setValue} />
          <button type="button" onClick={() => setValue('')}>
            Clear filters
          </button>
        </>
      )
    }
    render(<Clearable />)
    fireEvent.change(screen.getByLabelText('From date'), { target: { value: '2026-12-01' } })
    fireEvent.click(screen.getByRole('button', { name: 'Clear filters' }))
    expect(screen.getByLabelText('From date')).toHaveValue('')
  })
})
