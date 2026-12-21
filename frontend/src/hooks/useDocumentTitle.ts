import { useEffect } from 'react'

// Titel im Browser-Tab: „Seitentitel – Name der Webseite“, wie ihn der Server beim ersten Laden schon setzt (MetaController,
// SSI in frontend/nginx.conf). Name (Navbar, aus dem Branding) und Seitentitel (Seiten, Veranstaltungen, Galerien) kommen zu
// verschiedenen Zeiten an; beide landen hier, damit die Reihenfolge egal ist.
let siteName: string | null = null
let pageTitle: string | null = null

function apply() {
  const page = pageTitle?.trim() || null
  const site = siteName?.trim() || null
  if (page && site && page.toLowerCase() !== site.toLowerCase()) document.title = `${page} – ${site}`
  else if (page || site) document.title = (page ?? site)!
}

export function setSiteName(name: string | null | undefined) {
  siteName = name ?? null
  apply()
}

/** Seitentitel für den Tab, solange die Seite angezeigt wird (null = nur der Name der Webseite). */
export function useDocumentTitle(title: string | null | undefined) {
  useEffect(() => {
    pageTitle = title ?? null
    apply()
    return () => {
      pageTitle = null
      apply()
    }
  }, [title])
}
