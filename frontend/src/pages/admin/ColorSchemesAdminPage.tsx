import { useState } from 'react'
import { useQueryClient } from '@tanstack/react-query'
import { Link } from 'react-router-dom'
import { useTranslation } from 'react-i18next'
import { apiClient } from '../../api/client'
import { useDialogs } from '../../components/ui/DialogProvider'
import { useDesignSettingsQuery, type DesignSettings } from '../../design/DesignSettingsProvider'
import { COLOR_SCHEMES, DESIGN_COLOR_KEYS, isActiveScheme, schemeColors, type ColorScheme, type DesignColorKey } from '../../design/colorSchemes'

// Fertige Farbschemata für die öffentliche Website (Einstellungen → Farbschemata, hinter der Design-Kachel).
// Übernehmen schreibt die 13 Farbfelder des Design-Moduls; Schriften, Größen und Logo bleiben unverändert.
export default function ColorSchemesAdminPage() {
  const { t } = useTranslation()
  const { confirm } = useDialogs()
  const qc = useQueryClient()
  const { data } = useDesignSettingsQuery()
  const [busy, setBusy] = useState<string | null>(null)
  const [message, setMessage] = useState<{ ok: boolean; text: string } | null>(null)

  // Name des Schemas in der Sprache der Oberfläche; der Name aus colorSchemes.ts ist die Rückfallebene
  const nameOf = (sc: ColorScheme) => t(`admin.colorSchemes.names.${sc.id}`, { defaultValue: sc.name })

  const anyActive = COLOR_SCHEMES.some(sc => isActiveScheme(sc, data))

  async function apply(sc: ColorScheme) {
    if (!anyActive && !(await confirm({ message: t('admin.colorSchemes.confirmCustom', { name: nameOf(sc) }), danger: true }))) return
    setBusy(sc.id)
    setMessage(null)
    try {
      const colors = Object.fromEntries(DESIGN_COLOR_KEYS.map(k => [k, sc.colors ? sc.colors[k] : null])) as Partial<Record<DesignColorKey, string | null>>
      await apiClient.put('/design', { ...(data ?? {}), ...colors } satisfies DesignSettings)
      await qc.invalidateQueries({ queryKey: ['design-settings'] })
      setMessage({ ok: true, text: t('admin.colorSchemes.applied', { name: nameOf(sc) }) })
    } catch {
      setMessage({ ok: false, text: t('admin.colorSchemes.error') })
    } finally {
      setBusy(null)
    }
  }

  return (
    <div className="w-full max-w-[1100px] mx-auto p-4 sm:p-8">
      <Link to="/admin/settings" className="text-fg-muted text-sm">← {t('admin.colorSchemes.back')}</Link>
      <div className="flex flex-wrap justify-between items-center gap-3 my-4 mb-3">
        <h1 className="font-heading">{t('admin.colorSchemes.title')}</h1>
        <Link to="/admin/settings/design" className="text-sm underline text-at-muted">{t('admin.colorSchemes.fineTune')} →</Link>
      </div>
      <p className="text-[0.88rem] mb-2 max-w-[780px] text-at-muted">{t('admin.colorSchemes.intro')}</p>
      <p className="text-[0.8rem] mb-6 max-w-[780px] text-at-muted">{t('admin.colorSchemes.adminHint')}</p>

      {data && !anyActive && (
        <p className="text-[0.85rem] mb-4 px-3 py-2 rounded bg-at-surface2 border border-at-border text-at-text">
          {t('admin.colorSchemes.custom')}
        </p>
      )}
      {message && (
        <p role="status" className="text-[0.85rem] mb-4 px-3 py-2 rounded font-semibold text-white"
          style={{ background: message.ok ? '#1a6b1a' : '#a12a2a' }}>
          {message.ok ? '✓ ' : ''}{message.text}
        </p>
      )}

      <div className="grid gap-5 grid-cols-[repeat(auto-fill,minmax(280px,1fr))]">
        {COLOR_SCHEMES.map(sc => {
          const active = isActiveScheme(sc, data)
          return (
            <div key={sc.id} data-color-scheme={sc.id} className="rounded-lg p-3 flex flex-col gap-3 bg-at-surface"
              style={{ border: `${active ? 2 : 1}px solid ${active ? 'var(--at-accent)' : 'var(--at-border)'}` }}>
              <SchemePreview sc={sc} />
              <div className="flex justify-between items-start gap-3">
                <div className="min-w-0">
                  <p className="m-0 font-semibold text-at-text">{nameOf(sc)}</p>
                  <p className="m-0 text-[0.8rem] text-at-muted">{t(`admin.colorSchemes.desc.${sc.id}`)}</p>
                </div>
                {active
                  ? <span className="shrink-0 text-[0.75rem] font-semibold px-2.5 py-1 rounded-full bg-at-accent text-white">✓ {t('admin.colorSchemes.active')}</span>
                  : <button type="button" onClick={() => apply(sc)} disabled={busy !== null}
                      className="shrink-0 text-[0.8rem] font-semibold px-3 py-1.5 rounded border-0 cursor-pointer disabled:opacity-50 bg-at-accent text-white">
                      {busy === sc.id ? t('admin.colorSchemes.applying') : t('admin.colorSchemes.apply')}
                    </button>}
              </div>
            </div>
          )
        })}
      </div>
    </div>
  )
}

// Verkleinerte Musterseite in den Farben des Schemas (feste Werte, unabhängig vom aktuellen Design und Admin-Theme)
function SchemePreview({ sc }: { sc: ColorScheme }) {
  const { t } = useTranslation()
  const c = schemeColors(sc)
  return (
    <div aria-hidden className="rounded-md overflow-hidden text-left font-body leading-[1.35]" style={{ background: c.colorBg, border: `1px solid ${c.colorBorder}` }}>
      <div className="flex justify-between items-center px-3 py-1.5 text-[11px]" style={{ background: c.colorNavBg, borderBottom: `1px solid ${c.colorNavBorder}` }}>
        <span className="font-heading font-bold" style={{ color: c.colorNavText }}>{t('admin.colorSchemes.sample.site')}</span>
        <span className="flex gap-2.5">
          <span className="opacity-85" style={{ color: c.colorNavText }}>{t('admin.colorSchemes.sample.nav')}</span>
          <span className="font-bold" style={{ color: c.colorNavAccent }}>{t('admin.colorSchemes.sample.dashboard')}</span>
        </span>
      </div>
      <div className="p-3">
        <div className="rounded p-3" style={{ background: c.colorSurface, border: `1px solid ${c.colorBorder}` }}>
          <div className="flex justify-between items-baseline gap-2">
            <span className="font-heading font-semibold text-[15px]" style={{ color: c.colorHeading }}>{t('admin.colorSchemes.sample.title')}</span>
            <span className="font-bold text-[11px]" style={{ color: c.colorSecondary }}>{t('admin.colorSchemes.sample.date')}</span>
          </div>
          <p className="m-0 mt-1 text-[12px]" style={{ color: c.colorContent }}>{t('admin.colorSchemes.sample.text')}</p>
          <p className="m-0 text-[11px]" style={{ color: c.colorMuted }}>{t('admin.colorSchemes.sample.free')}</p>
          <div className="flex items-center gap-3 mt-2">
            <span className="rounded px-2.5 py-1 text-white text-[11px] font-semibold" style={{ background: c.colorPrimary }}>{t('admin.colorSchemes.sample.register')}</span>
            <span className="text-[11px] underline" style={{ color: c.colorPrimary }}>{t('admin.colorSchemes.sample.more')}</span>
          </div>
        </div>
        <div className="flex gap-1.5 mt-2">
          <span className="h-2.5 flex-1 rounded-sm" style={{ background: c.colorSurface2 }} />
          <span className="h-2.5 w-8 rounded-sm" style={{ background: c.colorPrimary }} />
          <span className="h-2.5 w-5 rounded-sm" style={{ background: c.colorSecondary }} />
        </div>
      </div>
    </div>
  )
}
