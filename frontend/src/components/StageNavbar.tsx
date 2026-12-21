import { useEffect, useRef, useState } from 'react'
import type { ReactNode } from 'react'
import { Link, useLocation } from 'react-router-dom'
import { useStageHero } from '../context/StageHero'

// Titelleiste im Bühnen-Design (Design → Titelleiste → „Bühne“), nach der früheren Hexer-Charta:
// - Das Logo steht groß in der Mitte. Auf Seiten mit Bühne ist die Leiste nur so hoch wie das Menü, das Logo hängt auf einem
//   Sockel mit runden unteren Ecken ins Bühnenbild. Ohne Bühne gibt es keinen Sockel: Die Leiste ist so hoch wie das Menü, das
//   Logo steht verkleinert mittig darin und bleibt dort auch beim Scrollen.
// - Das Menü steht links und rechts vom Logo. Wo die Grenze liegt, legt man unter Design → Titelleiste fest (leftCount); ohne
//   Festlegung füllt die Leiste von hinten rechts auf und setzt den Rest nach links. Passt eine Seite nicht in eine Zeile, bricht
//   sie in eine zweite um; reichen zwei Zeilen nicht, steht das Menü über dem Logo; zu schmal (Handy): Burger-Menü.
// - Beim Scrollen wird die Leiste schmal und das Logo klein; ohne feste Aufteilung gleitet es nach links, wenn das ganze Menü
//   daneben passt. Gemessen wird die echte Breite jedes Eintrags, weil die Menüpunkte je Instanz verschieden viele und lange sind.

const SIDE_PADDING = 64     // px-8 links und rechts
const LOGO_GAP = 32         // Abstand zwischen Logo (bzw. Sockel) und Menü
const LINK_GAP = 24         // gap-x-6 zwischen den Einträgen
const ROW_GAP = 8           // gap-y-2 zwischen zwei Menüzeilen
const BAR_PAD_Y = 14        // Luft über und unter dem Menü
const NOTCH_PADDING = 80    // px-10 des Sockels
const NOTCH_PAD_Y = 12      // Luft über und unter dem Logo im Sockel
const NOTCH_MIN_DEPTH = 24  // so weit ragt der Sockel mindestens unter der Leiste heraus
const SCROLL_MIN_BAR = 56   // Höhe der Leiste nach dem Scrollen (mindestens)
const MAX_ROWS = 2
const MOBILE_MAX_LOGO = 90

type Layout = 'split' | 'stacked' | 'burger'

const groupWidth = (widths: number[]) => (widths.length ? widths.reduce((a, b) => a + b, 0) + LINK_GAP * (widths.length - 1) : 0)

/** Zeilen, die die Einträge bei flex-wrap in der Breite max brauchen; Infinity, wenn einer allein nicht hineinpasst. */
function rowsOf(widths: number[], max: number): number {
  let rows = 0, line = 0
  for (const w of widths) {
    if (w > max) return Infinity
    if (rows === 0 || line + LINK_GAP + w > max) { rows++; line = w } else line += LINK_GAP + w
  }
  return rows
}

const menuHeight = (rows: number, itemH: number) => Math.max(1, rows) * itemH + (Math.max(1, rows) - 1) * ROW_GAP + 2 * BAR_PAD_Y

/** Logohöhe in einer einzeiligen, schmalen Leiste (nach dem Scrollen bzw. auf Seiten ohne Bühne). */
const compactLogoPx = (itemH: number, topLogo: number) => Math.min(Math.max(32, Math.max(menuHeight(1, itemH), SCROLL_MIN_BAR) - 12), topLogo)

export default function StageNavbar({ logo, items, leftCount, maxLogoPx, menuLabel }: {
  /** Logo (oder Name der Seite) in der angegebenen Höhe */
  logo: (heightPx: number) => ReactNode
  /** Menüeinträge in ihrer Reihenfolge, je genau ein Element mit Schlüssel */
  items: (mobile: boolean) => ReactNode[]
  /** So viele Einträge (von vorn) stehen links vom Logo; null/undefined = selbst verteilen */
  leftCount?: number | null
  /** Logohöhe am Seitenanfang */
  maxLogoPx: number
  menuLabel: string
}) {
  const location = useLocation()
  const hasHero = useStageHero()
  const [menuOpen, setMenuOpen] = useState(false)
  const [scrolled, setScrolled] = useState(false)
  const [layout, setLayout] = useState<Layout>('split')
  const [splitAt, setSplitAt] = useState(0)            // Einträge davor stehen links vom Logo
  const [rows, setRows] = useState(1)                  // Menüzeilen (je Seite höchstens MAX_ROWS)
  const [sideWidth, setSideWidth] = useState(0)        // Platz je Seite neben dem Logo
  const [itemH, setItemH] = useState(20)
  const [fitsBesideLogo, setFitsBesideLogo] = useState(false)  // ganzes Menü rechts neben dem kleinen Logo am linken Rand
  const [narrow, setNarrow] = useState(() => typeof window !== 'undefined' && window.innerWidth < 768)
  const containerRef = useRef<HTMLDivElement>(null)
  const logoMeasureRef = useRef<HTMLDivElement>(null)
  const navMeasureRef = useRef<HTMLDivElement>(null)

  const fixed = leftCount != null
  const topLogo = narrow ? Math.min(maxLogoPx, MOBILE_MAX_LOGO) : maxLogoPx
  const notch = hasHero && !scrolled
  // Logo links neben dem ganzen Menü (nur mit Bühne nach dem Scrollen, ohne feste Aufteilung, wenn alles in eine Zeile passt)
  const logoLeft = hasHero && scrolled && (layout === 'burger' || (layout === 'split' && !fixed && fitsBesideLogo))
  const contentBar = menuHeight(layout === 'split' && !logoLeft ? rows : 1, layout === 'burger' ? Math.max(itemH, 24) : itemH)
  const scrolledBar = Math.max(contentBar, SCROLL_MIN_BAR)
  const scrolledLogo = Math.min(Math.max(32, scrolledBar - 12), topLogo)
  // Ohne Bühne: Leiste so hoch wie das Menü (wie nach dem Scrollen), Logo so groß, dass es in eine einzeilige Leiste passt
  const compactLogo = compactLogoPx(itemH, topLogo)
  const logoPx = !hasHero ? compactLogo : scrolled ? scrolledLogo : topLogo
  // Zeile mit Logo: mit Sockel nur so hoch wie das Menü, ohne Bühne ebenso.
  const barPx = scrolled || !hasHero ? scrolledBar : contentBar
  const notchHeight = Math.max(logoPx + 2 * NOTCH_PAD_Y, barPx + NOTCH_MIN_DEPTH)

  useEffect(() => setMenuOpen(false), [location.pathname])
  useEffect(() => { if (layout !== 'burger') setMenuOpen(false) }, [layout])

  // Zwei Schwellen statt einer, sonst flackert die Leiste, wenn die Scrollposition um die Schwelle pendelt.
  useEffect(() => {
    const onScroll = () => setScrolled(prev => prev ? window.scrollY > 20 : window.scrollY > 60)
    onScroll()
    window.addEventListener('scroll', onScroll, { passive: true })
    return () => window.removeEventListener('scroll', onScroll)
  }, [])

  // Aufteilung nach dem Zustand am Seitenanfang (mit Sockel), damit beim Scrollen keine Einträge hin- und herspringen.
  useEffect(() => {
    const container = containerRef.current, logoEl = logoMeasureRef.current, navEl = navMeasureRef.current
    if (!container || !logoEl || !navEl) return
    const recompute = () => {
      const wide = window.innerWidth >= 768
      setNarrow(!wide)
      const usable = container.clientWidth - SIDE_PADDING
      const logoWidth = logoEl.offsetWidth
      const rects = Array.from(navEl.children, c => (c as HTMLElement).getBoundingClientRect())
      const widths = rects.map(r => r.width)
      const h = Math.max(16, ...rects.map(r => r.height))
      setItemH(Math.round(h))
      // Ohne Bühne steht das Logo klein in der Leiste, mit Bühne groß auf dem Sockel
      const shownLogoWidth = hasHero ? logoWidth + NOTCH_PADDING : logoWidth * compactLogoPx(h, topLogo) / topLogo
      const side = (usable - shownLogoWidth) / 2 - LOGO_GAP
      setSideWidth(Math.max(0, Math.floor(side)))

      let split: { at: number; rows: number } | null = null
      if (wide && fixed) {
        const at = Math.min(Math.max(0, leftCount ?? 0), widths.length)
        const r = Math.max(rowsOf(widths.slice(0, at), side), rowsOf(widths.slice(at), side))
        if (r <= MAX_ROWS) split = { at, rows: Math.max(1, r) }
      } else if (wide) {
        // Erst einzeilig versuchen, dann zweizeilig: von hinten so viele Einträge wie möglich nach rechts, der Rest nach links.
        for (let maxRows = 1; maxRows <= MAX_ROWS && !split; maxRows++) {
          let right = 0
          while (right < widths.length && rowsOf(widths.slice(widths.length - right - 1), side) <= maxRows) right++
          const at = widths.length - right
          const r = Math.max(rowsOf(widths.slice(0, at), side), rowsOf(widths.slice(at), side))
          if (r <= maxRows) split = { at, rows: Math.max(1, r) }
        }
      }
      if (split) { setLayout('split'); setSplitAt(split.at); setRows(split.rows) }
      else if (wide && rowsOf(widths, usable) <= MAX_ROWS) { setLayout('stacked'); setRows(rowsOf(widths, usable)) }
      else setLayout('burger')

      const smallLogoWidth = logoWidth * compactLogoPx(h, topLogo) / topLogo
      setFitsBesideLogo(smallLogoWidth + LOGO_GAP + groupWidth(widths) <= usable)
    }
    recompute()
    const ro = new ResizeObserver(recompute)
    ro.observe(container)
    ro.observe(logoEl)
    ro.observe(navEl)
    window.addEventListener('resize', recompute)
    return () => { ro.disconnect(); window.removeEventListener('resize', recompute) }
  }, [hasHero, topLogo, fixed, leftCount])

  const move = 'transition-all duration-300 ease-in-out'
  // Mit Bühne am Seitenanfang auf dem Sockel (hängt ins Bild), sonst mittig in der Leiste, nach dem Scrollen kleiner, links oder mittig.
  const notchLogo = (
    <div className="absolute left-1/2 -translate-x-1/2 top-0 z-[1]" data-testid="stage-notch">
      <Link to="/" className="block bg-nav-bg rounded-b-[2rem] px-10 shadow-xl"
        style={{ paddingTop: (notchHeight - logoPx) / 2, paddingBottom: (notchHeight - logoPx) / 2 }}>
        {logo(logoPx)}
      </Link>
    </div>
  )
  const centerLogo = notch ? notchLogo : (
    <Link to="/" className={`absolute top-1/2 -translate-y-1/2 ${move} ${logoLeft ? 'left-8 translate-x-0' : 'left-1/2 -translate-x-1/2'}`}>
      {logo(logoPx)}
    </Link>
  )

  const desktopItems = items(false)
  const left = logoLeft ? [] : desktopItems.slice(0, splitAt)
  const right = logoLeft ? desktopItems : desktopItems.slice(splitAt)
  const group = 'flex flex-wrap gap-x-6 gap-y-2 items-center'

  return (
    <nav className="site-nav bg-nav-bg border-b border-nav-border sticky top-0 z-[100]" data-testid="stage-navbar" data-layout={layout}
      data-split={layout === 'split' ? splitAt : undefined} data-rows={layout === 'burger' ? undefined : rows}>
      {/* Unsichtbare Kopien nur zum Messen der natürlichen Größe. */}
      <div ref={logoMeasureRef} aria-hidden="true" className="absolute invisible pointer-events-none top-0 left-0">
        {logo(topLogo)}
      </div>
      <div ref={navMeasureRef} aria-hidden="true" className="flex gap-6 items-center whitespace-nowrap w-max absolute invisible pointer-events-none top-0 left-0">
        {items(false)}
      </div>

      <div ref={containerRef} className="relative">
        {layout === 'split' && (
          <div className={`relative px-8 flex items-center whitespace-nowrap ${move}`} style={{ height: barPx }}>
            {centerLogo}
            <div className={`${group} justify-start`} data-testid="stage-nav-left" style={{ maxWidth: sideWidth || undefined }}>{left}</div>
            <div className={`${group} justify-end ml-auto`} data-testid="stage-nav-right"
              style={{ maxWidth: logoLeft ? undefined : sideWidth || undefined }}>{right}</div>
          </div>
        )}

        {layout === 'stacked' && (
          <div className="flex flex-col">
            <div className={`${group} justify-end px-8 whitespace-nowrap`} style={{ paddingTop: BAR_PAD_Y, paddingBottom: BAR_PAD_Y }}>
              {desktopItems}
            </div>
            {/* Mit Sockel hängt das Logo ganz ins Bild, sonst eigene Zeile darunter. */}
            {notch
              ? <div className="relative h-0">{notchLogo}</div>
              : <div className={`relative border-t border-nav-border ${move}`} style={{ height: logoPx + (scrolled ? 20 : 16) }}>{centerLogo}</div>}
          </div>
        )}

        {layout === 'burger' && (
          <div className={`relative px-8 flex items-center justify-end ${move}`} style={{ height: barPx }}>
            {centerLogo}
            <button className="relative z-[2] bg-transparent border-0 text-nav-text cursor-pointer text-[1.4rem] p-0 leading-none"
              onClick={() => setMenuOpen(v => !v)} aria-label={menuLabel} aria-expanded={menuOpen}>
              {menuOpen ? '✕' : '☰'}
            </button>
          </div>
        )}
      </div>

      {layout === 'burger' && menuOpen && (
        <div className="relative z-[2] border-t border-nav-border bg-nav-bg px-8 py-4 flex flex-col gap-4">{items(true)}</div>
      )}
    </nav>
  )
}
