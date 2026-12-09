import { useState, type FormEvent } from 'react'
import { Navigate, useLocation, useNavigate } from 'react-router-dom'
import { ApiError, defaultMessage } from '../api/ApiError'
import { useAuth } from '../auth/useAuth'
import { safeRedirect } from '../auth/safeRedirect'
import { FullPageMessage } from '../components/FullPageMessage'

export function LoginPage() {
  const { status, login } = useAuth()
  const navigate = useNavigate()
  const location = useLocation()
  const destination = safeRedirect((location.state as { from?: unknown } | null)?.from)

  const [userName, setUserName] = useState('')
  const [password, setPassword] = useState('')
  const [submitting, setSubmitting] = useState(false)
  const [error, setError] = useState<string | null>(null)

  if (status === 'loading') {
    return <FullPageMessage>Loading…</FullPageMessage>
  }
  if (status === 'authenticated') {
    return <Navigate to={destination} replace />
  }

  const missingUserName = error !== null && userName.trim() === ''
  const missingPassword = error !== null && password === ''

  async function handleSubmit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    if (submitting) {
      return
    }
    if (userName.trim() === '' || password === '') {
      setError('Enter your user name and password.')
      return
    }

    setSubmitting(true)
    setError(null)
    try {
      await login(userName.trim(), password)
      navigate(destination, { replace: true })
    } catch (caught) {
      setError(caught instanceof ApiError ? caught.message : defaultMessage(500))
      setPassword('') // never keep a wrong password sitting in the box
      setSubmitting(false)
    }
  }

  return (
    <main className="login-page">
      <form className="card login-card" onSubmit={handleSubmit} noValidate>
        <h1>Furniture Khata</h1>
        <p className="muted">Log in to continue.</p>

        <div className="field">
          <label htmlFor="userName">User name</label>
          <input
            id="userName"
            name="userName"
            type="text"
            autoComplete="username"
            autoCapitalize="none"
            autoCorrect="off"
            spellCheck={false}
            maxLength={256}
            value={userName}
            onChange={(event) => setUserName(event.target.value)}
            aria-invalid={missingUserName}
            disabled={submitting}
            autoFocus
          />
        </div>

        <div className="field">
          <label htmlFor="password">Password</label>
          <input
            id="password"
            name="password"
            type="password"
            autoComplete="current-password"
            maxLength={256}
            value={password}
            onChange={(event) => setPassword(event.target.value)}
            aria-invalid={missingPassword}
            disabled={submitting}
          />
        </div>

        {/* Always in the page, so a screen reader announces the message when it appears. */}
        <div className="form-error" role="alert">
          {error}
        </div>

        <button type="submit" className="button button-primary" disabled={submitting}>
          {submitting ? 'Logging in…' : 'Log in'}
        </button>
      </form>
    </main>
  )
}
