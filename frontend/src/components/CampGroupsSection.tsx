import { useRef, useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { useTranslation } from 'react-i18next'
import { imageUploadHint, uploadProblem } from '../utils/uploadCheck'
import { apiClient } from '../api/client'
import { useIsMobile } from '../hooks/useIsMobile'
import type { CampGroup, CampGroupsData } from '../types/campGroups'
import { CAMP_SYMBOLS } from '../utils/campSymbols'
import { GROUP_COLOR_PRESETS, groupKey, presetLabel } from '../utils/groupColors'
import { CampBadge, CampSymbol } from './CampBadge'
import { useDialogs } from './ui/DialogProvider'
import { errorText } from '../utils/errorText'

// Zieh-Art der Gruppen in diesem Fenster (Spielerkacheln und Zimmer haben eigene)
const GROUP_DRAG_TYPE = 'application/x-player-group'

const box: React.CSSProperties = { background: 'var(--ac-sunken)', border: '1px solid var(--ac-line-soft)', borderRadius: 8, padding: 12 }
const inputStyle: React.CSSProperties = { background: 'var(--ac-raised)', border: '1px solid var(--ac-line)', borderRadius: 6, padding: '7px 10px', color: 'var(--ac-fg-strong)', outline: 'none', minWidth: 0 }
const btn: React.CSSProperties = { padding: '6px 12px', background: 'var(--ac-line-soft)', border: '1px solid var(--ac-line-strong)', borderRadius: 7, color: 'var(--ac-fg-normal)', cursor: 'pointer', fontSize: 13, fontFamily: 'inherit' }
const primaryBtn: React.CSSProperties = { ...btn, background: '#4466ff', borderColor: '#4466ff', color: '#fff' }
const hint: React.CSSProperties = { margin: 0, fontSize: 12, lineHeight: 1.45, color: 'var(--ac-fg-muted)' }

/** Lagergruppen der Veranstaltung: anlegen, gestalten (Farbe, Symbol, eigenes Bild) und Gruppen zuordnen. */
export function CampGroupsSection({ slug }: { slug: string }) {
  const { t } = useTranslation()
  const { confirm } = useDialogs()
  const qc = useQueryClient()
  const [error, setError] = useState<string | null>(null)
  const [newName, setNewName] = useState('')
  const [designId, setDesignId] = useState<string | null>(null)
  const [dropTarget, setDropTarget] = useState<string | null>(null)

  const { data, isError } = useQuery<CampGroupsData>({
    queryKey: ['camp-groups', slug],
    queryFn: () => apiClient.get<CampGroupsData>(`/events/${slug}/camp-groups`).then(r => r.data),
  })
  // Auch Gruppen ohne Anmeldung in dieser Veranstaltung lassen sich schon zuordnen
  const { data: allGroups = [] } = useQuery<string[]>({
    queryKey: ['groups'],
    queryFn: () => apiClient.get<string[]>('/groups').then(r => r.data),
  })

  const save = useMutation({
    mutationFn: (request: () => Promise<unknown>) => request(),
    onMutate: () => setError(null),
    onSuccess: () => {
      qc.invalidateQueries({ queryKey: ['camp-groups', slug] })
      qc.invalidateQueries({ queryKey: ['distribution', slug] })
      qc.invalidateQueries({ queryKey: ['event-tickets', slug] })
    },
    onError: err => setError(errorText(err) ?? t('admin.campGroups.saveFailed')),
  })

  if (isError) return <p style={{ ...hint, color: 'var(--ac-fg-danger)' }}>{t('admin.campGroups.loadFailed')}</p>
  if (!data) return <p style={hint}>{t('admin.common.loading')}</p>

  const url = `/events/${slug}/camp-groups`
  const counts = new Map(data.groups.map(g => [groupKey(g.name), g.count]))
  const unassigned = data.groups.filter(g => !g.campGroupId)
  const assignedKeys = new Set(data.campGroups.flatMap(c => c.groups.map(groupKey)))
  const eventKeys = new Set(data.groups.map(g => groupKey(g.name)))
  const otherGroups = allGroups.filter(g => !eventKeys.has(groupKey(g)) && !assignedKeys.has(groupKey(g)))

  const assign = (name: string, campGroupId: string | null) => save.mutate(() => apiClient.put(`${url}/members`, { name, campGroupId }))
  const create = () => {
    const name = newName.trim()
    if (!name || save.isPending) return
    // Nächste noch freie Farbe vorschlagen
    const used = new Set(data.campGroups.map(c => c.color))
    const color = (GROUP_COLOR_PRESETS.find(p => !used.has(p.bg)) ?? GROUP_COLOR_PRESETS[data.campGroups.length % GROUP_COLOR_PRESETS.length]).bg
    save.mutate(async () => {
      const res = await apiClient.post<CampGroup>(url, { name, color, symbol: null })
      setNewName('')
      setDesignId(res.data.id)
    })
  }

  const dropProps = (target: string, campGroupId: string | null) => ({
    onDragOver: (e: React.DragEvent) => {
      if (!e.dataTransfer.types.includes(GROUP_DRAG_TYPE)) return
      e.preventDefault()
      setDropTarget(target)
    },
    onDragLeave: (e: React.DragEvent) => {
      if (!e.currentTarget.contains(e.relatedTarget as Node | null)) setDropTarget(prev => (prev === target ? null : prev))
    },
    onDrop: (e: React.DragEvent) => {
      const name = e.dataTransfer.getData(GROUP_DRAG_TYPE)
      setDropTarget(null)
      if (!name) return
      e.preventDefault()
      assign(name, campGroupId)
    },
  })

  const groupChip = (name: string, remove: boolean) => (
    <span key={name} draggable data-group-chip={name}
      onDragStart={e => { e.dataTransfer.setData(GROUP_DRAG_TYPE, name); e.dataTransfer.effectAllowed = 'move' }}
      className="inline-flex items-center gap-[6px] max-w-full py-[4px] px-[8px] rounded-[14px] cursor-grab text-[12px] bg-ac-overlay border border-ac-line-strong text-fg-strong">
      <span className="overflow-hidden text-ellipsis whitespace-nowrap">{name}</span>
      <span className="text-fg-muted">{counts.get(groupKey(name)) ?? 0}</span>
      {remove && (
        <button onClick={() => assign(name, null)} title={t('admin.campGroups.removeGroup')} aria-label={t('admin.campGroups.removeGroupNamed', { name })}
          className="[background:none] border-0 py-0 px-[2px] text-fg-soft cursor-pointer text-[14px] leading-none">×</button>
      )}
    </span>
  )

  return (
    <div className="flex flex-col gap-[10px]">
      <p style={hint}>{t('admin.campGroups.intro')}</p>
      {error && <p role="alert" style={{ ...hint, color: 'var(--ac-fg-danger)' }}>{error}</p>}

      {data.campGroups.map(camp => (
        <div key={camp.id} data-camp={camp.name} {...dropProps(camp.id, camp.id)}
          style={{ ...box, borderColor: dropTarget === camp.id ? camp.color : 'var(--ac-line-soft)', boxShadow: `inset 4px 0 0 ${camp.color}`, paddingLeft: 16, display: 'flex', flexDirection: 'column', gap: 10 }}>
          <CampHeader camp={camp} people={data.memberCounts[camp.id] ?? 0}
            designOpen={designId === camp.id}
            onToggleDesign={() => setDesignId(prev => (prev === camp.id ? null : camp.id))}
            onRename={name => save.mutate(() => apiClient.put(`${url}/${camp.id}`, { name, color: camp.color, symbol: camp.symbol }))}
            onDelete={async () => { if (await confirm({ message: t('admin.campGroups.deleteConfirm', { name: camp.name }), danger: true })) save.mutate(() => apiClient.delete(`${url}/${camp.id}`)) }} />

          {designId === camp.id && (
            <CampDesign camp={camp} busy={save.isPending}
              onChange={patch => save.mutate(() => apiClient.put(`${url}/${camp.id}`, { name: camp.name, color: camp.color, symbol: camp.symbol, ...patch }))}
              onUpload={file => {
                const fd = new FormData()
                fd.append('file', file)
                save.mutate(() => apiClient.post(`${url}/${camp.id}/image`, fd, { headers: { 'Content-Type': 'multipart/form-data' } }))
              }}
              onRemoveImage={() => save.mutate(() => apiClient.delete(`${url}/${camp.id}/image`))} />
          )}

          <div className="flex flex-wrap gap-[6px] items-center">
            {camp.groups.map(g => groupChip(g, true))}
            <select value="" aria-label={t('admin.campGroups.addGroupTo', { name: camp.name })}
              onChange={e => { if (e.target.value) assign(e.target.value, camp.id) }}
              style={{ ...inputStyle, padding: '4px 8px', fontSize: 12, maxWidth: 220 }}>
              <option value="">{t('admin.campGroups.addGroup')}</option>
              {unassigned.length > 0 && (
                <optgroup label={t('admin.campGroups.unassigned')}>
                  {unassigned.map(g => <option key={g.name} value={g.name}>{g.name} ({g.count})</option>)}
                </optgroup>
              )}
              {data.campGroups.filter(c => c.id !== camp.id && c.groups.length > 0).map(c => (
                <optgroup key={c.id} label={t('admin.campGroups.moveFrom', { name: c.name })}>
                  {c.groups.map(g => <option key={g} value={g}>{g}</option>)}
                </optgroup>
              ))}
              {otherGroups.length > 0 && (
                <optgroup label={t('admin.campGroups.otherGroups')}>
                  {otherGroups.map(g => <option key={g} value={g}>{g}</option>)}
                </optgroup>
              )}
            </select>
          </div>
        </div>
      ))}

      <div className="flex gap-[8px]">
        <input value={newName} maxLength={120} placeholder={t('admin.campGroups.newPlaceholder')} aria-label={t('admin.campGroups.newPlaceholder')}
          onChange={e => setNewName(e.target.value)} onKeyDown={e => { if (e.key === 'Enter') create() }}
          style={{ ...inputStyle, flex: 1 }} />
        <button onClick={create} disabled={!newName.trim() || save.isPending} style={{ ...primaryBtn, opacity: newName.trim() ? 1 : 0.5, whiteSpace: 'nowrap' }}>
          + {t('admin.campGroups.create')}
        </button>
      </div>

      <div {...dropProps('none', null)} style={{ ...box, borderStyle: 'dashed', borderColor: dropTarget === 'none' ? 'var(--ac-accent)' : 'var(--ac-line-strong)' }}>
        <p style={{ ...hint, marginBottom: 8, fontWeight: 600 }}>{t('admin.campGroups.unassigned')}</p>
        {unassigned.length === 0
          ? <p style={hint}>{data.groups.length === 0 ? t('admin.campGroups.noGroups') : t('admin.campGroups.allAssigned')}</p>
          : <div className="flex flex-wrap gap-[6px]">{unassigned.map(g => groupChip(g.name, false))}</div>}
      </div>
    </div>
  )
}

function CampHeader({ camp, people, designOpen, onToggleDesign, onRename, onDelete }: {
  camp: CampGroup
  people: number
  designOpen: boolean
  onToggleDesign: () => void
  onRename: (name: string) => void
  onDelete: () => void
}) {
  const { t } = useTranslation()
  const isMobile = useIsMobile()
  const [name, setName] = useState<string | null>(null)

  const commit = () => {
    const next = name?.trim()
    if (next && next !== camp.name) onRename(next)
    setName(null)
  }

  return (
    <div className="flex items-center gap-[10px]" style={{ flexWrap: isMobile ? 'wrap' : 'nowrap' }}>
      <CampBadge camp={camp} size={40} />
      <input value={name ?? camp.name} maxLength={120} aria-label={t('admin.campGroups.name')}
        onChange={e => setName(e.target.value)} onBlur={commit}
        onKeyDown={e => {
          if (e.key === 'Enter') e.currentTarget.blur()
          if (e.key === 'Escape') setName(null)
        }}
        style={{ ...inputStyle, flex: isMobile ? '1 1 calc(100% - 50px)' : 1, fontWeight: 600 }} />
      <span className="text-[12px] text-fg-muted whitespace-nowrap" style={{ marginRight: isMobile ? 'auto' : undefined }}>{t('admin.campGroups.people', { count: people })}</span>
      <button onClick={onToggleDesign} aria-expanded={designOpen} style={btn}>{t('admin.campGroups.design')} {designOpen ? '▴' : '▾'}</button>
      <button onClick={onDelete} title={t('admin.campGroups.delete')} aria-label={t('admin.campGroups.delete')}
        style={{ ...btn, padding: '6px 10px', color: 'var(--ac-fg-danger-strong)' }}>×</button>
    </div>
  )
}

function CampDesign({ camp, busy, onChange, onUpload, onRemoveImage }: {
  camp: CampGroup
  busy: boolean
  onChange: (patch: { color?: string; symbol?: string | null }) => void
  onUpload: (file: File) => void
  onRemoveImage: () => void
}) {
  const { t } = useTranslation()
  const isMobile = useIsMobile()
  const [imageError, setImageError] = useState<string | null>(null)
  const fileRef = useRef<HTMLInputElement>(null)
  // Farbwähler und Farbcode: erst beim Verlassen speichern, nicht bei jeder Bewegung bzw. jedem Zeichen
  const [draft, setDraft] = useState<string | null>(null)
  const color = draft ?? camp.color
  const valid = /^#[0-9a-f]{6}$/i.test(color)

  const commitColor = () => {
    if (draft !== null && valid && draft.toLowerCase() !== camp.color) onChange({ color: draft })
    setDraft(null)
  }

  const label: React.CSSProperties = { ...hint, marginBottom: 6, fontWeight: 600 }
  const swatch = isMobile ? 32 : 26

  return (
    <div className="flex flex-col gap-[12px] p-[10px] rounded-[8px] bg-ac-raised">
      <div>
        <p style={label}>{t('admin.campGroups.color')}</p>
        <div className="flex flex-wrap gap-[6px] items-center">
          {GROUP_COLOR_PRESETS.map(p => (
            <button key={p.bg} onClick={() => { setDraft(null); onChange({ color: p.bg }) }} title={presetLabel(p, t)} aria-label={presetLabel(p, t)} aria-pressed={camp.color === p.bg}
              className="rounded-[6px] p-0 cursor-pointer border-0 outline-offset-[1px]" style={{ width: swatch, height: swatch, background: p.bg, outline: camp.color === p.bg ? '2px solid var(--ac-inverse)' : 'none' }} />
          ))}
          <input type="color" value={valid ? color : camp.color} aria-label={t('admin.campGroups.pickColor')} title={t('admin.campGroups.pickColor')}
            onChange={e => setDraft(e.target.value)} onBlur={commitColor}
            className="w-[40px] p-[2px] rounded-[6px] border! border-ac-line-strong! bg-transparent! cursor-pointer" style={{ height: swatch + 4 }} />
          <input value={color} maxLength={7} aria-label={t('admin.campGroups.colorCode')} aria-invalid={!valid} spellCheck={false}
            onChange={e => setDraft(e.target.value)} onBlur={commitColor}
            onKeyDown={e => { if (e.key === 'Enter') e.currentTarget.blur() }}
            style={{ ...inputStyle, width: 96, fontFamily: 'monospace', fontSize: 13, borderColor: valid ? 'var(--ac-line)' : 'var(--ac-danger-solid)' }} />
        </div>
      </div>

      <div>
        <p style={label}>{t('admin.campGroups.image')}</p>
        <div className="flex flex-wrap gap-[8px] items-center">
          {camp.imageUrl && <CampBadge camp={camp} size={48} />}
          <button onClick={() => fileRef.current?.click()} disabled={busy} style={btn}>
            {camp.imageUrl ? t('admin.campGroups.replaceImage') : t('admin.campGroups.uploadImage')}
          </button>
          {camp.imageUrl && <button onClick={onRemoveImage} disabled={busy} style={btn}>{t('admin.campGroups.removeImage')}</button>}
          <input ref={fileRef} type="file" accept="image/png,image/jpeg,image/webp,image/gif" className="hidden"
            onChange={e => {
              const file = e.target.files?.[0]
              setImageError(null)
              if (file) uploadProblem(file, t).then(problem => problem ? setImageError(problem) : onUpload(file))
              e.target.value = ''
            }} />
        </div>
        <p style={{ ...hint, margin: '6px 0 0' }}>{imageUploadHint(t)}</p>
        {imageError && <p role="alert" data-testid="camp-image-error" style={{ ...hint, margin: '6px 0 0', color: 'var(--ac-fg-danger)', overflowWrap: 'anywhere' }}>{imageError}</p>}
      </div>

      <div>
        <p style={label}>{camp.imageUrl ? t('admin.campGroups.symbolBehindImage') : t('admin.campGroups.symbol')}</p>
        <div className="flex flex-wrap gap-[4px]">
          <button onClick={() => onChange({ symbol: null })} aria-pressed={!camp.symbol} title={t('admin.campGroups.noSymbol')} aria-label={t('admin.campGroups.noSymbol')}
            style={{ ...btn, width: 36, height: 36, padding: 0, borderColor: !camp.symbol ? 'var(--ac-accent)' : 'var(--ac-line-strong)' }}>–</button>
          {Object.keys(CAMP_SYMBOLS).map(key => (
            <button key={key} onClick={() => onChange({ symbol: key })} aria-pressed={camp.symbol === key}
              title={t(`admin.campSymbols.${key}`)} aria-label={t(`admin.campSymbols.${key}`)}
              style={{
                ...btn, width: 36, height: 36, padding: 0, display: 'inline-flex', alignItems: 'center', justifyContent: 'center',
                borderColor: camp.symbol === key ? 'var(--ac-accent)' : 'var(--ac-line-strong)',
                background: camp.symbol === key ? 'var(--ac-info-line)' : 'var(--ac-line-soft)',
              }}>
              <CampSymbol name={key} size={22} />
            </button>
          ))}
        </div>
      </div>
    </div>
  )
}
