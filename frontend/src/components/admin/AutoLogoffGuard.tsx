import { useEffect, useRef, useState } from 'react'
import { useQuery } from '@tanstack/react-query'
import { useTranslation } from 'react-i18next'
import { apiClient } from '../../api/client'
import { useAuth } from '../../context/AuthContext'

interface AutoLogoffConfig {
  inactivityMinutes: number
  absoluteMinutes: number
  warningSeconds: number
}

// Geteilt über alle Tabs (localStorage), damit Aktivität in einem Tab nicht durch einen
// inaktiven zweiten Tab überschrieben/verpasst wird.
const LAST_ACTIVITY_KEY = 'admin_last_activity'
const ACTIVITY_EVENTS = ['mousedown', 'keydown', 'wheel', 'touchstart'] as const

function getTokenIssuedAtMs(token: string): number {
  try {
    const payload = JSON.parse(atob(token.split('.')[1])) as { iat?: number }
    return payload.iat ? payload.iat * 1000 : Date.now()
  } catch {
    return Date.now()
  }
}

// Session-weite Wache gegen zwei Arten von "ewig angemeldet bleiben": lange Inaktivität
// (Schwellenwert x) und eine harte Obergrenze pro Sitzung unabhängig von Aktivität
// (Schwellenwert y, mit Vorwarnung) — beide konfigurierbar unter Einstellungen. Wird einmal
// in AdminLayoutWrapper gemountet, gilt also für den gesamten Admin-Bereich.
export default function AutoLogoffGuard() {
  const { t } = useTranslation()
  const { token, logout } = useAuth()
  const { data: config } = useQuery({
    queryKey: ['auto-logoff-config'],
    queryFn: () => apiClient.get<AutoLogoffConfig>('/settings/auto-logoff').then(r => r.data),
    staleTime: 5 * 60_000,
  })
  const [warning, setWarning] = useState<{ reason: 'inactivity' | 'absolute'; secondsLeft: number } | null>(null)
  const warningActiveRef = useRef(false)
  warningActiveRef.current = warning !== null

  useEffect(() => {
    const markActivity = () => {
      // Während die Warnung steht, zählt nur der explizite "Angemeldet bleiben"-Klick als
      // Aktivität — sonst würde z.B. ein Scroll-Event beim Lesen der Warnung sie sofort
      // wieder verschwinden lassen, ohne dass der Nutzer bewusst reagiert hat.
      if (warningActiveRef.current) return
      localStorage.setItem(LAST_ACTIVITY_KEY, String(Date.now()))
    }
    ACTIVITY_EVENTS.forEach(ev => window.addEventListener(ev, markActivity, { passive: true }))
    markActivity()
    return () => ACTIVITY_EVENTS.forEach(ev => window.removeEventListener(ev, markActivity))
  }, [])

  useEffect(() => {
    if (!config || !token) return
    if (config.inactivityMinutes <= 0 && config.absoluteMinutes <= 0) return

    const sessionStartMs = getTokenIssuedAtMs(token)

    const tick = () => {
      const now = Date.now()
      const lastActivity = Number(localStorage.getItem(LAST_ACTIVITY_KEY) ?? now)

      if (config.absoluteMinutes > 0) {
        const secondsLeft = Math.round((sessionStartMs + config.absoluteMinutes * 60_000 - now) / 1000)
        if (secondsLeft <= 0) { logout(); return }
        if (secondsLeft <= config.warningSeconds) { setWarning({ reason: 'absolute', secondsLeft }); return }
      }
      if (config.inactivityMinutes > 0) {
        const secondsLeft = Math.round((lastActivity + config.inactivityMinutes * 60_000 - now) / 1000)
        if (secondsLeft <= 0) { logout(); return }
        if (secondsLeft <= config.warningSeconds) { setWarning({ reason: 'inactivity', secondsLeft }); return }
      }
      setWarning(null)
    }

    tick()
    const intervalId = window.setInterval(tick, 1000)
    return () => window.clearInterval(intervalId)
  }, [config, token, logout])

  if (!warning) return null

  const isAbsolute = warning.reason === 'absolute'

  return (
    <div style={{
      position: 'fixed', inset: 0, background: 'rgba(0,0,0,0.65)', zIndex: 9999,
      display: 'flex', alignItems: 'center', justifyContent: 'center',
    }}>
      <div style={{
        background: 'var(--ac-1a1a1a,#1a1a1a)', border: '1px solid var(--ac-444444,#444444)', borderRadius: 10,
        padding: '2rem', maxWidth: 420, textAlign: 'center', color: 'var(--acf-e8e8e8,#e8e8e8)',
      }}>
        <h2 style={{ marginTop: 0, fontSize: '1.15rem' }}>{t('admin.autoLogoff.warningTitle')}</h2>
        <p style={{ color: 'var(--acf-aaaaaa,#aaaaaa)', fontSize: '0.9rem' }}>
          {isAbsolute ? t('admin.autoLogoff.absoluteWarning') : t('admin.autoLogoff.inactivityWarning')}
        </p>
        <p style={{ fontSize: '2.2rem', fontWeight: 700, margin: '0.75rem 0' }}>
          {Math.max(warning.secondsLeft, 0)}s
        </p>
        {isAbsolute ? (
          <p style={{ color: 'var(--acf-888888,#888888)', fontSize: '0.8rem' }}>{t('admin.autoLogoff.absoluteHint')}</p>
        ) : (
          <button
            onClick={() => { localStorage.setItem(LAST_ACTIVITY_KEY, String(Date.now())); setWarning(null) }}
            style={{ padding: '0.6rem 1.6rem', background: '#4466ff', color: '#fff', border: 0, borderRadius: 6, fontWeight: 600, cursor: 'pointer' }}>
            {t('admin.autoLogoff.stayLoggedIn')}
          </button>
        )}
      </div>
    </div>
  )
}
