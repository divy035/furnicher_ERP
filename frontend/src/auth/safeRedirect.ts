/** "/" sends business users to the Dashboard and the Super Admin to the platform page (see App.tsx). */
export const AFTER_LOGIN_PATH = '/'

/**
 * Decides where to go after login. Only a path inside THIS app is accepted ("/customers?x=1").
 * Anything else (another website, "//evil.com", "/\evil.com", "javascript:...") falls back to the default,
 * so a crafted link can never use the login page to send someone to another site (open redirect).
 */
export function safeRedirect(target: unknown): string {
  if (typeof target !== 'string' || target.length === 0 || target.length > 2000) {
    return AFTER_LOGIN_PATH
  }
  // Must start with exactly one "/". Browsers read "//host" and "/\host" as another site.
  if (!target.startsWith('/') || target.startsWith('//') || target.startsWith('/\\')) {
    return AFTER_LOGIN_PATH
  }
  for (const character of target) {
    const code = character.charCodeAt(0)
    if (code < 32 || code === 127 || character === '\\') {
      return AFTER_LOGIN_PATH
    }
  }
  const path = target.split(/[?#]/)[0]
  if (path === '/login') {
    return AFTER_LOGIN_PATH
  }
  return target
}
