import { useEffect, useState, type ReactNode } from 'react'
import { apiImage } from '../api/apiClient'
import { useAuth } from '../auth/useAuth'
import { TenantLogoContext, useTenantLogoUrl } from './tenantLogoContext'

/**
 * Loads the logged-in business's logo (GET /api/v1/branding/logo, with the access token) when the server
 * said it has one (user.tenant.hasLogo), and shares it with the screens below. The image is kept only in
 * memory as an object URL: nothing is saved in the browser's storage.
 */
export function TenantLogoProvider({ children }: { children: ReactNode }) {
  const { user } = useAuth()
  const tenantId = user?.tenant?.hasLogo ? user.tenant.id : null
  const [logo, setLogo] = useState<{ tenantId: string; url: string } | null>(null)

  useEffect(() => {
    if (tenantId === null) {
      return
    }
    const controller = new AbortController()
    let url: string | null = null
    apiImage('/api/v1/branding/logo', { signal: controller.signal })
      .then((blob) => {
        url = URL.createObjectURL(blob)
        setLogo({ tenantId, url })
      })
      .catch(() => {
        // No logo is not an error worth showing: the business name is still there.
      })
    return () => {
      controller.abort()
      if (url !== null) {
        URL.revokeObjectURL(url)
      }
      setLogo(null)
    }
  }, [tenantId])

  // Never show a previous business's logo after a different login.
  const current = logo !== null && logo.tenantId === tenantId ? logo.url : null
  return <TenantLogoContext.Provider value={current}>{children}</TenantLogoContext.Provider>
}

/** The business's logo, or nothing when it has none. */
export function TenantLogo({ className, alt }: { className?: string; alt: string }) {
  const url = useTenantLogoUrl()
  return url === null ? null : <img src={url} alt={alt} className={className} />
}
