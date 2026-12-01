import { useCallback, useEffect, useRef, useState } from 'react'
import { apiClient } from '../api/client'

export type RestartState = 'idle' | 'running' | 'slow' | 'failed'

// Neustart der API (Einstellungen → Lizenz, Einstellungen → Addons): Die API beendet sich, Docker startet sie neu. Erst warten,
// bis sie weg ist (oder ein paar Sekunden vergangen sind), dann, bis /licensing/status wieder antwortet, und die Seite neu laden.
// trigger: löst den Neustart aus und sagt, ob wirklich neu gestartet wird (Standard: POST /admin/system/restart).
export function useSystemRestart() {
  const [state, setState] = useState<RestartState>('idle')
  const pollTimer = useRef<number | undefined>(undefined)
  useEffect(() => () => window.clearTimeout(pollTimer.current), [])

  const restart = useCallback(async (trigger?: () => Promise<boolean>) => {
    setState('running')
    try {
      const restarting = trigger ? await trigger() : (await apiClient.post('/admin/system/restart'), true)
      if (!restarting) { setState('idle'); return false }
    } catch {
      setState('failed')
      return false
    }
    const started = Date.now()
    let wentDown = false
    const poll = async () => {
      const elapsed = Date.now() - started
      try {
        await apiClient.get('/licensing/status', { timeout: 3000 })
        if (wentDown || elapsed > 8000) { window.location.reload(); return }
      } catch {
        wentDown = true
      }
      if (elapsed > 120_000) setState('slow')
      pollTimer.current = window.setTimeout(poll, 2000)
    }
    pollTimer.current = window.setTimeout(poll, 2000)
    return true
  }, [])

  return { state, restart, busy: state === 'running' || state === 'slow' }
}
