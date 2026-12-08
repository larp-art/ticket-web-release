import { useMemo } from 'react'
import { useTranslation } from 'react-i18next'
import type { CampGroup } from '../../types/campGroups'
import { computeGaps } from '../../utils/sitePlan/distances'
import { areaM2, flatten, lengthM, localFrame, resizeShape, rotateShape, selfIntersects } from '../../utils/sitePlan/geometry'
import { AREA_KINDS, type AreaKind, type PlanShape, type SitePlanDoc } from '../../utils/sitePlan/types'
import { CampBadge } from '../CampBadge'
import { shapeColor, usePlanFormat } from './PlanLayer'
import { activeBtn, Labeled, mutedText, NumberField, panelBtn, panelInput, Section, TextField, Toggle, warnText } from './planUi'

/** Eigenschaften der ausgewählten Form */
export function ShapePanel({ doc, shape, camps, onChange, onDuplicate, onDelete }: {
  doc: SitePlanDoc
  shape: PlanShape
  camps: Map<string, CampGroup>
  onChange: (s: PlanShape) => void
  onDuplicate: () => void
  onDelete: () => void
}) {
  const { t } = useTranslation()
  const format = usePlanFormat()
  const upm = doc.unitsPerMeter
  const way = shape.kind === 'way'
  const frame = localFrame(shape)
  const area = areaM2(shape, upm), length = lengthM(shape, upm)
  const gaps = useMemo(() => computeGaps(doc).filter(g => g.a === shape.id || g.b === shape.id).sort((a, b) => a.meters - b.meters), [doc, shape.id])
  const nameOf = (id: string) => doc.shapes.find(s => s.id === id)?.name || t('admin.sitePlan.unnamed')
  const crossed = !way && selfIntersects(flatten(shape))

  return (
    <div data-testid="shape-panel">
      <Section title={way ? t('admin.sitePlan.way') : t('admin.sitePlan.shape')}>
        <Labeled label={t('admin.sitePlan.name')}>
          <TextField value={shape.name} maxLength={120} ariaLabel={t('admin.sitePlan.name')} onCommit={name => onChange({ ...shape, name })} />
        </Labeled>
        {!way && (
          <Labeled label={t('admin.sitePlan.kind')}>
            <select value={shape.kind} onChange={e => onChange({ ...shape, kind: e.target.value as AreaKind })} style={panelInput}>
              {AREA_KINDS.map(k => <option key={k} value={k}>{t(`admin.sitePlan.kind1.${k}`)}</option>)}
            </select>
          </Labeled>
        )}
        <div style={{ display: 'flex', gap: 6 }}>
          <button onClick={onDuplicate} style={{ ...panelBtn, flex: 1 }} title={t('common.shortcuts.duplicate')}>{t('admin.sitePlan.duplicate')}</button>
          <button onClick={onDelete} style={{ ...panelBtn, flex: 1, color: 'var(--acf-ff6666,#ff6666)' }} title={t('admin.sitePlan.deleteKey')}>{t('admin.sitePlan.delete')}</button>
        </div>
      </Section>

      <Section title={t('admin.sitePlan.measures')}>
        {area !== null && length !== null && (
          <div data-testid="shape-area" style={{ fontSize: 22, fontWeight: 700, color: 'var(--acf-eeeeee,#eeeeee)' }}>{format.area(area)}</div>
        )}
        {length !== null && <p style={mutedText}>{way ? t('admin.sitePlan.lengthValue', { value: format.length(length) }) : t('admin.sitePlan.perimeterValue', { value: format.length(length) })}</p>}
        {crossed && <p role="alert" style={warnText}>{t('admin.sitePlan.selfIntersects')}</p>}
        {upm && way && (
          <Labeled label={t('admin.sitePlan.wayWidth')}>
            <NumberField value={shape.width} min={0.1} max={100} ariaLabel={t('admin.sitePlan.wayWidth')} onCommit={v => onChange({ ...shape, width: v })} />
          </Labeled>
        )}
        {upm && !way && (
          <div style={{ display: 'flex', gap: 8 }}>
            <Labeled label={t('admin.sitePlan.sizeLength')}>
              <NumberField value={frame.w / upm} min={0.1} max={10000} ariaLabel={t('admin.sitePlan.sizeLength')} onCommit={v => v && onChange(resizeShape(shape, v * upm, frame.h))} />
            </Labeled>
            <Labeled label={t('admin.sitePlan.sizeWidth')}>
              <NumberField value={frame.h / upm} min={0.1} max={10000} ariaLabel={t('admin.sitePlan.sizeWidth')} onCommit={v => v && onChange(resizeShape(shape, frame.w, v * upm))} />
            </Labeled>
            <Labeled label={t('admin.sitePlan.angle')}>
              <NumberField value={shape.angle} min={-360} max={360} digits={1} ariaLabel={t('admin.sitePlan.angle')} onCommit={v => v !== null && onChange(rotateShape(shape, v - shape.angle))} />
            </Labeled>
          </div>
        )}
        <div role="group" aria-label={t('admin.sitePlan.outline')} style={{ display: 'flex', gap: 6 }}>
          <button aria-pressed={!shape.curved} onClick={() => onChange({ ...shape, curved: false })} style={{ ...(shape.curved ? panelBtn : activeBtn), flex: 1 }}>{t('admin.sitePlan.straight')}</button>
          <button aria-pressed={shape.curved} onClick={() => onChange({ ...shape, curved: true })} style={{ ...(shape.curved ? activeBtn : panelBtn), flex: 1 }}>{t('admin.sitePlan.curved')}</button>
        </div>
        <p style={mutedText}>{t('admin.sitePlan.pointsHint', { count: shape.points.length })}</p>
      </Section>

      {!way && (
        <Section title={t('admin.sitePlan.people')}>
          <Toggle label={t('admin.sitePlan.assignable')} checked={shape.assignable} onChange={assignable => onChange({ ...shape, assignable })} />
          {shape.assignable && (
            <Labeled label={t('admin.sitePlan.capacity')}>
              <NumberField value={shape.capacity} min={1} max={10000} digits={0} optional placeholder={t('admin.sitePlan.unlimited')}
                ariaLabel={t('admin.sitePlan.capacity')} onCommit={capacity => onChange({ ...shape, capacity })} />
            </Labeled>
          )}
          {camps.size > 0 && (
            <Labeled label={t('admin.campGroups.one')}>
              <span style={{ display: 'flex', gap: 8, alignItems: 'center' }}>
                {shape.campGroupId && camps.has(shape.campGroupId) && <CampBadge camp={camps.get(shape.campGroupId)!} size={26} />}
                <select value={shape.campGroupId ?? ''} aria-label={t('admin.campGroups.one')} style={panelInput}
                  onChange={e => onChange({ ...shape, campGroupId: e.target.value || null })}>
                  <option value="">{t('admin.campGroups.without')}</option>
                  {[...camps.values()].map(c => <option key={c.id} value={c.id}>{c.name}</option>)}
                </select>
              </span>
            </Labeled>
          )}
        </Section>
      )}

      <Section title={t('admin.sitePlan.color')}>
        {shape.campGroupId && camps.has(shape.campGroupId)
          ? <p style={mutedText}>{t('admin.sitePlan.campColor')}</p>
          : (
            <div style={{ display: 'flex', gap: 8, alignItems: 'center' }}>
              <input type="color" value={shapeColor(shape, camps)} aria-label={t('admin.sitePlan.color')}
                // Der Farbwähler meldet jede Bewegung; gespeichert wird im Verlauf nur die letzte (siehe onChange im Editor)
                onChange={e => onChange({ ...shape, color: e.target.value })}
                style={{ width: 44, height: 32, padding: 2, borderRadius: 6, border: '1px solid var(--ac-444444,#444444)', background: 'transparent', cursor: 'pointer' }} />
              {shape.color && <button onClick={() => onChange({ ...shape, color: null })} style={panelBtn}>{t('admin.sitePlan.defaultColor')}</button>}
            </div>
          )}
      </Section>

      {!way && (
        <Section title={t('admin.sitePlan.distances')}>
          <Toggle label={t('admin.sitePlan.countDistances')} checked={shape.distances} onChange={distances => onChange({ ...shape, distances })} />
          {shape.distances && upm && (gaps.length === 0
            ? <p style={mutedText}>{t('admin.sitePlan.noNeighbors')}</p>
            : (
              <ul data-testid="gap-list" style={{ listStyle: 'none', margin: 0, padding: 0, display: 'flex', flexDirection: 'column', gap: 4 }}>
                {gaps.map(g => (
                  <li key={`${g.a}-${g.b}`} style={{ display: 'flex', justifyContent: 'space-between', gap: 8, fontSize: 13, color: 'var(--acf-cccccc,#cccccc)' }}>
                    <span style={{ overflow: 'hidden', textOverflow: 'ellipsis', whiteSpace: 'nowrap' }}>{nameOf(g.a === shape.id ? g.b : g.a)}</span>
                    <strong style={{ whiteSpace: 'nowrap', color: g.overlap ? 'var(--acf-ff6666,#ff6666)' : undefined }}>
                      {g.overlap ? t('admin.sitePlan.overlap') : format.length(g.meters)}
                    </strong>
                  </li>
                ))}
              </ul>
            ))}
        </Section>
      )}
    </div>
  )
}

/** Einstellungen des ganzen Plans (wenn nichts ausgewählt ist) */
export function PlanSettingsPanel({ doc, hasImage, busy, onChange, onScale, onUploadImage, onRemoveImage }: {
  doc: SitePlanDoc
  hasImage: boolean
  busy: boolean
  onChange: (d: SitePlanDoc) => void
  onScale: () => void
  onUploadImage: () => void
  onRemoveImage: () => void
}) {
  const { t } = useTranslation()
  const format = usePlanFormat()
  const upm = doc.unitsPerMeter
  const show = (patch: Partial<SitePlanDoc['show']>) => onChange({ ...doc, show: { ...doc.show, ...patch } })

  return (
    <div data-testid="plan-panel">
      <Section title={t('admin.sitePlan.scale')}>
        <p style={mutedText}>
          {upm ? t('admin.sitePlan.planSize', { width: format.length(doc.width / upm), height: format.length(doc.height / upm) }) : t('admin.sitePlan.noScale')}
        </p>
        <button onClick={onScale} style={panelBtn}>{upm ? t('admin.sitePlan.changeScale') : t('admin.sitePlan.setScale')}</button>
      </Section>

      <Section title={t('admin.sitePlan.show')}>
        <Toggle label={t('admin.sitePlan.showAreas')} checked={doc.show.areas} onChange={areas => show({ areas })} />
        <Toggle label={t('admin.sitePlan.showDistances')} checked={doc.show.distances} onChange={distances => show({ distances })} />
        <Toggle label={t('admin.sitePlan.showTotals')} checked={doc.show.totals} onChange={totals => show({ totals })} />
        <Toggle label={t('admin.sitePlan.showGrid')} checked={doc.show.grid} onChange={grid => show({ grid })} />
        {doc.show.grid && (
          <Labeled label={t('admin.sitePlan.gridStep')}>
            <NumberField value={doc.gridStep} min={0.1} max={1000} ariaLabel={t('admin.sitePlan.gridStep')} onCommit={v => v && onChange({ ...doc, gridStep: v })} />
          </Labeled>
        )}
        {doc.show.distances && (
          <>
            <Labeled label={t('admin.sitePlan.neighborLimit')}>
              <NumberField value={doc.neighborLimit} min={0} max={10000} ariaLabel={t('admin.sitePlan.neighborLimit')} onCommit={v => v !== null && onChange({ ...doc, neighborLimit: v })} />
            </Labeled>
            <p style={mutedText}>{t('admin.sitePlan.neighborHint')}</p>
          </>
        )}
      </Section>

      <Section title={t('admin.sitePlan.ways')}>
        <Labeled label={t('admin.sitePlan.defaultWayWidth')}>
          <NumberField value={doc.wayWidth} min={0.1} max={100} ariaLabel={t('admin.sitePlan.defaultWayWidth')} onCommit={v => v && onChange({ ...doc, wayWidth: v })} />
        </Labeled>
      </Section>

      <Section title={t('admin.sitePlan.background')}>
        <div style={{ display: 'flex', gap: 6, flexWrap: 'wrap' }}>
          <button onClick={onUploadImage} disabled={busy} style={panelBtn}>{hasImage ? t('admin.sitePlan.replaceImage') : t('admin.sitePlan.uploadImage')}</button>
          {hasImage && <button onClick={onRemoveImage} disabled={busy} style={panelBtn}>{t('admin.sitePlan.removeImage')}</button>}
        </div>
        {hasImage && (
          <Labeled label={t('admin.sitePlan.imageOpacity', { value: Math.round(doc.imageOpacity * 100) })}>
            <input type="range" min={10} max={100} step={10} value={Math.round(doc.imageOpacity * 100)}
              onChange={e => onChange({ ...doc, imageOpacity: Number(e.target.value) / 100 })} />
          </Labeled>
        )}
        <p style={mutedText}>{t('admin.sitePlan.imageRights')}</p>
      </Section>

      <Section title={t('admin.sitePlan.keys')}>
        <p style={{ ...mutedText, whiteSpace: 'pre-line' }}>{t('admin.sitePlan.keysText')}</p>
      </Section>
    </div>
  )
}
