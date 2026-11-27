import { useMemo, useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { Link } from 'react-router-dom'
import { useTranslation } from 'react-i18next'
import { apiClient } from '../../api/client'
import { inpCls, btnCls } from './settingsShared'

// Blacklist der Orga (nur Admin, BlacklistController). Wer darauf steht, merkt bei der Anmeldung nichts —
// im Ticketkontingent erscheinen seine Buchungen mit "Blacklist prüfen!".

interface BlacklistMatch {
  registrationId: string
  firstName: string
  lastName: string
  status: string
  createdAt: string
  eventTitle: string
  eventSlug: string
  eventStart: string
  kind: 'email' | 'nameBirthDate' | 'name'
}

interface BlacklistEntry {
  id: string
  firstName: string
  lastName: string
  email?: string | null
  birthDate?: string | null
  reason: string
  createdAt: string
  createdBy?: string | null
  updatedAt?: string | null
  updatedBy?: string | null
  matches: BlacklistMatch[]
}

interface FormState { firstName: string; lastName: string; email: string; birthDate: string; reason: string }
const EMPTY: FormState = { firstName: '', lastName: '', email: '', birthDate: '', reason: '' }

const fmtDate = (iso?: string | null) => iso ? new Date(iso).toLocaleDateString('de-DE') : ''
// Geburtsdatum ist ein reines Datum (UTC-Mitternacht) — nicht über die lokale Zeitzone verschieben
const fmtBirth = (iso?: string | null) => iso ? iso.slice(0, 10).split('-').reverse().join('.') : ''

function errorMessage(err: unknown, fallback: string): string {
  const data = (err as { response?: { data?: unknown } })?.response?.data
  if (data && typeof data === 'object' && 'message' in data && typeof (data as { message: unknown }).message === 'string')
    return (data as { message: string }).message
  return fallback
}

export default function BlacklistAdminPage() {
  const { t } = useTranslation()
  const qc = useQueryClient()
  const [form, setForm] = useState<FormState>(EMPTY)
  const [editingId, setEditingId] = useState<string | null>(null)
  const [error, setError] = useState<string | null>(null)
  const [search, setSearch] = useState('')

  const { data: entries = [], isLoading } = useQuery({
    queryKey: ['blacklist'],
    queryFn: () => apiClient.get<BlacklistEntry[]>('/blacklist').then(r => r.data),
  })

  const saveMutation = useMutation({
    mutationFn: () => {
      const body = {
        firstName: form.firstName.trim(),
        lastName: form.lastName.trim(),
        email: form.email.trim() || null,
        birthDate: form.birthDate || null,
        reason: form.reason.trim(),
      }
      return editingId ? apiClient.put(`/blacklist/${editingId}`, body) : apiClient.post('/blacklist', body)
    },
    onSuccess: () => {
      setForm(EMPTY); setEditingId(null); setError(null)
      qc.invalidateQueries({ queryKey: ['blacklist'] })
      qc.invalidateQueries({ queryKey: ['event-tickets'] })
    },
    onError: (err) => setError(errorMessage(err, t('admin.blacklist.saveError'))),
  })

  const deleteMutation = useMutation({
    mutationFn: (id: string) => apiClient.delete(`/blacklist/${id}`),
    onSuccess: (_d, id) => {
      if (editingId === id) { setForm(EMPTY); setEditingId(null) }
      qc.invalidateQueries({ queryKey: ['blacklist'] })
      qc.invalidateQueries({ queryKey: ['event-tickets'] })
    },
  })

  function startEdit(e: BlacklistEntry) {
    setEditingId(e.id)
    setError(null)
    setForm({
      firstName: e.firstName, lastName: e.lastName, email: e.email ?? '',
      birthDate: e.birthDate ? e.birthDate.slice(0, 10) : '', reason: e.reason,
    })
    window.scrollTo({ top: 0, behavior: 'smooth' })
  }

  function cancelEdit() { setEditingId(null); setForm(EMPTY); setError(null) }

  const filtered = useMemo(() => {
    const q = search.trim().toLowerCase()
    if (!q) return entries
    return entries.filter(e =>
      `${e.firstName} ${e.lastName} ${e.email ?? ''} ${e.reason}`.toLowerCase().includes(q))
  }, [entries, search])

  const [privacyCopied, setPrivacyCopied] = useState(false)
  const canSave = form.firstName.trim() && form.lastName.trim() && form.reason.trim() && !saveMutation.isPending
  const set = (k: keyof FormState) => (ev: React.ChangeEvent<HTMLInputElement | HTMLTextAreaElement>) =>
    setForm(f => ({ ...f, [k]: ev.target.value }))

  return (
    <div className="w-full max-w-[1100px] mx-auto p-8">
      <Link to="/admin/settings/tickets" className="text-[color:var(--acf-888888,#888888)] text-sm">← {t('admin.settings.ticketsCategory')}</Link>
      <h1 className="font-heading my-4 mb-2">{t('admin.blacklist.title')}</h1>
      <p className="text-[0.85rem] text-muted mb-4 max-w-[760px]">{t('admin.blacklist.intro')}</p>

      {/* Die Datenschutzerklärung ist eine CMS-Seite der Orga: hier ein Textbaustein zum Übernehmen */}
      <details className="mb-6 max-w-[760px] rounded border border-border bg-surface px-4 py-3" data-blacklist-privacy>
        <summary className="cursor-pointer text-[0.9rem] font-semibold text-content">{t('admin.blacklist.privacyTitle')}</summary>
        <p className="text-[0.8rem] text-muted mt-2 mb-2">{t('admin.blacklist.privacyIntro')}</p>
        <pre className="whitespace-pre-wrap text-[0.82rem] text-content bg-surface2 rounded p-3 m-0 font-[inherit]" data-blacklist-privacy-text>
          {t('admin.blacklist.privacyText')}
        </pre>
        <div className="flex items-center gap-3 mt-2">
          <button type="button" className={btnCls}
            onClick={() => {
              void navigator.clipboard?.writeText(t('admin.blacklist.privacyText'))
                .then(() => setPrivacyCopied(true), () => setPrivacyCopied(false))
            }}>
            {t('admin.blacklist.privacyCopy')}
          </button>
          {privacyCopied && <span className="text-[0.8rem] text-muted">{t('admin.blacklist.privacyCopied')}</span>}
        </div>
      </details>

      {/* Formular */}
      <section className="bg-surface rounded-lg p-6 border border-border mb-6">
        <h2 className="text-[1.1rem] mb-4 text-muted font-semibold">
          {editingId ? t('admin.blacklist.editTitle') : t('admin.blacklist.addTitle')}
        </h2>
        <form className="grid gap-4" style={{ gridTemplateColumns: 'repeat(auto-fill, minmax(220px, 1fr))' }}
          onSubmit={ev => { ev.preventDefault(); if (canSave) saveMutation.mutate() }}>
          <label className="flex flex-col gap-1 text-[0.82rem] text-muted">
            {t('admin.blacklist.firstName')} *
            <input className={inpCls} value={form.firstName} onChange={set('firstName')} maxLength={200} required />
          </label>
          <label className="flex flex-col gap-1 text-[0.82rem] text-muted">
            {t('admin.blacklist.lastName')} *
            <input className={inpCls} value={form.lastName} onChange={set('lastName')} maxLength={200} required />
          </label>
          <label className="flex flex-col gap-1 text-[0.82rem] text-muted">
            {t('admin.blacklist.email')}
            <input className={inpCls} type="email" value={form.email} onChange={set('email')} maxLength={320} />
          </label>
          <label className="flex flex-col gap-1 text-[0.82rem] text-muted">
            {t('admin.blacklist.birthDate')}
            <input className={inpCls} type="date" value={form.birthDate} onChange={set('birthDate')} />
          </label>
          <label className="flex flex-col gap-1 text-[0.82rem] text-muted" style={{ gridColumn: '1 / -1' }}>
            {t('admin.blacklist.reason')} *
            <textarea className={inpCls} rows={3} value={form.reason} onChange={set('reason')} maxLength={2000} required />
            <span className="text-[0.75rem]">{t('admin.blacklist.reasonHint')}</span>
          </label>
          <div className="flex gap-3 items-center flex-wrap" style={{ gridColumn: '1 / -1' }}>
            <button type="submit" className={btnCls} disabled={!canSave} style={{ opacity: canSave ? 1 : 0.5 }}>
              {saveMutation.isPending ? t('admin.blacklist.saving') : editingId ? t('admin.blacklist.save') : t('admin.blacklist.add')}
            </button>
            {editingId && (
              <button type="button" onClick={cancelEdit}
                className="px-4 py-2 bg-transparent border border-[color:var(--ac-444444,#444444)] rounded text-sm text-muted cursor-pointer">
                {t('admin.blacklist.cancel')}
              </button>
            )}
            <span className="text-[0.78rem] text-muted">{t('admin.blacklist.matchHint')}</span>
          </div>
          {error && <p className="text-[0.85rem]" style={{ color: 'var(--acf-ff8888,#ff8888)', gridColumn: '1 / -1' }}>{error}</p>}
        </form>
      </section>

      {/* Liste */}
      <div className="flex items-center gap-3 mb-3 flex-wrap">
        <h2 className="text-[1.1rem] text-muted font-semibold m-0">
          {t('admin.blacklist.listTitle', { count: entries.length })}
        </h2>
        {entries.length > 0 && (
          <input className={`${inpCls} ml-auto w-[260px] max-w-full`} placeholder={t('admin.blacklist.search')}
            value={search} onChange={e => setSearch(e.target.value)} />
        )}
      </div>

      {isLoading && <p className="text-muted">{t('admin.common.loading')}</p>}
      {!isLoading && entries.length === 0 && <p className="text-muted text-[0.9rem]">{t('admin.blacklist.empty')}</p>}

      <div className="flex flex-col gap-3">
        {filtered.map(e => (
          <div key={e.id} className="bg-surface rounded-lg border p-4"
            style={{ borderColor: editingId === e.id ? 'var(--ac-aa3333,#aa3333)' : undefined }}>
            <div className="flex items-start gap-3 flex-wrap">
              <div className="min-w-0 flex-1">
                <div className="font-semibold text-content">{e.lastName}, {e.firstName}</div>
                <div className="text-[0.8rem] text-muted flex gap-3 flex-wrap">
                  {e.email && <span>✉ {e.email}</span>}
                  {e.birthDate && <span>{t('admin.blacklist.bornShort')} {fmtBirth(e.birthDate)}</span>}
                </div>
              </div>
              {e.matches.length > 0 && (
                <span className="text-[0.72rem] font-bold px-2 py-0.5 rounded"
                  style={{ background: 'var(--ac-5a1a1a,#5a1a1a)', color: 'var(--acf-ffbbbb,#ffbbbb)', letterSpacing: '0.04em' }}>
                  {t('admin.blacklist.matchCount', { count: e.matches.length })}
                </span>
              )}
              <div className="flex gap-2">
                <button onClick={() => startEdit(e)}
                  className="px-3 py-1 bg-transparent border border-[color:var(--ac-444444,#444444)] rounded text-[0.8rem] text-muted cursor-pointer">
                  {t('admin.blacklist.edit')}
                </button>
                <button onClick={() => {
                  if (window.confirm(t('admin.blacklist.confirmDelete', { name: `${e.firstName} ${e.lastName}` }))) deleteMutation.mutate(e.id)
                }}
                  className="px-3 py-1 bg-transparent border border-[color:var(--ac-663333,#663333)] rounded text-[0.8rem] cursor-pointer" style={{ color: 'var(--acf-ff8888,#ff8888)' }}>
                  {t('admin.blacklist.delete')}
                </button>
              </div>
            </div>
            <p className="text-[0.88rem] text-content mt-2 mb-1 whitespace-pre-wrap">{e.reason}</p>
            <div className="text-[0.72rem] text-muted">
              {t('admin.blacklist.createdBy', { date: fmtDate(e.createdAt), by: e.createdBy ?? '—' })}
              {e.updatedAt && <> · {t('admin.blacklist.updatedBy', { date: fmtDate(e.updatedAt), by: e.updatedBy ?? '—' })}</>}
            </div>
            {e.matches.length > 0 && (
              <ul className="mt-3 mb-0 pl-0 list-none flex flex-col gap-1 border-t border-border pt-2">
                {e.matches.map(m => (
                  <li key={m.registrationId} className="text-[0.82rem] flex gap-2 flex-wrap items-baseline">
                    <Link to={`/admin/tickets/${m.eventSlug}`} className="font-semibold">{m.eventTitle}</Link>
                    <span className="text-muted">{fmtDate(m.eventStart)}</span>
                    <span>{m.lastName}, {m.firstName}</span>
                    <span className="text-muted">· {t(`public.myBooking.status.${m.status}`, m.status)}</span>
                    <span className="text-[0.72rem] text-muted">({t(`admin.blacklist.kind.${m.kind}`)})</span>
                  </li>
                ))}
              </ul>
            )}
          </div>
        ))}
      </div>
    </div>
  )
}
