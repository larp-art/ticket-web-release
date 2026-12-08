import { useEffect, useRef, useState } from 'react'
import { useQuery, useQueryClient } from '@tanstack/react-query'
import { Link } from 'react-router-dom'
import { Trans, useTranslation } from 'react-i18next'
import { apiClient } from '../../api/client'
import { errorText } from '../../utils/errorText'
import {
  DEFAULT_FONT_HEADING, DEFAULT_FONT_BODY, CUSTOM_FONT_WEIGHTS,
  resolveHeadingFonts, resolveBodyFonts, googleFontsUrlFor, fontFaceCssFor, type FontOption,
} from '../../design/fonts'
import { useDesignSettingsQuery, type DesignSettings } from '../../design/DesignSettingsProvider'
import { DESIGN_COLOR_DEFAULTS } from '../../design/colorSchemes'
import { inpCls, btnCls } from './settingsShared'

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

// Aus einem Dateinamen einen brauchbaren Vorschlag für den Schriftart-Namen ableiten (nur
// Fallback, falls beim Hochladen kein eigener Name eingetragen wurde): Endung weg,
// "-"/"_" zu Leerzeichen, jedes Wort groß.
function familyFromFileName(fileName: string): string {
  const base = fileName.replace(/\.[^.]+$/, '').replace(/[-_]+/g, ' ').trim()
  return base.replace(/\w\S*/g, w => w.charAt(0).toUpperCase() + w.slice(1).toLowerCase())
}

// Verwaltung der verfügbaren Schriftarten je Kategorie (Überschrift/Fließtext) — zeigt die
// aktuell aufgelöste Liste (Default oder im Design-Modul bereits angepasst) als Chips mit
// Lösch-Button, plus ein Eingabefeld zum freien Hinzufügen weiterer Google Fonts ODER zum
// Hochladen einer eigenen Schriftdatei. Der Google-Font-Name wird nicht gegen den echten
// Katalog geprüft (kein API-Call) — ein Tippfehler führt höchstens dazu, dass die Schrift
// nicht lädt und auf den Fallback zurückfällt.
function FontListManager({ fonts, generic, onAdd, onUpload, onRemove }: {
  fonts: FontOption[]
  generic: 'serif' | 'sans-serif'
  onAdd: (family: string) => void
  onUpload: (family: string, file: File) => Promise<void>
  onRemove: (font: FontOption) => void
}) {
  const { t } = useTranslation()
  const [draft, setDraft] = useState('')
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

    const family = draft.trim() || familyFromFileName(file.name) || t('admin.design.ownFontFallback')
    if (nameTaken(family)) { setUploadError(t('admin.design.fontTaken', { family })); return }

    setUploading(true)
    setUploadError(null)
    try {
      await onUpload(family, file)
      setDraft('')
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
        {fonts.map(f => (
          <span key={f.family}
            className="inline-flex items-center gap-1.5 pl-3 pr-1.5 py-1 rounded-full border border-border bg-bg text-content text-[0.82rem]"
            style={{ fontFamily: `'${f.family}', ${generic}` }}>
            {f.uploadedFileName && <span title={t('admin.design.uploadedFont')} className="text-[0.7rem]">📁</span>}
            {f.family}
            <button type="button" onClick={() => onRemove(f)} disabled={fonts.length <= 1}
              title={fonts.length <= 1 ? t('admin.design.keepOneFont') : t('admin.design.removeFont', { family: f.family })}
              className="w-4 h-4 leading-none rounded-full border-0 bg-transparent text-muted hover:text-red cursor-pointer disabled:opacity-30 disabled:cursor-not-allowed"
              style={{ fontFamily: 'inherit' }}>
              ×
            </button>
          </span>
        ))}
      </div>
      <form onSubmit={handleAdd} className="flex gap-2 flex-wrap items-center">
        <input value={draft} onChange={e => setDraft(e.target.value)}
          placeholder={t('admin.design.fontPlaceholder')}
          className={`${inpCls} w-[300px]`} />
        <button type="submit" disabled={!draft.trim()}
          className="px-3 py-1 bg-transparent border border-border rounded text-sm text-content cursor-pointer disabled:opacity-40">
          {t('admin.design.addGoogleFont')}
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
  // die DesignSettingsProvider.tsx fürs Live-Theme lädt) — Google Fonts über ein eigenes
  // <link>, eigene hochgeladene Dateien über @font-face in einem eigenen <style>, beide
  // getrennt vom Live-Theme. Hier soll bewusst die ganze Liste vorgeladen werden, nicht nur
  // die gespeicherte Auswahl.
  const previewFonts = [...effectiveHeadingFonts, ...effectiveBodyFonts]
  const previewGoogleFonts = previewFonts.filter(f => !f.uploadedFileName)
  const previewUploadedFonts = previewFonts.filter(f => f.uploadedFileName)
  const previewFontsKey = previewFonts.map(f => `${f.family}:${f.uploadedFileName ?? ''}`).join('|')
  const PREVIEW_LINK_ID = 'design-admin-preview-fonts'
  const PREVIEW_STYLE_ID = 'design-admin-preview-uploaded-fonts'
  useEffect(() => {
    let link = document.getElementById(PREVIEW_LINK_ID) as HTMLLinkElement | null
    if (previewGoogleFonts.length === 0) {
      link?.remove()
    } else {
      if (!link) {
        link = document.createElement('link')
        link.id = PREVIEW_LINK_ID
        link.rel = 'stylesheet'
        document.head.appendChild(link)
      }
      link.href = googleFontsUrlFor(previewGoogleFonts)
    }

    let style = document.getElementById(PREVIEW_STYLE_ID) as HTMLStyleElement | null
    if (previewUploadedFonts.length === 0) {
      style?.remove()
    } else {
      if (!style) {
        style = document.createElement('style')
        style.id = PREVIEW_STYLE_ID
        document.head.appendChild(style)
      }
      style.textContent = fontFaceCssFor(previewUploadedFonts)
    }
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [previewFontsKey])
  // Nur beim Verlassen der Seite entfernen — sonst würde jede Änderung an der Liste
  // (Hinzufügen/Löschen eines Fonts) Link/Style kurz entfernen und neu anlegen.
  useEffect(() => () => {
    document.getElementById(PREVIEW_LINK_ID)?.remove()
    document.getElementById(PREVIEW_STYLE_ID)?.remove()
  }, [])

  // uploadedFileName muss beim Umbauen der Liste mit durchgereicht werden — sonst würde ein
  // vorher hochgeladener Font beim nächsten Hinzufügen/Entfernen eines anderen Eintrags in
  // derselben Kategorie stillschweigend zu einem (nicht existierenden) Google-Font-Namen.
  function toEntry(f: FontOption) {
    return { family: f.family, weights: f.weights, uploadedFileName: f.uploadedFileName }
  }

  function addFont(category: 'heading' | 'body', family: string) {
    const current = category === 'heading' ? effectiveHeadingFonts : effectiveBodyFonts
    const next = [...current.map(toEntry), { family, weights: CUSTOM_FONT_WEIGHTS }]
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
    try {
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
      <Link to="/admin/settings" className="text-[color:var(--acf-888888,#888888)] text-sm">{t('admin.design.back')}</Link>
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
      <NavbarLogoSection value={form.navbarLogoHeightPx ?? null} onChange={v => set('navbarLogoHeightPx', v)} />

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
        {saved && <span style={{ background: '#1a6b1a', color: '#fff', fontSize: '0.78rem', padding: '0.2rem 0.6rem', borderRadius: 12, fontWeight: 600 }}>{t('admin.design.savedBadge')}</span>}
      </div>
    </div>
  )
}

// Logo-Höhe in der Titelleiste mit Vorschau in den aktuellen Farben der Leiste (wird erst mit „Speichern“ übernommen).
function NavbarLogoSection({ value, onChange }: { value: number | null; onChange: (v: number | null) => void }) {
  const { t } = useTranslation()
  const { data: branding } = useQuery({
    queryKey: ['branding'],
    queryFn: () => apiClient.get<{ siteName?: string | null; navbarLogoUrl?: string | null }>('/settings/branding').then(r => r.data),
    staleTime: 300_000,
  })
  const height = value ?? 36
  return (
    <section className="bg-surface rounded-lg p-6 border border-border mb-6">
      <h2 className="text-[1.1rem] mb-1 text-muted font-semibold">{t('admin.design.navbarTitle')}</h2>
      <p className="text-[0.8rem] text-muted mb-5">
        <Trans i18nKey="admin.design.navbarIntro" components={{ 1: <Link to="/admin/settings/website" className="underline" /> }} />
      </p>
      <div className="flex flex-wrap items-center gap-4 mb-5">
        <input type="range" min={20} max={160} step={2} value={height} aria-label={t('admin.design.logoHeight')}
          onChange={e => onChange(Number(e.target.value))} className="w-[260px] max-md:w-auto max-md:flex-1 max-md:min-w-0" />
        <input type="number" min={20} max={160} value={value ?? ''} placeholder="36" aria-label={t('admin.design.logoHeightPx')}
          onChange={e => onChange(e.target.value ? Math.min(160, Math.max(20, Number(e.target.value))) : null)}
          className={inpCls} style={{ width: 90 }} />
        {value != null && (
          <button type="button" onClick={() => onChange(null)} className="text-[0.8rem] text-muted underline bg-transparent border-0 cursor-pointer p-0">
            {t('admin.design.reset')}
          </button>
        )}
      </div>
      <div data-testid="navbar-logo-preview" className="bg-nav-bg border border-nav-border rounded flex justify-between items-center px-8 py-3">
        {branding?.navbarLogoUrl
          ? <img src={branding.navbarLogoUrl} alt={t('admin.design.logoPreviewAlt')} className="navbar-logo" data-sized={value ? '' : undefined}
              style={value ? { '--navbar-logo-height': `${value}px` } as React.CSSProperties : undefined} />
          : <span className="font-bold text-nav-text font-heading tracking-wide">{branding?.siteName ?? t('admin.design.noLogo')}</span>}
        <span className="flex gap-6 text-sm text-nav-text opacity-85"><span>{t('admin.design.previewNavStart')}</span><span>{t('admin.design.previewNavEvents')}</span><span>{t('admin.design.previewNavContact')}</span></span>
      </div>
    </section>
  )
}
