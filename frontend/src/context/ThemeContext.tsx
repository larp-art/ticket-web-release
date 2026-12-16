import { createContext, useContext, useState } from 'react'
import { useAuth } from './AuthContext'

import themeData from '../admin-themes.json'

// Farbschemata: Werte in admin-themes.json, CSS erzeugt scripts/admin-colors.mjs
export type AdminTheme = string

export interface ThemeInfo { id: AdminTheme; label: string; light: boolean; swatch: string; surface: string; accent: string; nav: string }

const THEMES: ThemeInfo[] = themeData.themes.map(t => ({
  id: t.id, label: t.label, light: t.light, swatch: t.vars.bg, surface: t.vars.surface, accent: t.vars.accent, nav: t.vars['nav-bg'],
}))
const known = (t: string | null): AdminTheme => (t && THEMES.some(x => x.id === t) ? t : 'dark')

interface ThemeContextValue {
  theme: AdminTheme
  setTheme: (t: AdminTheme) => void
  themes: ThemeInfo[]
  /** helles Schema (dunkle Schrift auf hellen Kacheln) */
  isLight: boolean
}

const ThemeContext = createContext<ThemeContextValue>({
  theme: 'dark',
  setTheme: () => {},
  themes: THEMES,
  isLight: false,
})

export function ThemeProvider({ children }: { children: React.ReactNode }) {
  const { user } = useAuth()
  const storageKey = `admin_theme_${user?.id ?? 'guest'}`

  const [theme, setThemeState] = useState<AdminTheme>(() => {
    const saved = localStorage.getItem(storageKey)
    return known(saved)
  })

  // Konto gewechselt bzw. angemeldet: dessen Schema laden, noch im selben Rendern statt per Effekt (kein kurzes
  // Aufblitzen des alten Schemas). Beim Abmelden bleibt das bisherige stehen.
  const userId = user?.id
  const [themeUserId, setThemeUserId] = useState(userId)
  if (userId !== themeUserId) {
    setThemeUserId(userId)
    if (userId) setThemeState(known(localStorage.getItem(storageKey)))
  }

  function setTheme(t: AdminTheme) {
    setThemeState(t)
    localStorage.setItem(storageKey, t)
  }

  return (
    <ThemeContext.Provider value={{ theme, setTheme, themes: THEMES, isLight: THEMES.find(x => x.id === theme)?.light ?? false }}>
      {children}
    </ThemeContext.Provider>
  )
}

export function useTheme() {
  return useContext(ThemeContext)
}
