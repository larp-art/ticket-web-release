import { useEffect, useRef, useState } from 'react'
import { useQuery, useQueryClient } from '@tanstack/react-query'
import { Link } from 'react-router-dom'
import { Trans, useTranslation } from 'react-i18next'
import { apiClient } from '../../api/client'
import { errorText } from '../../utils/errorText'
import {
  DEFAULT_FONT_HEADING, DEFAULT_FONT_BODY, CUSTOM_FONT_WEIGHTS, ALL_FONTS,
  resolveHeadingFonts, resolveBodyFonts, builtInFont, fontFaceCssFor, type FontOption,
} from '../../design/fonts'
import { hasFontFiles, loadFonts } from '../../design/loadFonts'
import { useDesignSettingsQuery, type DesignSettings } from '../../design/DesignSettingsProvider'
import { DESIGN_COLOR_DEFAULTS } from '../../design/colorSchemes'
import { inpCls, btnCls } from './settingsShared'
import { STAGE_DEFAULT_LOGO_PX } from '../../components/Navbar'
import { useAddonSlot, useAddonText } from '../../hooks/useAddonDock'
import { useFeatureFlag } from '../../hooks/useFeatureFlags'
import {
  applyNavOrderWithLogo, isNavPageKey, navAddonKey, navPageKey, reorderedPageIds,
  NAV_KEY_ACCOUNT, NAV_KEY_ADMIN, NAV_KEY_LANG, NAV_KEY_LOGO, NAV_KEY_LOGOUT, NAV_KEY_ORGA,
} from '../../utils/navOrder'

// Code-Standardwerte der Farben (Quelle der Wahrheit bleibt index.css; leeres Feld = Standard, siehe DesignSettingsProvider)
const CSS_DEFAULTS = DESIGN_COLOR_DEFAULTS

const SIZE_DEFAULTS = { baseFontSizePx: 16, headingH1SizePx: 35, headingH2SizePx: 27, headingH3SizePx: 21, headingH4SizePx: 18 }

function ColorField({ label, value, defaultValue, onChange }: {
  label: string
  value: string
  defaultValue: string
  onChange: (v: string) => void
}) {
  return (
    // Handy: Beschriftung oben, Farbwähler und Hex-Feld darunter nebeneinander
    <div className="flex items-center gap-3 flex-wrap max-md:gap-y-1">
      <label className="w-[220px] max-md:w-full text-sm text-muted shrink-0">{label}</label>
      <input type="color" value={/^#[0-9a-f]{6}$/i.test(value) ? value : defaultValue}
        onChange={e => onChange(e.target.value)}
        className="w-9 h-9 rounded border border-border bg-transparent cursor-pointer p-0" />
      <input value={value} onChange={e => onChange(e.target.value)} placeholder={defaultValue}
        className={`${inpCls} w-[110px] font-mono`} />
    </div>
  )
}

const UPLOAD_ACCEPT = '.woff2,.woff,.ttf,.otf'

// Aus einem Dateinamen den Namen der hochgeladenen Schriftart ableiten: Endung weg,
// "-"/"_" zu Leerzeichen, jedes Wort groß.
function familyFromFileName(fileName: string): string {
  const base = fileName.replace(/\.[^.]+$/, '').replace(/[-_]+/g, ' ').trim()
  return base.replace(/\w\S*/g, w => w.charAt(0).toUpperCase() + w.slice(1).toLowerCase())
}

// Verwaltung der verfügbaren Schriftarten je Kategorie (Überschrift/Fließtext) — zeigt die
// aktuell aufgelöste Liste (Default oder im Design-Modul bereits angepasst) als Chips mit
// Lösch-Button, plus eine Auswahl der übrigen eingebauten Schriften (freie Schriften im eigenen
// Build, keine Verbindung zu Google) und das Hochladen einer eigenen Schriftdatei. Einträge, die
// weder eingebaut noch hochgeladen sind (frühere Google-Schriften), sind markiert: sie laden nicht.
function FontListManager({ fonts, generic, onAdd, onUpload, onRemove }: {
  fonts: FontOption[]
  generic: 'serif' | 'sans-serif'
  onAdd: (family: string) => void
  onUpload: (family: string, file: File) => Promise<void>
  onRemove: (font: FontOption) => void
}) {
  const { t } = useTranslation()
  const [draft, setDraft] = useState('')
  const addable = ALL_FONTS
    .filter(f => !fonts.some(own => own.family.toLowerCase() === f.family.toLowerCase()))
    .sort((a, b) => a.family.localeCompare(b.family))
  const [uploading, setUploading] = useState(false)
  const [uploadError, setUploadError] = useState<string | null>(null)
  const fileInputRef = useRef<HTMLInputElement>(null)

  function nameTaken(family: string): boolean {
    return fonts.some(f => f.family.toLowerCase() === family.toLowerCase())
  }

  function handleAdd(e: React.FormEvent) {
    e.preventDefault()
    const family = draft.trim()
    if (!family || nameTaken(family)) { setDraft(''); return }
    onAdd(family)
    setDraft('')
  }

  async function handleFileChosen(e: React.ChangeEvent<HTMLInputElement>) {
    const file = e.target.files?.[0]
    e.target.value = ''
    if (!file) return

    const family = familyFromFileName(file.name) || t('admin.design.ownFontFallback')
    if (nameTaken(family)) { setUploadError(t('admin.design.fontTaken', { family })); return }

    setUploading(true)
    setUploadError(null)
    try {
      await onUpload(family, file)
    } catch (err: unknown) {
      const msg = (err as { response?: { data?: string } })?.response?.data
      setUploadError(errorText(err) ?? (typeof msg === 'string' ? msg : t('admin.design.uploadFailed')))
    } finally {
      setUploading(false)
    }
  }

  return (
    <div className="mt-3">
      <div className="flex flex-wrap gap-2 mb-2">
        {fonts.map(f => {
          const unavailable = !f.uploadedFileName && !hasFontFiles(f.family)
          return (
          <span key={f.family} title={unavailable ? t('admin.design.fontUnavailable') : undefined}
            className={`inline-flex items-center gap-1.5 pl-3 pr-1.5 py-1 rounded-full border bg-bg text-content text-[0.82rem] ${unavailable ? 'border-red line-through' : 'border-border'}`}
            style={{ fontFamily: `'${f.family}', ${generic}` }}>
            {f.uploadedFileName && <span title={t('admin.design.uploadedFont')} className="text-[0.7rem]">📁</span>}
            {f.family}
            <button type="button" onClick={() => onRemove(f)} disabled={fonts.length <= 1}
              title={fonts.length <= 1 ? t('admin.design.keepOneFont') : t('admin.design.removeFont', { family: f.family })}
              className="w-4 h-4 leading-none rounded-full border-0 bg-transparent text-muted hover:text-red cursor-pointer disabled:opacity-30 disabled:cursor-not-allowed [font-family:inherit]">
              ×
            </button>
          </span>
          )
        })}
      </div>
      <form onSubmit={handleAdd} className="flex gap-2 flex-wrap items-center">
        <select value={draft} onChange={e => setDraft(e.target.value)} disabled={addable.length === 0}
          aria-label={t('admin.design.chooseFont')} className={`${inpCls} w-[260px]`}>
          <option value="">{t('admin.design.chooseFont')}</option>
          {addable.map(f => <option key={f.family} value={f.family}>{f.family}</option>)}
        </select>
        <button type="submit" disabled={!draft}
          className="px-3 py-1 bg-transparent border border-border rounded text-sm text-content cursor-pointer disabled:opacity-40">
          {t('admin.design.addFont')}
        </button>
        <input ref={fileInputRef} type="file" accept={UPLOAD_ACCEPT} onChange={handleFileChosen} className="hidden" />
        <button type="button" onClick={() => fileInputRef.current?.click()} disabled={uploading}
          className="px-3 py-1 bg-transparent border border-border rounded text-sm text-content cursor-pointer disabled:opacity-40">
          {uploading ? t('admin.design.uploading') : t('admin.design.uploadOwnFile')}
        </button>
      </form>
      <p className="text-[0.72rem] text-muted mt-1">{t('admin.design.uploadHint')}</p>
      {uploadError && <p className="text-[0.78rem] text-red mt-1">{uploadError}</p>}
    </div>
  )
}

export default function DesignAdminPage() {
  const { t } = useTranslation()
  const qc = useQueryClient()
  const { data } = useDesignSettingsQuery()
  const [form, setForm] = useState<DesignSettings>({})
  const [saved, setSaved] = useState(false)
  const [saving, setSaving] = useState(false)
  const [saveError, setSaveError] = useState<string | null>(null)

  useEffect(() => { if (data) setForm(data) }, [data])

  function set<K extends keyof DesignSettings>(key: K, value: DesignSettings[K]) {
    setForm(prev => ({ ...prev, [key]: value }))
  }

  function colorValue(key: keyof typeof CSS_DEFAULTS): string {
    return (form[key] as string | null | undefined) ?? ''
  }

  const effectiveHeadingFonts = resolveHeadingFonts(form.headingFonts)
  const effectiveBodyFonts = resolveBodyFonts(form.bodyFonts)

  // Fallback fürs <select>, falls DEFAULT_FONT_HEADING/-BODY selbst aus der Liste gelöscht
  // wurde (nur möglich, seit Löschen existiert) — sonst zeigt der Browser eine leere Auswahl,
  // weil form.fontHeading ?? DEFAULT_FONT_HEADING auf einen nicht mehr vorhandenen <option>-Wert
  // zeigen würde.
  const displayFontHeading = form.fontHeading
    ?? (effectiveHeadingFonts.some(f => f.family === DEFAULT_FONT_HEADING) ? DEFAULT_FONT_HEADING : effectiveHeadingFonts[0]?.family)
    ?? DEFAULT_FONT_HEADING
  const displayFontBody = form.fontBody
    ?? (effectiveBodyFonts.some(f => f.family === DEFAULT_FONT_BODY) ? DEFAULT_FONT_BODY : effectiveBodyFonts[0]?.family)
    ?? DEFAULT_FONT_BODY

  // Lädt alle im Dropdown/als Chips sichtbaren Schriftarten, damit Select-Optionen und Chips
  // tatsächlich in ihrer eigenen Schriftart erscheinen (nicht nur die gerade aktive Auswahl,
  // die DesignSettingsProvider.tsx fürs Live-Theme lädt) — eingebaute Schriften aus dem eigenen
  // Build (loadFonts, bleiben danach geladen), eigene hochgeladene Dateien über @font-face in
  // einem eigenen <style>, getrennt vom Live-Theme. Hier soll bewusst die ganze Liste vorgeladen
  // werden, nicht nur die gespeicherte Auswahl.
  const previewFonts = [...effectiveHeadingFonts, ...effectiveBodyFonts]
  const previewBuiltIn = previewFonts.filter(f => !f.uploadedFileName)
  const previewUploadedFonts = previewFonts.filter(f => f.uploadedFileName)
  // Fertige Liste bzw. CSS als Abhängigkeit: der Effekt läuft nur, wenn sich am Geladenen wirklich etwas ändert
  const previewBuiltInKey = previewBuiltIn.map(f => `${f.family}:${f.weights.join(',')}`).join('|')
  const previewFontFaceCss = previewUploadedFonts.length > 0 ? fontFaceCssFor(previewUploadedFonts) : ''
  const PREVIEW_STYLE_ID = 'design-admin-preview-uploaded-fonts'
  useEffect(() => {
    loadFonts(previewBuiltInKey.split('|').filter(Boolean).map(entry => {
      const [family, weights] = entry.split(':')
      return { family, weights: weights.split(',').map(Number) }
    }))

    let style = document.getElementById(PREVIEW_STYLE_ID) as HTMLStyleElement | null
    if (!previewFontFaceCss) {
      style?.remove()
    } else {
      if (!style) {
        style = document.createElement('style')
        style.id = PREVIEW_STYLE_ID
        document.head.appendChild(style)
      }
      style.textContent = previewFontFaceCss
    }
  }, [previewBuiltInKey, previewFontFaceCss])
  // Nur beim Verlassen der Seite entfernen — sonst würde jede Änderung an der Liste
  // (Hinzufügen/Löschen eines Fonts) den Style kurz entfernen und neu anlegen.
  useEffect(() => () => {
    document.getElementById(PREVIEW_STYLE_ID)?.remove()
  }, [])

  // uploadedFileName muss beim Umbauen der Liste mit durchgereicht werden — sonst würde ein
  // vorher hochgeladener Font beim nächsten Hinzufügen/Entfernen eines anderen Eintrags in
  // derselben Kategorie stillschweigend zu einer (nicht vorhandenen) eingebauten Schrift.
  function toEntry(f: FontOption) {
    return { family: f.family, weights: f.weights, uploadedFileName: f.uploadedFileName }
  }

  function addFont(category: 'heading' | 'body', family: string) {
    const current = category === 'heading' ? effectiveHeadingFonts : effectiveBodyFonts
    const next = [...current.map(toEntry), { family, weights: builtInFont(family)?.weights ?? CUSTOM_FONT_WEIGHTS }]
    set(category === 'heading' ? 'headingFonts' : 'bodyFonts', next)
  }

  async function uploadFont(category: 'heading' | 'body', family: string, file: File) {
    const body = new FormData()
    body.append('file', file)
    const res = await apiClient.post<{ fileName: string }>('/design/fonts', body, {
      headers: { 'Content-Type': 'multipart/form-data' },
    })
    const current = category === 'heading' ? effectiveHeadingFonts : effectiveBodyFonts
    const next = [...current.map(toEntry), { family, uploadedFileName: res.data.fileName }]
    set(category === 'heading' ? 'headingFonts' : 'bodyFonts', next)
  }

  function removeFont(category: 'heading' | 'body', font: FontOption) {
    const { family, uploadedFileName } = font
    const current = category === 'heading' ? effectiveHeadingFonts : effectiveBodyFonts
    if (current.length <= 1) return // mindestens eine Schriftart muss auswählbar bleiben
    const next = current.filter(f => f.family !== family).map(toEntry)
    set(category === 'heading' ? 'headingFonts' : 'bodyFonts', next)
    if (uploadedFileName) apiClient.delete(`/design/fonts/${uploadedFileName}`).catch(() => {})
    if (category === 'heading' && form.fontHeading === family) set('fontHeading', null)
    if (category === 'body' && form.fontBody === family) set('fontBody', null)
  }

  async function handleSave() {
    setSaving(true)
    setSaved(false)
    setSaveError(null)
    try {
      // Menüreihenfolge: Seiten untereinander auch in der Seitenverwaltung umstellen (das Menü ordnet Seiten nach ihr, siehe navOrder.ts).
      const navPageIds = (form.navOrder ?? []).filter(isNavPageKey).map(k => k.slice('page:'.length))
      if (navPageIds.length > 1) {
        try {
          const all = (await apiClient.get<{ id: string }[]>('/pages/admin')).data.map(p => p.id)
          const ids = reorderedPageIds(all, navPageIds.filter(id => all.includes(id)))
          if (ids) {
            await apiClient.put('/pages/admin/reorder', ids)
            await qc.invalidateQueries({ queryKey: ['nav-pages'] })
            await qc.invalidateQueries({ queryKey: ['admin-pages'] })
          }
        } catch {
          setSaveError(t('admin.design.navOrderPagesFailed'))
        }
      }
      // Leere Strings/0 als "zurück auf Default" (null) behandeln statt sie zu speichern.
      const cleaned: DesignSettings = Object.fromEntries(
        Object.entries(form).map(([k, v]) => [k, v === '' || v === 0 ? null : v])
      )
      await apiClient.put('/design', cleaned)
      await qc.invalidateQueries({ queryKey: ['design-settings'] })
      setSaved(true)
      setTimeout(() => setSaved(false), 3000)
    } finally {
      setSaving(false)
    }
  }

  function resetAll() {
    setForm({})
  }

  return (
    <div className="w-full max-w-[900px] mx-auto p-4 sm:p-8">
      <Link to="/admin/settings" className="text-fg-muted text-sm">{t('admin.design.back')}</Link>
      <div className="flex flex-wrap justify-between items-center gap-3 my-4 mb-8">
        <h1 className="font-heading">{t('admin.design.title')}</h1>
        <button onClick={resetAll} className="px-4 py-2 bg-transparent border border-border rounded text-sm text-muted cursor-pointer">
          {t('admin.design.resetAll')}
        </button>
      </div>

      {/* Schriftarten */}
      <section className="bg-surface rounded-lg p-6 border border-border mb-6">
        <h2 className="text-[1.1rem] mb-1 text-muted font-semibold">{t('admin.design.fontTitle')}</h2>
        <p className="text-[0.8rem] text-muted mb-5">
          {t('admin.design.fontIntro')}
        </p>

        <div className="flex flex-col gap-4">
          <div>
            <p className="text-sm font-semibold mb-2 text-content">{t('admin.design.headings')}</p>
            <select value={displayFontHeading} onChange={e => set('fontHeading', e.target.value)}
              className={`${inpCls} w-[260px]`} style={{ fontFamily: `'${displayFontHeading}', serif` }}>
              {effectiveHeadingFonts.map(f => (
                <option key={f.family} value={f.family} style={{ fontFamily: `'${f.family}', serif` }}>{f.family}</option>
              ))}
            </select>
            <p className="mt-2 text-[1.4rem] px-3 py-2 rounded" style={{
              background: colorValue('colorSurface') || CSS_DEFAULTS.colorSurface,
              fontFamily: `'${displayFontHeading}', serif`,
              color: colorValue('colorHeading') || colorValue('colorContent') || CSS_DEFAULTS.colorHeading,
            }}>
              {t('admin.design.sampleHeading')}
            </p>
            <FontListManager fonts={effectiveHeadingFonts} generic="serif"
              onAdd={f => addFont('heading', f)} onUpload={(f, file) => uploadFont('heading', f, file)}
              onRemove={f => removeFont('heading', f)} />
          </div>

          <div>
            <p className="text-sm font-semibold mb-2 text-content">{t('admin.design.bodyText')}</p>
            <select value={displayFontBody} onChange={e => set('fontBody', e.target.value)}
              className={`${inpCls} w-[260px]`} style={{ fontFamily: `'${displayFontBody}', sans-serif` }}>
              {effectiveBodyFonts.map(f => (
                <option key={f.family} value={f.family} style={{ fontFamily: `'${f.family}', sans-serif` }}>{f.family}</option>
              ))}
            </select>
            <p className="mt-2 text-[0.95rem] px-3 py-2 rounded" style={{
              background: colorValue('colorSurface') || CSS_DEFAULTS.colorSurface,
              fontFamily: `'${displayFontBody}', sans-serif`,
              color: colorValue('colorContent') || CSS_DEFAULTS.colorContent,
            }}>
              {t('admin.design.sampleBody')}
            </p>
            <FontListManager fonts={effectiveBodyFonts} generic="sans-serif"
              onAdd={f => addFont('body', f)} onUpload={(f, file) => uploadFont('body', f, file)}
              onRemove={f => removeFont('body', f)} />
          </div>
        </div>
      </section>

      {/* Farbschema */}
      <section className="bg-surface rounded-lg p-6 border border-border mb-6">
        <h2 className="text-[1.1rem] mb-1 text-muted font-semibold">{t('admin.design.colorsTitle')}</h2>
        <p className="text-[0.8rem] text-muted mb-5">
          {t('admin.design.colorsIntro')}
        </p>

        <div className="flex flex-col gap-6">
          <div>
            <p className="text-[0.78rem] text-muted uppercase tracking-[0.08em] mb-3">{t('admin.design.accentColors')}</p>
            <div className="flex flex-col gap-3">
              <ColorField label={t('admin.design.colorPrimary')} value={colorValue('colorPrimary')} defaultValue={CSS_DEFAULTS.colorPrimary} onChange={v => set('colorPrimary', v)} />
              <ColorField label={t('admin.design.colorSecondary')} value={colorValue('colorSecondary')} defaultValue={CSS_DEFAULTS.colorSecondary} onChange={v => set('colorSecondary', v)} />
            </div>
          </div>

          <div>
            <p className="text-[0.78rem] text-muted uppercase tracking-[0.08em] mb-3">{t('admin.design.backgrounds')}</p>
            <div className="flex flex-col gap-3">
              <ColorField label={t('admin.design.colorBg')} value={colorValue('colorBg')} defaultValue={CSS_DEFAULTS.colorBg} onChange={v => set('colorBg', v)} />
              <ColorField label={t('admin.design.colorSurface')} value={colorValue('colorSurface')} defaultValue={CSS_DEFAULTS.colorSurface} onChange={v => set('colorSurface', v)} />
              <ColorField label={t('admin.design.colorSurface2')} value={colorValue('colorSurface2')} defaultValue={CSS_DEFAULTS.colorSurface2} onChange={v => set('colorSurface2', v)} />
              <ColorField label={t('admin.design.colorBorder')} value={colorValue('colorBorder')} defaultValue={CSS_DEFAULTS.colorBorder} onChange={v => set('colorBorder', v)} />
            </div>
          </div>

          <div>
            <p className="text-[0.78rem] text-muted uppercase tracking-[0.08em] mb-3">{t('admin.design.textColors')}</p>
            <div className="flex flex-col gap-3">
              <ColorField label={t('admin.design.headings')} value={colorValue('colorHeading')} defaultValue={colorValue('colorContent') || CSS_DEFAULTS.colorHeading} onChange={v => set('colorHeading', v)} />
              <ColorField label={t('admin.design.bodyText')} value={colorValue('colorContent')} defaultValue={CSS_DEFAULTS.colorContent} onChange={v => set('colorContent', v)} />
              <ColorField label={t('admin.design.colorMuted')} value={colorValue('colorMuted')} defaultValue={CSS_DEFAULTS.colorMuted} onChange={v => set('colorMuted', v)} />
            </div>
          </div>

          <div>
            <p className="text-[0.78rem] text-muted uppercase tracking-[0.08em] mb-3">{t('admin.design.navFooter')}</p>
            <div className="flex flex-col gap-3">
              <ColorField label={t('admin.design.colorNavBg')} value={colorValue('colorNavBg')} defaultValue={CSS_DEFAULTS.colorNavBg} onChange={v => set('colorNavBg', v)} />
              <ColorField label={t('admin.design.colorNavText')} value={colorValue('colorNavText')} defaultValue={CSS_DEFAULTS.colorNavText} onChange={v => set('colorNavText', v)} />
              <ColorField label={t('admin.design.colorNavBorder')} value={colorValue('colorNavBorder')} defaultValue={CSS_DEFAULTS.colorNavBorder} onChange={v => set('colorNavBorder', v)} />
              <ColorField label={t('admin.design.colorNavAccent')} value={colorValue('colorNavAccent')} defaultValue={CSS_DEFAULTS.colorNavAccent} onChange={v => set('colorNavAccent', v)} />
            </div>
          </div>
        </div>
      </section>

      {/* Titelleiste */}
      <NavbarLogoSection value={form.navbarLogoHeightPx ?? null} onChange={v => set('navbarLogoHeightPx', v)}
        layout={form.navbarLayout === 'stage' ? 'stage' : 'standard'} onLayoutChange={v => set('navbarLayout', v === 'stage' ? 'stage' : null)} />
      <NavOrderSection value={form.navOrder} onChange={v => set('navOrder', v)} stage={form.navbarLayout === 'stage'}
        fontPx={form.navFontSizePx ?? null} onFontChange={v => set('navFontSizePx', v)} />

      {/* Schriftgrößen */}
      <section className="bg-surface rounded-lg p-6 border border-border mb-6">
        <h2 className="text-[1.1rem] mb-1 text-muted font-semibold">{t('admin.design.sizesTitle')}</h2>
        <p className="text-[0.8rem] text-muted mb-5">
          {t('admin.design.sizesIntro')}
        </p>
        <div className="flex flex-wrap gap-5">
          {([
            ['baseFontSizePx', t('admin.design.bodyText'), SIZE_DEFAULTS.baseFontSizePx],
            ['headingH1SizePx', t('admin.design.heading1'), SIZE_DEFAULTS.headingH1SizePx],
            ['headingH2SizePx', t('admin.design.heading2'), SIZE_DEFAULTS.headingH2SizePx],
            ['headingH3SizePx', t('admin.design.heading3'), SIZE_DEFAULTS.headingH3SizePx],
            ['headingH4SizePx', t('admin.design.heading4'), SIZE_DEFAULTS.headingH4SizePx],
          ] as const).map(([key, label, def]) => (
            <label key={key} className="flex flex-col gap-1 text-[0.8rem] text-muted">
              {label}
              <input type="number" min={8} max={96} value={(form[key] as number | null | undefined) ?? ''} placeholder={String(def)}
                onChange={e => set(key, e.target.value ? Number(e.target.value) : null)}
                className={inpCls} style={{ width: 90 }} />
            </label>
          ))}
        </div>
      </section>

      <div className="flex gap-3 items-center">
        <button onClick={handleSave} className={btnCls} disabled={saving}>
          {saving ? t('admin.common.saving') : t('admin.common.save')}
        </button>
        {saved && <span className="bg-[#1a6b1a] text-white text-[length:0.78rem] py-[0.2rem] px-[0.6rem] rounded-[12px] font-semibold">{t('admin.design.savedBadge')}</span>}
        {saveError && <span className="text-[0.8rem] text-red">{saveError}</span>}
      </div>
    </div>
  )
}

// Logo-Höhe in der Titelleiste mit Vorschau in den aktuellen Farben der Leiste (wird erst mit „Speichern“ übernommen).
function NavbarLogoSection({ value, onChange, layout, onLayoutChange }: {
  value: number | null
  onChange: (v: number | null) => void
  layout: 'standard' | 'stage'
  onLayoutChange: (v: 'standard' | 'stage') => void
}) {
  const { t } = useTranslation()
  const { data: branding } = useQuery({
    queryKey: ['branding'],
    queryFn: () => apiClient.get<{ siteName?: string | null; navbarLogoUrl?: string | null }>('/settings/branding').then(r => r.data),
    staleTime: 300_000,
  })
  const stage = layout === 'stage'
  const fallback = stage ? STAGE_DEFAULT_LOGO_PX : 36
  const height = value ?? fallback
  return (
    <section className="bg-surface rounded-lg p-6 border border-border mb-6">
      <h2 className="text-[1.1rem] mb-1 text-muted font-semibold">{t('admin.design.navbarTitle')}</h2>
      <div className="flex flex-col gap-2 mb-5" role="radiogroup" aria-label={t('admin.design.navbarLayout')}>
        <label className="flex gap-2 items-start cursor-pointer text-[0.9rem]">
          <input type="radio" name="navbar-layout" className="mt-1" checked={!stage} onChange={() => onLayoutChange('standard')} />
          <span><strong>{t('admin.design.navbarLayoutStandard')}</strong> <span className="text-muted text-[0.8rem]">— {t('admin.design.navbarLayoutStandardHint')}</span></span>
        </label>
        <label className="flex gap-2 items-start cursor-pointer text-[0.9rem]">
          <input type="radio" name="navbar-layout" className="mt-1" checked={stage} onChange={() => onLayoutChange('stage')} />
          <span><strong>{t('admin.design.navbarLayoutStage')}</strong> <span className="text-muted text-[0.8rem]">— {t('admin.design.navbarLayoutStageHint')}</span></span>
        </label>
      </div>
      <p className="text-[0.8rem] text-muted mb-5">
        <Trans i18nKey={stage ? 'admin.design.navbarIntroStage' : 'admin.design.navbarIntro'} values={{ px: STAGE_DEFAULT_LOGO_PX }}
          components={{ 1: <Link to="/admin/settings/website" className="underline" /> }} />
      </p>
      <div className="flex flex-wrap items-center gap-4 mb-5">
        <input type="range" min={20} max={160} step={2} value={height} aria-label={t('admin.design.logoHeight')}
          onChange={e => onChange(Number(e.target.value))} className="w-[260px] max-md:w-auto max-md:flex-1 max-md:min-w-0" />
        <input type="number" min={20} max={160} value={value ?? ''} placeholder={String(fallback)} aria-label={t('admin.design.logoHeightPx')}
          onChange={e => onChange(e.target.value ? Math.min(160, Math.max(20, Number(e.target.value))) : null)}
          className={inpCls} style={{ width: 90 }} />
        {value != null && (
          <button type="button" onClick={() => onChange(null)} className="text-[0.8rem] text-muted underline bg-transparent border-0 cursor-pointer p-0">
            {t('admin.design.reset')}
          </button>
        )}
      </div>
      {stage ? (
        <div data-testid="navbar-logo-preview" className="bg-nav-bg border border-nav-border rounded relative flex justify-end items-center px-8"
          style={{ height: height + 16 }}>
          <span className="absolute left-1/2 -translate-x-1/2 top-1/2 -translate-y-1/2">
            {branding?.navbarLogoUrl
              ? <img src={branding.navbarLogoUrl} alt={t('admin.design.logoPreviewAlt')} className="block w-auto max-w-[40vw] object-contain" style={{ height }} />
              : <span className="font-bold text-nav-text font-heading tracking-wide">{branding?.siteName ?? t('admin.design.noLogo')}</span>}
          </span>
          <span className="flex gap-6 text-sm text-nav-text opacity-85"><span>{t('admin.design.previewNavEvents')}</span><span>{t('admin.design.previewNavContact')}</span></span>
        </div>
      ) : (
        <div data-testid="navbar-logo-preview" className="bg-nav-bg border border-nav-border rounded flex justify-between items-center px-8 py-3">
          {branding?.navbarLogoUrl
            ? <img src={branding.navbarLogoUrl} alt={t('admin.design.logoPreviewAlt')} className="navbar-logo" data-sized={value ? '' : undefined}
                style={value ? { '--navbar-logo-height': `${value}px` } as React.CSSProperties : undefined} />
            : <span className="font-bold text-nav-text font-heading tracking-wide">{branding?.siteName ?? t('admin.design.noLogo')}</span>}
          <span className="flex gap-6 text-sm text-nav-text opacity-85"><span>{t('admin.design.previewNavStart')}</span><span>{t('admin.design.previewNavEvents')}</span><span>{t('admin.design.previewNavContact')}</span></span>
        </div>
      )}
    </section>
  )
}

interface MenuPage { id: string; title: string; sortOrder: number; showInNav: boolean }
type MenuEntry = { key: string; label: string; note: string }

const NAV_FONT_DEFAULT = 14

// Menü der Titelleiste: Schriftgröße und Reihenfolge aller Einträge (Seiten, Dashboard, Orga, Addon-Einträge, Konto, Abmelden,
// Sprachwahl). Bei „Bühne“ wahlweise selbst festlegen, was links und was rechts vom Logo steht (Schlüssel „logo“ in navOrder). Wird
// erst mit „Speichern“ übernommen; die Seiten untereinander dann auch in der Seitenverwaltung.
function NavOrderSection({ value, onChange, stage, fontPx, onFontChange }: {
  value: string[] | null | undefined
  onChange: (v: string[] | null) => void
  stage: boolean
  fontPx: number | null
  onFontChange: (v: number | null) => void
}) {
  const { t } = useTranslation()
  const { data: allPages } = useQuery({
    queryKey: ['nav-pages'],
    queryFn: () => apiClient.get<MenuPage[]>('/pages').then(r => r.data),
    staleTime: 60_000,
  })
  const addonLinks = useAddonSlot('site.nav')
  const addonText = useAddonText()
  const languageSwitcher = useFeatureFlag('LanguageSwitcherFrontend', false)
  const pages = (allPages ?? []).filter(p => p.showInNav).sort((a, b) => a.sortOrder - b.sortOrder)
  const entries: MenuEntry[] = [
    ...pages.map(p => ({ key: navPageKey(p.id), label: p.title, note: t('admin.design.navOrderNotePage') })),
    { key: NAV_KEY_ADMIN, label: t('admin.design.navOrderAdmin'), note: t('admin.design.navOrderNoteAdmin') },
    { key: NAV_KEY_ORGA, label: t('adminNav.orga'), note: t('admin.design.navOrderNoteOrga') },
    ...addonLinks.map(i => ({ key: navAddonKey(i.addon, i.id), label: addonText(i.label), note: t('admin.design.navOrderNoteAddon') })),
    { key: NAV_KEY_ACCOUNT, label: t('common.myAccount'), note: t('admin.design.navOrderNoteAccount') },
    { key: NAV_KEY_LOGOUT, label: t('common.logout'), note: t('admin.design.navOrderNoteLogout') },
    ...(languageSwitcher ? [{ key: NAV_KEY_LANG, label: t('admin.design.navOrderLang'), note: t('admin.design.navOrderNoteLang') }] : []),
  ]
  const { items: list, logoAt } = applyNavOrderWithLogo(entries, value, true)
  const fixed = stage && logoAt !== null
  const keys = list.map(e => e.key)
  // Gespeichert wird immer die ganze Liste; die Logo-Stelle bleibt erhalten, auch wenn gerade „Standard“ eingestellt ist.
  const save = (k: string[], at: number | null) => onChange(at === null ? k : [...k.slice(0, at), NAV_KEY_LOGO, ...k.slice(at)])

  function move(idx: number, delta: -1 | 1) {
    const k = [...keys]
    const [moved] = k.splice(idx, 1)
    k.splice(idx + delta, 0, moved)
    save(k, logoAt)
  }
  // Auf die andere Seite: nach links ans Ende der linken Liste, nach rechts an den Anfang der rechten (jeweils ans Logo).
  function switchSide(idx: number) {
    const at = logoAt ?? 0
    const k = [...keys]
    const [moved] = k.splice(idx, 1)
    if (idx < at) { k.splice(at - 1, 0, moved); save(k, at - 1) }
    else { k.splice(at, 0, moved); save(k, at + 1) }
  }
  const setFixed = (on: boolean) => save(keys, on ? Math.ceil(keys.length / 2) : null)

  const arrowCls = 'bg-transparent border border-border rounded px-2 py-0.5 text-[0.75rem] cursor-pointer disabled:opacity-30 disabled:cursor-default'
  const row = (e: MenuEntry, idx: number, first: boolean, last: boolean, side?: 'left' | 'right') => (
    <li key={e.key} className="flex items-center gap-3 px-3 py-1.5 rounded border border-border bg-bg text-[0.9rem]">
      <span className="w-6 text-muted text-[0.75rem] text-right">{idx + 1}.</span>
      <span className="flex-1">{e.label} <span className="text-muted text-[0.75rem]">— {e.note}</span></span>
      {side && (
        <button type="button" className={arrowCls} onClick={() => switchSide(idx)}
          aria-label={t(side === 'left' ? 'admin.design.navToRightAria' : 'admin.design.navToLeftAria', { label: e.label })}>
          {t(side === 'left' ? 'admin.design.navToRight' : 'admin.design.navToLeft')}
        </button>
      )}
      <button type="button" className={arrowCls} disabled={first} onClick={() => move(idx, -1)}
        aria-label={t('admin.design.navOrderUp', { label: e.label })}>▲</button>
      <button type="button" className={arrowCls} disabled={last} onClick={() => move(idx, 1)}
        aria-label={t('admin.design.navOrderDown', { label: e.label })}>▼</button>
    </li>
  )
  const listCls = 'flex flex-col gap-1 mb-3 list-none p-0'
  const at = logoAt ?? 0

  return (
    <section className="bg-surface rounded-lg p-6 border border-border mb-6" data-testid="nav-order">
      <h2 className="text-[1.1rem] mb-4 text-muted font-semibold">{t('admin.design.navMenuTitle')}</h2>

      <div className="flex flex-wrap items-center gap-4 mb-5">
        <label className="text-[0.9rem]" htmlFor="nav-font-size">{t('admin.design.navFontSize')}</label>
        <input id="nav-font-size" type="range" min={10} max={28} step={1} value={fontPx ?? NAV_FONT_DEFAULT}
          onChange={e => onFontChange(Number(e.target.value))} className="w-[200px] max-md:w-auto max-md:flex-1 max-md:min-w-0" />
        <input type="number" min={10} max={28} value={fontPx ?? ''} placeholder={String(NAV_FONT_DEFAULT)} aria-label={t('admin.design.navFontSizePx')}
          onChange={e => onFontChange(e.target.value ? Math.min(28, Math.max(10, Number(e.target.value))) : null)}
          className={inpCls} style={{ width: 80 }} />
        {fontPx != null && (
          <button type="button" onClick={() => onFontChange(null)} className="text-[0.8rem] text-muted underline bg-transparent border-0 cursor-pointer p-0">
            {t('admin.design.reset')}
          </button>
        )}
        <span className="text-muted" style={{ fontSize: fontPx ?? NAV_FONT_DEFAULT }}>{t('admin.design.navFontPreview', { label: list[0]?.label ?? '' })}</span>
      </div>

      <h3 className="text-[0.95rem] font-semibold mb-1">{t('admin.design.navOrderTitle')}</h3>
      {stage && (
        <div className="flex flex-col gap-1 mb-3 text-[0.9rem]" role="radiogroup" aria-label={t('admin.design.navSplitAria')}>
          <label className="flex gap-2 items-start cursor-pointer">
            <input type="radio" name="nav-split" className="mt-1" checked={!fixed} onChange={() => setFixed(false)} />
            <span>{t('admin.design.navSplitAuto')} <span className="text-muted text-[0.8rem]">— {t('admin.design.navSplitAutoHint')}</span></span>
          </label>
          <label className="flex gap-2 items-start cursor-pointer">
            <input type="radio" name="nav-split" className="mt-1" checked={fixed} onChange={() => setFixed(true)} />
            <span>{t('admin.design.navSplitFixed')} <span className="text-muted text-[0.8rem]">— {t('admin.design.navSplitFixedHint')}</span></span>
          </label>
        </div>
      )}
      <p className="text-[0.8rem] text-muted mb-4">
        {t('admin.design.navOrderIntro')}
        {' '}<Trans i18nKey="admin.design.navOrderIntroPages" components={{ 1: <Link to="/admin/pages" className="underline" /> }} />
      </p>

      {fixed ? (
        <div className="grid grid-cols-2 max-md:grid-cols-1 gap-4">
          <div data-testid="nav-order-left">
            <h4 className="text-[0.85rem] text-muted mb-2">{t('admin.design.navLeftTitle')}</h4>
            {at === 0 && <p className="text-[0.8rem] text-muted mb-3">{t('admin.design.navSideEmpty')}</p>}
            <ol className={listCls}>{list.slice(0, at).map((e, i) => row(e, i, i === 0, i === at - 1, 'left'))}</ol>
          </div>
          <div data-testid="nav-order-right">
            <h4 className="text-[0.85rem] text-muted mb-2">{t('admin.design.navRightTitle')}</h4>
            {at === list.length && <p className="text-[0.8rem] text-muted mb-3">{t('admin.design.navSideEmpty')}</p>}
            <ol className={listCls}>{list.slice(at).map((e, i) => row(e, at + i, i === 0, at + i === list.length - 1, 'right'))}</ol>
          </div>
        </div>
      ) : (
        <ol className={listCls}>{list.map((e, idx) => row(e, idx, idx === 0, idx === list.length - 1))}</ol>
      )}

      {value?.length ? (
        <button type="button" onClick={() => onChange(null)} className="text-[0.8rem] text-muted underline bg-transparent border-0 cursor-pointer p-0">
          {t('admin.design.navOrderReset')}
        </button>
      ) : null}
    </section>
  )
}
