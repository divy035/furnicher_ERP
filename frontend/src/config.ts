// Public settings only. Everything here is visible to anyone who opens the site, so no secrets.

/**
 * Base URL of the API.
 * Empty (the default) = same site: the browser calls "/api/v1/..." and the Vite dev server (or the
 * production web server) forwards it to the .NET API. The refresh-token cookie is SameSite=Strict,
 * so the app and the API must look like one site to the browser.
 */
export const API_BASE_URL: string = (import.meta.env.VITE_API_BASE_URL ?? '').replace(/\/+$/, '')
