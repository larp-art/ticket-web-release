import { useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { useTranslation } from 'react-i18next'
import { apiClient } from '../../api/client'
import { type ApiError, Change, CheckRow, Group, primary, secondary, SyncDialog, textError, textMuted, textWarn } from './dialogUi'
import { errorText } from '../../utils/errorText'

interface PullItem {
  key: string
  /** new-…: ergänzt nur; area/room: überschreibt den Stand dieser Veranstaltung */
  type: 'new-area' | 'new-room' | 'area' | 'room'
  name: string
  areaName: string | null
  /** Neuer Raum: Dieses Areal fehlt hier noch und muss mitkommen */
  areaKey: string | null
  capacity: number | null
  nameChange: { here: string; there: string } | null
  bedsChange: { here: number; there: number } | null
  areaChange: { here: string | null; there: string } | null
  losingBed: number
}

export interface LocationDiff {
  hasChanges: boolean
  /** Hinweis in der Spielerverteilung ausgeblendet; wieder einblenden nur bei der Location */
  hidden?: boolean
  /** null = keine Location */
  locationId?: string | null
  locationName: string | null
  /** Neuerungen beim Hub zur Location (stündlich geprüft): neuerer Stand einer übernommenen Location oder neue erweiterte
   * Fassungen einer eigenen; geladen wird im Location-Modul. null = nichts Neues */
  hubNews?: { kind: 'update' | 'variants'; count: number } | null
  revision: string
  items: PullItem[]
}

export const isNewItem = (i: PullItem) => i.type === 'new-area' || i.type === 'new-room'
export const locationDiffQuery = (slug: string | undefined) => ({
  queryKey: ['location-diff', slug],
  queryFn: () => apiClient.get<LocationDiff>(`/events/${slug}/distribution/location-diff`).then(r => r.data),
})

const MODES = ['none', 'selection', 'all'] as const
type Mode = typeof MODES[number]

/** Locationupdates laden: Neues auswählen und entscheiden, ob eigene Änderungen überschrieben werden (keine, Auswahl, alle). */
export function LocationPullDialog({ slug, onClose }: { slug: string; onClose: () => void }) {
  const { t } = useTranslation()
  const ts = (key: string, options?: Record<string, unknown>) => t(`admin.locationSync.${key}`, options)
  const qc = useQueryClient()
  // Beim Öffnen immer frisch laden; kommt danach doch etwas dazwischen, lehnt der Server ab (Prüfsumme)
  const { data, isFetchedAfterMount, isError } = useQuery({
    ...locationDiffQuery(slug), staleTime: 0, refetchOnMount: 'always', refetchOnWindowFocus: false,
  })
  const [skipped, setSkipped] = useState<Set<string>>(new Set())
  const [mode, setMode] = useState<Mode>('none')
  const [selected, setSelected] = useState<Set<string>>(new Set())
  const [removeExcess, setRemoveExcess] = useState(false)
  const [error, setError] = useState<string | null>(null)

  const items = data?.items ?? []
  const added = items.filter(isNewItem)
  const changes = items.filter(i => !isNewItem(i))
  const adds = (i: PullItem) => !skipped.has(i.key) && !(i.areaKey && skipped.has(i.areaKey))
  const overwrites = (i: PullItem) => mode === 'all' || (mode === 'selection' && selected.has(i.key))
  const addKeys = added.filter(adds).map(i => i.key)
  const overwritten = changes.filter(overwrites)
  const losing = overwritten.reduce((sum, i) => sum + i.losingBed, 0)

  const toggle = (set: Set<string>, key: string, on: boolean) => {
    const next = new Set(set)
    if (on) next.add(key); else next.delete(key)
    return next
  }

  const load = useMutation({
    mutationFn: () => apiClient.post(`/events/${slug}/distribution/sync-location`, {
      removeExcessAssignments: losing > 0 && removeExcess, revision: data!.revision, add: addKeys, overwrite: overwritten.map(i => i.key),
    }),
    onMutate: () => setError(null),
    onSuccess: () => {
      qc.invalidateQueries({ queryKey: ['distribution', slug] })
      qc.invalidateQueries({ queryKey: ['location-diff', slug] })
      onClose()
    },
    onError: (err: ApiError) => {
      const changed = err.response?.data?.code === 'changed'
      setError(changed ? ts('changed') : errorText(err) ?? ts('failed'))
      if (changed) {
        // Die Auswahl galt für den alten Stand
        setMode('none')
        setSelected(new Set())
        setRemoveExcess(false)
        qc.invalidateQueries({ queryKey: ['location-diff', slug] })
      }
    },
  })

  const title = (i: PullItem) => i.type === 'new-area' || i.type === 'area'
    ? ts('areaTitle', { name: i.name }) : ts('roomTitle', { name: i.name, area: i.areaName })

  return (
    <SyncDialog title={ts('pullTitle')} onClose={onClose} busy={load.isPending} footer={
      <>
        <button type="button" onClick={onClose} disabled={load.isPending} style={secondary}>{ts('cancel')}</button>
        <button type="button" onClick={() => load.mutate()} disabled={!isFetchedAfterMount || load.isPending || addKeys.length + overwritten.length === 0}
          style={{ ...primary, opacity: addKeys.length + overwritten.length === 0 ? 0.5 : 1 }}>
          {load.isPending ? ts('loading') : ts('pull')}
        </button>
      </>
    }>
      {isError && <p role="alert" style={textError}>{ts('failed')}</p>}
      {error && <p role="alert" style={textError}>{error}</p>}
      {!isFetchedAfterMount ? (!isError && <p style={textMuted}>{ts('loading')}</p>) : (
        <>
          <p style={textMuted}>{ts('pullIntro', { location: data?.locationName })}</p>
          {items.length === 0 && <p style={textMuted}>{ts('nothing')}</p>}
          {added.length > 0 && (
            <Group title={ts('newTitle')}>
              {added.map(i => (
                <CheckRow key={i.key} dataKey={i.key} title={title(i)} checked={adds(i)} disabled={load.isPending || (!!i.areaKey && skipped.has(i.areaKey))}
                  onChange={on => setSkipped(s => toggle(s, i.key, !on))}>
                  {i.capacity !== null && ts('beds', { count: i.capacity })}
                </CheckRow>
              ))}
            </Group>
          )}
          {changes.length > 0 && (
            <Group title={ts('changesTitle')}>
              <p id="overwrite-question" className="m-0 text-[13px] leading-[1.45] text-fg-strong">{ts('overwriteQuestion')}</p>
              <div role="radiogroup" aria-labelledby="overwrite-question" className="flex gap-[6px] flex-wrap">
                {MODES.map(m => (
                  <label key={m} className="flex-[1_1_110px] flex items-center gap-[8px] py-[8px] px-[10px] rounded-[8px] text-[13px] cursor-pointer" style={{ color: mode === m ? 'var(--ac-fg-info)' : 'var(--ac-fg-normal)', background: mode === m ? 'var(--ac-info-line)' : 'var(--ac-overlay)', border: `1px solid ${mode === m ? 'var(--ac-accent)' : 'var(--ac-line-strong)'}` }}>
                    <input type="radio" name="overwrite" checked={mode === m} disabled={load.isPending} onChange={() => setMode(m)} />
                    {ts(`mode.${m}`)}
                  </label>
                ))}
              </div>
              <p style={textMuted}>{ts(`modeHint.${mode}`)}</p>
              {changes.map(i => (
                <CheckRow key={i.key} dataKey={i.key} title={title(i)} checked={overwrites(i)} disabled={mode !== 'selection' || load.isPending}
                  onChange={on => setSelected(s => toggle(s, i.key, on))}>
                  {i.nameChange && <Change label={ts('nameLabel')} from={i.nameChange.here} to={i.nameChange.there} />}
                  {i.bedsChange && <Change label={ts('bedsLabel')} from={i.bedsChange.here} to={i.bedsChange.there} />}
                  {i.areaChange && <Change label={ts('areaLabel')} from={i.areaChange.here ?? ts('noArea')} to={i.areaChange.there} />}
                  {i.losingBed > 0 && <span className="block text-fg-danger">{ts('losingBed', { count: i.losingBed })}</span>}
                </CheckRow>
              ))}
            </Group>
          )}
          {losing > 0 && (
            <CheckRow dataKey="remove-excess" title={ts('removeExcess', { count: losing })} checked={removeExcess} disabled={load.isPending} onChange={setRemoveExcess}>
              {ts('removeExcessHint')}
            </CheckRow>
          )}
          {changes.length > 0 && <p style={textWarn}>{ts('noUndo')}</p>}
        </>
      )}
    </SyncDialog>
  )
}
