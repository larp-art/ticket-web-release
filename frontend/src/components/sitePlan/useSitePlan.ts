import { useCallback, useEffect, useRef, useState } from 'react'
import { useQueryClient } from '@tanstack/react-query'
import { apiClient } from '../../api/client'
import type { SitePlanDoc, StoredSitePlan } from '../../utils/sitePlan/types'

export type SaveState = 'saved' | 'dirty' | 'saving' | 'error' | 'conflict'

const SAVE_DELAY = 900, HISTORY = 100

interface History { past: SitePlanDoc[]; present: SitePlanDoc | null; future: SitePlanDoc[] }

/**
 * Plan eines Areals im Editor: Verlauf (rückgängig/wiederholen) und automatisches Speichern. Es läuft immer nur eine Anfrage;
 * was währenddessen dazukommt, folgt danach. Hat jemand anderes gespeichert, hält das Speichern an, bis entschieden ist.
 */
export function useSitePlan(slug: string, positionId: string) {
  const qc = useQueryClient()
  const [history, setHistory] = useState<History>({ past: [], present: null, future: [] })
  const [saveState, setSaveState] = useState<SaveState>('saved')
  const [saveError, setSaveError] = useState<string | null>(null)
  /** Seit dem Laden schon gespeichert (sonst steht „Gespeichert“ nur da, weil nichts geändert wurde) */
  const [savedSinceLoad, setSavedSinceLoad] = useState(false)

  const latest = useRef<SitePlanDoc | null>(null)
  const saved = useRef<SitePlanDoc | null>(null)
  const revision = useRef(0)
  const timer = useRef<number | undefined>(undefined)
  const running = useRef<Promise<void> | null>(null)
  const blocked = useRef(false)

  const doc = history.present
  latest.current = doc

  const save = useCallback(async (force = false): Promise<void> => {
    window.clearTimeout(timer.current)
    if (running.current) {
      await running.current
      return save(force)
    }
    const current = latest.current
    if (!current || current === saved.current || (blocked.current && !force)) return
    const run = async () => {
      setSaveState('saving')
      try {
        const res = await apiClient.put<{ revision: number }>(`/events/${slug}/distribution/positions/${positionId}/plan`,
          { revision: revision.current, plan: current, force })
        revision.current = res.data.revision
        saved.current = current
        blocked.current = false
        setSaveError(null)
        setSavedSinceLoad(true)
        setSaveState(latest.current === current ? 'saved' : 'dirty')
        qc.invalidateQueries({ queryKey: ['distribution-plans', slug] })
        // Umbenannte oder gelöschte Plätze ändern auch die Zuordnung der Personen
        qc.invalidateQueries({ queryKey: ['distribution', slug] })
      } catch (err) {
        const res = (err as { response?: { status?: number; data?: { code?: string; error?: string } } }).response
        blocked.current = res?.status === 409
        setSaveError(res?.data?.error ?? null)
        setSaveState(blocked.current ? 'conflict' : 'error')
      }
    }
    running.current = run()
    await running.current
    running.current = null
    if (latest.current !== saved.current && saved.current === current) {
      timer.current = window.setTimeout(() => { void save() }, SAVE_DELAY)
    }
  }, [qc, slug, positionId])

  useEffect(() => {
    if (!doc || doc === saved.current) return
    if (!blocked.current) {
      setSaveState('dirty')
      window.clearTimeout(timer.current)
      timer.current = window.setTimeout(() => { void save() }, SAVE_DELAY)
    }
  }, [doc, save])

  // Seite verlassen: sofort speichern; beim Schließen des Tabs fragt der Browser nach
  useEffect(() => () => { void save() }, [save])
  useEffect(() => {
    const onUnload = (e: BeforeUnloadEvent) => {
      if (!latest.current || latest.current === saved.current) return
      void save()
      e.preventDefault()
    }
    window.addEventListener('beforeunload', onUnload)
    return () => window.removeEventListener('beforeunload', onUnload)
  }, [save])

  /** Stand vom Server laden; verwirft Verlauf und ungespeicherte Änderungen. */
  const load = useCallback(async () => {
    window.clearTimeout(timer.current)
    const res = await apiClient.get<StoredSitePlan[]>(`/events/${slug}/distribution/plans`)
    const stored = res.data.find(p => p.positionId === positionId)
    revision.current = stored?.revision ?? 0
    saved.current = stored?.plan ?? null
    blocked.current = false
    setSaveError(null)
    setSavedSinceLoad(false)
    setSaveState('saved')
    setHistory({ past: [], present: stored?.plan ?? null, future: [] })
    return stored?.plan ?? null
  }, [slug, positionId])

  const commit = useCallback((change: (d: SitePlanDoc) => SitePlanDoc) => {
    setHistory(h => {
      if (!h.present) return h
      const next = change(h.present)
      return next === h.present ? h : { past: [...h.past, h.present].slice(-HISTORY), present: next, future: [] }
    })
  }, [])

  /** Wie commit, aber ohne eigenen Schritt im Verlauf (Zwischenwerte eines Farbwählers oder Schiebereglers) */
  const replace = useCallback((change: (d: SitePlanDoc) => SitePlanDoc) => {
    setHistory(h => h.present ? { ...h, present: change(h.present), future: [] } : h)
  }, [])

  /** Neuer Plan; untouched = erst nach der ersten Änderung speichern (nur den Editor zu öffnen legt keinen Plan an) */
  const start = useCallback((first: SitePlanDoc, untouched = false) => {
    if (untouched) saved.current = first
    setHistory({ past: [], present: first, future: [] })
  }, [])

  const undo = useCallback(() => setHistory(h => h.past.length && h.present
    ? { past: h.past.slice(0, -1), present: h.past[h.past.length - 1], future: [h.present, ...h.future] } : h), [])
  const redo = useCallback(() => setHistory(h => h.future.length && h.present
    ? { past: [...h.past, h.present], present: h.future[0], future: h.future.slice(1) } : h), [])

  return {
    doc, commit, replace, start, load, save, undo, redo, saveState, saveError, savedSinceLoad,
    canUndo: history.past.length > 0, canRedo: history.future.length > 0,
    /** Für Aktionen auf dem Server, die den gespeicherten Stand voraussetzen */
    isSaved: () => latest.current === saved.current,
    revision: () => revision.current,
  }
}
