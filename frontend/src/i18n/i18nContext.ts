import { createContext, useContext } from 'react'

/** The languages the screens can be shown in. English is the default and the fallback. */
export type Language = 'en' | 'gu' | 'hi'

export const LANGUAGES: ReadonlyArray<{ code: Language; label: string; englishName: string }> = [
  { code: 'en', label: 'English', englishName: 'English' },
  { code: 'gu', label: 'ગુજરાતી', englishName: 'Gujarati' },
  { code: 'hi', label: 'हिन्दी', englishName: 'Hindi' },
]

export function isLanguage(value: unknown): value is Language {
  return value === 'en' || value === 'gu' || value === 'hi'
}

export type TranslateValues = Record<string, string | number>

/**
 * Translates one English text. The English text itself is the key, so a text without a translation simply
 * stays in English. "{name}" parts are filled from `values`, e.g. t('Showing {from}-{to} of {total}', {...}).
 */
export type Translate = (english: string, values?: TranslateValues) => string

export interface I18nValue {
  language: Language
  setLanguage: (language: Language) => void
  t: Translate
}

export function fill(text: string, values?: TranslateValues): string {
  if (!values) {
    return text
  }
  return text.replace(/\{(\w+)\}/g, (whole, name: string) => (name in values ? String(values[name]) : whole))
}

const english: I18nValue = { language: 'en', setLanguage: () => {}, t: fill }

export const I18nContext = createContext<I18nValue>(english)

/** The translate function for the chosen language: const t = useT(); t('Items & stock'). */
export function useT(): Translate {
  return useContext(I18nContext).t
}

export function useLanguage(): I18nValue {
  return useContext(I18nContext)
}

/** "Showing 21-40 of 93" for one page of results. */
export function showing(t: Translate, data: { page: number; pageSize: number; totalCount: number; items: readonly unknown[] }): string {
  const from = (data.page - 1) * data.pageSize + 1
  return t('Showing {from}-{to} of {total}', { from, to: from + data.items.length - 1, total: data.totalCount })
}

/**
 * For table cells that turn into "label: value" cards on a phone: data-label stays English (the CSS and tests
 * find columns by it), data-title is the translated text the phone layout shows. Use: <td {...cell('Date')}>.
 */
export function useCellLabel(): (english: string) => { 'data-label': string; 'data-title': string } {
  const t = useT()
  return (english) => ({ 'data-label': english, 'data-title': t(english) })
}
