import { useState } from 'react'
import { useQuery, useMutation, useQueryClient } from '@tanstack/react-query'
import { useTranslation } from 'react-i18next'
import { apiClient } from '../../api/client'
import { inpCls, btnCls, noAutofill, noAutofillSecret } from './settingsShared'

interface Hub {
  id: string; name: string; baseUrl: string; enabled: boolean; autoPush: boolean
  status: 'new' | 'pending' | 'active' | 'rejected'; lastError?: string | null; lastContactAt?: string | null
  inHub: number; queued: number; errors: number; locations: number; pulled: number; directoryUrl: string
  keySource: 'assigned' | 'default' | null; keyHint?: string | null
}

const smallBtn = "px-3 py-1 bg-ac-line-soft border border-ac-line-strong rounded text-fg-strong text-xs font-semibold cursor-pointer disabled:opacity-50"

function errorOf(e: unknown): string | undefined {
  return (e as { response?: { data?: { error?: string } } })?.response?.data?.error
}

/** Einstellungen → Locations: angebundene Location-Hubs (Standard larp-locations.eu), weitere hinzufügen. */
export default function LocationHubsSection() {
  const { t } = useTranslation()
  const qc = useQueryClient()
  const [name, setName] = useState('')
  const [url, setUrl] = useState('')
  const [newKey, setNewKey] = useState('')
  const [keyEdit, setKeyEdit] = useState<{ id: string; value: string } | null>(null)
  const [nameEdit, setNameEdit] = useState<{ id: string; value: string } | null>(null)
  const [confirm, setConfirm] = useState<{ id: string; kind: 'delete' | 'pushAll' | 'removeKey' } | null>(null)
  const [message, setMessage] = useState<string | null>(null)

  const { data: hubs } = useQuery({
    queryKey: ['location-hubs'],
    queryFn: () => apiClient.get<Hub[]>('/location-hubs').then(r => r.data),
    refetchInterval: q => q.state.data?.some(h => h.queued > 0) ? 5000 : false,
  })
  const refresh = () => qc.invalidateQueries({ queryKey: ['location-hubs'] })

  const add = useMutation({
    mutationFn: () => apiClient.post('/location-hubs', { name: name.trim() || null, baseUrl: url.trim(), apiKey: newKey.trim() || null }),
    onSuccess: () => { setName(''); setUrl(''); setNewKey(''); refresh() },
  })
  const saveKey = useMutation({
    mutationFn: ({ id, value }: { id: string; value: string }) => apiClient.put(`/location-hubs/${id}/api-key`, { apiKey: value.trim() }),
    onSuccess: () => setKeyEdit(null),
    onSettled: refresh,
  })
  const rename = useMutation({
    mutationFn: ({ id, value }: { id: string; value: string }) => apiClient.put(`/location-hubs/${id}`, { name: value.trim() }),
    onSuccess: () => setNameEdit(null),
    onSettled: refresh,
  })
  const removeKey = useMutation({
    mutationFn: (id: string) => apiClient.delete(`/location-hubs/${id}/api-key`),
    onSuccess: () => setConfirm(null),
    onSettled: refresh,
  })
  const update = useMutation({
    mutationFn: ({ id, ...body }: { id: string; enabled?: boolean; autoPush?: boolean }) => apiClient.put(`/location-hubs/${id}`, body),
    onSettled: refresh,
  })
  const connect = useMutation({
    mutationFn: (id: string) => apiClient.post<{ status: string; lastError?: string }>(`/location-hubs/${id}/connect`).then(r => r.data),
    onSettled: refresh,
  })
  const pushAll = useMutation({
    mutationFn: (id: string) => apiClient.post<{ queued: number }>(`/location-hubs/${id}/push-all`).then(r => r.data),
    onSuccess: r => { setMessage(t('admin.locationHubs.pushAllQueued', { count: r.queued })); setConfirm(null) },
    onSettled: refresh,
  })
  const remove = useMutation({
    mutationFn: (id: string) => apiClient.delete(`/location-hubs/${id}`),
    onSuccess: () => setConfirm(null),
    onSettled: refresh,
  })

  const statusBadge = (h: Hub) => {
    const map = {
      new: ['var(--ac-line)', 'var(--ac-fg-normal)', t('admin.locationHubs.statusNew')],
      pending: ['var(--ac-warning-bg-strong)', 'var(--ac-fg-warning-soft)', t('admin.locationHubs.statusPending')],
      active: ['var(--ac-success-bg-strong)', 'var(--ac-fg-success-bright)', t('admin.locationHubs.statusActive')],
      rejected: ['var(--ac-danger-bg-strong)', 'var(--ac-fg-danger)', t('admin.locationHubs.statusRejected')],
    } as const
    const [bg, fg, label] = h.status === 'new' && !h.keySource ? ['var(--ac-line)', 'var(--ac-fg-normal)', t('admin.locationHubs.statusNoKey')] : map[h.status] ?? map.new
    return <span data-hub-status={h.status === 'new' && !h.keySource ? 'nokey' : h.status} className="text-[length:0.75rem] py-[0.15rem] px-[0.6rem] rounded-[12px] font-semibold" style={{ background: bg, color: fg }}>{label}</span>
  }

  return (
    <section className="bg-surface rounded-lg p-6 border border-border mb-6" data-location-hubs>
      <h2 className="text-[1.1rem] mb-[0.35rem] text-muted font-semibold">{t('admin.locationHubs.title')}</h2>
      <p className="text-[0.85rem] text-muted mb-5">{t('admin.locationHubs.desc')}</p>

      <div className="grid gap-3 mb-5">
        {hubs?.length === 0 && <p className="text-muted text-sm m-0">{t('admin.locationHubs.none')}</p>}
        {hubs?.map(h => (
          <div key={h.id} className="bg-bg rounded border border-border p-4" data-hub={h.baseUrl}>
            <div className="flex flex-wrap justify-between items-start gap-3">
              <div className="min-w-0">
                <div className="flex items-center gap-2 flex-wrap">
                  {nameEdit?.id === h.id ? (
                    <form className="flex items-center gap-2 flex-wrap" autoComplete="off" onSubmit={e => { e.preventDefault(); rename.mutate(nameEdit) }}>
                      <input {...noAutofill} autoFocus value={nameEdit.value} maxLength={100} aria-label={t('admin.locationHubs.nameLabel')}
                        onChange={e => setNameEdit({ id: h.id, value: e.target.value })} className={`${inpCls} w-[220px] max-w-full`} />
                      <button type="submit" className={smallBtn} disabled={!nameEdit.value.trim() || rename.isPending}>{t('admin.locationHubs.nameSave')}</button>
                      <button type="button" className={smallBtn} onClick={() => { setNameEdit(null); rename.reset() }}>{t('admin.locations.cancel')}</button>
                    </form>
                  ) : (
                    <>
                      <strong className="text-content">{h.name}</strong>
                      <button type="button" className={smallBtn} data-hub-rename onClick={() => { rename.reset(); setNameEdit({ id: h.id, value: h.name }) }}>{t('admin.locationHubs.rename')}</button>
                    </>
                  )}
                  {statusBadge(h)}
                  {!h.enabled && <span className="text-xs text-muted">{t('admin.locationHubs.off')}</span>}
                </div>
                <a href={h.baseUrl} target="_blank" rel="noopener noreferrer" className="text-xs text-fg-indigo break-all">{h.baseUrl}</a>
                <p className="text-xs text-muted mt-1 mb-0">
                  {t('admin.locationHubs.counts', { inHub: h.inHub, locations: h.locations })}
                  {h.pulled > 0 && ` · ${t('admin.locationHubs.countPulled', { count: h.pulled })}`}
                  {h.queued > 0 && ` · ${t('admin.locationHubs.countQueued', { count: h.queued })}`}
                  {h.errors > 0 && ` · ${t('admin.locationHubs.countErrors', { count: h.errors })}`}
                </p>
                <p className="text-xs text-muted mt-1 mb-0">
                  {t('admin.locationHubs.keyLabel')}{' '}
                  {h.keySource === 'assigned' && <span className="text-content font-mono">{h.keyHint}</span>}
                  {h.keySource === 'default' && <><span className="text-content font-mono">{h.keyHint}</span> <span className="text-fg-warning-dim">{t('admin.locationHubs.keyDefault')}</span></>}
                  {!h.keySource && <span className="text-fg-warning-dim">{t('admin.locationHubs.keyNone')}</span>}
                </p>
                {h.status === 'pending' && <p className="text-xs text-fg-warning-dim mt-1 mb-0">{t('admin.locationHubs.pendingHint')}</p>}
                {h.lastError && <p className="text-xs text-fg-danger-deep mt-1 mb-0 break-words">{h.lastError}</p>}
              </div>
              <div className="flex flex-col gap-2 text-sm">
                <label className="flex items-center gap-2 cursor-pointer text-content">
                  <input type="checkbox" checked={h.enabled} onChange={e => update.mutate({ id: h.id, enabled: e.target.checked })} />
                  {t('admin.locationHubs.enabled')}
                </label>
                <label className="flex items-center gap-2 cursor-pointer text-content">
                  <input type="checkbox" checked={h.autoPush} disabled={!h.enabled} onChange={e => update.mutate({ id: h.id, autoPush: e.target.checked })} />
                  {t('admin.locationHubs.autoPush')}
                </label>
              </div>
            </div>
            <div className="flex flex-wrap gap-2 mt-3 items-center">
              {keyEdit?.id === h.id ? (
                <form className="flex items-center gap-2 flex-wrap basis-full" autoComplete="off" onSubmit={e => { e.preventDefault(); saveKey.mutate(keyEdit) }}>
                  <input type="password" {...noAutofillSecret} autoFocus value={keyEdit.value} placeholder="ehk_…" aria-label={t('admin.locationHubs.keyLabel')}
                    onChange={e => setKeyEdit({ id: h.id, value: e.target.value })} className={`${inpCls} w-[320px] max-w-full !mt-0`} />
                  <button type="submit" className={smallBtn} disabled={!keyEdit.value.trim() || saveKey.isPending}>{t('admin.locationHubs.keySave')}</button>
                  <button type="button" className={smallBtn} onClick={() => { setKeyEdit(null); saveKey.reset() }}>{t('admin.locations.cancel')}</button>
                  <span className="text-xs text-muted basis-full">{t('admin.locationHubs.keyHint')}</span>
                </form>
              ) : (
                <button className={smallBtn} onClick={() => { saveKey.reset(); setKeyEdit({ id: h.id, value: '' }) }}>
                  {h.keySource === 'assigned' ? t('admin.locationHubs.keyChange') : t('admin.locationHubs.keySet')}
                </button>
              )}
              {h.keySource === 'assigned' && (confirm?.id === h.id && confirm.kind === 'removeKey' ? (
                <span className="flex items-center gap-2 flex-wrap">
                  <span className="text-xs text-fg-danger">{t('admin.locationHubs.keyRemoveConfirm')}</span>
                  <button className={smallBtn} disabled={removeKey.isPending} onClick={() => removeKey.mutate(h.id)}>{t('admin.locationHubs.yes')}</button>
                  <button className={smallBtn} onClick={() => setConfirm(null)}>{t('admin.locations.cancel')}</button>
                </span>
              ) : (
                <button className={smallBtn} onClick={() => setConfirm({ id: h.id, kind: 'removeKey' })}>{t('admin.locationHubs.keyRemove')}</button>
              ))}
              <button className={smallBtn} disabled={!h.enabled || !h.keySource || (connect.isPending && connect.variables === h.id)} onClick={() => connect.mutate(h.id)}>
                {t('admin.locationHubs.check')}
              </button>
              {confirm?.id === h.id && confirm.kind === 'pushAll' ? (
                <span className="flex items-center gap-2 flex-wrap">
                  <span className="text-xs text-content">{t('admin.locationHubs.pushAllConfirm', { count: h.locations, hub: h.name })}</span>
                  <button className={smallBtn} disabled={pushAll.isPending} onClick={() => pushAll.mutate(h.id)}>{t('admin.locationHubs.yes')}</button>
                  <button className={smallBtn} onClick={() => setConfirm(null)}>{t('admin.locations.cancel')}</button>
                </span>
              ) : (
                <button className={smallBtn} disabled={!h.enabled || !h.keySource || h.status === 'rejected'} onClick={() => { setMessage(null); setConfirm({ id: h.id, kind: 'pushAll' }) }}>
                  {t('admin.locationHubs.pushAll', { hub: h.name })}
                </button>
              )}
              <a href={h.directoryUrl} target="_blank" rel="noopener noreferrer" className="text-xs text-fg-indigo">{t('admin.locationHubs.openDirectory')}</a>
              {confirm?.id === h.id && confirm.kind === 'delete' ? (
                <span className="flex items-center gap-2 flex-wrap ml-auto">
                  <span className="text-xs text-fg-danger">{t('admin.locationHubs.deleteConfirm')}</span>
                  <button className={smallBtn} disabled={remove.isPending} onClick={() => remove.mutate(h.id)}>{t('admin.locationHubs.yes')}</button>
                  <button className={smallBtn} onClick={() => setConfirm(null)}>{t('admin.locations.cancel')}</button>
                </span>
              ) : (
                <button className={`${smallBtn} ml-auto text-fg-danger`} onClick={() => setConfirm({ id: h.id, kind: 'delete' })}>{t('admin.locationHubs.remove')}</button>
              )}
            </div>
          </div>
        ))}
      </div>
      {message && <p className="text-sm text-fg-success-bright mb-4">{message}</p>}
      {(connect.isError || update.isError || pushAll.isError || remove.isError || saveKey.isError || removeKey.isError || rename.isError) && (
        <p className="text-sm text-fg-danger mb-4">{errorOf(connect.error ?? update.error ?? pushAll.error ?? remove.error ?? saveKey.error ?? removeKey.error ?? rename.error) ?? t('admin.locationHubs.actionFailed')}</p>
      )}

      <form onSubmit={e => { e.preventDefault(); if (url.trim()) add.mutate() }} className="flex flex-wrap gap-2 items-end" autoComplete="off" data-hub-add>
        <div>
          <p className="text-xs text-muted mb-1">{t('admin.locationHubs.addUrl')}</p>
          <input {...noAutofill} value={url} onChange={e => setUrl(e.target.value)} placeholder="https://hub.example.org" className={`${inpCls} w-[300px]`} required />
        </div>
        <div>
          <p className="text-xs text-muted mb-1">{t('admin.locationHubs.addName')}</p>
          <input {...noAutofill} value={name} onChange={e => setName(e.target.value)} placeholder={t('admin.locationHubs.addNamePlaceholder')} className={`${inpCls} w-[200px]`} />
        </div>
        <div>
          <p className="text-xs text-muted mb-1">{t('admin.locationHubs.keyLabel')}</p>
          <input type="password" {...noAutofillSecret} value={newKey} onChange={e => setNewKey(e.target.value)} placeholder="ehk_…" className={`${inpCls} w-[240px]`} />
        </div>
        <button type="submit" className={btnCls} disabled={add.isPending}>{t('admin.locationHubs.add')}</button>
        {add.isError && <span className="text-sm text-fg-danger">{errorOf(add.error) ?? t('admin.locationHubs.actionFailed')}</span>}
      </form>
      <p className="text-xs text-muted mt-2 mb-0">{t('admin.locationHubs.addHint')}</p>
    </section>
  )
}
