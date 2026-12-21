import { useState } from 'react'
import { useAuth } from '../../context/AuthContext'
import { errorText } from '../../utils/errorText'
import { useQuery, useMutation, useQueryClient } from '@tanstack/react-query'
import { Link } from 'react-router-dom'
import { useTranslation } from 'react-i18next'
import { apiClient } from '../../api/client'
import { useDialogs } from '../../components/ui/DialogProvider'
import { inpCls } from './settingsShared'
import PaymentDataSection from './PaymentDataSection'
import { useIsMobile } from '../../hooks/useIsMobile'
import { EventModuleSwitches } from './EventModuleSwitches'
import PartnerCalendarsSection from './PartnerCalendarsSection'
import type { CharacterTypeOption } from '../../types/event'

export default function SettingsEventsPage() {
  const { t } = useTranslation()
  const { confirm } = useDialogs()
  const qc = useQueryClient()
  const [newCharTypeName, setNewCharTypeName] = useState('')
  const isMobile = useIsMobile()
  const isAdmin = !!useAuth().user?.roles.includes('Admin')

  const { data: charTypes = [] } = useQuery<CharacterTypeOption[]>({
    queryKey: ['character-type-options-admin'],
    queryFn: () => apiClient.get<CharacterTypeOption[]>('/character-type-options/admin').then(r => r.data),
  })

  const createCharTypeMutation = useMutation({
    mutationFn: (name: string) => apiClient.post('/character-type-options', { name }),
    onSuccess: () => { setNewCharTypeName(''); qc.invalidateQueries({ queryKey: ['character-type-options-admin'] }) },
  })

  const updateCharTypeMutation = useMutation({
    mutationFn: ({ id, patch }: { id: string; patch: object }) =>
      apiClient.patch(`/character-type-options/${id}`, patch),
    onSuccess: () => qc.invalidateQueries({ queryKey: ['character-type-options-admin'] }),
  })

  const deleteCharTypeMutation = useMutation({
    mutationFn: (id: string) => apiClient.delete(`/character-type-options/${id}`),
    onSuccess: () => qc.invalidateQueries({ queryKey: ['character-type-options-admin'] }),
  })

  function moveCharType(id: string, dir: 'up' | 'down') {
    const idx = charTypes.findIndex(t => t.id === id)
    const swapIdx = dir === 'up' ? idx - 1 : idx + 1
    if (swapIdx < 0 || swapIdx >= charTypes.length) return
    const a = charTypes[idx], b = charTypes[swapIdx]
    updateCharTypeMutation.mutate({ id: a.id, patch: { sortOrder: b.sortOrder } })
    updateCharTypeMutation.mutate({ id: b.id, patch: { sortOrder: a.sortOrder } })
  }

  return (
    <div className="w-full max-w-[1100px] mx-auto p-4 sm:p-8">
      <Link to="/admin/settings" className="text-fg-muted text-sm">← {t('admin.settings.title')}</Link>
      <h1 className="font-heading my-4 mb-8">{t('admin.settings.eventsCategory')}</h1>

      <EventListSettings />
      <EventModuleTemplate />
      {isAdmin && <PartnerCalendarsSection />}

      <section className="bg-surface rounded-lg p-6 border border-border mb-6">
        <h2 className="text-[1.1rem] mb-[0.35rem] text-muted font-semibold">{t('admin.settings.charTypesTitle')}</h2>
        <p className="text-[0.85rem] text-muted mb-5">
          {t('admin.settings.charTypesDesc')}
        </p>

        {/* Tabellenkopf (Handy: Karten mit beschrifteten Schaltern, ohne Kopf) */}
        <div className="grid gap-3 px-2 py-1 text-[0.78rem] text-muted mb-1 max-md:hidden grid-cols-[1fr_120px_160px_70px_36px]">
          <span>{t('admin.settings.colName')}</span>
          <span className="text-center">{t('admin.settings.colInTickets')}</span>
          <span className="text-center">{t('admin.settings.colApplicationRequired')}</span>
          <span />
          <span />
        </div>

        <div className="flex flex-col gap-1 mb-4">
          {charTypes.length === 0 && (
            <p className="text-sm text-muted italic py-2">{t('admin.settings.noCharTypesYet')}</p>
          )}
          {charTypes.map((ct, idx) => (
            <div key={ct.id} className="grid gap-3 items-center px-3 py-2 rounded border border-border bg-bg max-md:grid-cols-[minmax(0,1fr)_auto_auto] max-md:gap-y-1"
              style={isMobile ? undefined : { gridTemplateColumns: '1fr 120px 160px 70px 36px' }}>
              <div className="min-w-0">
                <span className="text-sm text-content font-medium max-md:break-words">{ct.name}</span>
              </div>

              <label className="flex justify-center max-md:order-4 max-md:col-span-3 max-md:justify-start max-md:items-center max-md:gap-2 max-md:min-h-9 max-md:text-sm max-md:text-content">
                <input type="checkbox" checked={ct.showInTickets}
                  onChange={e => updateCharTypeMutation.mutate({ id: ct.id, patch: { showInTickets: e.target.checked } })}
                  className="w-4 h-4 max-md:w-5 max-md:h-5 cursor-pointer accent-red" />
                <span className="md:hidden">{t('admin.settings.colInTickets')}</span>
              </label>

              <label className="flex justify-center max-md:order-5 max-md:col-span-3 max-md:justify-start max-md:items-center max-md:gap-2 max-md:min-h-9 max-md:text-sm max-md:text-content">
                <input type="checkbox" checked={ct.requiresApplication}
                  onChange={e => updateCharTypeMutation.mutate({ id: ct.id, patch: { requiresApplication: e.target.checked } })}
                  className="w-4 h-4 max-md:w-5 max-md:h-5 cursor-pointer accent-red" />
                <span className="md:hidden">{t('admin.settings.colApplicationRequired')}</span>
              </label>

              <div className="flex gap-1 justify-center max-md:order-2">
                <button onClick={() => moveCharType(ct.id, 'up')} disabled={idx === 0}
                  className={`px-[0.3rem] max-md:w-9 max-md:h-9 max-md:text-[0.8rem] bg-surface2 border border-border rounded text-[0.65rem] ${idx === 0 ? 'text-fg-normal cursor-default' : 'text-muted cursor-pointer'}`}>▲</button>
                <button onClick={() => moveCharType(ct.id, 'down')} disabled={idx === charTypes.length - 1}
                  className={`px-[0.3rem] max-md:w-9 max-md:h-9 max-md:text-[0.8rem] bg-surface2 border border-border rounded text-[0.65rem] ${idx === charTypes.length - 1 ? 'text-fg-normal cursor-default' : 'text-muted cursor-pointer'}`}>▼</button>
              </div>

              <button onClick={async () => { if (await confirm({ message: t('admin.settings.deleteCharTypeConfirm', { name: ct.name }), danger: true })) deleteCharTypeMutation.mutate(ct.id) }}
                className="text-fg-danger-deep bg-transparent border-0 cursor-pointer text-[1rem] max-md:text-[1.3rem] max-md:w-9 max-md:h-9 max-md:order-3 leading-none text-center">
                ×
              </button>
            </div>
          ))}
        </div>

        <div className="flex gap-2 items-center pt-3 border-t border-border max-md:flex-wrap">
          <input value={newCharTypeName} onChange={e => setNewCharTypeName(e.target.value)}
            placeholder={t('admin.settings.newCharTypePlaceholder')}
            onKeyDown={e => { if (e.key === 'Enter' && newCharTypeName.trim()) createCharTypeMutation.mutate(newCharTypeName.trim()) }}
            className={`${inpCls} w-[260px] max-md:w-auto max-md:flex-1 max-md:min-w-0`} />
          <button
            onClick={() => { if (newCharTypeName.trim()) createCharTypeMutation.mutate(newCharTypeName.trim()) }}
            disabled={createCharTypeMutation.isPending || !newCharTypeName.trim()}
            className="px-4 py-[0.4rem] max-md:min-h-10 whitespace-nowrap bg-surface2 border border-border rounded text-sm text-content cursor-pointer disabled:opacity-60">
            + {t('admin.settings.add')}
          </button>
        </div>

        <ApplicationImagesSetting />
      </section>

      <h2 className="text-[0.78rem] text-muted uppercase tracking-[0.08em] mb-3">{t('admin.settings.paymentDataTitle')}</h2>
      <PaymentDataSection />
    </div>
  )
}

// Wie viele Bilder eine Charakter-Bewerbung haben darf (alle Charaktertypen). Ändern können es wie die Typen nur Admins.
function ApplicationImagesSetting() {
  const { t } = useTranslation()
  const qc = useQueryClient()
  const isAdmin = !!useAuth().user?.roles.includes('Admin')
  const { data } = useQuery<{ maxImages: number }>({
    queryKey: ['application-settings'],
    queryFn: () => apiClient.get<{ maxImages: number }>('/settings/applications').then(r => r.data),
  })
  // null = nichts geändert, dann gilt der gespeicherte Wert
  const [input, setInput] = useState<string | null>(null)
  const value = input ?? (data ? String(data.maxImages) : '')
  const valid = /^\d{1,9}$/.test(value.trim())
  const save = useMutation({
    mutationFn: (maxImages: number) => apiClient.put('/settings/applications', { maxImages }),
    onSuccess: async () => { await qc.invalidateQueries({ queryKey: ['application-settings'] }); setInput(null) },
  })
  return (
    <form className="mt-5 pt-4 border-t border-border" data-testid="application-images-setting"
      onSubmit={e => { e.preventDefault(); if (valid && isAdmin) save.mutate(Number(value)) }}>
      <label className="block text-sm text-content font-medium mb-1" htmlFor="max-application-images">{t('admin.settings.applicationImagesLabel')}</label>
      <p className="text-[0.85rem] text-muted mb-2">{t('admin.settings.applicationImagesHint')}</p>
      <div className="flex flex-wrap gap-2 items-center">
        <input id="max-application-images" type="number" inputMode="numeric" min={0} step={1} value={value} disabled={!data || !isAdmin}
          onChange={e => { setInput(e.target.value); save.reset() }} className={`${inpCls} w-[110px]`} />
        {isAdmin && (
          <button type="submit" disabled={!data || !valid || save.isPending || Number(value) === data.maxImages}
            className="px-4 py-[0.4rem] max-md:min-h-10 bg-surface2 border border-border rounded text-sm text-content cursor-pointer disabled:opacity-60">
            {save.isPending ? t('admin.settings.saving') : t('admin.settings.save')}
          </button>
        )}
        {save.isSuccess && <span role="status" className="text-[0.8rem] text-fg-success-dim">✓ {t('admin.settings.saved')}</span>}
      </div>
      {data && !valid && <p role="alert" className="text-[0.8rem] text-fg-danger-strong mt-2 mb-0">{t('admin.settings.applicationImagesInvalid')}</p>}
      {save.isError && <p role="alert" className="text-[0.8rem] text-fg-danger-strong mt-2 mb-0">{errorText(save.error) ?? t('admin.cancellationPolicy.saveFailed')}</p>}
    </form>
  )
}

// Öffentliche Veranstaltungsliste: vergangene Veranstaltungen im eingeklappten Bereich "Vergangene" zeigen oder weglassen.
// Speichert sofort beim Umschalten.
// Vorlage für neue Veranstaltungen: welche abschaltbaren Bereiche beim Anlegen an sind (je Veranstaltung änderbar)
function EventModuleTemplate() {
  const { t } = useTranslation()
  const qc = useQueryClient()
  const { data } = useQuery<Record<string, boolean>>({
    queryKey: ['event-module-defaults'],
    queryFn: () => apiClient.get<Record<string, boolean>>('/settings/event-modules').then(r => r.data),
  })
  const [local, setLocal] = useState<Record<string, boolean> | null>(null)
  const values = local ?? data ?? {}
  const [saved, setSaved] = useState(false)
  const save = useMutation({
    mutationFn: (next: Record<string, boolean>) => apiClient.put('/settings/event-modules', next),
    onSuccess: () => {
      qc.invalidateQueries({ queryKey: ['event-module-defaults'] })
      setSaved(true); setTimeout(() => setSaved(false), 2500)
    },
  })
  const change = (key: string, on: boolean) => {
    const next = { ...values, [key]: on }
    setLocal(next)
    save.mutate(next)
  }
  return (
    <section className="bg-surface rounded-lg p-6 border border-border mb-6" data-event-module-template>
      <h2 className="text-[1.1rem] mb-[0.35rem] text-muted font-semibold">{t('admin.eventModules.templateTitle')}</h2>
      <p className="text-[0.85rem] text-muted mb-4">{t('admin.eventModules.templateHint')}</p>
      <EventModuleSwitches look="settings" values={values} onChange={change} disabled={!data} />
      {saved && <p className="text-[0.8rem] text-fg-success-dim mt-2 mb-0">✓ {t('admin.paymentRequestTemplate.saved')}</p>}
      {save.isError && <p className="text-[0.8rem] text-fg-danger-strong mt-2 mb-0">{t('admin.cancellationPolicy.saveFailed')}</p>}
    </section>
  )
}

function EventListSettings() {
  const { t } = useTranslation()
  const qc = useQueryClient()
  const { data } = useQuery<{ showPastEvents: boolean }>({
    queryKey: ['event-list-settings'],
    queryFn: () => apiClient.get<{ showPastEvents: boolean }>('/settings/event-list').then(r => r.data),
  })
  const [saved, setSaved] = useState(false)
  // Sofort umschalten, gespeichert wird im Hintergrund
  const [local, setLocal] = useState<boolean | null>(null)
  const checked = local ?? data?.showPastEvents ?? true
  const save = useMutation({
    mutationFn: (showPastEvents: boolean) => apiClient.put('/settings/event-list', { showPastEvents }),
    onSuccess: () => {
      qc.invalidateQueries({ queryKey: ['event-list-settings'] })
      qc.invalidateQueries({ queryKey: ['events'] })
      setSaved(true); setTimeout(() => setSaved(false), 2500)
    },
  })
  return (
    <section className="bg-surface rounded-lg p-6 border border-border mb-6" data-event-list-settings>
      <h2 className="text-[1.1rem] mb-[0.35rem] text-muted font-semibold">{t('admin.settings.eventListTitle')}</h2>
      <label className="flex items-start gap-2 text-sm text-content cursor-pointer mt-3">
        <input type="checkbox" className="mt-[3px]" checked={checked} disabled={!data}
          onChange={e => { setLocal(e.target.checked); save.mutate(e.target.checked) }} />
        <span>
          {t('admin.settings.showPastEvents')}
          <span className="block text-[0.78rem] text-muted">{t('admin.settings.showPastEventsHint')}</span>
        </span>
      </label>
      {saved && <p className="text-[0.8rem] text-fg-success-dim mt-2 mb-0">✓ {t('admin.paymentRequestTemplate.saved')}</p>}
      {save.isError && <p className="text-[0.8rem] text-fg-danger-strong mt-2 mb-0">{t('admin.cancellationPolicy.saveFailed')}</p>}
    </section>
  )
}

