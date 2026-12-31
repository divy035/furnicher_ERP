import {
  adminPassword, adminToken, adminUser, apiClient, createCustomer, createItem, expect, paymentBody, saleBody, test, uiLogin,
} from './support'

/**
 * The same screens on a phone, a tablet and a desktop: nothing may push the page sideways,
 * nothing may be cut off, and the buttons must stay big enough to tap.
 */
const sizes = [
  { name: 'phone', width: 375, height: 700 },
  { name: 'tablet', width: 768, height: 1000 },
  { name: 'desktop', width: 1280, height: 800 },
]

for (const size of sizes) {
  test.describe(`layout on a ${size.name} (${size.width}px)`, () => {
    test.use({ viewport: { width: size.width, height: size.height } })

    test('login page and every main screen fit the width, without sideways scrolling', async ({ page, request }) => {
      const admin = apiClient(request, await adminToken(request))
      const customer = await createCustomer(admin, { name: 'Layout Customer With A Fairly Long Name To Test Wrapping', openingBalance: { amount: 1234567.5, type: 'Due' } })
      const item = await createItem(admin, { name: 'Layout Item With A Fairly Long Name To Test Wrapping', stock: 50, price: 123456.5 })
      const sale = (await admin.post('/api/v1/sales', saleBody(customer.id, item.id, 3))).json
      const payment = (await admin.post('/api/v1/payments', paymentBody(customer.id, 99999.5))).json

      const noSidewaysScroll = async (label: string) => {
        const { scrollWidth, clientWidth } = await page.evaluate(() => ({
          scrollWidth: document.documentElement.scrollWidth,
          clientWidth: document.documentElement.clientWidth,
        }))
        expect(scrollWidth, `${label} on a ${size.name}: page is ${scrollWidth}px wide in a ${clientWidth}px window`).toBeLessThanOrEqual(clientWidth)
      }

      await page.goto('/login')
      await expect(page.getByRole('heading', { level: 1, name: 'Welcome back' })).toBeVisible()
      await noSidewaysScroll('login')

      await uiLogin(page, adminUser(), adminPassword())
      await noSidewaysScroll('dashboard')

      const screens: Array<[string, string, string | RegExp]> = [
        ['customers list', '/customers', 'Customers / Khata'],
        ['customer khata', `/customers/${customer.id}`, customer.name],
        ['new customer', '/customers/new', 'New customer'],
        ['items list', '/items', 'Items & stock'],
        ['item page', `/items/${item.id}`, item.name],
        ['new item', '/items/new', 'New item'],
        ['invoices list', '/sales', 'Invoices'],
        ['invoice', `/sales/${sale.id}`, `Invoice ${sale.invoiceNumber}`],
        ['receipts list', '/payments', 'Receipts'],
        ['receipt', `/payments/${payment.id}`, `Receipt ${payment.receiptNumber}`],
        ['new sale', `/customers/${customer.id}/sale`, /./],
        ['new payment', `/customers/${customer.id}/payment`, /./],
        ['outstanding report', '/reports/outstanding', /./],
        ['sales report', '/reports/sales', /./],
        ['receipts report', '/reports/receipts', /./],
        ['quotations list', '/quotations', 'Quotations'],
        ['new quotation', '/quotations/new', 'New quotation'],
        ['item categories', '/items/categories', 'Item categories'],
      ]
      for (const [label, path, heading] of screens) {
        await page.goto(path)
        await expect(page.getByRole('heading', { level: 1 }).first()).toBeVisible()
        if (typeof heading === 'string') {
          await expect(page.getByRole('heading', { level: 1, name: heading }).first()).toBeVisible()
        }
        await page.waitForLoadState('networkidle')
        await noSidewaysScroll(label)

        // nothing may be silently cut off at the edge of a table cell or a card
        const clipped = await page.evaluate(() =>
          [...document.querySelectorAll<HTMLElement>('td, th, .card, button, a')]
            .filter((el) => el.offsetParent !== null && el.scrollWidth > el.clientWidth + 1 && getComputedStyle(el).overflowX === 'hidden')
            .map((el) => (el.textContent ?? '').trim().slice(0, 40)),
        )
        expect(clipped, `${label}: text cut off`).toEqual([])
      }
    })

    test('buttons can be tapped: every visible button and menu link is at least 36px tall', async ({ page }) => {
      await uiLogin(page, adminUser(), adminPassword())
      const tooSmall = await page.evaluate(() =>
        [...document.querySelectorAll<HTMLElement>('button, .main-nav a, a.button, a.btn')]
          .filter((el) => el.offsetParent !== null)
          .map((el) => ({ text: (el.textContent ?? '').trim().slice(0, 30), height: Math.round(el.getBoundingClientRect().height) }))
          .filter((b) => b.height < 36),
      )
      expect(tooSmall).toEqual([])
    })

    test('the main menu is reachable', async ({ page }) => {
      await uiLogin(page, adminUser(), adminPassword())
      const nav = page.locator('.main-nav')
      // ERP-style menu: Dashboard, then the sales flow (quotation -> invoice -> receipt), masters and reports.
      const labels = ['Dashboard', 'Quotations', 'Invoices', 'Receipts', 'Customers / Khata', 'Items', 'Item categories', 'Who owes money', 'Sales by period', 'Money received']
      for (const label of labels) {
        const link = nav.getByRole('link', { name: label, exact: true })
        await link.scrollIntoViewIfNeeded() // on a phone the menu may need scrolling
        await expect(link).toBeVisible()
      }
    })
  })
}
