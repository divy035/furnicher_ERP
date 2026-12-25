import { defineConfig } from '@playwright/test'

/**
 * End-to-end tests. They are started by ..\run-e2e.ps1, which:
 *   1. builds a release (the API + the built web app, exactly what would be deployed),
 *   2. creates a throw-away database (FurnitureBusiness_E2E) with the real "migrate" command,
 *   3. starts the server in PRODUCTION mode over HTTPS (a throw-away self-signed certificate),
 *   4. runs these tests in a real browser, then removes the throw-away database and certificate.
 * The addresses and the admin login come in through environment variables (see tests/support.ts).
 *
 * Two projects, because they need the server in two different set-ups:
 *   main        = everything except the rate-limit test (login limits are raised so the suite is not throttled)
 *   rate-limit  = only the rate-limit test, against a server that uses the REAL default limits
 */
export default defineConfig({
  testDir: './tests',
  fullyParallel: false,
  workers: 1, // one shared database, so tests run one after another
  retries: 0, // a flaky pass is not a pass
  timeout: 90_000,
  expect: { timeout: 10_000 },
  reporter: [['list'], ['html', { open: 'never', outputFolder: 'playwright-report' }]],
  outputDir: 'test-results',
  use: {
    baseURL: process.env.E2E_BASE_URL ?? 'https://localhost:7443',
    ignoreHTTPSErrors: true, // the throw-away certificate is self-signed
    channel: process.env.E2E_BROWSER_CHANNEL ?? 'msedge', // the Edge/Chrome that is already installed
    acceptDownloads: true,
    actionTimeout: 15_000,
    trace: 'retain-on-failure',
    screenshot: 'only-on-failure',
  },
  projects: [
    { name: 'main', testIgnore: /09-rate-limit/ },
    { name: 'rate-limit', testMatch: /09-rate-limit/ },
  ],
})
