import { useEffect, useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { useNavigate } from 'react-router-dom'
import { useTranslation } from 'react-i18next'
import { apiClient } from '../../api/client'
import {
  KIND_ICON, accentOf, openItem, useMoney, useOrgaEvents,
  type OrgaItemSummary, type OrgaPrefs, type OrgaWidget, type WidgetMode,
} from './orgaApi'
import { AreaDialog, apiError, inputStyle, primaryBtn, type AreaFormValue } from './OrgaDialogs'
import { ItemRow, ItemTile, OrgaImageLightbox } from './OrgaItemViews'
import { MAILBOX_ROUTE, useWebmailInbox } from '../../hooks/useWebmailInbox'
import { AddonDockLink, useAddonSlot, useAddonText } from '../../hooks/useAddonDock'
import { uiLocale } from '../../utils/format'

// Orga-Dashboard: ein großes Sammel-Widget je Themenbereich (3 pro Zeile). Titel oder freie
// Fläche öffnet den Themenbereich, ein Item öffnet direkt das Item. Gezeigt werden die pro Person
// zuletzt benutzten Items, als Liste oder Kacheln (pro Widget umschaltbar, wird gemerkt).
export default function OrgaDashboardPage() {
  const { t } = useTranslation()
  const navigate = useNavigate()
  const qc = useQueryClient()
  const { data: events = [] } = useOrgaEvents()
  const money = useMoney()
  const [creating, setCreating] = useState(false)
  const [createError, setCreateError] = useState<string | null>(null)
  const [image, setImage] = useState<OrgaItemSummary | null>(null)

  const { data: prefs } = useQuery({
    queryKey: ['orga-prefs'],
    queryFn: () => apiClient.get<OrgaPrefs>('/orga/prefs').then(r => r.data ?? {}),
  })
  const [localPrefs, setLocalPrefs] = useState<OrgaPrefs>({})
  useEffect(() => { if (prefs) setLocalPrefs(prefs) }, [prefs])
  const eventId = localPrefs.eventId ?? ''

  const savePrefs = useMutation({
    mutationFn: (p: OrgaPrefs) => apiClient.put('/orga/prefs', p),
    onSuccess: (_, p) => qc.setQueryData(['orga-prefs'], p),
  })
  function updatePrefs(p: OrgaPrefs) {
    setLocalPrefs(p)
    savePrefs.mutate(p)
  }

  const { data: widgets = [], isLoading } = useQuery({
    queryKey: ['orga-dashboard', eventId],
    queryFn: () => apiClient.get<OrgaWidget[]>('/orga/dashboard', { params: eventId ? { eventId } : {} }).then(r => r.data),
    enabled: prefs !== undefined,
  })

  const createArea = useMutation({
    mutationFn: (v: AreaFormValue) => apiClient.post<{ id: string }>('/orga/areas', v).then(r => r.data),
    onSuccess: data => {
      qc.invalidateQueries({ queryKey: ['orga-dashboard'] })
      setCreating(false)
      navigate(`/admin/orga/areas/${data.id}`)
    },
    onError: err => setCreateError(apiError(err, t('orga.saveFailed'))),
  })

  const modeOf = (id: string): WidgetMode => localPrefs.widgets?.[id]?.mode ?? 'list'
  function setMode(id: string, mode: WidgetMode) {
    updatePrefs({ ...localPrefs, widgets: { ...localPrefs.widgets, [id]: { ...localPrefs.widgets?.[id], mode } } })
  }

  // Reihenfolge per Ziehen und Ablegen (Griff ⠿ am Widget-Kopf) — gilt für alle, siehe OrgaController.ReorderAreas
  const [dragId, setDragId] = useState<string | null>(null)
  const [overId, setOverId] = useState<string | null>(null)
  const reorder = useMutation({
    mutationFn: (ids: string[]) => apiClient.put('/orga/areas/order', { ids }),
    onSettled: () => qc.invalidateQueries({ queryKey: ['orga-dashboard'] }),
  })
  function dropOn(targetId: string) {
    const from = widgets.findIndex(w => w.id === dragId)
    const to = widgets.findIndex(w => w.id === targetId)
    setDragId(null); setOverId(null)
    if (from < 0 || to < 0 || from === to) return
    const next = [...widgets]
    const [moved] = next.splice(from, 1)
    next.splice(to, 0, moved)
    qc.setQueryData(['orga-dashboard', eventId], next)
    reorder.mutate(next.map(w => w.id))
  }

  const open = (item: OrgaItemSummary) => openItem(item, {
    navigate, showImage: setImage, onUsed: () => qc.invalidateQueries({ queryKey: ['orga-dashboard'] }),
  })

  return (
    <div className="w-full max-w-[1400px] mx-auto p-4 sm:p-8">
      <div className="flex items-center gap-3 flex-wrap mb-6">
        <h1 className="m-0 text-[1.6rem]">{t('orga.dashboard.title')}</h1>
        <div className="ml-auto flex items-center gap-2 flex-wrap">
          <label className="flex items-center gap-2 text-sm" style={{ color: 'var(--at-muted)' }}>
            {t('orga.dashboard.eventFilter')}
            <select value={eventId} onChange={e => updatePrefs({ ...localPrefs, eventId: e.target.value || null })}
              className="px-3 py-2 rounded text-sm" style={inputStyle}>
              <option value="">{t('orga.dashboard.allEvents')}</option>
              {events.map(ev => <option key={ev.id} value={ev.id}>{ev.title}</option>)}
            </select>
          </label>
          <button onClick={() => { setCreateError(null); setCreating(true) }} className={primaryBtn} style={{ background: 'var(--at-accent)' }}>
            + {t('orga.dashboard.newArea')}
          </button>
        </div>
      </div>

      <MailboxBar />
      <AddonTiles />

      {isLoading && <p style={{ color: 'var(--at-muted)' }}>{t('orga.loading')}</p>}
      {!isLoading && widgets.length === 0 && (
        <div className="p-10 text-center rounded-lg" style={{ border: '1px dashed var(--at-border)', color: 'var(--at-muted)' }}>
          {eventId ? t('orga.dashboard.emptyFiltered') : t('orga.dashboard.empty')}
        </div>
      )}

      <div className="grid gap-5 grid-cols-1 md:grid-cols-2 xl:grid-cols-3">
        {widgets.map(w => {
          const accent = accentOf(w.color)
          const mode = modeOf(w.id)
          const areaTitle = w.kind === 'generic' ? w.title : `${t(`orga.kinds.${w.kind}Prefix`)}: ${w.title}`
          return (
            <section key={w.id}
              onClick={() => navigate(`/admin/orga/areas/${w.id}`)}
              onDragOver={e => { if (dragId && dragId !== w.id) { e.preventDefault(); setOverId(w.id) } }}
              onDragLeave={() => setOverId(o => (o === w.id ? null : o))}
              onDrop={e => { e.preventDefault(); dropOn(w.id) }}
              className="rounded-lg flex flex-col cursor-pointer transition-shadow hover:shadow-lg md:min-h-[300px]"
              style={{
                background: 'var(--at-surface)', border: '1px solid var(--at-border)', borderTop: `4px solid ${accent}`,
                opacity: dragId === w.id ? 0.4 : 1,
                outline: overId === w.id ? '2px dashed var(--at-accent)' : undefined, outlineOffset: 3,
              }}>
              <header className="flex items-start gap-2 px-4 pt-3 pb-2">
                <span draggable onClick={e => e.stopPropagation()}
                  onDragStart={e => { e.dataTransfer.effectAllowed = 'move'; e.dataTransfer.setData('text/plain', w.id); setDragId(w.id) }}
                  onDragEnd={() => { setDragId(null); setOverId(null) }}
                  title={t('orga.dashboard.dragHandle')} aria-label={t('orga.dashboard.dragHandle')}
                  className="select-none text-lg leading-none pt-[2px] cursor-grab max-md:hidden" style={{ color: 'var(--at-muted)' }}>⠿</span>
                <div className="flex-1 min-w-0">
                  <h2 className="m-0 text-[1.05rem] font-semibold truncate" title={areaTitle}>
                    <span aria-hidden="true">{KIND_ICON[w.kind]}</span> {areaTitle}
                  </h2>
                  <div className="text-xs mt-[2px]" style={{ color: 'var(--at-muted)' }}>
                    {t('orga.dashboard.itemCount', { count: w.itemCount })}
                    {w.eventIds.length > 0 && ' · ' + w.eventIds.map(id => events.find(e => e.id === id)?.title).filter(Boolean).join(', ')}
                  </div>
                </div>
                <div className="flex gap-1" onClick={e => e.stopPropagation()}>
                  {w.kind !== 'finance' && (['list', 'tiles'] as WidgetMode[]).map(m => (
                    <button key={m} type="button" onClick={() => setMode(w.id, m)} title={t(`orga.dashboard.mode_${m}`)}
                      className="w-7 h-7 max-md:w-9 max-md:h-9 rounded cursor-pointer text-sm"
                      style={{ border: '1px solid var(--at-border)', background: mode === m ? 'var(--at-surface2)' : 'transparent', color: mode === m ? 'var(--at-text)' : 'var(--at-muted)' }}>
                      {m === 'list' ? '☰' : '▦'}
                    </button>
                  ))}
                </div>
              </header>
              <div className="px-3 pb-3 flex-1">
                {w.kind === 'finance' && w.finance ? (
                  <div className="flex flex-col gap-3">
                    <div className="grid grid-cols-3 gap-2 px-1">
                      {[
                        { label: t('orga.finance.balance'), value: w.finance.totals.balance, tone: true },
                        { label: t('orga.finance.income'), value: w.finance.totals.actualIncome },
                        { label: t('orga.finance.expenses'), value: w.finance.totals.expense },
                      ].map(k => (
                        <div key={k.label}>
                          <div className="text-[0.7rem]" style={{ color: 'var(--at-muted)' }}>{k.label}</div>
                          <div className="text-sm font-semibold" style={{ color: k.tone ? (k.value < 0 ? 'var(--acf-ee6666,#ee6666)' : 'var(--acf-44cc44,#44cc44)') : 'var(--at-text)' }}>{money(k.value)}</div>
                        </div>
                      ))}
                    </div>
                    {w.finance.totals.registrationExpected > w.finance.totals.registrationPaid && (
                      <div className="text-xs px-1" style={{ color: 'var(--at-muted)' }}>
                        {t('orga.finance.openShort', { value: money(w.finance.totals.registrationExpected - w.finance.totals.registrationPaid) })}
                      </div>
                    )}
                    <div className="flex flex-col">
                      {w.finance.recentEntries.length === 0
                        ? <p className="text-sm px-1 m-0" style={{ color: 'var(--at-muted)' }}>{t('orga.finance.noEntries')}</p>
                        : w.finance.recentEntries.map(e => (
                          <div key={e.id} className="flex items-center gap-2 px-2 py-[5px] text-sm">
                            <span className="text-[0.7rem] whitespace-nowrap" style={{ color: 'var(--at-muted)' }}>
                              {new Date(e.date).toLocaleDateString(uiLocale(), { timeZone: 'UTC', day: '2-digit', month: '2-digit' })}
                            </span>
                            <span className="truncate flex-1">{e.description}</span>
                            <span className="whitespace-nowrap" style={{ color: e.kind === 'expense' ? 'var(--acf-ee6666,#ee6666)' : 'var(--acf-44cc44,#44cc44)' }}>
                              {money(e.kind === 'expense' ? -e.amount : e.amount, true)}
                            </span>
                          </div>
                        ))}
                    </div>
                  </div>
                ) : w.recentItems.length === 0 ? (
                  <p className="text-sm px-1" style={{ color: 'var(--at-muted)' }}>{t('orga.dashboard.widgetEmpty')}</p>
                ) : mode === 'list' ? (
                  <div className="flex flex-col">
                    {w.recentItems.map(item => <ItemRow key={item.id} item={item} onOpen={open} />)}
                  </div>
                ) : (
                  <div className="grid grid-cols-3 gap-2">
                    {w.recentItems.slice(0, 6).map(item => <ItemTile key={item.id} item={item} onOpen={open} />)}
                  </div>
                )}
              </div>
            </section>
          )
        })}
      </div>

      {creating && (
        <AreaDialog onClose={() => setCreating(false)} onSave={v => createArea.mutate(v)}
          saving={createArea.isPending} error={createError} />
      )}
      <OrgaImageLightbox item={image} onClose={() => setImage(null)} />
    </div>
  )
}

// Direkter Zugang zum Postfach (Webmail-Addon): neue Mails im Posteingang je Postfach, Klick öffnet die Unterseite
// /admin/postfach. Nur sichtbar, wenn das Addon installiert ist und die Person ein Postfach sehen darf.
// Kacheln der Addons (Andockpunkt orga.dashboard, unter Einstellungen → Addons wählbar), als Leiste über den Themenbereichen.
function AddonTiles() {
  const { t } = useTranslation()
  const text = useAddonText()
  const tiles = useAddonSlot('orga.dashboard')
  if (tiles.length === 0) return null
  return (
    <nav className="flex gap-3 flex-wrap mb-6" aria-label={t('orga.dashboard.addonsNav')}>
      {tiles.map(i => (
        <AddonDockLink key={`${i.addon}:${i.id}`} item={i} title={text(i.description) || undefined}
          className="rounded-lg px-4 py-3 flex items-center gap-3 no-underline transition-shadow hover:shadow-lg"
          style={{ background: 'var(--at-surface)', border: '1px solid var(--at-border)', color: 'var(--at-text)' }}>
          <span aria-hidden="true" className="text-2xl leading-none">{i.icon ?? '🧩'}</span>
          <span className="min-w-0">
            <span className="block font-semibold">{text(i.label)}</span>
            {i.description && <span className="block text-sm" style={{ color: 'var(--at-muted)' }}>{text(i.description)}</span>}
          </span>
        </AddonDockLink>
      ))}
    </nav>
  )
}

function MailboxBar() {
  const { t } = useTranslation()
  const navigate = useNavigate()
  const inbox = useWebmailInbox()
  if (!inbox.available) return null
  const open = (accountId?: string) => navigate(accountId ? `${MAILBOX_ROUTE}?konto=${accountId}` : MAILBOX_ROUTE)
  const highlighted = inbox.mailboxes.filter(m => m.unread > 0 || m.error)

  return (
    <section onClick={() => open()}
      className="rounded-lg mb-6 px-4 py-3 flex items-center gap-4 flex-wrap cursor-pointer transition-shadow hover:shadow-lg"
      style={{
        background: 'var(--at-surface)', border: '1px solid var(--at-border)',
        borderLeft: `4px solid ${inbox.unread > 0 ? 'var(--at-accent)' : 'var(--at-border)'}`,
      }}>
      <span aria-hidden="true" className="text-2xl leading-none">✉️</span>
      <div className="min-w-0">
        <div className="font-semibold">{t('orga.dashboard.mailbox')}</div>
        <div className="text-sm" style={{ color: inbox.unread > 0 ? 'var(--at-text)' : 'var(--at-muted)' }}>
          {inbox.unread > 0 ? t('orga.dashboard.mailboxNew', { count: inbox.unread }) : t('orga.dashboard.mailboxNoNew')}
        </div>
      </div>
      <div className="flex gap-2 flex-wrap flex-1" onClick={e => e.stopPropagation()}>
        {highlighted.map(m => (
          <button key={m.id} type="button" onClick={() => open(m.id)} title={m.error ?? undefined}
            className="px-3 py-1 rounded-full text-sm cursor-pointer"
            style={{ border: '1px solid var(--at-border)', background: 'var(--at-surface2)', color: 'var(--at-text)' }}>
            {m.error ? '⚠ ' : ''}{m.name}{m.unread > 0 && <strong className="ml-2">{m.unread}</strong>}
          </button>
        ))}
      </div>
      <button type="button" className={primaryBtn} style={{ background: 'var(--at-accent)' }}
        onClick={e => { e.stopPropagation(); open() }}>
        {t('orga.dashboard.openMailbox')} →
      </button>
    </section>
  )
}
