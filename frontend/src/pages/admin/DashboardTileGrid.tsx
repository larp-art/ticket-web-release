import { Fragment, useRef, useState, type CSSProperties, type KeyboardEvent, type PointerEvent, type ReactNode } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { useTranslation } from 'react-i18next'
import { apiClient } from '../../api/client'
import { useIsMobile } from '../../hooks/useIsMobile'
import MaterialIcon, { type MaterialIconName } from '../../components/MaterialIcon'
import { errorText } from '../../utils/errorText'
import {
  backgroundOf, cellAt, columnsOf, compactRows, MAX_ROWS, mergeHidden, moveTile, NARROW_COLUMNS, placeTiles, rowCount, stepFrom,
  textColorFor, WIDE_COLUMNS, type DashboardLayout, type GridView, type TilePos,
} from '../../utils/dashboardGrid'

// Kacheln des Dashboards im Raster wie auf einem Handy-Startbildschirm (siehe utils/dashboardGrid). Ein Admin ordnet sie über
// „Kacheln anordnen“: ziehen (Maus oder Finger), oder antippen und dann einen Platz antippen, oder mit den Pfeiltasten. Zwei
// Raster: breit (8 Spalten) und Handy (4 Spalten); solange das Handy-Raster nicht eigens angeordnet ist, folgt es der Reihenfolge
// des breiten. Dazu Hintergrundfarben je Kachel und für alle. Die Anordnung gilt für alle, die das Dashboard sehen; wer nicht
// alle Kacheln sieht, bekommt keine ganz leeren Zeilen.

export interface DashboardTile {
  key: string
  label: string
  title?: string
  icon: MaterialIconName
  /** Kachel als Link (außerhalb des Bearbeitens) */
  link: (props: { className: string; style: CSSProperties; title?: string; children: ReactNode }) => ReactNode
}

const GAP = 16
const ROW_HEIGHT: Record<GridView, number> = { wide: 110, narrow: 92 }
const ICON_SIZE = 34
const SWATCHES = ['#ffffff', '#f3efe6', '#e8eef7', '#1f2937', '#2563eb', '#0f766e', '#16a34a', '#d97706', '#dc2626', '#7c3aed']

const tileCls = 'flex flex-col items-center justify-center gap-2 rounded-2xl py-2 px-1 no-underline'
// Lange Wörter (z. B. „Ticketkontingent“) im schmalen Handy-Raster trennen statt über den Rand laufen lassen
const labelCls = 'w-full text-[0.76rem] text-center font-medium leading-tight [hyphens:auto] [overflow-wrap:anywhere]'
const btn = 'px-3 py-1.5 rounded text-sm cursor-pointer border border-at-border bg-at-surface text-at-text disabled:opacity-50'
const primary = 'px-3 py-1.5 rounded text-sm font-semibold cursor-pointer border-0 text-white disabled:opacity-50'

interface Drag { key: string; id: number; sx: number; sy: number; dx: number; dy: number; moved: boolean; target: TilePos | null }

const ARROWS: Record<string, 'left' | 'right' | 'up' | 'down'> = { ArrowLeft: 'left', ArrowRight: 'right', ArrowUp: 'up', ArrowDown: 'down' }
const samePos = (a: TilePos | null | undefined, b: TilePos | null | undefined) => !!a && !!b && a.x === b.x && a.y === b.y

export default function DashboardTileGrid({ tiles, canEdit }: { tiles: DashboardTile[]; canEdit: boolean }) {
  const { t } = useTranslation()
  const isMobile = useIsMobile()
  const qc = useQueryClient()
  const gridRef = useRef<HTMLDivElement>(null)
  const { data: saved } = useQuery({
    queryKey: ['dashboard-layout'],
    queryFn: () => apiClient.get<DashboardLayout>('/dashboard/layout').then(r => r.data),
    staleTime: 5 * 60_000,
    retry: false,
  })
  // draft != null: Bearbeiten (nur Admin); Änderungen gelten erst mit „Speichern“
  const [draft, setDraft] = useState<DashboardLayout | null>(null)
  const [editView, setEditView] = useState<GridView>('wide')
  const [selected, setSelected] = useState<string | null>(null)
  // Zustand des Ziehens auch in einer Ref: pointerup kann vor dem nächsten Rendern kommen
  const [drag, setDragState] = useState<Drag | null>(null)
  const dragRef = useRef<Drag | null>(null)
  const setDrag = (d: Drag | null) => { dragRef.current = d; setDragState(d) }
  const [error, setError] = useState<string | null>(null)

  const save = useMutation({
    mutationFn: (layout: DashboardLayout) => apiClient.put<DashboardLayout>('/admin/dashboard/layout', layout).then(r => r.data),
    onSuccess: data => {
      qc.setQueryData(['dashboard-layout'], data)
      setDraft(null)
      setSelected(null)
      setError(null)
    },
    onError: err => setError(errorText(err) ?? t('admin.dashboard.layout.saveError')),
  })

  const editing = draft !== null
  const layout = draft ?? saved ?? null
  const view: GridView = editing ? editView : isMobile ? 'narrow' : 'wide'
  const columns = columnsOf(view)
  const rowHeight = ROW_HEIGHT[view]
  const keys = tiles.map(tile => tile.key)
  const widePositions = placeTiles(keys, layout?.wide, WIDE_COLUMNS)
  const narrowPositions = placeTiles(keys, layout?.narrow, NARROW_COLUMNS, widePositions)
  const viewPositions = view === 'wide' ? widePositions : narrowPositions
  const positions = editing ? viewPositions : compactRows(viewPositions)
  // Beim Bearbeiten eine leere Zeile mehr, damit man eine Kachel nach unten ziehen kann
  const rows = editing ? Math.min(MAX_ROWS, Math.max(rowCount(positions) + 1, 2)) : rowCount(positions)

  if (tiles.length === 0) return null

  function startEditing() {
    setDraft({ wide: saved?.wide ?? null, narrow: saved?.narrow ?? null, tiles: saved?.tiles ?? null, background: saved?.background ?? null })
    setEditView(isMobile ? 'narrow' : 'wide')
    setSelected(null)
    setError(null)
  }

  function move(key: string, target: TilePos) {
    setDraft(d => d && { ...d, [view]: moveTile(viewPositions, key, target) })
    setSelected(key)
  }

  function setBackground(key: string | null, color: string | null) {
    setDraft(d => {
      if (!d) return d
      if (key === null) return { ...d, background: color }
      const next = { ...(d.tiles ?? {}) }
      if (color) next[key] = { background: color }
      else delete next[key]
      return { ...d, tiles: next }
    })
  }

  function submit() {
    if (!draft) return
    const tilesStyles = Object.fromEntries(Object.entries(draft.tiles ?? {}).filter(([, s]) => s?.background))
    save.mutate({
      wide: draft.wide ? mergeHidden(widePositions, saved?.wide) : null,
      narrow: draft.narrow ? mergeHidden(narrowPositions, saved?.narrow) : null,
      tiles: Object.keys(tilesStyles).length ? tilesStyles : null,
      background: draft.background ?? null,
    })
  }

  // ── Ziehen mit Maus oder Finger ────────────────────────────────────────────────────────────────────────────────────────────
  function onPointerDown(e: PointerEvent<HTMLDivElement>, key: string) {
    if (e.button !== 0) return
    e.currentTarget.setPointerCapture(e.pointerId)
    setDrag({ key, id: e.pointerId, sx: e.clientX, sy: e.clientY, dx: 0, dy: 0, moved: false, target: null })
  }
  function onPointerMove(e: PointerEvent<HTMLDivElement>) {
    const d = dragRef.current
    const rect = gridRef.current?.getBoundingClientRect()
    if (!d || d.id !== e.pointerId || !rect) return
    const dx = e.clientX - d.sx, dy = e.clientY - d.sy
    const moved = d.moved || Math.hypot(dx, dy) > 6
    setDrag({ ...d, dx, dy, moved, target: moved ? cellAt({ x: e.clientX, y: e.clientY }, rect, columns, rows, rowHeight, GAP) : null })
  }
  function onPointerUp(e: PointerEvent<HTMLDivElement>) {
    const d = dragRef.current
    setDrag(null)
    if (!d || d.id !== e.pointerId) return
    if (d.moved && d.target) move(d.key, d.target)
    else setSelected(s => (s === d.key ? null : d.key))
  }
  function onKeyDown(e: KeyboardEvent<HTMLDivElement>, key: string) {
    const direction = ARROWS[e.key]
    if (direction) {
      e.preventDefault()
      move(key, stepFrom(viewPositions[key], direction, columns, rows))
    } else if (e.key === 'Enter' || e.key === ' ') {
      e.preventDefault()
      setSelected(s => (s === key ? null : key))
    }
  }

  function tileStyle(key: string, p: TilePos): CSSProperties {
    const bg = backgroundOf(layout, key)
    return {
      gridColumnStart: p.x + 1,
      gridRowStart: p.y + 1,
      background: bg ?? 'var(--at-surface)',
      border: '1px solid var(--at-border)',
      color: bg ? textColorFor(bg) : 'var(--at-text)',
    }
  }

  const content = (tile: DashboardTile) => <>
    <MaterialIcon name={tile.icon} size={ICON_SIZE} />
    <span className={labelCls}>{tile.label}</span>
  </>

  const occupied = new Set(Object.values(positions).map(p => `${p.x},${p.y}`))
  const emptyCells: TilePos[] = []
  if (editing)
    for (let y = 0; y < rows; y++) for (let x = 0; x < columns; x++) if (!occupied.has(`${x},${y}`)) emptyCells.push({ x, y })

  const selectedTile = editing && selected ? tiles.find(tile => tile.key === selected) : undefined

  return (
    <div className="mb-6">
      {canEdit && !editing && (
        <div className="flex justify-end mb-2">
          <button type="button" className={btn} onClick={startEditing} data-dashboard-arrange>
            {t('admin.dashboard.layout.arrange')}
          </button>
        </div>
      )}

      {editing && (
        <div className="rounded-lg p-3 mb-3 flex flex-col gap-3 bg-at-surface border border-at-border" data-dashboard-editor>
          <div className="flex flex-wrap items-center gap-2">
            <div className="inline-flex rounded border border-at-border overflow-hidden" role="group" aria-label={t('admin.dashboard.layout.viewLabel')}>
              {(['wide', 'narrow'] as const).map(v => (
                <button key={v} type="button" aria-pressed={editView === v} onClick={() => { setEditView(v); setSelected(null) }}
                  className="px-3 py-1.5 text-sm cursor-pointer border-0"
                  style={editView === v ? { background: 'var(--at-accent)', color: '#fff' } : { background: 'transparent', color: 'var(--at-text)' }}>
                  {t(v === 'wide' ? 'admin.dashboard.layout.viewWide' : 'admin.dashboard.layout.viewNarrow')}
                </button>
              ))}
            </div>
            <button type="button" className={btn} onClick={() => setDraft(d => d && { ...d, [editView]: null })}
              disabled={!draft[editView]}>
              {t('admin.dashboard.layout.resetPositions')}
            </button>
            <span className="flex-1" />
            <button type="button" className={btn} onClick={() => { setDraft(null); setSelected(null); setError(null) }} disabled={save.isPending}>
              {t('admin.dashboard.layout.cancel')}
            </button>
            <button type="button" className={primary} style={{ background: 'var(--at-accent)' }} onClick={submit} disabled={save.isPending}>
              {save.isPending ? t('admin.dashboard.layout.saving') : t('admin.dashboard.layout.save')}
            </button>
          </div>
          <p className="text-[0.8rem] text-at-muted m-0">
            {t(editView === 'narrow' && !draft.narrow ? 'admin.dashboard.layout.hintNarrowDerived' : 'admin.dashboard.layout.hint')}
          </p>
          {error && <p className="text-sm m-0" style={{ color: 'var(--ac-fg-danger)' }} role="alert">{error}</p>}
        </div>
      )}

      <div className={editing && view === 'narrow' && !isMobile ? 'max-w-[420px] mx-auto' : undefined}>
        <div ref={gridRef} className="grid" data-dashboard-grid={view}
          style={{ gap: GAP, gridTemplateColumns: `repeat(${columns}, minmax(0, 1fr))`, gridAutoRows: `${rowHeight}px`,
            gridTemplateRows: `repeat(${rows}, ${rowHeight}px)` }}>
          {emptyCells.map(c => {
            const target = drag?.moved && samePos(drag.target, c)
            return (
              <button key={`${c.x},${c.y}`} type="button" disabled={!selected}
                aria-label={t('admin.dashboard.layout.emptyCell', { column: c.x + 1, row: c.y + 1 })}
                onClick={() => selected && move(selected, c)}
                className="rounded-2xl border border-dashed cursor-pointer disabled:cursor-default"
                style={{ gridColumnStart: c.x + 1, gridRowStart: c.y + 1, borderColor: 'var(--at-border)',
                  background: target ? 'color-mix(in srgb, var(--at-accent) 18%, transparent)' : 'transparent' }} />
            )
          })}

          {tiles.map(tile => {
            const p = positions[tile.key]
            if (!p) return null
            const style = tileStyle(tile.key, p)
            if (!editing) return <Fragment key={tile.key}>{tile.link({ className: tileCls, style, title: tile.title, children: content(tile) })}</Fragment>
            const dragging = drag?.key === tile.key && drag.moved
            const dropOnMe = !!drag?.moved && drag.key !== tile.key && samePos(drag.target, p)
            return (
              <div key={tile.key} role="button" tabIndex={0} aria-pressed={selected === tile.key}
                aria-label={t('admin.dashboard.layout.tileLabel', { name: tile.label, column: p.x + 1, row: p.y + 1 })}
                data-dashboard-tile={tile.key}
                onPointerDown={e => onPointerDown(e, tile.key)} onPointerMove={onPointerMove} onPointerUp={onPointerUp}
                onPointerCancel={() => setDrag(null)} onKeyDown={e => onKeyDown(e, tile.key)}
                className={`${tileCls} select-none`}
                style={{
                  ...style,
                  cursor: dragging ? 'grabbing' : 'grab',
                  touchAction: 'none',
                  outline: selected === tile.key || dropOnMe ? '3px solid var(--at-accent)' : undefined,
                  outlineOffset: 2,
                  transform: dragging ? `translate(${drag.dx}px, ${drag.dy}px) scale(1.06)` : undefined,
                  zIndex: dragging ? 10 : undefined,
                  boxShadow: dragging ? '0 10px 24px rgba(0,0,0,.25)' : undefined,
                  transition: dragging ? 'none' : 'transform .15s',
                }}>
                {content(tile)}
              </div>
            )
          })}
        </div>
      </div>

      {editing && (
        <div className="rounded-lg p-3 mt-3 grid gap-3 sm:grid-cols-2 bg-at-surface border border-at-border" data-dashboard-colors>
          <ColorPicker
            label={selectedTile ? t('admin.dashboard.layout.backgroundOf', { name: selectedTile.label }) : t('admin.dashboard.layout.backgroundOfNone')}
            value={selectedTile ? draft.tiles?.[selectedTile.key]?.background ?? null : null}
            disabled={!selectedTile}
            onChange={c => selectedTile && setBackground(selectedTile.key, c)} />
          <ColorPicker label={t('admin.dashboard.layout.backgroundAll')} value={draft.background ?? null}
            onChange={c => setBackground(null, c)} />
        </div>
      )}
    </div>
  )
}

function ColorPicker({ label, value, disabled, onChange }: {
  label: string; value: string | null; disabled?: boolean; onChange: (color: string | null) => void
}) {
  const { t } = useTranslation()
  return (
    <fieldset className="m-0 p-0 border-0 min-w-0" disabled={disabled}>
      <legend className="text-sm font-semibold text-at-text mb-2">{label}</legend>
      <div className="flex flex-wrap items-center gap-1.5">
        <button type="button" onClick={() => onChange(null)} aria-pressed={value === null}
          className="px-2 h-7 rounded text-[0.75rem] cursor-pointer border text-at-text bg-at-surface disabled:opacity-50"
          style={{ borderColor: value === null ? 'var(--at-accent)' : 'var(--at-border)' }}>
          {t('admin.dashboard.layout.standard')}
        </button>
        {SWATCHES.map(c => (
          <button key={c} type="button" onClick={() => onChange(c)} aria-pressed={value === c} title={c} aria-label={c}
            className="w-7 h-7 rounded cursor-pointer disabled:opacity-50 disabled:cursor-default"
            style={{ background: c, border: value === c ? '3px solid var(--at-accent)' : '1px solid var(--at-border)' }} />
        ))}
        <label className="inline-flex items-center gap-1 text-[0.75rem] text-at-muted cursor-pointer">
          <input type="color" value={value ?? '#ffffff'} onChange={e => onChange(e.target.value)}
            className="w-8 h-7 p-0 border border-at-border rounded cursor-pointer bg-transparent" />
          {t('admin.dashboard.layout.customColor')}
        </label>
      </div>
    </fieldset>
  )
}
