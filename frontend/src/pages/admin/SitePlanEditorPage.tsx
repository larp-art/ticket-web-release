import { useCallback, useEffect, useMemo, useRef, useState } from 'react'
import { Link, useParams } from 'react-router-dom'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { useTranslation } from 'react-i18next'
import { uploadErrorText, uploadProblem } from '../../utils/uploadCheck'
import { apiClient } from '../../api/client'
import { PlanCanvas, type DrawForm, type PlanCanvasHandle, type Tool } from '../../components/sitePlan/PlanCanvas'
import { PlanImage } from '../../components/sitePlan/PlanImage'
import { PlanLayer } from '../../components/sitePlan/PlanLayer'
import { PlanSettingsPanel, ShapePanel } from '../../components/sitePlan/PlanPanels'
import { PlanTemplatesModal } from '../../components/sitePlan/PlanTemplatesModal'
import { activeBtn, errorText, Labeled, mutedText, panelBtn, panelInput, parseNumber, primaryBtn, Section, Toggle, warnText } from '../../components/sitePlan/planUi'
import { useSitePlan } from '../../components/sitePlan/useSitePlan'
import { useIsMobile } from '../../hooks/useIsMobile'
import type { CampGroup } from '../../types/campGroups'
import { downloadBlob, svgToPng } from '../../utils/sitePlan/exportPng'
import { dist, translateShape } from '../../utils/sitePlan/geometry'
import { naturalRatio, resizePlan, stretchOf, validPlanSize } from '../../utils/sitePlan/size'
import { AREA_KINDS, emptyPlan, MAX_SHAPES, type PlanShape, type Point, type ShapeKind, type SitePlanDoc } from '../../utils/sitePlan/types'
import i18n from 'i18next'
import { formatNumber } from '../../utils/format'

interface DistributionData {
  positions: { id: string; name: string; backgroundImageUrl?: string | null }[]
  campGroups: CampGroup[]
}

const newId = () => {
  if (typeof crypto.randomUUID === 'function') return crypto.randomUUID()
  // Ohne HTTPS gibt es randomUUID nicht
  const b = crypto.getRandomValues(new Uint8Array(16))
  b[6] = (b[6] & 0x0f) | 0x40
  b[8] = (b[8] & 0x3f) | 0x80
  const h = [...b].map(x => x.toString(16).padStart(2, '0')).join('')
  return `${h.slice(0, 8)}-${h.slice(8, 12)}-${h.slice(12, 16)}-${h.slice(16, 20)}-${h.slice(20)}`
}

const FORMS: DrawForm[] = ['rect', 'ellipse', 'poly', 'free']
const FORM_KEYS: Record<string, DrawForm> = { r: 'rect', e: 'ellipse', l: 'poly', f: 'free' }

function imageSize(url: string): Promise<{ width: number; height: number }> {
  return new Promise((resolve, reject) => {
    const img = new Image()
    img.onload = () => resolve({ width: img.naturalWidth, height: img.naturalHeight })
    img.onerror = () => reject(new Error(i18n.t('admin.sitePlan.imageNotLoaded')))
    img.src = url
  })
}

/** Zeichner für Zeltplätze, Hütten, Zimmer und Wege auf einem Areal der Spielerverteilung, maßstabgetreu. */
export default function SitePlanEditorPage() {
  const { slug = '', positionId = '' } = useParams<{ slug: string; positionId: string }>()
  // Anderes Areal = neuer Editor (Verlauf und Speichern gehören zu genau einem Plan)
  return <Editor key={`${slug}/${positionId}`} slug={slug} positionId={positionId} />
}

function Editor({ slug, positionId }: { slug: string; positionId: string }) {
  const { t } = useTranslation()
  const qc = useQueryClient()
  const isMobile = useIsMobile()
  const plan = useSitePlan(slug, positionId)
  const { doc, commit, load, start, save, undo, redo } = plan
  const canvas = useRef<PlanCanvasHandle>(null)
  const fileRef = useRef<HTMLInputElement>(null)
  const exportRef = useRef<SVGSVGElement>(null)

  const [loaded, setLoaded] = useState<'loading' | 'ready' | 'error'>('loading')
  const [tool, setTool] = useState<Tool>('select')
  const [kind, setKind] = useState<ShapeKind>('pitch')
  const [form, setForm] = useState<DrawForm>('rect')
  const [snap, setSnap] = useState(true)
  const [keepTool, setKeepTool] = useState(false)
  const [selectedId, setSelectedId] = useState<string | null>(null)
  const [line, setLine] = useState<[Point, Point] | null>(null)
  const [showTemplates, setShowTemplates] = useState(false)
  const [exporting, setExporting] = useState(false)
  const [notice, setNotice] = useState<string | null>(null)

  const { data, isError } = useQuery<DistributionData>({
    queryKey: ['distribution', slug],
    queryFn: () => apiClient.get<DistributionData>(`/events/${slug}/distribution`).then(r => r.data),
  })
  const position = data?.positions.find(p => p.id === positionId)
  const imageUrl = position?.backgroundImageUrl ?? null
  const camps = useMemo(() => new Map((data?.campGroups ?? []).map(c => [c.id, c])), [data?.campGroups])

  const reload = useCallback(async () => {
    try { await load(); setSelectedId(null); setLoaded('ready') }
    catch { setLoaded('error') }
  }, [load])
  useEffect(() => { void reload() }, [reload])

  // Bild vorhanden, aber noch kein Plan: Zeichenfläche in Bildgröße, zuerst den Maßstab festlegen
  useEffect(() => {
    if (loaded !== 'ready' || doc || !imageUrl) return
    let active = true
    imageSize(imageUrl)
      .then(size => { if (active) { start(emptyPlan(size.width, size.height, null), true); setTool('scale') } })
      .catch(() => { if (active) setNotice(t('admin.sitePlan.imageFailed')) })
    return () => { active = false }
  }, [loaded, doc, imageUrl, start, t])

  const upm = doc?.unitsPerMeter ?? null
  const selected = doc?.shapes.find(s => s.id === selectedId) ?? null
  const selectTool = useCallback((next: Tool) => {
    setLine(null)
    setNotice(null)
    if (next !== 'select') setSelectedId(null)
    setTool(next)
  }, [])

  // Ohne Maßstab ließe sich nicht maßstabgetreu zeichnen
  const draw = useCallback((nextKind: ShapeKind, nextForm: DrawForm) => {
    if (!upm) return
    setKind(nextKind)
    setForm(nextForm)
    selectTool('draw')
  }, [upm, selectTool])

  // Farbwähler und Schieberegler melden viele Zwischenwerte: kurz aufeinanderfolgende Änderungen am selben Feld sind ein Schritt
  const merge = useRef<{ key: string; time: number } | null>(null)
  const update = useCallback((change: (d: SitePlanDoc) => SitePlanDoc, mergeKey?: string) => {
    const now = Date.now()
    if (mergeKey && merge.current?.key === mergeKey && now - merge.current.time < 800) plan.replace(change)
    else commit(change)
    merge.current = mergeKey ? { key: mergeKey, time: now } : null
  }, [commit, plan.replace])

  const changeShape = useCallback((s: PlanShape) => {
    const before = doc?.shapes.find(x => x.id === s.id)
    update(d => ({ ...d, shapes: d.shapes.map(x => x.id === s.id ? s : x) }), before && before.color !== s.color ? `color-${s.id}` : undefined)
  }, [doc, update])

  const addShape = useCallback((s: PlanShape) => {
    if ((doc?.shapes.length ?? 0) >= MAX_SHAPES) { setNotice(t('admin.sitePlan.tooMany', { count: MAX_SHAPES })); return }
    update(d => ({ ...d, shapes: [...d.shapes, s] }))
    setSelectedId(s.id)
  }, [doc, update, t])

  /** "Zeltplatz 3": kleinste freie Nummer */
  const nextName = useCallback((k: ShapeKind) => {
    const base = t(`admin.sitePlan.kind1.${k}`)
    const used = new Set(doc?.shapes.map(s => s.name))
    let n = 1
    while (used.has(`${base} ${n}`)) n++
    return `${base} ${n}`
  }, [doc, t])

  const onDrawn = useCallback((points: Point[], curved: boolean) => {
    if (!doc) return
    addShape({
      id: newId(), kind, name: nextName(kind), points, curved, angle: 0,
      ...(kind === 'way' ? { width: doc.wayWidth } : {}),
      assignable: kind === 'pitch' || kind === 'hut' || kind === 'room',
      distances: kind === 'pitch' || kind === 'hut',
    })
    if (!keepTool) setTool('select')
  }, [doc, kind, nextName, addShape, keepTool])

  const removeSelected = useCallback(() => {
    if (!selectedId) return
    update(d => ({ ...d, shapes: d.shapes.filter(s => s.id !== selectedId) }))
    setSelectedId(null)
  }, [selectedId, update])

  const duplicateSelected = useCallback(() => {
    if (!selected) return
    // Etwas versetzt: 1 m bzw. 1 % der Planbreite
    const off = upm ?? (doc?.width ?? 1000) / 100
    addShape({ ...translateShape(selected, off, off), id: newId(), name: nextName(selected.kind) })
  }, [selected, upm, doc?.width, addShape, nextName])

  // ── Tastatur ───────────────────────────────────────────────────────────

  useEffect(() => {
    if (showTemplates) return
    const onKey = (e: KeyboardEvent) => {
      if (e.target instanceof HTMLElement && e.target.closest('input, select, textarea')) return
      const key = e.key.toLowerCase(), ctrl = e.ctrlKey || e.metaKey
      const done = () => e.preventDefault()
      if (ctrl && key === 'z') { done(); if (!canvas.current?.undoDraftPoint()) { if (e.shiftKey) redo(); else undo() } return }
      if (ctrl && key === 'y') { done(); redo(); return }
      if (ctrl && key === 'd') { done(); duplicateSelected(); return }
      if (ctrl || e.altKey) return
      if (key === 'escape') { if (!canvas.current?.cancelDraft()) { if (tool !== 'select') selectTool('select'); else setSelectedId(null) } return }
      // Enter auf einem Knopf bedient den Knopf
      if (key === 'enter') { if (!(e.target instanceof HTMLButtonElement) && canvas.current?.finishDraft()) done(); return }
      if (key === 'backspace' && canvas.current?.undoDraftPoint()) { done(); return }
      if (key === 'delete' || key === 'backspace') { removeSelected(); return }
      if (key === 'v') selectTool('select')
      else if (key === 'm' && upm) selectTool('measure')
      else if (key === 'w') draw('way', form === 'free' ? 'free' : 'poly')
      else if (FORM_KEYS[key]) draw(kind, FORM_KEYS[key])
      else if (key === '+' || key === '=') canvas.current?.zoomBy(1.25)
      else if (key === '-') canvas.current?.zoomBy(0.8)
      else if (key.startsWith('arrow') && selected && upm) {
        done()
        const step = (e.shiftKey ? 1 : 0.1) * upm
        const [dx, dy] = key === 'arrowleft' ? [-step, 0] : key === 'arrowright' ? [step, 0] : key === 'arrowup' ? [0, -step] : [0, step]
        update(d => ({ ...d, shapes: d.shapes.map(s => s.id === selected.id ? translateShape(s, dx, dy) : s) }), `move-${selected.id}`)
      }
    }
    window.addEventListener('keydown', onKey)
    return () => window.removeEventListener('keydown', onKey)
  }, [showTemplates, undo, redo, duplicateSelected, removeSelected, selectTool, draw, update, selected, upm, tool, kind, form])

  // ── Bild ───────────────────────────────────────────────────────────────

  const imageMut = useMutation({
    mutationFn: async (file: File | null) => {
      const url = `/events/${slug}/distribution/positions/${positionId}/background`
      if (!file) { await apiClient.delete(url); return null }
      const fd = new FormData()
      fd.append('file', file)
      return (await apiClient.post<{ url: string }>(url, fd, { headers: { 'Content-Type': 'multipart/form-data' } })).data.url
    },
    onMutate: () => setNotice(null),
    onSuccess: async url => {
      // Leerer Plan übernimmt die Größe des neuen Bilds. Sind schon Formen da, bleibt die Zeichenfläche, das Bild wird eingepasst.
      if (url && doc && doc.shapes.length === 0) {
        const size = await imageSize(url)
        update(d => ({ ...d, width: size.width, height: size.height, unitsPerMeter: null, imageStretch: 1 }))
        selectTool('scale')
      } else if (url && doc) {
        setNotice(t('admin.sitePlan.imageReplaced'))
      }
      // Die Streckung gehörte zum bisherigen Bild, ein neues wird unverzerrt eingepasst
      if (doc) update(d => stretchOf(d) === 1 ? d : { ...d, imageStretch: 1 })
      await qc.invalidateQueries({ queryKey: ['distribution', slug] })
    },
    onError: err => setNotice(uploadErrorText(err, t, t('admin.sitePlan.imageFailed'))),
  })

  // ── PNG ────────────────────────────────────────────────────────────────

  useEffect(() => {
    if (!exporting || !doc || !exportRef.current) return
    svgToPng(exportRef.current, EXPORT_WIDTH(doc))
      .then(blob => downloadBlob(blob, `${(position?.name ?? 'Plan').replace(/[\\/:*?"<>|]/g, '_')}.png`))
      .catch(() => setNotice(t('admin.sitePlan.exportFailed')))
      .finally(() => setExporting(false))
  }, [exporting, doc, position?.name, t])

  // ── Anzeige ────────────────────────────────────────────────────────────

  if (isError || loaded === 'error' || (data && !position)) {
    return (
      <div style={{ padding: 40, display: 'flex', flexDirection: 'column', alignItems: 'flex-start', gap: 12 }}>
        <p style={errorText}>{t('admin.sitePlan.notFound')}</p>
        <Link to={`/admin/distribution/${slug}`} style={{ ...panelBtn, textDecoration: 'none' }}>← {t('admin.sitePlan.back')}</Link>
      </div>
    )
  }
  if (loaded === 'loading' || !data || !position) return <div style={{ padding: 40, color: 'var(--acf-888888,#888888)' }}>{t('admin.common.loading')}</div>

  const saveLabel = t(`admin.sitePlan.saveState.${plan.saveState}`)
  const fileInput = (
    <input ref={fileRef} type="file" accept="image/*" style={{ display: 'none' }} data-testid="editor-image"
      onChange={e => {
        const file = e.target.files?.[0]
        if (file) uploadProblem(file, t).then(problem => problem ? setNotice(problem) : imageMut.mutate(file))
        e.target.value = ''
      }} />
  )

  return (
    <div style={isMobile
      ? { display: 'flex', flexDirection: 'column' }
      : { height: 'calc(100vh - 56px)', display: 'flex', flexDirection: 'column', overflow: 'hidden' }}>
      {fileInput}

      <div style={{ padding: '10px 16px', background: 'var(--ac-111111,#111111)', borderBottom: '1px solid var(--ac-222222,#222222)', display: 'flex', alignItems: 'center', gap: 8, flexWrap: 'wrap', flexShrink: 0 }}>
        <Link to={`/admin/distribution/${slug}?view=map&area=${positionId}`} style={{ ...panelBtn, textDecoration: 'none' }}>← {t('admin.sitePlan.back')}</Link>
        <span style={{ fontSize: 15, fontWeight: 600, color: 'var(--acf-dddddd,#dddddd)' }}>{t('admin.sitePlan.title', { name: position.name })}</span>
        {doc && (
          <span role="status" data-save-state={plan.saveState} className={plan.saveState === 'saved' && plan.savedSinceLoad ? 'plan-saved' : undefined}
            style={{ fontSize: 12, color: plan.saveState === 'error' || plan.saveState === 'conflict' ? 'var(--acf-ff8888,#ff8888)' : 'var(--acf-888888,#888888)' }}>
            {saveLabel}
          </span>
        )}
        <div style={{ marginLeft: 'auto', display: 'flex', gap: 6, flexWrap: 'wrap' }}>
          {doc && (
            <>
              <button onClick={undo} disabled={!plan.canUndo} style={{ ...panelBtn, opacity: plan.canUndo ? 1 : 0.4 }} title={t('common.shortcuts.undo')}>↩ {t('admin.sitePlan.undo')}</button>
              <button onClick={redo} disabled={!plan.canRedo} style={{ ...panelBtn, opacity: plan.canRedo ? 1 : 0.4 }} title={t('common.shortcuts.redo')}>↪ {t('admin.sitePlan.redo')}</button>
              <button onClick={() => canvas.current?.zoomBy(0.8)} style={panelBtn} aria-label={t('admin.sitePlan.zoomOut')} title={t('admin.sitePlan.zoomOut')}>−</button>
              <button onClick={() => canvas.current?.zoomBy(1.25)} style={panelBtn} aria-label={t('admin.sitePlan.zoomIn')} title={t('admin.sitePlan.zoomIn')}>+</button>
              <button onClick={() => canvas.current?.fit()} style={panelBtn}>{t('admin.sitePlan.fit')}</button>
              <button onClick={() => setExporting(true)} disabled={exporting} style={panelBtn}>{t('admin.sitePlan.png')}</button>
            </>
          )}
          <button onClick={() => setShowTemplates(true)} style={panelBtn}>{t('admin.sitePlan.templates')}</button>
        </div>
      </div>

      {plan.saveState === 'conflict' && (
        <Banner>
          <span style={{ flex: 1 }}>{t('admin.sitePlan.conflict')}</span>
          <button onClick={() => void reload()} style={panelBtn}>{t('admin.sitePlan.loadTheirs')}</button>
          <button onClick={() => { if (confirm(t('admin.sitePlan.overwriteConfirm'))) void save(true) }} style={panelBtn}>{t('admin.sitePlan.overwrite')}</button>
        </Banner>
      )}
      {plan.saveState === 'error' && (
        <Banner>
          <span style={{ flex: 1 }}>{plan.saveError ?? t('admin.sitePlan.saveFailed')}</span>
          <button onClick={() => void save()} style={panelBtn}>{t('admin.sitePlan.retry')}</button>
        </Banner>
      )}
      {notice && (
        <Banner>
          <span role="status" style={{ flex: 1 }}>{notice}</span>
          <button onClick={() => setNotice(null)} aria-label={t('admin.sitePlan.close')} style={panelBtn}>×</button>
        </Banner>
      )}

      {!doc ? (
        imageUrl
          ? <p style={{ ...mutedText, padding: 40 }}>{t('admin.common.loading')}</p>
          : <StartPanel busy={imageMut.isPending} onUpload={() => fileRef.current?.click()} onTemplates={() => setShowTemplates(true)}
              onBlank={(w, h) => { const units = 2000 / Math.max(w, h); start(emptyPlan(w * units, h * units, units)) }} />
      ) : (
        <div style={isMobile ? { display: 'flex', flexDirection: 'column' } : { flex: 1, display: 'flex', minHeight: 0 }}>
          {/* Werkzeuge */}
          <div style={{ width: isMobile ? '100%' : 210, flexShrink: 0, overflowY: isMobile ? undefined : 'auto', background: 'var(--ac-111111,#111111)', borderRight: '1px solid var(--ac-222222,#222222)' }}>
            <Section title={t('admin.sitePlan.tools')}>
              <ToolButton active={tool === 'select'} onClick={() => selectTool('select')} label={t('admin.sitePlan.select')} hotkey="V" />
              <ToolButton active={tool === 'measure'} onClick={() => selectTool('measure')} label={t('admin.sitePlan.measure')} hotkey="M" disabled={!upm} />
              <ToolButton active={tool === 'scale'} onClick={() => selectTool('scale')} label={t('admin.sitePlan.scale')} />
            </Section>
            <Section title={t('admin.sitePlan.draw')}>
              {!upm && <p style={warnText}>{t('admin.sitePlan.scaleFirst')}</p>}
              {AREA_KINDS.map(k => (
                <ToolButton key={k} active={tool === 'draw' && kind === k} onClick={() => draw(k, form)} label={t(`admin.sitePlan.kind1.${k}`)} disabled={!upm} />
              ))}
              <ToolButton active={tool === 'draw' && kind === 'way'} onClick={() => draw('way', form === 'free' ? 'free' : 'poly')}
                label={t('admin.sitePlan.kind1.way')} hotkey="W" disabled={!upm} />
            </Section>
            <Section title={t('admin.sitePlan.form')}>
              <div style={{ display: 'grid', gridTemplateColumns: '1fr 1fr', gap: 6 }}>
                {FORMS.filter(f => kind !== 'way' || f === 'poly' || f === 'free').map(f => (
                  <button key={f} data-form={f} aria-pressed={form === f} disabled={!upm} onClick={() => draw(kind, f)}
                    style={{ ...(tool === 'draw' && form === f ? activeBtn : panelBtn), opacity: upm ? 1 : 0.4 }}>
                    {kind === 'way' && f === 'poly' ? t('admin.sitePlan.forms.line') : t(`admin.sitePlan.forms.${f}`)}
                  </button>
                ))}
              </div>
              {tool === 'draw' && <p style={mutedText}>{t(`admin.sitePlan.formHint.${form}`)}</p>}
              <Toggle label={t('admin.sitePlan.snap')} checked={snap} onChange={setSnap} />
              <Toggle label={t('admin.sitePlan.keepTool')} checked={keepTool} onChange={setKeepTool} />
            </Section>
          </div>

          {/* Plan */}
          <div style={{ position: 'relative', flex: isMobile ? undefined : 1, height: isMobile ? '65vh' : undefined, minWidth: 0 }}>
            <PlanCanvas ref={canvas} doc={doc} imageUrl={imageUrl} camps={camps} tool={tool} kind={kind} form={form} snap={snap}
              selectedId={selectedId} onSelect={setSelectedId} onChange={changeShape} onDrawn={onDrawn} line={line} onLine={setLine} />
            {tool === 'scale' && (
              <ScaleBox key={line ? line.join() : `${doc.width}x${doc.height}/${upm}`} doc={doc} line={line}
                onSet={change => { update(change); selectTool('select') }}
                onCancel={upm ? () => selectTool('select') : undefined} />
            )}
          </div>

          {/* Eigenschaften */}
          <div style={{ width: isMobile ? '100%' : 290, flexShrink: 0, overflowY: isMobile ? undefined : 'auto', background: 'var(--ac-111111,#111111)', borderLeft: '1px solid var(--ac-222222,#222222)' }}>
            {selected
              ? <ShapePanel key={selected.id} doc={doc} shape={selected} camps={camps} onChange={changeShape} onDuplicate={duplicateSelected} onDelete={removeSelected} />
              : <PlanSettingsPanel doc={doc} hasImage={!!imageUrl} busy={imageMut.isPending}
                  onChange={next => update(() => next, next.imageOpacity !== doc.imageOpacity ? 'opacity' : undefined)}
                  onScale={() => selectTool('scale')} onUploadImage={() => fileRef.current?.click()} onRemoveImage={() => imageMut.mutate(null)} />}
          </div>
        </div>
      )}

      {/* Unsichtbare Fassung in Ausgabegröße für das PNG */}
      {exporting && doc && (
        <svg ref={exportRef} viewBox={`0 0 ${doc.width} ${doc.height}`} style={{ position: 'absolute', left: -99999, width: 100, height: 100 }} aria-hidden="true">
          <rect width={doc.width} height={doc.height} fill="#f4f1e8" />
          {imageUrl && <PlanImage doc={doc} href={imageUrl} />}
          <PlanLayer doc={doc} camps={camps} px={doc.width / EXPORT_WIDTH(doc) * 1.6} />
        </svg>
      )}

      {showTemplates && (
        <PlanTemplatesModal slug={slug} positionId={positionId} defaultName={position.name} hasPlan={!!doc} hasShapes={!!doc?.shapes.length}
          flush={async () => { await save(); return plan.isSaved() }} revision={plan.revision}
          onApplied={() => { setShowTemplates(false); setLine(null); setTool('select'); void qc.invalidateQueries({ queryKey: ['distribution', slug] }); void reload() }}
          onClose={() => setShowTemplates(false)} />
      )}
    </div>
  )
}

/** Breite des PNG: höchstens 3000 px an der längeren Seite */
const EXPORT_WIDTH = (doc: SitePlanDoc) => doc.width >= doc.height ? 3000 : 3000 * doc.width / doc.height

function Banner({ children }: { children: React.ReactNode }) {
  return (
    <div role="alert" style={{ display: 'flex', alignItems: 'center', gap: 8, flexWrap: 'wrap', padding: '8px 16px', background: 'var(--ac-1a1500,#1a1500)', borderBottom: '1px solid var(--ac-3a3000,#3a3000)', color: 'var(--acf-ffcc44,#ffcc44)', fontSize: 13, flexShrink: 0 }}>
      {children}
    </div>
  )
}

function ToolButton({ active, onClick, label, hotkey, disabled }: { active: boolean; onClick: () => void; label: string; hotkey?: string; disabled?: boolean }) {
  return (
    <button onClick={onClick} disabled={disabled} aria-pressed={active}
      style={{ ...(active ? activeBtn : panelBtn), display: 'flex', justifyContent: 'space-between', textAlign: 'left', opacity: disabled ? 0.4 : 1 }}>
      {label}
      {hotkey && <span aria-hidden="true" style={{ opacity: 0.5 }}>{hotkey}</span>}
    </button>
  )
}

/** Noch kein Plan und kein Bild: womit anfangen? */
function StartPanel({ busy, onUpload, onBlank, onTemplates }: { busy: boolean; onUpload: () => void; onBlank: (w: number, h: number) => void; onTemplates: () => void }) {
  const { t } = useTranslation()
  const [w, setW] = useState('100')
  const [h, setH] = useState('60')
  const width = parseNumber(w), height = parseNumber(h)
  // Verhältnis begrenzt, sonst wäre eine Seite der Zeichenfläche zu schmal zum Speichern
  const valid = width !== null && height !== null && width >= 1 && height >= 1 && width <= 5000 && height <= 5000 && Math.max(width, height) / Math.min(width, height) <= 30
  return (
    <div style={{ padding: 32, display: 'flex', gap: 20, flexWrap: 'wrap', justifyContent: 'center', overflowY: 'auto' }}>
      <div style={card}>
        <h2 style={cardTitle}>{t('admin.sitePlan.startImage')}</h2>
        <p style={mutedText}>{t('admin.sitePlan.startImageText')}</p>
        <p style={mutedText}>{t('admin.sitePlan.imageRights')}</p>
        <button onClick={onUpload} disabled={busy} style={primaryBtn}>{busy ? t('admin.common.loading') : t('admin.sitePlan.uploadImage')}</button>
      </div>
      <div style={card}>
        <h2 style={cardTitle}>{t('admin.sitePlan.startBlank')}</h2>
        <p style={mutedText}>{t('admin.sitePlan.startBlankText')}</p>
        <div style={{ display: 'flex', gap: 8 }}>
          <Labeled label={t('admin.sitePlan.blankWidth')}><input value={w} inputMode="decimal" onChange={e => setW(e.target.value)} style={panelInput} /></Labeled>
          <Labeled label={t('admin.sitePlan.blankHeight')}><input value={h} inputMode="decimal" onChange={e => setH(e.target.value)} style={panelInput} /></Labeled>
        </div>
        <button onClick={() => valid && onBlank(width, height)} disabled={!valid} style={{ ...primaryBtn, opacity: valid ? 1 : 0.5 }}>{t('admin.sitePlan.createBlank')}</button>
      </div>
      <div style={card}>
        <h2 style={cardTitle}>{t('admin.sitePlan.startTemplate')}</h2>
        <p style={mutedText}>{t('admin.sitePlan.startTemplateText')}</p>
        <button onClick={onTemplates} style={panelBtn}>{t('admin.sitePlan.chooseTemplate')}</button>
      </div>
    </div>
  )
}
const card: React.CSSProperties = { width: 300, display: 'flex', flexDirection: 'column', gap: 12, padding: 20, background: 'var(--ac-1a1a1a,#1a1a1a)', border: '1px solid var(--ac-333333,#333333)', borderRadius: 12, alignSelf: 'flex-start' }
const cardTitle: React.CSSProperties = { margin: 0, fontSize: 16, color: 'var(--acf-eeeeee,#eeeeee)' }

const meterText = (v: number) => formatNumber(v, { maximumFractionDigits: 2, useGrouping: false })

/**
 * Maßstab: Linie über eine bekannte Strecke ziehen (z. B. den Maßstabsbalken im Kartenausschnitt) und deren Länge eintragen, oder
 * Breite und Höhe des ganzen Plans. Gekoppelt ergibt sich die eine aus der anderen, sonst wird der Plan in der Höhe gestreckt.
 */
function ScaleBox({ doc, line, onSet, onCancel }: {
  doc: SitePlanDoc
  line: [Point, Point] | null
  onSet: (change: (d: SitePlanDoc) => SitePlanDoc) => void
  onCancel?: () => void
}) {
  const { t } = useTranslation()
  const [length, setLength] = useState('')
  const upm = doc.unitsPerMeter
  const ratio = naturalRatio(doc)
  const [coupled, setCoupled] = useState(stretchOf(doc) === 1)
  // Genaue Werte neben dem gerundeten Text: Wer nur ein Feld ändert, verschiebt das andere nicht durch Rundung
  const [size, setSize] = useState(() => {
    const width = upm ? doc.width / upm : null, height = upm ? doc.height / upm : null
    return { width, height, widthText: width ? meterText(width) : '', heightText: height ? meterText(height) : '', last: 'width' as 'width' | 'height' }
  })
  const positive = (v: number | null) => v !== null && v > 0 ? v : null

  const edit = (field: 'width' | 'height', text: string) => {
    const value = positive(parseNumber(text))
    const other = value === null ? null : field === 'width' ? value / ratio : value * ratio
    const otherText = other ? meterText(other) : ''
    setSize(prev => field === 'width'
      ? { ...prev, width: value, widthText: text, last: field, ...(coupled ? { height: other, heightText: otherText } : {}) }
      : { ...prev, height: value, heightText: text, last: field, ...(coupled ? { width: other, widthText: otherText } : {}) })
  }
  // Beim Koppeln gilt die zuletzt geänderte Seite, die andere folgt dem ursprünglichen Seitenverhältnis
  const couple = (on: boolean) => {
    setCoupled(on)
    if (!on) return
    setSize(prev => {
      if (prev.height !== null && (prev.last === 'height' || prev.width === null)) {
        const width = prev.height * ratio
        return { ...prev, width, widthText: meterText(width) }
      }
      if (prev.width === null) return prev
      const height = prev.width / ratio
      return { ...prev, height, heightText: meterText(height) }
    })
  }

  const meters = positive(parseNumber(length))
  const lineScale = line && meters ? dist(line[0], line[1]) / meters : null
  const { width, height } = size
  const complete = width !== null && height !== null
  // Grenzen wie auf dem Server
  const valid = line
    ? lineScale !== null && lineScale >= 0.001 && lineScale <= 100_000
    : complete && validPlanSize(doc, width, height)
  const submit = () => {
    if (!valid) return
    if (line) onSet(d => ({ ...d, unitsPerMeter: lineScale }))
    else if (complete) onSet(d => resizePlan(d, width, height))
  }
  return (
    <form data-testid="scale-box" onSubmit={e => { e.preventDefault(); submit() }}
      style={{ position: 'absolute', top: 12, left: '50%', transform: 'translateX(-50%)', width: 'min(420px, calc(100% - 24px))', boxSizing: 'border-box', display: 'flex', flexDirection: 'column', gap: 8, padding: 14, background: 'var(--ac-1a1a1a,#1a1a1a)', border: '1px solid var(--ac-4d7cff,#4d7cff)', borderRadius: 10, boxShadow: '0 8px 24px rgba(0,0,0,0.5)' }}>
      <strong style={{ fontSize: 14, color: 'var(--acf-eeeeee,#eeeeee)' }}>{t('admin.sitePlan.scaleTitle')}</strong>
      <p style={mutedText}>{line ? t('admin.sitePlan.scaleLineDone') : t('admin.sitePlan.scaleText')}</p>
      {line ? (
        <Labeled label={t('admin.sitePlan.lineLength')}>
          {/* Nach dem Ziehen der Linie gleich die Länge eintippen */}
          <input value={length} inputMode="decimal" autoFocus onChange={e => setLength(e.target.value)} style={panelInput} />
        </Labeled>
      ) : (
        <>
          <div style={{ display: 'flex', gap: 8 }}>
            <Labeled label={t('admin.sitePlan.planWidth')}>
              <input value={size.widthText} inputMode="decimal" onChange={e => edit('width', e.target.value)} style={panelInput} />
            </Labeled>
            <Labeled label={t('admin.sitePlan.planHeight')}>
              <input value={size.heightText} inputMode="decimal" onChange={e => edit('height', e.target.value)} style={panelInput} />
            </Labeled>
          </div>
          <Toggle label={t('admin.sitePlan.coupleSize')} checked={coupled} onChange={couple} />
          <p style={mutedText}>{t(coupled ? 'admin.sitePlan.coupledHint' : 'admin.sitePlan.uncoupledHint')}</p>
          {complete && !valid && <p role="alert" style={warnText}>{t('admin.sitePlan.sizeInvalid')}</p>}
        </>
      )}
      <div style={{ display: 'flex', gap: 8, justifyContent: 'flex-end' }}>
        {onCancel && <button type="button" onClick={onCancel} style={panelBtn}>{t('admin.sitePlan.cancel')}</button>}
        <button type="submit" disabled={!valid} style={{ ...primaryBtn, opacity: valid ? 1 : 0.5 }}>{t('admin.sitePlan.apply')}</button>
      </div>
      {upm && doc.shapes.length > 0 && <p style={warnText}>{t('admin.sitePlan.rescaleHint')}</p>}
    </form>
  )
}
