import { useState } from 'react'
import { apiDownload } from '../api/apiClient'
import { ApiError, defaultMessage } from '../api/ApiError'
import { useIsAdmin } from '../auth/useAuth'
import { useT } from '../i18n/i18nContext'
import { saveFile } from '../lib/saveFile'

type Format = 'xlsx' | 'pdf'

const FORMATS: { format: Format; label: string; accept: string }[] = [
  { format: 'xlsx', label: 'Excel', accept: 'application/vnd.openxmlformats-officedocument.spreadsheetml.sheet' },
  { format: 'pdf', label: 'PDF', accept: 'application/pdf' },
]

interface ExportButtonsProps {
  /** The address without the ending, e.g. "/api/v1/sales/{id}/export" or "/api/v1/reports/sales". */
  base: string
  /** The same filters the screen uses (without "?"), so the file matches what is shown. */
  query?: string
  /** Whole lists and reports: only an Admin may download them (the server refuses everyone else). */
  adminOnly?: boolean
  /** Fallback file name stem, used only if the server sends none. */
  fileStem?: string
}

/**
 * "Excel" and "PDF" download buttons. The files are made by the server, always in English, with the business
 * letterhead. They are fetched with the access token (a plain link would not send it) and saved by the browser.
 */
export function ExportButtons({ base, query = '', adminOnly = false, fileStem = 'export' }: ExportButtonsProps) {
  const isAdmin = useIsAdmin()
  const t = useT()
  const [busy, setBusy] = useState<Format | null>(null)
  const [error, setError] = useState<string | null>(null)

  if (adminOnly && !isAdmin) {
    return null
  }

  async function download(format: Format, accept: string) {
    setBusy(format)
    setError(null)
    try {
      const path = `${base}.${format}${query ? `?${query}` : ''}`
      saveFile(await apiDownload(path, { accept, fallbackName: `${fileStem}.${format}` }))
    } catch (caught) {
      setError(caught instanceof ApiError ? caught.message : defaultMessage(500))
    } finally {
      setBusy(null)
    }
  }

  return (
    <div className="export-buttons no-print" role="group" aria-label={t('Download as a file')}>
      <span className="muted small">{t('Download:')}</span>
      {FORMATS.map(({ format, label, accept }) => (
        <button
          key={format}
          type="button"
          className="button button-outline button-small"
          onClick={() => void download(format, accept)}
          disabled={busy !== null}
          aria-label={t('Download {format} file', { format: label })}
        >
          {busy === format ? t('Preparing file…') : label}
        </button>
      ))}
      {error && (
        <p className="field-error" role="alert">
          {t(error)}
        </p>
      )}
    </div>
  )
}
