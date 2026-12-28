import { createContext, useContext } from 'react'

/**
 * The logged-in business's own logo, as an object URL (blob:...) the browser can show in an <img>.
 * null while it loads, when the business has no logo, or when it could not be loaded.
 * It is fetched once per login by <TenantLogoProvider> (inside the app frame) and shared by the
 * header and the printable quotation.
 */
export const TenantLogoContext = createContext<string | null>(null)

export function useTenantLogoUrl(): string | null {
  return useContext(TenantLogoContext)
}

/** The OM INTERIOR files that ship with the app (folder frontend/public/brand). */
export const APP_LOGO_URL = '/brand/om-interior-logo.svg'
export const APP_MARK_URL = '/brand/om-interior-mark.svg'
