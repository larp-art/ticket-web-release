import { useEffect } from 'react'
import { useQuery } from '@tanstack/react-query'
import { apiClient } from '../api/client'
import {
  DEFAULT_FONT_HEADING, DEFAULT_FONT_BODY, googleFontsUrlFor, fontFaceCssFor,
  resolveHeadingFonts, resolveBodyFonts, type CustomFontEntry,
} from './fonts'

export interface DesignSettings {
  fontHeading?: string | null
  fontBody?: string | null
  headingFonts?: CustomFontEntry[] | null
  bodyFonts?: CustomFontEntry[] | null
  colorBg?: string | null
  colorSurface?: string | null
  colorSurface2?: string | null
  colorBorder?: string | null
  colorContent?: string | null
  colorHeading?: string | null
  colorMuted?: string | null
  colorNavBg?: string | null
  colorNavText?: string | null
  colorNavBorder?: string | null
  colorNavAccent?: string | null
  colorPrimary?: string | null
  colorSecondary?: string | null
  baseFontSizePx?: number | null
  headingH1SizePx?: number | null
  headingH2SizePx?: number | null
  headingH3SizePx?: number | null
  headingH4SizePx?: number | null
  // Logo in der Titelleiste (Navbar.tsx, Klasse navbar-logo in index.css); null = wie bisher höchstens 36 px
  navbarLogoHeightPx?: number | null
  // Titelleiste: 'stage' = Bühnen-Design (StageNavbar.tsx, Logo groß und mittig), sonst die schlichte Leiste mit Logo links
  navbarLayout?: 'standard' | 'stage' | null
  // Reihenfolge des Hauptmenüs (Schlüssel siehe utils/navOrder.ts); null = Standard (Seiten, Dashboard, Orga, Addons, Konto, Sprache)
  navOrder?: string[] | null
  // Schriftgröße der Menüeinträge in px (CSS-Variable --nav-font-size, Klasse site-nav in index.css); null = 14 px
  navFontSizePx?: number | null
}

// Mapping: DesignSettings-Feld -> tatsächlicher CSS-Variablenname aus index.css. ColorPrimary/
// ColorSecondary heißen im UI so, in der CSS bewusst weiterhin --color-red/--color-gold (siehe
// Kommentar in DesignController.cs).
const COLOR_VAR_MAP: Record<string, string> = {
  colorBg: '--color-bg',
  colorSurface: '--color-surface',
  colorSurface2: '--color-surface2',
  colorBorder: '--color-border',
  colorContent: '--color-content',
  colorHeading: '--color-heading',
  colorMuted: '--color-muted',
  colorNavBg: '--color-nav-bg',
  colorNavText: '--color-nav-text',
  colorNavBorder: '--color-nav-border',
  colorNavAccent: '--color-nav-accent',
  colorPrimary: '--color-red',
  colorSecondary: '--color-gold',
}

const HEADING_SIZE_VAR_MAP: Record<string, string> = {
  headingH1SizePx: '--heading-h1-size',
  headingH2SizePx: '--heading-h2-size',
  headingH3SizePx: '--heading-h3-size',
  headingH4SizePx: '--heading-h4-size',
  navFontSizePx: '--nav-font-size',
}

const FONT_LINK_ID = 'design-google-fonts-dynamic'
const UPLOADED_FONT_STYLE_ID = 'design-uploaded-fonts-dynamic'

export function useDesignSettingsQuery() {
  return useQuery({
    queryKey: ['design-settings'],
    queryFn: () => apiClient.get<DesignSettings>('/design').then(r => r.data),
    staleTime: 60_000,
  })
}

// Wendet gespeicherte Design-Einstellungen als Inline-Styles auf <html> an (höchste
// CSS-Spezifität, gewinnt garantiert gegen die @theme-generierten :root-Regeln aus Tailwind)
// und lädt bei Bedarf zusätzliche Google-Fonts nach. Muss einmal nahe der App-Wurzel gerendert
// werden (siehe App.tsx) — betrifft absichtlich auch den Admin-Bereich, da dessen eigenes
// Farbschema (ThemeContext, --at-*) einen komplett getrennten Variablen-Namensraum nutzt.
export function DesignSettingsProvider() {
  const { data } = useDesignSettingsQuery()

  useEffect(() => {
    const root = document.documentElement

    for (const [field, cssVar] of Object.entries(COLOR_VAR_MAP)) {
      const value = data?.[field as keyof DesignSettings] as string | null | undefined
      if (value) root.style.setProperty(cssVar, value)
      else root.style.removeProperty(cssVar)
    }

    if (data?.fontHeading) root.style.setProperty('--font-heading', `'${data.fontHeading}', Georgia, serif`)
    else root.style.removeProperty('--font-heading')

    if (data?.fontBody) root.style.setProperty('--font-body', `'${data.fontBody}', system-ui, sans-serif`)
    else root.style.removeProperty('--font-body')

    if (data?.baseFontSizePx) root.style.setProperty('font-size', `${data.baseFontSizePx}px`)
    else root.style.removeProperty('font-size')

    for (const [field, cssVar] of Object.entries(HEADING_SIZE_VAR_MAP)) {
      const value = data?.[field as keyof DesignSettings] as number | null | undefined
      if (value) root.style.setProperty(cssVar, `${value}px`)
      else root.style.removeProperty(cssVar)
    }
  }, [data])

  useEffect(() => {
    // Cinzel/Inter (Standardwerte) sind bereits statisch in index.html verlinkt — hier nur
    // zusätzlich nachladen, wenn eine abweichende Schrift gewählt wurde. Die Gewichte kommen
    // aus der jeweils aktiven Liste (Default oder im Design-Modul angepasst), damit auch frei
    // hinzugefügte Fonts mit ihren eigenen Gewichten korrekt geladen werden.
    const available = [...resolveHeadingFonts(data?.headingFonts), ...resolveBodyFonts(data?.bodyFonts)]
    const chosen = [data?.fontHeading, data?.fontBody]
      .filter((f): f is string => !!f && f !== DEFAULT_FONT_HEADING && f !== DEFAULT_FONT_BODY)
      .map(f => available.find(af => af.family === f))
      .filter((f): f is NonNullable<typeof f> => !!f)

    // Eigene hochgeladene Fonts laufen nicht über Google Fonts, sondern über eine eigene
    // @font-face-Regel (siehe fontFaceCssFor) — beide Quellen können gleichzeitig gewählt sein
    // (z.B. Überschrift = eigene Datei, Fließtext = Google Font).
    const uploaded = chosen.filter(f => f.uploadedFileName)
    const googleChosen = chosen.filter(f => !f.uploadedFileName)

    let style = document.getElementById(UPLOADED_FONT_STYLE_ID) as HTMLStyleElement | null
    if (uploaded.length === 0) {
      style?.remove()
    } else {
      if (!style) {
        style = document.createElement('style')
        style.id = UPLOADED_FONT_STYLE_ID
        document.head.appendChild(style)
      }
      style.textContent = fontFaceCssFor(uploaded)
    }

    let link = document.getElementById(FONT_LINK_ID) as HTMLLinkElement | null

    if (googleChosen.length === 0) {
      link?.remove()
      return
    }

    const href = googleFontsUrlFor(googleChosen)
    if (!link) {
      link = document.createElement('link')
      link.id = FONT_LINK_ID
      link.rel = 'stylesheet'
      document.head.appendChild(link)
    }
    if (link.href !== href) link.href = href
  }, [data?.fontHeading, data?.fontBody, data?.headingFonts, data?.bodyFonts])

  return null
}
