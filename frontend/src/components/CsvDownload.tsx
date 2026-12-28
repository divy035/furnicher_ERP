import { useState } from 'react'
import { apiDownload } from '../api/apiClient'
import { ApiError, defaultMessage } from '../api/ApiError'
import { useIsAdmin } from '../auth/useAuth'
import { useT } from '../i18n/i18nContext'
import { saveFile } from '../lib/saveFile'

/**
 * "Download CSV" for a report. Only an Admin may download (the server refuses everyone else with 403 and
 * writes each download to the audit log), so Staff see a short explanation instead of the button.
 * The file is fetched with the access token and saved by the browser.
 */
export function CsvDownload({ path, label = 'Download CSV' }: { path: string; label?: string }) {
  const isAdmin = useIsAdmin()
  const t = useT()
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState<string | null>(null)

  if (!isAdmin) {
    return <p className="muted small">{t('Only an Admin can download CSV files.')}</p>
  }

  async function download() {
    setBusy(true)
    setError(null)
    try {
      saveFile(await apiDownload(path))
    } catch (caught) {
      setError(caught instanceof ApiError ? caught.message : defaultMessage(500))
    } finally {
      setBusy(false)
    }
  }

  return (
    <div className="csv-download">
      <button type="button" className="button button-outline" onClick={download} disabled={busy}>
        {busy ? t('Preparing file…') : t(label)}
      </button>
      {error && (
        <p className="field-error" role="alert">
          {t(error)}
        </p>
      )}
    </div>
  )
}
