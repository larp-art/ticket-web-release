import { useEffect, useSyncExternalStore } from 'react'

// Zeigt die aktuelle Seite eine Bühne (großes Titelbild direkt unter der Titelleiste)? Die Titelleiste im Bühnen-Design
// (StageNavbar) setzt das Logo dann auf einen Sockel, der ins Bild hineinragt. Gemeldet von PageView (StageLayout).
let stages = 0
const listeners = new Set<() => void>()
const emit = () => listeners.forEach(l => l())

/** Meldet eine Bühne, solange die Komponente angezeigt wird. */
export function useMarkStageHero(active = true) {
  useEffect(() => {
    if (!active) return
    stages++
    emit()
    return () => { stages--; emit() }
  }, [active])
}

export function useStageHero(): boolean {
  return useSyncExternalStore(
    cb => { listeners.add(cb); return () => { listeners.delete(cb) } },
    () => stages > 0,
  )
}
