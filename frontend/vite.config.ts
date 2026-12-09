import react from '@vitejs/plugin-react'
import { defineConfig } from 'vitest/config'

// Where the .NET API runs while you develop. This is read by the Vite dev server only
// (it is NOT a VITE_ variable, so it is never put into the code the browser downloads).
// Override with:  $env:API_PROXY_TARGET = "http://localhost:5080"
const apiTarget = process.env.API_PROXY_TARGET ?? 'https://localhost:7080'

// The browser talks to the Vite server (http://localhost:5173) and Vite forwards every
// /api/... request to the API. To the browser it is ONE site, which the refresh cookie
// (SameSite=Strict) requires. It also means no CORS configuration is needed.
const apiProxy = {
  '/api': {
    target: apiTarget,
    changeOrigin: true,
    // The .NET development certificate is self-signed, so Vite must accept it. Development only.
    secure: false,
  },
}

// https://vite.dev/config/
export default defineConfig({
  plugins: [react()],
  server: { port: 5173, strictPort: true, proxy: apiProxy },
  preview: { port: 4173, strictPort: true, proxy: apiProxy },
  test: {
    environment: 'jsdom',
    setupFiles: ['./src/test/setup.ts'],
    css: false,
  },
})
