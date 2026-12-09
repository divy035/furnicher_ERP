import { NavLink, Outlet } from 'react-router-dom'

/**
 * The frame around the three reports: a row of tabs and the report below. Every figure on these screens is
 * worked out by the server from the same khata the customer pages show, so the totals always agree.
 */
export function ReportsLayout() {
  return (
    <section aria-labelledby="reports-heading">
      <h1 id="reports-heading">Reports</h1>
      <nav aria-label="Report type" className="tabs">
        <NavLink to="/reports/outstanding">Who owes (outstanding)</NavLink>
        <NavLink to="/reports/sales">Sales report</NavLink>
        <NavLink to="/reports/receipts">Receipts report</NavLink>
      </nav>
      <Outlet />
    </section>
  )
}
