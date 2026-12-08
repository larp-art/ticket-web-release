import { useMemo, useRef, useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { useTranslation } from 'react-i18next'
import { uploadErrorText } from '../../utils/uploadCheck'
import { apiClient } from '../../api/client'
import RichTextEditor from '../../components/RichTextEditor'
import { usePluginInstalled } from '../../hooks/usePlugins'
import { useIsMobile } from '../../hooks/useIsMobile'
import { Modal, apiError, ghostBtn, inputCls, inputStyle, primaryBtn } from './OrgaDialogs'
import { formatDate } from '../../utils/format'

type CharacterType = 'pc' | 'npc'
type RelationKind = 'ally' | 'enemy' | 'family' | 'love' | 'business' | 'other'

interface Character {
  id: string; name: string; role: string | null; characterType: CharacterType; summaryHtml: string | null; hasPortrait: boolean
  playerName: string | null; playerEmail: string | null; playerPhone: string | null; playerNotes: string | null
  registrationId: string | null; sortOrder: number; updatedAt: string
}
interface ExternalCharacter { id: string; name: string; role: string | null; characterType: CharacterType; areaId: string; areaTitle: string; hasPortrait: boolean }
interface Relation { id: string; fromId: string; toId: string; label: string; kind: RelationKind; mutual: boolean; notes: string | null }
interface RolesData { characters: Character[]; relations: Relation[]; externalCharacters: ExternalCharacter[] }

export const RELATION_KINDS: RelationKind[] = ['ally', 'enemy', 'family', 'love', 'business', 'other']
// Farben passend zur Planer-Palette (gleiche Kennungen beim Export)
const KIND_COLOR: Record<RelationKind, { hex: string; planner: string }> = {
  ally: { hex: '#22c55e', planner: 'green' }, enemy: { hex: '#ef4444', planner: 'red' }, family: { hex: '#a855f7', planner: 'purple' },
  love: { hex: '#ec4899', planner: 'pink' }, business: { hex: '#3b82f6', planner: 'blue' }, other: { hex: '#78716c', planner: 'gray' },
}

const card = { background: 'var(--at-surface)', border: '1px solid var(--at-border)' }
const muted = { color: 'var(--at-muted)' }

function usePortrait(id: string | null, version: string) {
  return useQuery({
    queryKey: ['orga-portrait', id, version],
    queryFn: async () => URL.createObjectURL((await apiClient.get(`/orga/characters/${id}/portrait`, { responseType: 'blob' })).data as Blob),
    enabled: !!id,
    staleTime: Infinity,
  })
}

function Avatar({ id, name, hasPortrait, version, size }: { id: string; name: string; hasPortrait: boolean; version: string; size: number }) {
  const { data: src } = usePortrait(hasPortrait ? id : null, version)
  return src
    ? <img src={src} alt="" className="rounded object-cover" style={{ width: size, height: size }} />
    : <span className="rounded flex items-center justify-center font-semibold"
        style={{ width: size, height: size, background: 'var(--at-surface2)', color: 'var(--at-muted)', fontSize: size / 2.6 }}>
        {name.split(/\s+/).map(w => w[0]).slice(0, 2).join('').toUpperCase()}
      </span>
}

// Rollen-Ansicht eines Themenbereichs der Art "roles".
export default function OrgaRolesPanel({ areaId, areaTitle }: { areaId: string; areaTitle: string }) {
  const { t } = useTranslation()
  const qc = useQueryClient()
  const plannerInstalled = usePluginInstalled('Planner')
  const [editing, setEditing] = useState<Character | 'new' | null>(null)
  const [typeFilter, setTypeFilter] = useState<'all' | CharacterType>('all')
  const [exportError, setExportError] = useState<string | null>(null)
  const [exporting, setExporting] = useState(false)

  const { data } = useQuery({
    queryKey: ['orga-roles', areaId],
    queryFn: () => apiClient.get<RolesData>(`/orga/roles/${areaId}`).then(r => r.data),
  })
  const refresh = () => qc.invalidateQueries({ queryKey: ['orga-roles'] })

  const names = useMemo(() => {
    const m = new Map<string, string>()
    data?.characters.forEach(c => m.set(c.id, c.name))
    data?.externalCharacters.forEach(c => m.set(c.id, `${c.name} (${c.areaTitle})`))
    return m
  }, [data])

  // Beziehungsnetz als Planer-Board anlegen und im Themenbereich verlinken
  async function exportToPlanner() {
    if (!data) return
    setExporting(true)
    setExportError(null)
    const win = window.open('', '_blank')
    try {
      const all = [
        ...data.characters.map(c => ({ id: c.id, name: c.name, role: c.role, type: c.characterType, player: c.playerName, group: areaTitle, external: false })),
        ...data.externalCharacters.map(c => ({ id: c.id, name: c.name, role: c.role, type: c.characterType, player: null as string | null, group: c.areaTitle, external: true })),
      ]
      const inner = all.filter(c => !c.external), outer = all.filter(c => c.external)
      const pos = (i: number, n: number, r: number) => ({ x: Math.round(r * Math.cos((2 * Math.PI * i) / Math.max(n, 1))), y: Math.round(r * Math.sin((2 * Math.PI * i) / Math.max(n, 1))) })
      const r1 = Math.max(350, inner.length * 70), r2 = r1 + 450
      const fid = () => crypto.randomUUID()
      const nodes = [...inner.map((c, i) => ({ c, p: pos(i, inner.length, r1) })), ...outer.map((c, i) => ({ c, p: pos(i, outer.length, r2) }))]
        .map(({ c, p }) => ({
          id: c.id, type: 'card', x: p.x, y: p.y, width: 260, height: 170,
          data: {
            title: c.name, color: c.external ? 'gray' : c.type === 'pc' ? 'cyan' : 'orange',
            fields: [
              { id: fid(), label: t('orga.roles.group'), type: 'text', value: c.group },
              { id: fid(), label: t('orga.roles.type'), type: 'text', value: t(`orga.roles.type_${c.type}`) },
              ...(c.role ? [{ id: fid(), label: t('orga.roles.role'), type: 'text', value: c.role }] : []),
              ...(c.player ? [{ id: fid(), label: t('orga.roles.player'), type: 'text', value: c.player }] : []),
            ],
          },
        }))
      const edges = data.relations.map(r => ({
        id: r.id, source: r.fromId, target: r.toId, label: r.label, color: KIND_COLOR[r.kind].planner,
        arrow: !r.mutual, dashed: r.kind === 'enemy', curve: 'bezier',
      }))
      const title = `${t('orga.roles.networkTitle')}: ${areaTitle}`
      const doc = { version: 1, nodes, edges, viewport: { x: r2 + 200, y: r2 + 200, zoom: 0.5 } }
      const board = await apiClient.post<{ id: string }>('/planner/boards', { title, document: JSON.stringify(doc) }).then(r => r.data)
      await apiClient.post(`/orga/areas/${areaId}/items`, {
        type: 'planner', title: `${title} (${formatDate(new Date())})`, plannerBoardId: board.id,
      })
      qc.invalidateQueries({ queryKey: ['orga-area', areaId] })
      qc.invalidateQueries({ queryKey: ['orga-dashboard'] })
      if (win) win.location.href = `/planner/board/${board.id}`
    } catch (err) {
      win?.close()
      setExportError(apiError(err, t('orga.roles.exportFailed')))
    } finally {
      setExporting(false)
    }
  }

  if (!data) return <p style={muted}>{t('orga.loading')}</p>
  const shown = data.characters.filter(c => typeFilter === 'all' || c.characterType === typeFilter)

  return (
    <div className="flex flex-col gap-5 mb-6">
      <section className="rounded-lg p-4" style={card}>
        <div className="flex items-center gap-2 mb-3 flex-wrap">
          <h2 className="m-0 text-[1.05rem]">{t('orga.roles.characters')} <span className="text-sm" style={muted}>({data.characters.length})</span></h2>
          <select value={typeFilter} onChange={e => setTypeFilter(e.target.value as 'all' | CharacterType)} className="px-2 py-1 rounded text-sm" style={inputStyle}>
            <option value="all">{t('orga.roles.filterAll')}</option>
            <option value="pc">{t('orga.roles.type_pc')}</option>
            <option value="npc">{t('orga.roles.type_npc')}</option>
          </select>
          <div className="ml-auto flex gap-2">
            {plannerInstalled && (
              <button onClick={exportToPlanner} disabled={exporting || data.characters.length === 0} className={ghostBtn}
                style={{ border: '1px solid var(--at-border)', color: 'var(--at-text)' }} title={t('orga.roles.exportHint')}>
                🧭 {exporting ? t('orga.roles.exporting') : t('orga.roles.export')}
              </button>
            )}
            <button onClick={() => setEditing('new')} className={primaryBtn} style={{ background: 'var(--at-accent)' }}>+ {t('orga.roles.newCharacter')}</button>
          </div>
        </div>
        {exportError && <p className="text-sm text-[color:var(--acf-ff8888,#ff8888)]">{exportError}</p>}
        {shown.length === 0 ? (
          <p className="text-sm m-0" style={muted}>{t('orga.roles.empty')}</p>
        ) : (
          <div className="grid gap-3 grid-cols-1 sm:grid-cols-2 lg:grid-cols-3">
            {shown.map(c => {
              const relCount = data.relations.filter(r => r.fromId === c.id || r.toId === c.id).length
              return (
                <button key={c.id} type="button" onClick={() => setEditing(c)}
                  className="flex gap-3 p-3 rounded text-left cursor-pointer"
                  style={{ background: 'var(--at-surface2)', border: '1px solid var(--at-border)', color: 'var(--at-text)' }}>
                  <Avatar id={c.id} name={c.name} hasPortrait={c.hasPortrait} version={c.updatedAt} size={64} />
                  <span className="flex flex-col gap-[2px] min-w-0">
                    <span className="font-semibold truncate">{c.name}</span>
                    {c.role && <span className="text-xs truncate" style={muted}>{c.role}</span>}
                    <span className="flex gap-1 flex-wrap mt-1">
                      <span className="text-[0.7rem] px-2 rounded-full" style={{ background: c.characterType === 'pc' ? 'var(--ac-0e4f5c,#0e4f5c)' : 'var(--ac-5c3a0e,#5c3a0e)', color: 'var(--acf-ffffff,#ffffff)' }}>
                        {t(`orga.roles.type_${c.characterType}`)}
                      </span>
                      {relCount > 0 && <span className="text-[0.7rem] px-2 rounded-full" style={{ background: 'var(--at-bg)', ...muted }}>🔗 {relCount}</span>}
                    </span>
                    {c.playerName && <span className="text-xs truncate mt-1" style={muted}>🎭 {c.playerName}</span>}
                  </span>
                </button>
              )
            })}
          </div>
        )}
      </section>

      {data.relations.length > 0 && (
        <section className="rounded-lg p-4" style={card}>
          <h2 className="m-0 mb-2 text-[1.05rem]">{t('orga.roles.network')}</h2>
          <RelationGraph data={data} />
          <div className="flex gap-3 flex-wrap mt-2">
            {RELATION_KINDS.map(k => (
              <span key={k} className="text-xs flex items-center gap-1" style={muted}>
                <span className="inline-block w-3 h-[3px]" style={{ background: KIND_COLOR[k].hex }} /> {t(`orga.roles.kind_${k}`)}
              </span>
            ))}
          </div>
          <ul className="mt-3 mb-0 pl-4 text-sm flex flex-col gap-1">
            {data.relations.map(r => (
              <li key={r.id}>
                <strong>{names.get(r.fromId)}</strong> <span style={{ color: KIND_COLOR[r.kind].hex }}>{r.mutual ? '⟷' : '→'} {r.label}</span> <strong>{names.get(r.toId)}</strong>
                {r.notes && <span style={muted}> — {r.notes}</span>}
              </li>
            ))}
          </ul>
        </section>
      )}

      {editing && (
        <CharacterDialog areaId={areaId} character={editing === 'new' ? null : editing} data={data}
          onClose={() => setEditing(null)} onChanged={refresh} />
      )}
    </div>
  )
}

// Einfaches Beziehungsnetz als SVG: eigene Charaktere im inneren Kreis, Charaktere anderer
// Rollengruppen außen (gestrichelt). Für Bearbeitung/Layout gibt es den Export in den Planer.
function RelationGraph({ data }: { data: RolesData }) {
  const isMobile = useIsMobile()
  const inner = data.characters.filter(c => data.relations.some(r => r.fromId === c.id || r.toId === c.id))
  const outer = data.externalCharacters
  const W = isMobile ? 440 : 760, H = isMobile ? Math.max(440, 240 + (inner.length + outer.length) * 12) : Math.max(420, 200 + (inner.length + outer.length) * 12)
  const cx = W / 2, cy = H / 2
  // Am Handy weiter innen, damit die Namen am Rand nicht abgeschnitten werden
  const spread = isMobile ? 0.8 : 1
  const r1 = Math.min(cx, cy) * (outer.length ? 0.45 : 0.75) * spread, r2 = Math.min(cx, cy) * 0.85 * spread
  const posMap = new Map<string, { x: number; y: number; external: boolean; name: string }>()
  inner.forEach((c, i) => {
    const a = (2 * Math.PI * i) / Math.max(inner.length, 1) - Math.PI / 2
    posMap.set(c.id, { x: cx + r1 * Math.cos(a), y: cy + r1 * Math.sin(a), external: false, name: c.name })
  })
  outer.forEach((c, i) => {
    const a = (2 * Math.PI * i) / Math.max(outer.length, 1) - Math.PI / 2 + 0.3
    posMap.set(c.id, { x: cx + r2 * Math.cos(a), y: cy + r2 * Math.sin(a), external: true, name: c.name })
  })
  return (
    <div className="overflow-x-auto">
      <svg viewBox={`0 0 ${W} ${H}`} className="w-full" style={{ minWidth: isMobile ? 0 : 520, maxHeight: 560 }}>
        <defs>
          {RELATION_KINDS.map(k => (
            <marker key={k} id={`arrow-${k}`} viewBox="0 0 10 10" refX="22" refY="5" markerWidth="7" markerHeight="7" orient="auto-start-reverse">
              <path d="M0,0 L10,5 L0,10 z" fill={KIND_COLOR[k].hex} />
            </marker>
          ))}
        </defs>
        {data.relations.map(r => {
          const a = posMap.get(r.fromId), b = posMap.get(r.toId)
          if (!a || !b) return null
          const color = KIND_COLOR[r.kind].hex
          return (
            <g key={r.id}>
              <line x1={a.x} y1={a.y} x2={b.x} y2={b.y} stroke={color} strokeWidth={2}
                strokeDasharray={r.kind === 'enemy' ? '6 4' : undefined} markerEnd={r.mutual ? undefined : `url(#arrow-${r.kind})`} />
              <text x={(a.x + b.x) / 2} y={(a.y + b.y) / 2 - 4} textAnchor="middle" fontSize={isMobile ? 13 : 11} fill={color}
                style={{ paintOrder: 'stroke', stroke: 'var(--at-surface)', strokeWidth: 3 }}>{r.label}</text>
            </g>
          )
        })}
        {[...posMap.entries()].map(([id, p]) => (
          <g key={id}>
            <circle cx={p.x} cy={p.y} r={14} fill="var(--at-surface2)" stroke={p.external ? 'var(--at-muted)' : 'var(--at-accent)'}
              strokeWidth={2} strokeDasharray={p.external ? '3 3' : undefined} />
            <text x={p.x} y={p.y + 28} textAnchor="middle" fontSize={isMobile ? 14 : 12} fill="var(--at-text)">{p.name}</text>
          </g>
        ))}
      </svg>
    </div>
  )
}

interface RegistrationHit { id: string; name: string; email: string; characterName: string | null; eventTitle: string }
interface CharacterHit { id: string; name: string; role: string | null; areaId: string; areaTitle: string }

function Field({ label, children }: { label: string; children: React.ReactNode }) {
  return (
    <label className="flex flex-col gap-1">
      <span className="text-xs" style={muted}>{label}</span>
      {children}
    </label>
  )
}

function CharacterDialog({ areaId, character, data, onClose, onChanged }: {
  areaId: string; character: Character | null; data: RolesData; onClose: () => void; onChanged: () => void
}) {
  const { t } = useTranslation()
  const qc = useQueryClient()
  const fileRef = useRef<HTMLInputElement>(null)
  const [id, setId] = useState<string | null>(character?.id ?? null)
  const [v, setV] = useState({
    name: character?.name ?? '', role: character?.role ?? '', characterType: (character?.characterType ?? 'npc') as CharacterType,
    summaryHtml: character?.summaryHtml ?? '', playerName: character?.playerName ?? '', playerEmail: character?.playerEmail ?? '',
    playerPhone: character?.playerPhone ?? '', playerNotes: character?.playerNotes ?? '', registrationId: character?.registrationId ?? null as string | null,
  })
  const [error, setError] = useState<string | null>(null)
  const [regQuery, setRegQuery] = useState('')
  const [portraitVersion, setPortraitVersion] = useState(character?.updatedAt ?? '')
  const [hasPortrait, setHasPortrait] = useState(character?.hasPortrait ?? false)

  const regs = useQuery({
    queryKey: ['orga-role-regs', areaId, regQuery],
    queryFn: () => apiClient.get<RegistrationHit[]>(`/orga/roles/${areaId}/registrations`, { params: { q: regQuery } }).then(r => r.data),
    enabled: regQuery.trim().length >= 2,
  })

  const save = useMutation({
    mutationFn: async () => {
      const body = { ...v, role: v.role || null, summaryHtml: v.summaryHtml || null }
      if (id) { await apiClient.put(`/orga/characters/${id}`, body); return id }
      return (await apiClient.post<{ id: string }>(`/orga/roles/${areaId}/characters`, body)).data.id
    },
    // Dialog bleibt nach dem ersten Speichern offen, damit Porträt und Verstrickungen folgen können
    onSuccess: newId => { setId(newId); setError(null); onChanged() },
    onError: err => setError(apiError(err, t('orga.saveFailed'))),
  })
  const remove = useMutation({
    mutationFn: () => apiClient.delete(`/orga/characters/${id}`),
    onSuccess: () => { onChanged(); onClose() },
  })

  async function uploadPortrait(file: File | undefined) {
    if (!file || !id) return
    const fd = new FormData(); fd.append('file', file)
    try {
      await apiClient.post(`/orga/characters/${id}/portrait`, fd, { headers: { 'Content-Type': 'multipart/form-data' } })
      setHasPortrait(true); setPortraitVersion(new Date().toISOString()); onChanged()
    } catch (err) { setError(uploadErrorText(err, t, t('orga.uploadFailed'))) }
  }
  async function removePortrait() {
    if (!id) return
    await apiClient.delete(`/orga/characters/${id}/portrait`)
    setHasPortrait(false); setPortraitVersion(new Date().toISOString()); onChanged()
    qc.invalidateQueries({ queryKey: ['orga-portrait', id] })
  }

  return (
    <Modal title={character ? t('orga.roles.editCharacter') : t('orga.roles.newCharacter')} onClose={onClose} wide>
      <div className="flex gap-4 items-start flex-wrap">
        <div className="flex flex-col gap-2 items-center">
          {id ? <Avatar id={id} name={v.name || '?'} hasPortrait={hasPortrait} version={portraitVersion} size={110} />
              : <span className="text-xs w-[110px] text-center" style={muted}>{t('orga.roles.portraitAfterSave')}</span>}
          {id && (
            <span className="flex gap-2">
              <button type="button" onClick={() => fileRef.current?.click()} className="bg-transparent border-0 cursor-pointer text-xs text-[color:var(--acf-88aaff,#88aaff)]">{t('orga.roles.portraitUpload')}</button>
              {hasPortrait && <button type="button" onClick={removePortrait} className="bg-transparent border-0 cursor-pointer text-xs text-[color:var(--acf-ee6666,#ee6666)]">{t('orga.finance.removeReceipt')}</button>}
            </span>
          )}
          <input ref={fileRef} type="file" accept="image/*" className="hidden" onChange={e => uploadPortrait(e.target.files?.[0])} />
        </div>
        <div className="flex-1 min-w-[240px] flex flex-col gap-3">
          <Field label={t('orga.roles.name')}>
            <input autoFocus value={v.name} onChange={e => setV({ ...v, name: e.target.value })} className={inputCls} style={inputStyle} />
          </Field>
          <Field label={t('orga.roles.role')}>
            <input value={v.role} onChange={e => setV({ ...v, role: e.target.value })} placeholder={t('orga.roles.rolePlaceholder')} className={inputCls} style={inputStyle} />
          </Field>
          <div className="flex gap-2">
            {(['pc', 'npc'] as CharacterType[]).map(ty => (
              <button key={ty} type="button" onClick={() => setV({ ...v, characterType: ty })} className="flex-1 px-3 py-2 rounded text-sm cursor-pointer"
                style={{ border: `1px solid ${v.characterType === ty ? 'var(--at-accent)' : 'var(--at-border)'}`, background: v.characterType === ty ? 'var(--at-surface2)' : 'transparent', color: 'var(--at-text)' }}>
                {t(`orga.roles.type_${ty}_long`)}
              </button>
            ))}
          </div>
        </div>
      </div>

      <Field label={t('orga.roles.summary')}>
        <RichTextEditor value={v.summaryHtml} onChange={html => setV({ ...v, summaryHtml: html })} minHeight={160} />
      </Field>

      <div className="rounded p-3 flex flex-col gap-2" style={{ border: '1px solid var(--at-border)' }}>
        <span className="text-sm font-semibold">🎭 {t('orga.roles.player')}</span>
        <div className="flex flex-col gap-1">
          <input value={regQuery} onChange={e => setRegQuery(e.target.value)} placeholder={t('orga.roles.registrationSearch')} className={inputCls} style={inputStyle} />
          {regs.data && regs.data.length > 0 && (
            <div className="flex flex-col rounded max-h-[160px] overflow-y-auto" style={{ border: '1px solid var(--at-border)' }}>
              {regs.data.map(r => (
                <button key={r.id} type="button" className="text-left px-2 py-1 text-sm bg-transparent border-0 cursor-pointer hover:bg-[var(--at-surface2)]" style={{ color: 'var(--at-text)' }}
                  onClick={() => { setV({ ...v, registrationId: r.id, playerName: r.name, playerEmail: r.email }); setRegQuery('') }}>
                  {r.name} <span style={muted}>· {r.email} · {r.eventTitle}{r.characterName ? ` · ${r.characterName}` : ''}</span>
                </button>
              ))}
            </div>
          )}
          {regs.data && regs.data.length === 0 && regQuery.trim().length >= 2 && <span className="text-xs" style={muted}>{t('orga.roles.noRegistrations')}</span>}
          {v.registrationId && (
            <span className="text-xs" style={muted}>{t('orga.roles.linkedRegistration')} <button type="button" onClick={() => setV({ ...v, registrationId: null })} className="bg-transparent border-0 cursor-pointer text-xs text-[color:var(--acf-ee6666,#ee6666)]">{t('orga.finance.removeReceipt')}</button></span>
          )}
        </div>
        <div className="grid grid-cols-1 sm:grid-cols-3 gap-2">
          <input value={v.playerName} onChange={e => setV({ ...v, playerName: e.target.value })} placeholder={t('orga.roles.playerName')} className={inputCls} style={inputStyle} />
          <input value={v.playerEmail} onChange={e => setV({ ...v, playerEmail: e.target.value })} placeholder={t('orga.roles.playerEmail')} className={inputCls} style={inputStyle} />
          <input value={v.playerPhone} onChange={e => setV({ ...v, playerPhone: e.target.value })} placeholder={t('orga.roles.playerPhone')} className={inputCls} style={inputStyle} />
        </div>
        <textarea rows={2} value={v.playerNotes} onChange={e => setV({ ...v, playerNotes: e.target.value })} placeholder={t('orga.roles.playerNotes')} className={inputCls} style={inputStyle} />
        {(v.playerEmail || v.playerPhone) && (
          <span className="text-xs flex gap-3">
            {v.playerEmail && <a href={`mailto:${v.playerEmail}`} className="text-[color:var(--acf-88aaff,#88aaff)]">✉ {v.playerEmail}</a>}
            {v.playerPhone && <a href={`tel:${v.playerPhone.replace(/[^\d+]/g, '')}`} className="text-[color:var(--acf-88aaff,#88aaff)]">☎ {v.playerPhone}</a>}
          </span>
        )}
        <span className="text-[0.7rem]" style={muted}>{t('orga.roles.privacyHint')}</span>
      </div>

      {id && <RelationsEditor characterId={id} data={data} onChanged={onChanged} />}

      {error && <p className="text-sm text-[color:var(--acf-ff8888,#ff8888)] m-0">{error}</p>}
      <div className="flex gap-2 justify-between flex-wrap">
        {id ? (
          <button onClick={() => { if (confirm(t('orga.roles.deleteConfirm', { name: v.name }))) remove.mutate() }}
            className="px-3 py-2 rounded text-sm cursor-pointer" style={{ background: 'var(--ac-3a1515,#3a1515)', border: '1px solid var(--ac-663333,#663333)', color: 'var(--acf-ff8888,#ff8888)' }}>{t('orga.delete')}</button>
        ) : <span />}
        <div className="flex gap-2">
          <button onClick={onClose} className={ghostBtn} style={{ border: '1px solid var(--at-border)', color: 'var(--at-muted)' }}>{t('orga.roles.close')}</button>
          <button onClick={() => save.mutate()} disabled={!v.name.trim() || save.isPending} className={primaryBtn} style={{ background: 'var(--at-accent)' }}>
            {save.isSuccess && !save.isPending ? `✓ ${t('orga.text.saved')}` : t('orga.save')}
          </button>
        </div>
      </div>
    </Modal>
  )
}

function RelationsEditor({ characterId, data, onChanged }: { characterId: string; data: RolesData; onChanged: () => void }) {
  const { t } = useTranslation()
  const [q, setQ] = useState('')
  const [target, setTarget] = useState<CharacterHit | null>(null)
  const [label, setLabel] = useState('')
  const [kind, setKind] = useState<RelationKind>('ally')
  const [mutual, setMutual] = useState(false)
  const [error, setError] = useState<string | null>(null)

  const hits = useQuery({
    queryKey: ['orga-char-search', q],
    queryFn: () => apiClient.get<CharacterHit[]>('/orga/characters', { params: { q } }).then(r => r.data),
    enabled: q.trim().length >= 1 && !target,
  })
  const names = new Map<string, string>()
  data.characters.forEach(c => names.set(c.id, c.name))
  data.externalCharacters.forEach(c => names.set(c.id, `${c.name} (${c.areaTitle})`))
  const mine = data.relations.filter(r => r.fromId === characterId || r.toId === characterId)

  const add = useMutation({
    mutationFn: () => apiClient.post('/orga/relations', { fromCharacterId: characterId, toCharacterId: target!.id, label, kind, mutual, notes: null }),
    onSuccess: () => { setTarget(null); setQ(''); setLabel(''); setMutual(false); setError(null); onChanged() },
    onError: err => setError(apiError(err, t('orga.saveFailed'))),
  })
  const del = useMutation({ mutationFn: (id: string) => apiClient.delete(`/orga/relations/${id}`), onSuccess: onChanged })

  return (
    <div className="rounded p-3 flex flex-col gap-2" style={{ border: '1px solid var(--at-border)' }}>
      <span className="text-sm font-semibold">🔗 {t('orga.roles.relations')}</span>
      {mine.length === 0 && <span className="text-xs" style={muted}>{t('orga.roles.noRelations')}</span>}
      {mine.map(r => {
        const outgoing = r.fromId === characterId
        const other = names.get(outgoing ? r.toId : r.fromId) ?? '?'
        return (
          <div key={r.id} className="flex items-center gap-2 text-sm">
            <span className="inline-block w-2 h-2 rounded-full" style={{ background: KIND_COLOR[r.kind].hex }} />
            <span className="flex-1">
              {outgoing || r.mutual ? <>{r.label} <strong>{other}</strong></> : <><strong>{other}</strong> {r.label} <span style={muted}>({t('orga.roles.incoming')})</span></>}
            </span>
            <button type="button" onClick={() => del.mutate(r.id)} className="bg-transparent border-0 cursor-pointer text-xs text-[color:var(--acf-ee6666,#ee6666)]">✕</button>
          </div>
        )
      })}
      <div className="flex flex-col gap-2 pt-2" style={{ borderTop: '1px solid var(--at-border)' }}>
        {target ? (
          <span className="text-sm">→ <strong>{target.name}</strong> <span style={muted}>({target.areaTitle})</span>
            <button type="button" onClick={() => setTarget(null)} className="ml-2 bg-transparent border-0 cursor-pointer text-xs" style={muted}>{t('orga.roles.change')}</button></span>
        ) : (
          <>
            <input value={q} onChange={e => setQ(e.target.value)} placeholder={t('orga.roles.relationSearch')} className={inputCls} style={inputStyle} />
            {hits.data && hits.data.filter(h => h.id !== characterId).length > 0 && (
              <div className="flex flex-col rounded max-h-[140px] overflow-y-auto" style={{ border: '1px solid var(--at-border)' }}>
                {hits.data.filter(h => h.id !== characterId).map(h => (
                  <button key={h.id} type="button" onClick={() => setTarget(h)} className="text-left px-2 py-1 text-sm bg-transparent border-0 cursor-pointer hover:bg-[var(--at-surface2)]" style={{ color: 'var(--at-text)' }}>
                    {h.name} <span style={muted}>· {h.areaTitle}{h.role ? ` · ${h.role}` : ''}</span>
                  </button>
                ))}
              </div>
            )}
          </>
        )}
        <div className="grid grid-cols-1 sm:grid-cols-[1fr_auto] gap-2">
          <input value={label} onChange={e => setLabel(e.target.value)} placeholder={t('orga.roles.labelPlaceholder')} className={inputCls} style={inputStyle} />
          <select value={kind} onChange={e => setKind(e.target.value as RelationKind)} className={inputCls} style={inputStyle}>
            {RELATION_KINDS.map(k => <option key={k} value={k}>{t(`orga.roles.kind_${k}`)}</option>)}
          </select>
        </div>
        <div className="flex items-center gap-3 justify-between flex-wrap">
          <label className="flex items-center gap-2 text-sm cursor-pointer"><input type="checkbox" checked={mutual} onChange={e => setMutual(e.target.checked)} /> {t('orga.roles.mutual')}</label>
          <button type="button" onClick={() => add.mutate()} disabled={!target || !label.trim() || add.isPending} className={primaryBtn} style={{ background: 'var(--at-accent)' }}>
            + {t('orga.roles.addRelation')}
          </button>
        </div>
        {error && <span className="text-sm text-[color:var(--acf-ff8888,#ff8888)]">{error}</span>}
      </div>
    </div>
  )
}
