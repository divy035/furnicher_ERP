import { Navigate, Outlet, Route, Routes } from 'react-router-dom'
import { ProtectedRoute } from './auth/ProtectedRoute'
import { useIsSuperAdmin } from './auth/useAuth'
import { AppLayout } from './components/AppLayout'
import { AdjustmentFormPage } from './pages/customers/AdjustmentFormPage'
import { ChooseCustomerPage } from './pages/customers/ChooseCustomerPage'
import { DashboardPage } from './pages/dashboard/DashboardPage'
import { CustomerDetailPage } from './pages/customers/CustomerDetailPage'
import { CustomerFormPage } from './pages/customers/CustomerFormPage'
import { CustomersPage } from './pages/customers/CustomersPage'
import { PaymentFormPage } from './pages/customers/PaymentFormPage'
import { SaleFormPage } from './pages/customers/SaleFormPage'
import { CategoriesPage } from './pages/items/CategoriesPage'
import { ItemDetailPage } from './pages/items/ItemDetailPage'
import { ItemFormPage } from './pages/items/ItemFormPage'
import { ItemsPage } from './pages/items/ItemsPage'
import { LoginPage } from './pages/LoginPage'
import { NotFoundPage } from './pages/NotFoundPage'
import { PaymentDetailPage } from './pages/payments/PaymentDetailPage'
import { PaymentsPage } from './pages/payments/PaymentsPage'
import { PlatformPage } from './pages/platform/PlatformPage'
import { QuotationDetailPage } from './pages/quotations/QuotationDetailPage'
import { QuotationFormPage } from './pages/quotations/QuotationFormPage'
import { QuotationInvoicePage } from './pages/quotations/QuotationInvoicePage'
import { QuotationsPage } from './pages/quotations/QuotationsPage'
import { BusinessSettingsPage } from './pages/settings/BusinessSettingsPage'
import { OutstandingReport } from './pages/reports/OutstandingReport'
import { ReceiptsReport } from './pages/reports/ReceiptsReport'
import { ReportsLayout } from './pages/reports/ReportsLayout'
import { SalesReport } from './pages/reports/SalesReport'
import { SaleDetailPage } from './pages/sales/SaleDetailPage'
import { SalesPage } from './pages/sales/SalesPage'

/**
 * All screens. Everything except /login sits inside <ProtectedRoute>, so a visitor who is not logged in
 * is sent to the login page first (also for URLs that do not exist, just like the API answers 401
 * for unknown URLs). After login you land on the Dashboard.
 *
 *   /dashboard                       today's figures, latest invoices/quotations, biggest dues, quick start (home)
 *   /sales/new, /payments/new        step 1 of a new invoice / receipt: choose the customer
 *   /customers                       the customer list
 *   /customers/new                   add a customer
 *   /customers/:id                   one customer: details and khata (ledger)
 *   /customers/:id/edit              change a customer's details
 *   /customers/:id/sale              create an invoice for the customer
 *   /customers/:id/payment           record a payment from the customer
 *   /customers/:id/adjustment        add a khata adjustment (Admin)
 *
 *   /items                           the item list with stock
 *   /items/new                       add an item
 *   /items/categories                item categories
 *   /items/:id                       one item: details, receive/adjust stock, stock history
 *   /items/:id/edit                  change an item's details
 *
 *   /sales                           the invoice list
 *   /sales/:id                       one invoice (print, cancel for Admin)
 *   /payments                        the receipt list
 *   /payments/:id                    one receipt (print, reverse for Admin)
 *
 *   /quotations                      the quotation (estimate) list
 *   /quotations/new                  make a quotation (size in inches → Sq. Ft. → amount)
 *   /quotations/:id                  one quotation, printable like the business's letterhead
 *   /quotations/:id/edit             change a quotation (it never touches khata or stock; not once invoiced)
 *   /quotations/:id/invoice          make an invoice from it: same lines, same total (step 2 of the sales flow)
 *   /settings                        business details printed on quotations (Admin edits)
 *
 *   /reports/outstanding             who owes money
 *   /reports/sales                   sales per day or month
 *   /reports/receipts                money received per day or month
 *
 *   /platform                        Super Admin only: explains that businesses (tenants) are managed through
 *                                    the API (/api/v1/tenants, Swagger); there is no business screen in the app
 *
 * The platform Super Admin has no business, so every business screen sends them to /platform,
 * and a business user who opens /platform/... sees "Page not found". The server enforces the same rules.
 *
 * What a Staff user may NOT do (cancel an invoice, reverse a payment, adjust stock or the khata, see cost
 * prices, download CSV) is hidden here, but the real protection is the server, which checks the role on every request.
 */
export function App() {
  return (
    <Routes>
      <Route path="/login" element={<LoginPage />} />

      <Route element={<ProtectedRoute />}>
        <Route element={<AppLayout />}>
          <Route index element={<HomeRedirect />} />

          <Route path="platform" element={<SuperAdminOnly />}>
            <Route index element={<PlatformPage />} />
          </Route>

          <Route element={<BusinessOnly />}>
            <Route path="dashboard" element={<DashboardPage />} />

            <Route path="customers" element={<CustomersPage />} />
            <Route path="customers/new" element={<CustomerFormPage />} />
            <Route path="customers/:customerId" element={<CustomerDetailPage />} />
            <Route path="customers/:customerId/edit" element={<CustomerFormPage />} />
            <Route path="customers/:customerId/sale" element={<SaleFormPage />} />
            <Route path="customers/:customerId/payment" element={<PaymentFormPage />} />
            <Route path="customers/:customerId/adjustment" element={<AdjustmentFormPage />} />

            <Route path="items" element={<ItemsPage />} />
            <Route path="items/new" element={<ItemFormPage />} />
            <Route path="items/categories" element={<CategoriesPage />} />
            <Route path="items/:itemId" element={<ItemDetailPage />} />
            <Route path="items/:itemId/edit" element={<ItemFormPage />} />

            <Route path="sales" element={<SalesPage />} />
            <Route path="sales/new" element={<ChooseCustomerPage key="sale" kind="sale" />} />
            <Route path="sales/:saleId" element={<SaleDetailPage />} />
            <Route path="payments" element={<PaymentsPage />} />
            <Route path="payments/new" element={<ChooseCustomerPage key="payment" kind="payment" />} />
            <Route path="payments/:paymentId" element={<PaymentDetailPage />} />

            <Route path="quotations" element={<QuotationsPage />} />
            <Route path="quotations/new" element={<QuotationFormPage />} />
            <Route path="quotations/:quotationId" element={<QuotationDetailPage />} />
            <Route path="quotations/:quotationId/edit" element={<QuotationFormPage />} />
            <Route path="quotations/:quotationId/invoice" element={<QuotationInvoicePage />} />

            <Route path="settings" element={<BusinessSettingsPage />} />

            <Route path="reports" element={<ReportsLayout />}>
              <Route index element={<Navigate to="outstanding" replace />} />
              <Route path="outstanding" element={<OutstandingReport />} />
              <Route path="sales" element={<SalesReport />} />
              <Route path="receipts" element={<ReceiptsReport />} />
            </Route>
          </Route>

          <Route path="*" element={<NotFoundPage />} />
        </Route>
      </Route>
    </Routes>
  )
}

/** After login: business users start at the Dashboard, the Super Admin at the platform page. */
function HomeRedirect() {
  return <Navigate to={useIsSuperAdmin() ? '/platform' : '/dashboard'} replace />
}

/** Business screens. The Super Admin has no business data, so they are sent to their own page. */
function BusinessOnly() {
  return useIsSuperAdmin() ? <Navigate to="/platform" replace /> : <Outlet />
}

/** Platform screens: only for the Super Admin (others see "Page not found", like an unknown URL). */
function SuperAdminOnly() {
  return useIsSuperAdmin() ? <Outlet /> : <NotFoundPage />
}
