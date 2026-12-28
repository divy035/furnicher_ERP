import { useEffect, useId, useRef, useState } from 'react'
import { Link } from 'react-router-dom'
import { LANGUAGES, useLanguage } from '../i18n/i18nContext'

/**
 * The ⚙ button at the top right. Opens a small panel with: Business details (business users only),
 * the language (English / ગુજરાતી / हिन्दी) and Log out. Closes with Escape, a click outside, or after a choice.
 */
export function SettingsMenu({
  showBusinessDetails,
  loggingOut,
  onLogout,
}: {
  showBusinessDetails: boolean
  loggingOut: boolean
  onLogout: () => void
}) {
  const { language, setLanguage, t } = useLanguage()
  const [open, setOpen] = useState(false)
  const boxRef = useRef<HTMLDivElement>(null)
  const buttonRef = useRef<HTMLButtonElement>(null)
  const panelId = useId()
  const languageLabelId = useId()

  useEffect(() => {
    if (!open) {
      return
    }
    function onPointerDown(event: PointerEvent) {
      if (boxRef.current && !boxRef.current.contains(event.target as Node)) {
        setOpen(false)
      }
    }
    function onKeyDown(event: KeyboardEvent) {
      if (event.key === 'Escape') {
        setOpen(false)
        buttonRef.current?.focus()
      }
    }
    document.addEventListener('pointerdown', onPointerDown)
    document.addEventListener('keydown', onKeyDown)
    return () => {
      document.removeEventListener('pointerdown', onPointerDown)
      document.removeEventListener('keydown', onKeyDown)
    }
  }, [open])

  return (
    <div className="settings-menu" ref={boxRef}>
      <button
        ref={buttonRef}
        type="button"
        className="settings-button"
        aria-label={t('Settings')}
        title={t('Settings')}
        aria-expanded={open}
        aria-controls={panelId}
        onClick={() => setOpen((value) => !value)}
      >
        <GearIcon />
      </button>

      {open && (
        <div id={panelId} className="settings-panel" role="group" aria-label={t('Settings')}>
          {showBusinessDetails && (
            <Link to="/settings" className="settings-item" onClick={() => setOpen(false)}>
              {t('Business details')}
            </Link>
          )}

          <div className="settings-section">
            <p id={languageLabelId} className="settings-section-title">
              {t('Language')}
            </p>
            <div role="radiogroup" aria-labelledby={languageLabelId} className="settings-languages">
              {LANGUAGES.map((option) => (
                <button
                  key={option.code}
                  type="button"
                  role="radio"
                  aria-checked={language === option.code}
                  lang={option.code}
                  className="settings-language"
                  onClick={() => setLanguage(option.code)}
                >
                  {option.label}
                </button>
              ))}
            </div>
          </div>

          <button type="button" className="settings-item settings-logout" onClick={onLogout} disabled={loggingOut}>
            {loggingOut ? t('Logging out…') : t('Log out')}
          </button>
        </div>
      )}
    </div>
  )
}

function GearIcon() {
  return (
    <svg viewBox="0 0 24 24" width="22" height="22" aria-hidden="true" focusable="false">
      <path
        fill="currentColor"
        d="M19.14 12.94a7.07 7.07 0 0 0 .05-.94 7.07 7.07 0 0 0-.05-.94l2.03-1.58a.48.48 0 0 0 .12-.61l-1.92-3.32a.49.49 0 0 0-.59-.22l-2.39.96a7.03 7.03 0 0 0-1.62-.94l-.36-2.54A.48.48 0 0 0 13.93 2h-3.86a.48.48 0 0 0-.48.41l-.36 2.54a7.36 7.36 0 0 0-1.62.94l-2.39-.96a.48.48 0 0 0-.59.22L2.71 8.47a.47.47 0 0 0 .12.61l2.03 1.58a7.4 7.4 0 0 0 0 1.88l-2.03 1.58a.48.48 0 0 0-.12.61l1.92 3.32c.12.22.37.29.59.22l2.39-.96c.5.38 1.04.7 1.62.94l.36 2.54c.05.24.25.41.48.41h3.86c.24 0 .44-.17.48-.41l.36-2.54a7.36 7.36 0 0 0 1.62-.94l2.39.96c.22.08.47 0 .59-.22l1.92-3.32a.48.48 0 0 0-.12-.61zM12 15.6A3.6 3.6 0 1 1 12 8.4a3.6 3.6 0 0 1 0 7.2z"
      />
    </svg>
  )
}
