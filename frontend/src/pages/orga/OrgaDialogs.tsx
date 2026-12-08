import { useState } from 'react'
import { useQuery } from '@tanstack/react-query'
import { useTranslation } from 'react-i18next'
import { apiClient } from '../../api/client'
import { usePluginInstalled } from '../../hooks/usePlugins'
import {
  AREA_COLORS, AREA_KINDS, ITEM_ICON, KIND_ICON, useOrgaAccess, useOrgaEvents,
  type AreaKind, type ItemType, type OrgaItemSummary,
} from './orgaApi'
import { eventDate } from '../../utils/eventDate'
import { formatDate } from '../../utils/format'

export const inputCls = "w-full px-3 py-2 rounded text-sm"
export const inputStyle = { background: 'var(--at-input-bg)', border: '1px solid var(--at-input-border)', color: 'var(--at-text)' }
export const primaryBtn = "px-4 py-2 rounded text-sm font-semibold cursor-pointer border-0 text-white disabled:opacity-50"
export const ghostBtn = "px-4 py-2 rounded text-sm cursor-pointer bg-transparent"

export function Modal({ title, onClose, children, wide }: { title: string; onClose: () => void; children: React.ReactNode; wide?: boolean }) {
  return (
    <div className="fixed inset-0 flex items-center justify-center p-4" style={{ background: 'rgba(0,0,0,0.6)', zIndex: 300 }}
      onClick={onClose}>
      <div className={`w-full ${wide ? 'max-w-[860px]' : 'max-w-[560px]'} max-h-[90vh] max-md:max-h-[90dvh] overflow-y-auto rounded-lg p-6 max-md:p-4 flex flex-col gap-4`}
        style={{ background: 'var(--at-surface)', border: '1px solid var(--at-border)', color: 'var(--at-text)' }}
        onClick={e => e.stopPropagation()}>
        <div className="flex items-center justify-between">
          <h2 className="text-[1.1rem] font-semibold m-0">{title}</h2>
          <button onClick={onClose} className="bg-transparent border-0 cursor-pointer text-[1.2rem] max-md:px-2 max-md:py-1" style={{ color: 'var(--at-muted)' }}>✕</button>
        </div>
        {children}
      </div>
    </div>
  )
}

function Field({ label, children }: { label: string; children: React.ReactNode }) {
  return (
    <label className="flex flex-col gap-1">
      <span className="text-xs" style={{ color: 'var(--at-muted)' }}>{label}</span>
      {children}
    </label>
  )
}

// ── Themenbereich anlegen / bearbeiten ──────────────────────────────────────

export interface AreaFormValue {
  kind: AreaKind
  title: string
  description: string
  color: string | null
  eventIds: string[]
}

export function AreaDialog({ initial, onSave, onClose, saving, error }: {
  initial?: AreaFormValue
  onSave: (v: AreaFormValue) => void
  onClose: () => void
  saving?: boolean
  error?: string | null
}) {
  const { t } = useTranslation()
  const { data: events = [] } = useOrgaEvents()
  const { canFinance } = useOrgaAccess()
  const kinds = AREA_KINDS.filter(k => k !== 'finance' || canFinance)
  const [v, setV] = useState<AreaFormValue>(initial ?? { kind: 'generic', title: '', description: '', color: null, eventIds: [] })

  return (
    <Modal title={initial ? t('orga.area.editTitle') : t('orga.area.newTitle')} onClose={onClose}>
      <Field label={t('orga.area.kind')}>
        <div role="radiogroup" className="grid grid-cols-1 sm:grid-cols-2 gap-2">
          {kinds.map(k => {
            const selected = v.kind === k
            return (
              <button key={k} type="button" role="radio" aria-checked={selected} onClick={() => setV({ ...v, kind: k })}
                className="flex flex-col items-start gap-1 text-left px-3 py-2 rounded cursor-pointer"
                style={{ border: `1px solid ${selected ? 'var(--at-accent)' : 'var(--at-border)'}`, background: selected ? 'var(--at-surface2)' : 'transparent', color: 'var(--at-text)' }}>
                <span className="text-sm font-semibold">{KIND_ICON[k]} {t(`orga.kinds.${k}`)}</span>
                <span className="text-xs leading-snug" style={{ color: 'var(--at-muted)' }}>{t(`orga.kinds.${k}Desc`)}</span>
              </button>
            )
          })}
        </div>
      </Field>
      <Field label={v.kind === 'generic' ? t('orga.area.title') : t('orga.area.titleWithPrefix', { prefix: t(`orga.kinds.${v.kind}Prefix`) })}>
        <input autoFocus value={v.title} onChange={e => setV({ ...v, title: e.target.value })}
          placeholder={t(`orga.area.titlePlaceholder_${v.kind}`)} className={inputCls} style={inputStyle} />
      </Field>
      <Field label={t('orga.area.description')}>
        <textarea rows={2} value={v.description} onChange={e => setV({ ...v, description: e.target.value })}
          className={inputCls} style={inputStyle} />
      </Field>
      <Field label={t('orga.area.color')}>
        <div className="flex gap-2 flex-wrap">
          {Object.entries(AREA_COLORS).map(([key, hex]) => (
            <button key={key} type="button" onClick={() => setV({ ...v, color: key })} aria-label={key}
              className="w-7 h-7 rounded-full cursor-pointer"
              style={{ background: hex, border: (v.color ?? 'blue') === key ? '3px solid var(--at-text)' : '3px solid transparent' }} />
          ))}
        </div>
      </Field>
      <Field label={t('orga.area.events')}>
        <div className="flex flex-col gap-1 max-h-[180px] overflow-y-auto p-2 rounded" style={{ border: '1px solid var(--at-border)' }}>
          {events.length === 0 && <span className="text-xs" style={{ color: 'var(--at-muted)' }}>{t('orga.area.noEvents')}</span>}
          {events.map(ev => (
            <label key={ev.id} className="flex items-center gap-2 text-sm cursor-pointer">
              <input type="checkbox" checked={v.eventIds.includes(ev.id)}
                onChange={e => setV({ ...v, eventIds: e.target.checked ? [...v.eventIds, ev.id] : v.eventIds.filter(x => x !== ev.id) })} />
              {ev.title}
              <span className="text-xs" style={{ color: 'var(--at-muted)' }}>{formatDate(eventDate(ev.startDate))}</span>
            </label>
          ))}
        </div>
        <span className="text-xs" style={{ color: 'var(--at-muted)' }}>{t('orga.area.eventsHint')}</span>
      </Field>
      {error && <p className="text-sm text-[color:var(--acf-ff8888,#ff8888)] m-0">{error}</p>}
      <div className="flex gap-2 justify-end">
        <button onClick={onClose} className={ghostBtn} style={{ border: '1px solid var(--at-border)', color: 'var(--at-muted)' }}>{t('orga.cancel')}</button>
        <button onClick={() => onSave(v)} disabled={!v.title.trim() || saving} className={primaryBtn} style={{ background: 'var(--at-accent)' }}>
          {t('orga.save')}
        </button>
      </div>
    </Modal>
  )
}

// ── Eintrag anlegen / bearbeiten (Links, Google Drive, Webseiten, Planer-Boards, Textdokumente) ──

interface PlannerBoard { id: string; title: string; updatedAt: string; role: string; ownerName: string | null }

export interface ItemFormValue {
  title: string
  description: string
  url: string
  plannerBoardId: string
  areaId: string
}

export function ItemDialog({ type, item, areas, currentAreaId, onSave, onClose, saving, error }: {
  type: ItemType
  item?: OrgaItemSummary
  areas?: { id: string; title: string }[]
  currentAreaId: string
  onSave: (v: ItemFormValue) => void
  onClose: () => void
  saving?: boolean
  error?: string | null
}) {
  const { t } = useTranslation()
  const plannerInstalled = usePluginInstalled('Planner')
  const [v, setV] = useState<ItemFormValue>({
    title: item?.title ?? '', description: item?.description ?? '', url: item?.url ?? '',
    plannerBoardId: item?.plannerBoardId ?? '', areaId: currentAreaId,
  })
  const isLink = type === 'link' || type === 'gdrive' || type === 'website'

  const boards = useQuery({
    queryKey: ['planner-boards-for-orga'],
    queryFn: () => apiClient.get<PlannerBoard[]>('/planner/boards').then(r => r.data),
    enabled: type === 'planner' && plannerInstalled,
    retry: false,
  })

  const canSave = v.title.trim() && (!isLink || v.url.trim()) && (type !== 'planner' || v.plannerBoardId)

  return (
    <Modal title={`${ITEM_ICON[type]} ${item ? t('orga.item.editTitle') : t(`orga.itemTypes.${type}`)}`} onClose={onClose}>
      {type === 'planner' && (
        <Field label={t('orga.item.board')}>
          {!plannerInstalled ? (
            <span className="text-sm text-[color:var(--acf-ffaa88,#ffaa88)]">{t('orga.item.plannerMissing')}</span>
          ) : boards.isError ? (
            <span className="text-sm text-[color:var(--acf-ffaa88,#ffaa88)]">{t('orga.item.plannerNoAccess')}</span>
          ) : (
            <select value={v.plannerBoardId} className={inputCls} style={inputStyle}
              onChange={e => {
                const b = boards.data?.find(x => x.id === e.target.value)
                setV({ ...v, plannerBoardId: e.target.value, title: v.title || b?.title || '' })
              }}>
              <option value="">{boards.isLoading ? t('orga.loading') : t('orga.item.chooseBoard')}</option>
              {boards.data?.map(b => (
                <option key={b.id} value={b.id}>{b.title}{b.ownerName ? ` (${b.ownerName})` : ''}</option>
              ))}
            </select>
          )}
          {plannerInstalled && (
            <a href="/planner" target="_blank" rel="noreferrer" className="text-xs text-[color:var(--acf-88aaff,#88aaff)]">{t('orga.item.openPlanner')}</a>
          )}
        </Field>
      )}
      {isLink && (
        <Field label={t(`orga.item.url_${type}`)}>
          <input autoFocus value={v.url} onChange={e => setV({ ...v, url: e.target.value })}
            placeholder="https://…" className={inputCls} style={inputStyle} />
        </Field>
      )}
      <Field label={t('orga.item.title')}>
        <input autoFocus={!isLink && type !== 'planner'} value={v.title} onChange={e => setV({ ...v, title: e.target.value })}
          className={inputCls} style={inputStyle} />
      </Field>
      {type !== 'text' && type !== 'drawio' && (
        <Field label={t('orga.item.description')}>
          <textarea rows={2} value={v.description} onChange={e => setV({ ...v, description: e.target.value })}
            className={inputCls} style={inputStyle} />
        </Field>
      )}
      {item && areas && areas.length > 1 && (
        <Field label={t('orga.item.area')}>
          <select value={v.areaId} onChange={e => setV({ ...v, areaId: e.target.value })} className={inputCls} style={inputStyle}>
            {areas.map(a => <option key={a.id} value={a.id}>{a.title}</option>)}
          </select>
        </Field>
      )}
      {error && <p className="text-sm text-[color:var(--acf-ff8888,#ff8888)] m-0">{error}</p>}
      <div className="flex gap-2 justify-end">
        <button onClick={onClose} className={ghostBtn} style={{ border: '1px solid var(--at-border)', color: 'var(--at-muted)' }}>{t('orga.cancel')}</button>
        <button onClick={() => onSave(v)} disabled={!canSave || saving} className={primaryBtn} style={{ background: 'var(--at-accent)' }}>
          {(type === 'text' || type === 'drawio') && !item ? t('orga.item.createText') : t('orga.save')}
        </button>
      </div>
    </Modal>
  )
}

export function apiError(err: unknown, fallback: string): string {
  const e = err as { response?: { data?: { error?: string } } }
  return e?.response?.data?.error ?? fallback
}
