import { render, screen } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { StrictMode } from 'react'
import { MemoryRouter } from 'react-router-dom'
import { App } from '../App'
import { AuthProvider } from '../auth/AuthProvider'
import { I18nProvider } from '../i18n/I18nProvider'
import type { UserSummary } from '../api/types'
import { jsonResponse, sampleSession, sampleUser, type FakeHandler } from './fakeApi'
import { LocationDisplay } from './LocationDisplay'

// The page tests run the WHOLE app (routes, login state, layout) against a fake server, inside
// React.StrictMode exactly like main.tsx. Only the network is fake.

export type Entry = string | { pathname: string; state?: unknown }

export function renderApp(initialEntries: Entry[] = ['/']) {
  const user = userEvent.setup()
  render(
    <StrictMode>
      <MemoryRouter initialEntries={initialEntries}>
        <I18nProvider>
          <AuthProvider>
            <App />
            <LocationDisplay />
          </AuthProvider>
        </I18nProvider>
      </MemoryRouter>
    </StrictMode>,
  )
  return user
}

export type User = ReturnType<typeof userEvent.setup>

export const currentPath = () => screen.getByTestId('location').textContent
/** The router state of the current page as JSON text ("null" when there is none). */
export const currentState = () => screen.getByTestId('location').getAttribute('data-state')

/** Handlers for a visitor who already has a valid session (as an Admin unless another user is given). */
export function sessionHandlers(user: UserSummary = sampleUser): Record<string, FakeHandler> {
  return {
    'POST /api/v1/auth/refresh': () => jsonResponse(200, sampleSession('t1', user)),
    'POST /api/v1/auth/logout': () => jsonResponse(204),
  }
}

export const staffUser: UserSummary = { ...sampleUser, userName: 'helper', fullName: 'Shop Helper', roles: ['Staff'] }

/** A page's main heading (level 1) by exact name. */
export const findHeading = (name: string | RegExp) => screen.findByRole('heading', { level: 1, name })
