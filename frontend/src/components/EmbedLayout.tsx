import { useEffect, useRef } from 'react'
import { Outlet } from 'react-router-dom'

// Meldet die eigene Inhaltshöhe per postMessage an die einbettende Seite (z.B. eine
// Orga-eigene WordPress-Seite), damit deren <iframe> automatisch mitwächst statt eine feste
// Höhe mit Scrollbalken zu erzwingen. Ziel-Origin bewusst "*" — es wird nur eine Pixelzahl
// verschickt, keine sensiblen Daten, und zur Build-Zeit ist nicht bekannt, welche Domain
// im jeweiligen Deployment tatsächlich einbettet (siehe EMBED_FRAME_ANCESTORS).
function useReportEmbedHeight() {
  const ref = useRef<HTMLDivElement>(null)

  useEffect(() => {
    const el = ref.current
    if (!el || window.parent === window) return // nicht eingebettet — nichts zu melden

    let lastHeight = 0
    function report() {
      const height = el!.scrollHeight
      if (Math.abs(height - lastHeight) < 2) return
      lastHeight = height
      window.parent.postMessage({ type: 'larp-art-embed-height', height }, '*')
    }

    report()
    const observer = new ResizeObserver(report)
    observer.observe(el)
    return () => observer.disconnect()
  }, [])

  return ref
}

// Bewusst ohne Navbar/Footer — für das Einbetten einzelner Seiten (Eventliste, Eventseite,
// Anmeldeformular) per <iframe> auf einer fremden Seite (siehe App.tsx, Routen unter /embed).
export default function EmbedLayout() {
  const ref = useReportEmbedHeight()
  return (
    <div ref={ref} className="bg-bg">
      <Outlet />
    </div>
  )
}
