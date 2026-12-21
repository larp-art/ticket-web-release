import { useEffect, useLayoutEffect, useRef } from 'react'
import { Outlet, useLocation, useNavigationType } from 'react-router-dom'
import { useTranslation } from 'react-i18next'
import { ThemeProvider, useTheme } from '../../context/ThemeContext'
import { breakOutOfSelfFrame } from '../../utils/selfFrame'
import AdminNavbar from '../AdminNavbar'
import AutoLogoffGuard from './AutoLogoffGuard'
import LazyBoundary from '../ui/LazyBoundary'

// Rahmen des Backends (Theme, Admin-Leiste, automatische Abmeldung). Wird wie die Admin-Seiten erst nach der Wache in
// App.tsx nachgeladen.
export default function AdminLayout() {
  return <ThemeProvider><AdminLayoutInner /></ThemeProvider>
}

function AdminLayoutInner() {
  const { t } = useTranslation()
  const { theme } = useTheme()
  const { pathname, key } = useLocation()
  const navigationType = useNavigationType()
  const scrollRef = useRef<HTMLDivElement>(null)
  const positions = useRef(new Map<string, number>())
  // Im Backend scrollt nicht das Fenster, sondern der Bereich unter der Leiste. Ohne Zurücksetzen behielt eine neue Seite die
  // Scrollstelle der vorigen: Wer in der Veranstaltungsliste weiter unten auf "Bearbeiten" klickte, landete mitten in der
  // Bearbeitungsseite, die so leer aussah. Neue Seite: oben anfangen. Zurück/Vor im Browser: dort weiter, wo man war. Ändert
  // sich nur die Abfrage (?tab=…, Filter), bleibt die Stelle.
  const lastPath = useRef(pathname)
  useLayoutEffect(() => {
    const el = scrollRef.current
    if (!el || lastPath.current === pathname) return
    lastPath.current = pathname
    el.scrollTop = navigationType === 'POP' ? positions.current.get(key) ?? 0 : 0
  }, [pathname, key, navigationType])
  // Für Wechsel innerhalb der Oberfläche; beim Laden prüft schon main.tsx, bevor etwas gezeichnet wird.
  useEffect(() => { breakOutOfSelfFrame() }, [])
  // Dialoge, die per Portal direkt in <body> hängen, brauchen das Theme ebenfalls (helle Gegenstücke der festen
  // Admin-Farben, siehe admin-colors.css)
  useEffect(() => {
    // <html> für den Scrollbalken des Fensters (index.css)
    const targets = [document.documentElement, document.body]
    targets.forEach(el => { el.dataset.adminTheme = theme })
    return () => targets.forEach(el => { delete el.dataset.adminTheme })
  }, [theme])
  return (
    <div className="admin-layout flex flex-col h-[100dvh]" data-admin-theme={theme}>
      <AutoLogoffGuard />
      <AdminNavbar />
      <div ref={scrollRef} onScroll={e => { positions.current.set(key, e.currentTarget.scrollTop) }}
        className="flex-1 overflow-y-auto flex flex-col">
        <LazyBoundary resetKey={pathname} fallback={<div className="p-8 text-fg-muted">{t('admin.common.loading')}</div>}>
          <Outlet />
        </LazyBoundary>
      </div>
    </div>
  )
}
