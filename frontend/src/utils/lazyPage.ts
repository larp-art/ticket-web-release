import { lazy, type ComponentType } from 'react'

// Nach einem Update liegen die Dateien der vorigen Fassung nicht mehr auf dem Server. Wer die Seite noch offen hat, bekäme
// beim Wechsel in einen nachgeladenen Bereich einen Fehler: dann einmal neu laden (holt die neue index.html), aber nicht
// endlos, falls der Server wirklich nicht erreichbar ist.
const RELOAD_KEY = 'lazy-page-reloaded'

/** Ein nachgeladener Bereich ließ sich auch nach dem Neuladen nicht holen. LazyBoundary zeigt dafür einen Hinweis. */
export class LazyLoadError extends Error {
  readonly reason: unknown

  constructor(reason: unknown) {
    super('Seite konnte nicht geladen werden')
    this.name = 'LazyLoadError'
    this.reason = reason
  }
}

/** Seite, die erst beim ersten Aufruf geladen wird (eigene Datei im Build). */
export function lazyPage<P extends object>(load: () => Promise<{ default: ComponentType<P> }>) {
  return lazy(() => load().then(
    mod => { sessionStorage.removeItem(RELOAD_KEY); return mod },
    err => {
      if (!sessionStorage.getItem(RELOAD_KEY)) {
        sessionStorage.setItem(RELOAD_KEY, '1')
        window.location.reload()
        return new Promise<never>(() => {})
      }
      throw new LazyLoadError(err)
    },
  ))
}
