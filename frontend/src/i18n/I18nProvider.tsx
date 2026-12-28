import { useCallback, useEffect, useMemo, useState, type ReactNode } from 'react'
import { fill, I18nContext, isLanguage, type Language, type TranslateValues } from './i18nContext'
import { translations } from './translations'

/**
 * The chosen language is remembered in this browser (localStorage, key below) so it also applies to the
 * login page. It is only a display preference: never a password, token or business data.
 */
export const LANGUAGE_STORAGE_KEY = 'furniture-khata-language'

function readSavedLanguage(): Language {
  try {
    const saved = window.localStorage.getItem(LANGUAGE_STORAGE_KEY)
    return isLanguage(saved) ? saved : 'en'
  } catch {
    return 'en' // storage switched off in the browser: just use English
  }
}

const column: Record<Exclude<Language, 'en'>, 0 | 1> = { gu: 0, hi: 1 }

export function I18nProvider({ children }: { children: ReactNode }) {
  const [language, setLanguageState] = useState<Language>(readSavedLanguage)

  const setLanguage = useCallback((next: Language) => {
    setLanguageState(next)
    try {
      if (next === 'en') {
        window.localStorage.removeItem(LANGUAGE_STORAGE_KEY)
      } else {
        window.localStorage.setItem(LANGUAGE_STORAGE_KEY, next)
      }
    } catch {
      // not saved; the choice still applies until the page is reloaded
    }
  }, [])

  useEffect(() => {
    document.documentElement.lang = language
  }, [language])

  const value = useMemo(() => {
    const t = (english: string, values?: TranslateValues) => {
      if (language === 'en') {
        return fill(english, values)
      }
      const translated = translations[english]?.[column[language]]
      return fill(translated || english, values)
    }
    return { language, setLanguage, t }
  }, [language, setLanguage])

  return <I18nContext.Provider value={value}>{children}</I18nContext.Provider>
}
