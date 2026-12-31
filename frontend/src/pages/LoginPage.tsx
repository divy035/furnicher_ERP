import { useState, type FormEvent, type ReactNode } from 'react'
import { Navigate, useLocation, useNavigate, useSearchParams } from 'react-router-dom'
import { ApiError, defaultMessage } from '../api/ApiError'
import { useAuth } from '../auth/useAuth'
import { APP_MARK_URL } from '../branding/tenantLogoContext'
import { safeRedirect } from '../auth/safeRedirect'
import { FullPageMessage } from '../components/FullPageMessage'
import { LANGUAGES, useLanguage } from '../i18n/i18nContext'

/** Worked out once when the app loads (the page is rebuilt on every visit anyway). */
const COPYRIGHT_YEAR = new Date().getFullYear()

/**
 * The login page: one light mint background for the whole screen, the OM INTERIOR story on the left (on a
 * phone it shrinks to the logo) and the sign-in form in a white card on the right. Everything on it works: there is no "remember me" box (the secure session cookie
 * already keeps you logged in) and no reset link (an Admin resets a forgotten password from the Users screen).
 */
export function LoginPage() {
  const { status, login } = useAuth()
  const { language, setLanguage, t } = useLanguage()
  const navigate = useNavigate()
  const location = useLocation()
  const destination = safeRedirect((location.state as { from?: unknown } | null)?.from)
  // A business can bookmark its own login link, e.g. /login?business=om-interior, so nobody has to type
  // the code every day. The business code is not saved in the browser (only the chosen screen language is).
  const [searchParams] = useSearchParams()

  const [tenantCode, setTenantCode] = useState(() => (searchParams.get('business') ?? '').trim().slice(0, 30))
  const [userName, setUserName] = useState('')
  const [password, setPassword] = useState('')
  const [showPassword, setShowPassword] = useState(false)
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
      await login(userName.trim(), password, tenantCode.trim().toLowerCase() || undefined)
      navigate(destination, { replace: true })
    } catch (caught) {
      setError(caught instanceof ApiError ? caught.message : defaultMessage(500))
      setPassword('') // never keep a wrong password sitting in the box
      setShowPassword(false)
      setSubmitting(false)
    }
  }

  return (
    <main className="login-page">
      <section className="login-brand" aria-label="OM INTERIOR">
        <div className="login-brand-top">
          <div className="login-brand-logo">
            <img src={APP_MARK_URL} alt="OM INTERIOR" className="login-brand-mark" width={56} height={56} />
            <div>
              <p className="login-brand-name">
                OM <span>INTERIOR</span>
              </p>
              <p className="login-brand-tagline">Design · Decor · Living</p>
            </div>
          </div>
        </div>

        <div className="login-brand-story">
          <p className="login-brand-pill">
            <SparkIcon />
            {t('Furniture & interior ERP')}
          </p>
          <p className="login-brand-headline">
            {t('Every order, every rupee,')}
            <br />
            <span className="login-brand-highlight">{t('in one place.')}</span>
          </p>
          <p className="login-brand-text">
            {t("Quotations, invoices, receipts, stock and every customer's khata: clear, safe and always up to date.")}
          </p>
          <ul className="login-points">
            <li className="login-point">
              <span className="login-point-icon">
                <ShieldIcon />
              </span>
              <span>
                <strong>{t('Safe & private')}</strong>
                <span>{t('Only your team can see it')}</span>
              </span>
            </li>
            <li className="login-point">
              <span className="login-point-icon login-point-icon-gold">
                <RupeeIcon />
              </span>
              <span>
                <strong>{t('Every rupee counted')}</strong>
                <span>{t('Khata always up to date')}</span>
              </span>
            </li>
          </ul>
        </div>

        <div className="login-brand-bottom">
          <ul className="login-brand-chips" aria-label={t('What you can do here')}>
            <Chip icon={<DocIcon />}>{t('Quotations')}</Chip>
            <Chip icon={<BillIcon />}>{t('Invoices')}</Chip>
            <Chip icon={<BookIcon />}>{t('Khata')}</Chip>
            <Chip icon={<BoxIcon />}>{t('Stock')}</Chip>
          </ul>
        </div>

        <FurnitureArt />
      </section>

      <section className="login-panel">
        <div className="login-languages" role="radiogroup" aria-label={t('Language')}>
          <GlobeIcon />
          {LANGUAGES.map((option) => (
            <button
              key={option.code}
              type="button"
              role="radio"
              aria-checked={language === option.code}
              lang={option.code}
              className="login-language"
              onClick={() => setLanguage(option.code)}
            >
              {option.label}
            </button>
          ))}
        </div>

        <div className="login-card">
          <form className="login-form" onSubmit={handleSubmit} noValidate>
            <p className="login-secure">
              <span className="login-secure-dot" aria-hidden="true" />
              {t('Secure sign in')}
            </p>
            <h1>{t('Welcome back')}</h1>
            <p className="login-lead">{t('Log in to continue.')}</p>

            {/* Always in the page, so a screen reader announces the message when it appears. */}
            <div className="form-error login-error" role="alert">
              {error && t(error)}
            </div>

            <div className="field login-field">
              <label htmlFor="tenantCode">{t('Business code')}</label>
              <div className="login-input">
                <BuildingIcon />
                <input
                  id="tenantCode"
                  name="tenantCode"
                  type="text"
                  autoComplete="organization"
                  autoCapitalize="none"
                  autoCorrect="off"
                  spellCheck={false}
                  maxLength={30}
                  placeholder="om-interior"
                  value={tenantCode}
                  onChange={(event) => setTenantCode(event.target.value)}
                  aria-describedby="tenantCode-hint"
                  disabled={submitting}
                  autoFocus={tenantCode === ''}
                />
              </div>
              <p id="tenantCode-hint" className="field-hint">
                {t('The short code of your business, e.g. om-interior. Leave it empty only if you are the platform owner.')}
              </p>
            </div>

            <div className="field login-field">
              <label htmlFor="userName">{t('User name')}</label>
              <div className="login-input">
                <UserIcon />
                <input
                  id="userName"
                  name="userName"
                  type="text"
                  autoComplete="username"
                  autoCapitalize="none"
                  autoCorrect="off"
                  spellCheck={false}
                  maxLength={256}
                  placeholder={t('Enter your user name')}
                  value={userName}
                  onChange={(event) => setUserName(event.target.value)}
                  aria-invalid={missingUserName}
                  disabled={submitting}
                  autoFocus={tenantCode !== ''}
                />
              </div>
            </div>

            <div className="field login-field">
              <label htmlFor="password">{t('Password')}</label>
              <div className="login-input">
                <LockIcon />
                <input
                  id="password"
                  name="password"
                  type={showPassword ? 'text' : 'password'}
                  autoComplete="current-password"
                  maxLength={256}
                  placeholder={t('Enter your password')}
                  value={password}
                  onChange={(event) => setPassword(event.target.value)}
                  aria-invalid={missingPassword}
                  disabled={submitting}
                />
                <button
                  type="button"
                  className="login-eye"
                  onClick={() => setShowPassword((shown) => !shown)}
                  aria-pressed={showPassword}
                  aria-controls="password"
                  disabled={submitting}
                >
                  <EyeIcon crossed={!showPassword} />
                  <span className="sr-only">{showPassword ? t('Hide password') : t('Show password')}</span>
                </button>
              </div>
              <p className="field-hint">{t('Forgot your password? Ask your Admin to reset it.')}</p>
            </div>

            <button type="submit" className="button button-primary login-submit" disabled={submitting}>
              {submitting ? t('Logging in…') : t('Log in')}
              {!submitting && <ArrowIcon />}
            </button>
          </form>

          <p className="login-footer">
            © {COPYRIGHT_YEAR} OM INTERIOR · {t('Furniture Khata')}
          </p>
        </div>
      </section>
    </main>
  )
}

function Chip({ icon, children }: { icon: ReactNode; children: ReactNode }) {
  return (
    <li className="login-chip">
      {icon}
      {children}
    </li>
  )
}

// ---------- small line icons (decoration only, hidden from screen readers) ----------

function Svg({ children, size = 20 }: { children: ReactNode; size?: number }) {
  return (
    <svg viewBox="0 0 24 24" width={size} height={size} fill="none" stroke="currentColor" strokeWidth="1.8" strokeLinecap="round" strokeLinejoin="round" aria-hidden="true" focusable="false">
      {children}
    </svg>
  )
}

const SparkIcon = () => (
  <Svg size={16}>
    <path d="M12 3v4M12 17v4M3 12h4M17 12h4M5.6 5.6l2.8 2.8M15.6 15.6l2.8 2.8M5.6 18.4l2.8-2.8M15.6 8.4l2.8-2.8" />
  </Svg>
)
const GlobeIcon = () => (
  <span className="login-globe">
    <Svg size={18}>
      <circle cx="12" cy="12" r="9" />
      <path d="M3 12h18M12 3c2.5 2.7 3.8 5.7 3.8 9s-1.3 6.3-3.8 9c-2.5-2.7-3.8-5.7-3.8-9S9.5 5.7 12 3z" />
    </Svg>
  </span>
)
const BuildingIcon = () => (
  <Svg>
    <path d="M4 21V5a2 2 0 0 1 2-2h8a2 2 0 0 1 2 2v16M16 9h2a2 2 0 0 1 2 2v10M3 21h18M8 7h4M8 11h4M8 15h4" />
  </Svg>
)
const UserIcon = () => (
  <Svg>
    <circle cx="12" cy="8" r="4" />
    <path d="M4 21c1.5-4 4.5-6 8-6s6.5 2 8 6" />
  </Svg>
)
const LockIcon = () => (
  <Svg>
    <rect x="5" y="10" width="14" height="11" rx="2" />
    <path d="M8 10V7a4 4 0 0 1 8 0v3" />
  </Svg>
)
const EyeIcon = ({ crossed }: { crossed: boolean }) => (
  <Svg>
    <path d="M2 12s3.6-7 10-7 10 7 10 7-3.6 7-10 7S2 12 2 12z" />
    <circle cx="12" cy="12" r="3" />
    {crossed && <path d="M4 4l16 16" />}
  </Svg>
)
const ArrowIcon = () => (
  <Svg size={18}>
    <path d="M5 12h14M13 6l6 6-6 6" />
  </Svg>
)
const DocIcon = () => (
  <Svg size={18}>
    <path d="M7 3h7l5 5v13H7zM14 3v5h5M10 13h6M10 17h6" />
  </Svg>
)
const BillIcon = () => (
  <Svg size={18}>
    <path d="M6 3h12v18l-3-2-3 2-3-2-3 2zM9 8h6M9 12h6" />
  </Svg>
)
const BookIcon = () => (
  <Svg size={18}>
    <path d="M4 5a2 2 0 0 1 2-2h13v16H6a2 2 0 0 0-2 2zM4 19V5M9 7h6" />
  </Svg>
)
const BoxIcon = () => (
  <Svg size={18}>
    <path d="M3 7l9-4 9 4-9 4zM3 7v10l9 4 9-4V7M12 11v10" />
  </Svg>
)
const ShieldIcon = () => (
  <Svg size={22}>
    <path d="M12 3l8 3.5v5.5c0 4.5-3.4 8-8 9-4.6-1-8-4.5-8-9V6.5z" />
    <path d="M9 12l2 2 4-4" />
  </Svg>
)
const RupeeIcon = () => (
  <Svg size={22}>
    <path d="M7 4h10M7 9h10M9 4c3.5 0 5.5 2 5.5 5S12.5 14 9 14H7l7 6" />
  </Svg>
)

/** A lamp, a sofa and a plant in thin lines: decoration for the brand side on a big screen only. */
function FurnitureArt() {
  return (
    <svg className="login-art" viewBox="0 0 300 200" fill="none" strokeWidth="2.2" strokeLinecap="round" strokeLinejoin="round" aria-hidden="true" focusable="false">
      <g className="login-art-gold">
        <path d="M40 30h40l-8 26H48z" />
        <path d="M262 172h24l-4-30h-16z" />
        <path d="M150 112h40" />
      </g>
      <g className="login-art-teal">
        <path d="M60 56v104M44 160h32" />
        <path className="login-art-fill" d="M100 120c0-12 8-18 18-18h104c10 0 18 6 18 18v14H100z" />
        <path className="login-art-fill" d="M92 126c0-8 12-8 12 0v26h132v-26c0-8 12-8 12 0v28c0 6-4 8-8 8H100c-4 0-8-2-8-8z" />
        <path d="M110 162v10M230 162v10" />
        <path d="M274 142c0-20-8-30-18-36M274 142c0-24 6-36 16-42M274 142c-2-14-12-20-22-20" />
        <path className="login-art-floor" d="M20 174h270" />
      </g>
    </svg>
  )
}
