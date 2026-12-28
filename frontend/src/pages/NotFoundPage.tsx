import { Link } from 'react-router-dom'
import { useT } from '../i18n/i18nContext'

export function NotFoundPage() {
  const t = useT()
  return (
    <section>
      <h1>{t('Page not found')}</h1>
      <p className="muted">{t('This page does not exist.')}</p>
      <p>
        <Link to="/customers">{t('Go to Customers / Khata')}</Link>
      </p>
    </section>
  )
}
