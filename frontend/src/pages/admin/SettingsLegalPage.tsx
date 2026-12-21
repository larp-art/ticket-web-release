import { useEffect, useState } from 'react'
import { Link } from 'react-router-dom'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { useTranslation } from 'react-i18next'
import { apiClient } from '../../api/client'
import { btnCls } from './settingsShared'

// Einstellungen → Rechtliches (LegalController): welche CMS-Seite Impressum, Datenschutz und Teilnahmebedingungen ist, mit
// Status je Seite, die Meldestelle für Sicherheitslücken und Datenschutz-Bausteine für die eingeschalteten Funktionen.

type Status = 'missing' | 'unpublished' | 'placeholder' | 'ok'
interface Entry { pageId: string | null; slug: string | null; title: string | null; assigned: boolean; status: Status }
interface Features { tickets: boolean; bankTransfer: boolean; payPal: boolean; analytics: boolean; blacklist: boolean; checkIn: boolean; locationHub: boolean; healthData: boolean }
interface LegalAdmin {
  imprintPageId: string | null
  privacyPageId: string | null
  termsPageId: string | null
  securityContact: string | null
  healthConsentEnabled: boolean
  healthConsentText: string
  imprint: Entry
  privacy: Entry
  terms: Entry
  pages: { id: string; slug: string; title: string; isPublished: boolean }[]
  features: Features
}
interface FormState { imprintPageId: string; privacyPageId: string; termsPageId: string; securityContact: string; healthConsentEnabled: boolean }

const STATUS_STYLE: Record<Status, { background: string; color: string }> = {
  missing: { background: '#b01818', color: '#fff' },
  unpublished: { background: '#a85d00', color: '#fff' },
  placeholder: { background: 'var(--ac-warning-solid)', color: 'var(--ac-fg-on-warning)' },
  ok: { background: '#1f7a33', color: '#fff' },
}

// Bausteine in fester Reihenfolge; "always" = gilt für jede Instanz (Mails verschickt jede)
const BLOCKS: { key: string; feature: keyof Features | 'always'; textKey?: string }[] = [
  { key: 'tickets', feature: 'tickets' },
  { key: 'email', feature: 'always' },
  { key: 'healthData', feature: 'healthData' },
  { key: 'bankTransfer', feature: 'bankTransfer' },
  { key: 'payPal', feature: 'payPal' },
  { key: 'analytics', feature: 'analytics' },
  { key: 'blacklist', feature: 'blacklist', textKey: 'admin.blacklist.privacyText' },
  { key: 'checkIn', feature: 'checkIn' },
  { key: 'locationHub', feature: 'locationHub' },
]

export default function SettingsLegalPage() {
  const { t } = useTranslation()
  const qc = useQueryClient()
  const [form, setForm] = useState<FormState | null>(null)
  const [error, setError] = useState('')
  const [saved, setSaved] = useState(false)
  const [copied, setCopied] = useState<string | null>(null)

  const { data, isLoading } = useQuery({
    queryKey: ['legal-admin'],
    queryFn: () => apiClient.get<LegalAdmin>('/settings/legal/admin').then(r => r.data),
  })

  useEffect(() => {
    if (data && !form) setForm({
      imprintPageId: data.imprintPageId ?? '',
      privacyPageId: data.privacyPageId ?? '',
      termsPageId: data.termsPageId ?? '',
      securityContact: data.securityContact ?? '',
      healthConsentEnabled: data.healthConsentEnabled,
    })
  }, [data, form])

  const save = useMutation({
    mutationFn: (f: FormState) => apiClient.put('/settings/legal', {
      imprintPageId: f.imprintPageId || null,
      privacyPageId: f.privacyPageId || null,
      termsPageId: f.termsPageId || null,
      securityContact: f.securityContact.trim() || null,
      healthConsentEnabled: f.healthConsentEnabled,
    }),
    onSuccess: () => {
      setError(''); setSaved(true)
      qc.invalidateQueries({ queryKey: ['legal-admin'] })
      qc.invalidateQueries({ queryKey: ['legal'] })
    },
    onError: (err: unknown) => {
      setSaved(false)
      setError((err as { response?: { data?: { error?: string } } })?.response?.data?.error ?? t('admin.legal.saveError'))
    },
  })

  const set = (k: Exclude<keyof FormState, 'healthConsentEnabled'>) => (v: string) => { setSaved(false); setForm(f => f ? { ...f, [k]: v } : f) }

  async function copy(key: string, text: string) {
    try { await navigator.clipboard?.writeText(text); setCopied(key) } catch { setCopied(null) }
  }

  const rows: { key: 'imprint' | 'privacy' | 'terms'; field: 'imprintPageId' | 'privacyPageId' | 'termsPageId'; fallback?: string }[] = [
    { key: 'imprint', field: 'imprintPageId', fallback: 'impressum' },
    { key: 'privacy', field: 'privacyPageId', fallback: 'datenschutz' },
    { key: 'terms', field: 'termsPageId' },
  ]

  const activeBlocks = data ? BLOCKS.filter(b => b.feature === 'always' || data.features[b.feature]) : []
  const inactiveBlocks = data ? BLOCKS.filter(b => b.feature !== 'always' && !data.features[b.feature]) : []

  return (
    <div className="w-full max-w-[1100px] mx-auto p-4 sm:p-8">
      <Link to="/admin/settings" className="text-fg-muted text-sm">← {t('admin.settings.title')}</Link>
      <h1 className="font-heading my-4 mb-2">{t('admin.legal.title')}</h1>
      <p className="text-[0.85rem] text-muted mb-6 max-w-[760px]">{t('admin.legal.intro')}</p>

      {isLoading || !data || !form ? <p className="text-muted">{t('admin.common.loading')}</p> : <>
        <section className="bg-surface rounded-lg p-4 sm:p-6 border border-border mb-6" data-legal-settings>
          <h2 className="text-[1.1rem] mb-4 text-muted font-semibold">{t('admin.legal.pagesTitle')}</h2>
          <div className="flex flex-col gap-4">
            {rows.map(r => {
              const entry = data[r.key]
              return (
                <div key={r.key} className="grid gap-2 sm:grid-cols-[180px_1fr] sm:items-start" data-legal-row={r.key}>
                  <div className="font-semibold text-content pt-1">{t(`admin.legal.${r.key}`)}</div>
                  <div className="flex flex-col gap-1 min-w-0">
                    <div className="flex flex-wrap items-center gap-2">
                      <select value={form[r.field]} onChange={e => set(r.field)(e.target.value)}
                        className="px-[0.6rem] py-[0.4rem] bg-surface2 border border-border rounded text-content text-sm max-w-full">
                        <option value="">{r.fallback ? t('admin.legal.noAssignmentFallback', { slug: r.fallback }) : t('admin.legal.noAssignment')}</option>
                        {data.pages.map(p => (
                          <option key={p.id} value={p.id}>
                            {p.title} (/{p.slug}){p.isPublished ? '' : ` – ${t('admin.legal.unpublishedSuffix')}`}
                          </option>
                        ))}
                      </select>
                      {(r.key !== 'terms' || entry.pageId) && (
                        <span className="text-[0.75rem] font-semibold px-2 py-0.5 rounded" style={STATUS_STYLE[entry.status]} data-legal-status={entry.status}>
                          {t(`admin.legal.status.${entry.status}`)}
                        </span>
                      )}
                      {entry.slug && entry.status !== 'missing' && (
                        <a href={`/${entry.slug}`} target="_blank" rel="noopener noreferrer" className="text-sm underline text-content">{t('admin.legal.view')}</a>
                      )}
                    </div>
                    <p className="text-[0.78rem] text-muted m-0">
                      {r.key === 'terms' ? t('admin.legal.termsHint') : t(`admin.legal.statusHint.${entry.status}`)}
                    </p>
                  </div>
                </div>
              )
            })}

            <div className="grid gap-2 sm:grid-cols-[180px_1fr] sm:items-start" data-legal-row="security">
              <div className="font-semibold text-content pt-1">{t('admin.legal.security')}</div>
              <div className="flex flex-col gap-1 min-w-0">
                <input value={form.securityContact} onChange={e => set('securityContact')(e.target.value)} maxLength={300}
                  placeholder={t('admin.legal.securityPlaceholder')}
                  className="px-[0.6rem] py-[0.4rem] bg-surface2 border border-border rounded text-content text-sm w-full max-w-[460px]" />
                <p className="text-[0.78rem] text-muted m-0">{t('admin.legal.securityHint')}</p>
              </div>
            </div>

            <div className="grid gap-2 sm:grid-cols-[180px_1fr] sm:items-start" data-legal-row="health-consent">
              <div className="font-semibold text-content pt-1">{t('admin.legal.healthConsent')}</div>
              <div className="flex flex-col gap-1 min-w-0">
                <label className="flex items-start gap-2 text-sm text-content cursor-pointer">
                  <input type="checkbox" className="mt-[3px]" checked={form.healthConsentEnabled}
                    onChange={e => { setSaved(false); setForm(f => f && ({ ...f, healthConsentEnabled: e.target.checked })) }} />
                  <span>{t('admin.legal.healthConsentLabel')}</span>
                </label>
                <p className="text-[0.78rem] text-muted m-0 max-w-[640px]">{t('admin.legal.healthConsentHint')}</p>
                <blockquote className="text-[0.82rem] text-content bg-surface2 border border-border rounded px-3 py-2 m-0 mt-1 max-w-[640px]" data-health-consent-text>
                  {data?.healthConsentText}
                </blockquote>
                <p className="text-[0.78rem] text-muted m-0">
                  {t('admin.legal.healthConsentTextHint')}{' '}
                  <Link to="/admin/settings/languages" className="underline text-content">{t('admin.legal.healthConsentTextLink')}</Link>
                </p>
              </div>
            </div>
          </div>

          <div className="flex flex-wrap items-center gap-3 mt-5">
            <button className={btnCls} disabled={save.isPending} onClick={() => save.mutate(form)}>
              {save.isPending ? t('admin.legal.saving') : t('admin.legal.save')}
            </button>
            <Link to="/admin/pages" className="text-sm underline text-content">{t('admin.legal.managePages')}</Link>
            <Link to="/rechtliches" className="text-sm underline text-content">{t('admin.legal.publicOverview')}</Link>
            {saved && <span className="text-sm text-muted">{t('admin.legal.saved')}</span>}
            {error && <span className="text-sm text-fg-danger">{error}</span>}
          </div>
        </section>

        <section className="bg-surface rounded-lg p-4 sm:p-6 border border-border mb-6" data-legal-blocks>
          <h2 className="text-[1.1rem] mb-2 text-muted font-semibold">{t('admin.legal.blocksTitle')}</h2>
          <p className="text-[0.82rem] text-muted mt-0 mb-4 max-w-[760px]">{t('admin.legal.blocksIntro')}</p>
          <div className="flex flex-col gap-2">
            {activeBlocks.map(b => {
              const text = t(b.textKey ?? `admin.legal.blocks.${b.key}.text`)
              return (
                <details key={b.key} className="rounded border border-border bg-surface2 px-3 py-2" data-legal-block={b.key}>
                  <summary className="cursor-pointer text-[0.9rem] font-semibold text-content">{t(`admin.legal.blocks.${b.key}.title`)}</summary>
                  <pre className="whitespace-pre-wrap text-[0.82rem] text-content bg-surface rounded p-3 mt-2 mb-2 font-[inherit]">{text}</pre>
                  <div className="flex items-center gap-3 mb-1">
                    <button type="button" className={btnCls} onClick={() => copy(b.key, text)}>{t('admin.legal.copy')}</button>
                    {copied === b.key && <span className="text-[0.8rem] text-muted">{t('admin.legal.copied')}</span>}
                  </div>
                </details>
              )
            })}
          </div>
          {inactiveBlocks.length > 0 && (
            <p className="text-[0.78rem] text-muted mt-3 mb-0" data-legal-inactive>
              {t('admin.legal.inactiveBlocks', { list: inactiveBlocks.map(b => t(`admin.legal.blocks.${b.key}.title`)).join(', ') })}
            </p>
          )}
        </section>
      </>}
    </div>
  )
}
