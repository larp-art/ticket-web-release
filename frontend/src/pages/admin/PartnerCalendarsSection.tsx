import { useState } from 'react'
import { useQuery, useMutation, useQueryClient } from '@tanstack/react-query'
import { useTranslation } from 'react-i18next'
import { apiClient } from '../../api/client'
import { inpCls, btnCls, noAutofill, noAutofillSecret } from './settingsShared'

interface Target {
  id: string; name: string; baseUrl: string; enabled: boolean
  status: 'new' | 'active' | 'rejected' | 'error'; lastError?: string | null
  lastPushAt?: string | null; nextAttemptAt?: string | null; lastCount: number
  keyHint?: string | null
  itemErrors: { externalId: string; title?: string | null; error?: string | null }[]
}
interface Overview { siteDomain: string; events: number; targets: Target[] }

const smallBtn = "px-3 py-1 bg-ac-line-soft border border-ac-line-strong rounded text-fg-strong text-xs font-semibold cursor-pointer disabled:opacity-50"

function errorOf(e: unknown): string | undefined {
  return (e as { response?: { data?: { error?: string } } })?.response?.data?.error
}

/** Konfiguration → Events: Partner-Kalender (z.B. Hexer-Charta), an die Events mit Haken gemeldet werden. Nur Admins. */
export default function PartnerCalendarsSection() {
  const { t, i18n } = useTranslation()
  const qc = useQueryClient()
  const [name, setName] = useState('')
  const [url, setUrl] = useState('')
  const [newKey, setNewKey] = useState('')
  const [keyEdit, setKeyEdit] = useState<{ id: string; value: string } | null>(null)
  const [nameEdit, setNameEdit] = useState<{ id: string; value: string } | null>(null)
  const [confirm, setConfirm] = useState<{ id: string; kind: 'delete' | 'removeKey' } | null>(null)

  const { data } = useQuery({
    queryKey: ['partner-calendars'],
    queryFn: () => apiClient.get<Overview>('/partner-calendars').then(r => r.data),
  })
  const refresh = () => qc.invalidateQueries({ queryKey: ['partner-calendars'] })

  const add = useMutation({
    mutationFn: () => apiClient.post('/partner-calendars', { name: name.trim() || null, baseUrl: url.trim(), apiKey: newKey.trim() || null }),
    onSuccess: () => { setName(''); setUrl(''); setNewKey('') },
    onSettled: refresh,
  })
  const saveKey = useMutation({
    mutationFn: ({ id, value }: { id: string; value: string }) => apiClient.put(`/partner-calendars/${id}/api-key`, { apiKey: value.trim() }),
    onSuccess: () => setKeyEdit(null),
    onSettled: refresh,
  })
  const rename = useMutation({
    mutationFn: ({ id, value }: { id: string; value: string }) => apiClient.put(`/partner-calendars/${id}`, { name: value.trim() }),
    onSuccess: () => setNameEdit(null),
    onSettled: refresh,
  })
  const removeKey = useMutation({
    mutationFn: (id: string) => apiClient.delete(`/partner-calendars/${id}/api-key`),
    onSuccess: () => setConfirm(null),
    onSettled: refresh,
  })
  const update = useMutation({
    mutationFn: ({ id, ...body }: { id: string; enabled?: boolean }) => apiClient.put(`/partner-calendars/${id}`, body),
    onSettled: refresh,
  })
  const syncNow = useMutation({
    mutationFn: (id: string) => apiClient.post(`/partner-calendars/${id}/sync`),
    onSettled: refresh,
  })
  const remove = useMutation({
    mutationFn: (id: string) => apiClient.delete(`/partner-calendars/${id}`),
    onSuccess: () => setConfirm(null),
    onSettled: refresh,
  })

  const when = (iso?: string | null) => iso ? new Date(iso).toLocaleString(i18n.language, { dateStyle: 'short', timeStyle: 'short' }) : null

  const statusBadge = (s: Target) => {
    const map = {
      new: ['var(--ac-line)', 'var(--ac-fg-normal)', t('admin.partnerCalendars.statusNew')],
      active: ['var(--ac-success-bg-strong)', 'var(--ac-fg-success-bright)', t('admin.partnerCalendars.statusActive')],
      rejected: ['var(--ac-danger-bg-strong)', 'var(--ac-fg-danger)', t('admin.partnerCalendars.statusRejected')],
      error: ['var(--ac-warning-bg-strong)', 'var(--ac-fg-warning-soft)', t('admin.partnerCalendars.statusError')],
    } as const
    const [bg, fg, label] = !s.keyHint ? ['var(--ac-line)', 'var(--ac-fg-normal)', t('admin.partnerCalendars.statusNoKey')] : map[s.status] ?? map.new
    return <span data-partner-status={s.keyHint ? s.status : 'nokey'} className="text-[length:0.75rem] py-[0.15rem] px-[0.6rem] rounded-[12px] font-semibold" style={{ background: bg, color: fg }}>{label}</span>
  }

  const actionError = syncNow.error ?? update.error ?? remove.error ?? saveKey.error ?? removeKey.error ?? rename.error

  return (
    <section className="bg-surface rounded-lg p-6 border border-border mb-6" data-partner-calendars>
      <h2 className="text-[1.1rem] mb-[0.35rem] text-muted font-semibold">{t('admin.partnerCalendars.title')}</h2>
      <p className="text-[0.85rem] text-muted mb-2">{t('admin.partnerCalendars.desc')}</p>
      {data && (
        <p className="text-[0.85rem] text-muted mb-5">
          {t('admin.partnerCalendars.domainHint', { domain: data.siteDomain })}{' '}
          {t('admin.partnerCalendars.eventCount', { count: data.events })}
        </p>
      )}

      <div className="grid gap-3 mb-5">
        {data?.targets.length === 0 && <p className="text-muted text-sm m-0">{t('admin.partnerCalendars.none')}</p>}
        {data?.targets.map(s => (
          <div key={s.id} className="bg-bg rounded border border-border p-4" data-partner={s.baseUrl}>
            <div className="flex flex-wrap justify-between items-start gap-3">
              <div className="min-w-0">
                <div className="flex items-center gap-2 flex-wrap">
                  {nameEdit?.id === s.id ? (
                    <form className="flex items-center gap-2 flex-wrap" autoComplete="off" onSubmit={e => { e.preventDefault(); rename.mutate(nameEdit) }}>
                      <input {...noAutofill} autoFocus value={nameEdit.value} maxLength={100} aria-label={t('admin.partnerCalendars.nameLabel')}
                        onChange={e => setNameEdit({ id: s.id, value: e.target.value })} className={`${inpCls} w-[220px] max-w-full`} />
                      <button type="submit" className={smallBtn} disabled={!nameEdit.value.trim() || rename.isPending}>{t('admin.partnerCalendars.nameSave')}</button>
                      <button type="button" className={smallBtn} onClick={() => { setNameEdit(null); rename.reset() }}>{t('admin.partnerCalendars.cancel')}</button>
                    </form>
                  ) : (
                    <>
                      <strong className="text-content">{s.name}</strong>
                      <button type="button" className={smallBtn} data-partner-rename onClick={() => { rename.reset(); setNameEdit({ id: s.id, value: s.name }) }}>{t('admin.partnerCalendars.rename')}</button>
                    </>
                  )}
                  {statusBadge(s)}
                  {!s.enabled && <span className="text-xs text-muted">{t('admin.partnerCalendars.off')}</span>}
                </div>
                <a href={s.baseUrl} target="_blank" rel="noopener noreferrer" className="text-xs text-fg-indigo break-all">{s.baseUrl}</a>
                <p className="text-xs text-muted mt-1 mb-0">
                  {s.lastPushAt
                    ? t('admin.partnerCalendars.lastPush', { when: when(s.lastPushAt), count: s.lastCount })
                    : t('admin.partnerCalendars.neverPushed')}
                </p>
                <p className="text-xs text-muted mt-1 mb-0">
                  {t('admin.partnerCalendars.keyLabel')}{' '}
                  {s.keyHint ? <span className="text-content font-mono">{s.keyHint}</span>
                    : <span className="text-fg-warning-dim">{t('admin.partnerCalendars.keyNone')}</span>}
                </p>
                {s.lastError && (
                  <p className="text-xs text-fg-danger-deep mt-1 mb-0 break-words">
                    {s.lastError}
                    {s.nextAttemptAt && ` ${t('admin.partnerCalendars.nextAttempt', { when: when(s.nextAttemptAt) })}`}
                  </p>
                )}
                {s.itemErrors.length > 0 && (
                  <div className="mt-2" data-partner-item-errors>
                    <p className="text-xs text-fg-warning-soft m-0">{t('admin.partnerCalendars.itemErrors')}</p>
                    <ul className="text-xs text-muted mt-1 mb-0 pl-5">
                      {s.itemErrors.map(e => <li key={e.externalId}><span className="text-content">{e.title}</span>: {e.error}</li>)}
                    </ul>
                  </div>
                )}
              </div>
              <label className="flex items-center gap-2 cursor-pointer text-content text-sm">
                <input type="checkbox" checked={s.enabled} onChange={e => update.mutate({ id: s.id, enabled: e.target.checked })} />
                {t('admin.partnerCalendars.enabled')}
              </label>
            </div>
            <div className="flex flex-wrap gap-2 mt-3 items-center">
              {keyEdit?.id === s.id ? (
                <form className="flex items-center gap-2 flex-wrap basis-full" autoComplete="off" onSubmit={e => { e.preventDefault(); saveKey.mutate(keyEdit) }}>
                  <input type="password" {...noAutofillSecret} autoFocus value={keyEdit.value} placeholder="hck_…" aria-label={t('admin.partnerCalendars.keyLabel')}
                    onChange={e => setKeyEdit({ id: s.id, value: e.target.value })} className={`${inpCls} w-[320px] max-w-full !mt-0`} />
                  <button type="submit" className={smallBtn} disabled={!keyEdit.value.trim() || saveKey.isPending}>{t('admin.partnerCalendars.keySave')}</button>
                  <button type="button" className={smallBtn} onClick={() => { setKeyEdit(null); saveKey.reset() }}>{t('admin.partnerCalendars.cancel')}</button>
                </form>
              ) : (
                <button className={smallBtn} onClick={() => { saveKey.reset(); setKeyEdit({ id: s.id, value: '' }) }}>
                  {s.keyHint ? t('admin.partnerCalendars.keyChange') : t('admin.partnerCalendars.keySet')}
                </button>
              )}
              {s.keyHint && (confirm?.id === s.id && confirm.kind === 'removeKey' ? (
                <span className="flex items-center gap-2 flex-wrap">
                  <span className="text-xs text-fg-danger">{t('admin.partnerCalendars.keyRemoveConfirm')}</span>
                  <button className={smallBtn} disabled={removeKey.isPending} onClick={() => removeKey.mutate(s.id)}>{t('admin.partnerCalendars.yes')}</button>
                  <button className={smallBtn} onClick={() => setConfirm(null)}>{t('admin.partnerCalendars.cancel')}</button>
                </span>
              ) : (
                <button className={smallBtn} onClick={() => setConfirm({ id: s.id, kind: 'removeKey' })}>{t('admin.partnerCalendars.keyRemove')}</button>
              ))}
              <button className={smallBtn} data-partner-sync disabled={!s.keyHint || (syncNow.isPending && syncNow.variables === s.id)} onClick={() => syncNow.mutate(s.id)}>
                {t('admin.partnerCalendars.syncNow')}
              </button>
              {confirm?.id === s.id && confirm.kind === 'delete' ? (
                <span className="flex items-center gap-2 flex-wrap ml-auto">
                  <span className="text-xs text-fg-danger">{t('admin.partnerCalendars.deleteConfirm')}</span>
                  <button className={smallBtn} disabled={remove.isPending} onClick={() => remove.mutate(s.id)}>{t('admin.partnerCalendars.yes')}</button>
                  <button className={smallBtn} onClick={() => setConfirm(null)}>{t('admin.partnerCalendars.cancel')}</button>
                </span>
              ) : (
                <button className={`${smallBtn} ml-auto text-fg-danger`} onClick={() => setConfirm({ id: s.id, kind: 'delete' })}>{t('admin.partnerCalendars.remove')}</button>
              )}
            </div>
          </div>
        ))}
      </div>
      {actionError && (
        <p className="text-sm text-fg-danger mb-4">{errorOf(actionError) ?? t('admin.partnerCalendars.actionFailed')}</p>
      )}

      <form onSubmit={e => { e.preventDefault(); if (url.trim()) add.mutate() }} className="flex flex-wrap gap-2 items-end" autoComplete="off" data-partner-add>
        <div>
          <p className="text-xs text-muted mb-1">{t('admin.partnerCalendars.addUrl')}</p>
          <input {...noAutofill} value={url} onChange={e => setUrl(e.target.value)} placeholder="https://hexer-charta.de" className={`${inpCls} w-[300px]`} required />
        </div>
        <div>
          <p className="text-xs text-muted mb-1">{t('admin.partnerCalendars.addName')}</p>
          <input {...noAutofill} value={name} onChange={e => setName(e.target.value)} placeholder={t('admin.partnerCalendars.addNamePlaceholder')} className={`${inpCls} w-[200px]`} />
        </div>
        <div>
          <p className="text-xs text-muted mb-1">{t('admin.partnerCalendars.keyLabel')}</p>
          <input type="password" {...noAutofillSecret} value={newKey} onChange={e => setNewKey(e.target.value)} placeholder="hck_…" className={`${inpCls} w-[240px]`} />
        </div>
        <button type="submit" className={btnCls} disabled={add.isPending}>{t('admin.partnerCalendars.add')}</button>
        {add.isError && <span className="text-sm text-fg-danger">{errorOf(add.error) ?? t('admin.partnerCalendars.actionFailed')}</span>}
      </form>
      <p className="text-xs text-muted mt-2 mb-0">{t('admin.partnerCalendars.addHint')}</p>
    </section>
  )
}
