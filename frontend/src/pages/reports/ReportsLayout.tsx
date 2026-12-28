import { NavLink, Outlet } from 'react-router-dom'
import { useT } from '../../i18n/i18nContext'

/**
 * The frame around the three reports: a row of tabs and the report below. Every figure on these screens is
 * worked out by the server from the same khata the customer pages show, so the totals always agree.
 */
export function ReportsLayout() {
  const t = useT()
  return (
    <section aria-labelledby="reports-heading">
      <h1 id="reports-heading">{t('Reports')}</h1>
      <nav aria-label={t('Report type')} className="tabs">
        <NavLink to="/reports/outstanding">{t('Who owes (outstanding)')}</NavLink>
        <NavLink to="/reports/sales">{t('Sales report')}</NavLink>
        <NavLink to="/reports/receipts">{t('Receipts report')}</NavLink>
      </nav>
      <Outlet />
    </section>
  )
}
