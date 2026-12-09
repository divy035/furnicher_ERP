/**
 * Holds the short-lived access token IN MEMORY ONLY (a plain variable).
 *
 * It is deliberately NOT saved in localStorage or sessionStorage: any script running on the page
 * (for example through a security hole in a library) could read those. A variable is gone when the
 * tab closes or reloads; the page then gets a new token silently from the refresh cookie, which
 * JavaScript cannot read at all (it is HttpOnly).
 */
let accessToken: string | null = null

export const tokenStore = {
  get: (): string | null => accessToken,
  set: (token: string): void => {
    accessToken = token
  },
  clear: (): void => {
    accessToken = null
  },
}
