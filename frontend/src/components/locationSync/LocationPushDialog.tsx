import { useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { useTranslation } from 'react-i18next'
import { apiClient } from '../../api/client'
import { type ApiError, Change, CheckRow, Group, primary, secondary, SyncDialog, textError, textMuted, textWarn } from './dialogUi'

interface PushRoom {
  id: string
  name: string
  beds: number
  /** new = dort noch nicht da, link = gleichnamiger Raum wird verknüpft, linked = schon verknüpft */
  status: 'new' | 'link' | 'linked'
  changed: boolean
  thereName: string | null
  thereBeds: number | null
  /** Anderes Areal der Location, in dem der Raum dort liegt */
  thereArea: string | null
}

interface PushPreview {
  revision: string
  locationName: string
  /** Von einem Hub gezogene Location */
  pulled: boolean
  /** Änderungen gehen von selbst an einen Hub */
  hubPush: boolean
  linked: boolean
  /** null = neues Areal */
  targetId: string | null
  targets: { id: string; name: string }[]
  name: string
  nameChange: { here: string; there: string } | null
  image: 'none' | 'same' | 'add' | 'replace'
  hasPlan: boolean
  rooms: PushRoom[]
}

/** Areal der Veranstaltung samt Räumen in die Location übernehmen. Neues ist vorausgewählt, Überschreiben nicht. */
export function LocationPushDialog({ slug, positionId, onClose }: { slug: string; positionId: string; onClose: () => void }) {
  const { t } = useTranslation()
  const ts = (key: string, options?: Record<string, unknown>) => t(`admin.locationSync.${key}`, options)
  const qc = useQueryClient()
  const url = `/events/${slug}/distribution/positions/${positionId}`
  /** '' = Vorschlag des Servers, "new" oder die Id eines Areals der Location */
  const [target, setTarget] = useState('')
  // Nur die Abweichungen von der Vorauswahl
  const [choice, setChoice] = useState<Record<string, boolean>>({})
  const [error, setError] = useState<string | null>(null)
  const [result, setResult] = useState<{ template: boolean; problem: string | null } | null>(null)

  const { data, isFetching, error: loadError } = useQuery({
    queryKey: ['location-push', slug, positionId, target],
    queryFn: () => apiClient.get<PushPreview>(`${url}/location`, { params: target ? { target } : undefined }).then(r => r.data),
    staleTime: 0, gcTime: 0, retry: false, refetchOnWindowFocus: false, enabled: !result,
  })

  const picked = (key: string, preset: boolean) => choice[key] ?? preset
  const pick = (key: string) => (on: boolean) => setChoice(c => ({ ...c, [key]: on }))
  const setsName = !!data?.nameChange && picked('name', false)
  const setsImage = (data?.image === 'add' && picked('image', true)) || (data?.image === 'replace' && picked('image', false))
  const rooms = (data?.rooms ?? []).filter(r => r.status === 'new' || r.changed)
  const unchanged = (data?.rooms ?? []).filter(r => r.status !== 'new' && !r.changed)
  const pickedRooms = rooms.filter(r => picked(r.id, r.status === 'new'))
  const savesPlan = !!data?.hasPlan && picked('plan', false)
  // Schon verknüpft und nichts gewählt: nichts zu tun (Räume ohne Änderung, aber mit neuer Verknüpfung zählen)
  const hasWork = !!data && (!data.linked || setsName || setsImage || savesPlan || pickedRooms.length > 0 || data.rooms.some(r => r.status === 'link'))

  const saveTemplate = async (name: string): Promise<string | null> => {
    try {
      await apiClient.post(`${url}/plan-templates`, { name })
    } catch (err) {
      const res = (err as ApiError).response
      if (res?.status !== 409 || res.data?.code !== 'exists') return res?.data?.error ?? ts('templateFailed')
      if (!confirm(t('admin.sitePlan.templateExists', { name }))) return ts('templateSkipped')
      try { await apiClient.post(`${url}/plan-templates`, { name, replace: true }) }
      catch (again) { return (again as ApiError).response?.data?.error ?? ts('templateFailed') }
    }
    return null
  }

  const push = useMutation({
    mutationFn: async () => {
      await apiClient.post(`${url}/location`, {
        targetId: data!.targetId, revision: data!.revision, name: setsName, image: setsImage, rooms: pickedRooms.map(r => r.id),
      })
      // Das Areal ist jetzt übernommen; scheitert die Vorlage, ist das ein eigener Hinweis
      return savesPlan ? { template: true, problem: await saveTemplate(data!.name) } : { template: false, problem: null }
    },
    onMutate: () => setError(null),
    onSuccess: r => {
      setResult(r)
      for (const key of ['location-diff', 'plan-templates']) qc.invalidateQueries({ queryKey: [key] })
      qc.invalidateQueries({ queryKey: ['location-areas'] })
      qc.invalidateQueries({ queryKey: ['admin-locations'] })
    },
    onError: (err: ApiError) => {
      const changed = err.response?.data?.code === 'changed'
      setError(changed ? ts('changed') : err.response?.data?.error ?? ts('failed'))
      if (changed) reset('')
    },
  })

  /** Anderes Ziel oder neuer Stand: Die bisherige Auswahl passt nicht mehr */
  const reset = (next: string) => {
    setTarget(next)
    setChoice({})
    qc.invalidateQueries({ queryKey: ['location-push', slug, positionId] })
  }

  if (result) {
    return (
      <SyncDialog title={ts('pushTitle')} onClose={onClose} busy={false} footer={<button type="button" onClick={onClose} style={primary}>{ts('close')}</button>}>
        <p role="status" style={{ margin: 0, fontSize: 14, color: 'var(--acf-6abb6a,#6abb6a)' }}>
          ✓ {ts('pushed', { area: data?.name, location: data?.locationName })}
          {result.template && !result.problem && ` ${ts('templateSaved')}`}
        </p>
        {result.problem && <p role="alert" style={textWarn}>{ts('templateProblem', { reason: result.problem })}</p>}
        <p style={textMuted}>{ts('pushedHint')}</p>
      </SyncDialog>
    )
  }

  const loading = isFetching || !data
  const serverError = (loadError as ApiError | null)?.response
  const rowsDisabled = push.isPending || loading
  return (
    <SyncDialog title={ts('pushTitle')} onClose={onClose} busy={push.isPending} footer={
      <>
        <button type="button" onClick={onClose} disabled={push.isPending} style={secondary}>{ts('cancel')}</button>
        <button type="button" onClick={() => push.mutate()} disabled={rowsDisabled || !hasWork} style={{ ...primary, opacity: rowsDisabled || !hasWork ? 0.5 : 1 }}>
          {push.isPending ? ts('saving') : ts('push')}
        </button>
      </>
    }>
      {error && <p role="alert" style={textError}>{error}</p>}
      {loadError && !isFetching && (
        <div role="alert" style={{ ...textError, display: 'flex', flexWrap: 'wrap', alignItems: 'center', gap: 10 }}>
          <span style={{ flex: 1 }}>{serverError?.data?.code === 'changed' ? ts('changed') : serverError?.data?.error ?? ts('failed')}</span>
          <button type="button" onClick={() => { setError(null); reset('') }} style={secondary}>{ts('retry')}</button>
        </div>
      )}
      {!data ? (isFetching && <p style={textMuted}>{ts('loading')}</p>) : (
        <>
          <p style={{ margin: 0, fontSize: 13, lineHeight: 1.45, color: 'var(--acf-dddddd,#dddddd)' }}>
            {ts(data.linked ? 'pushIntroLinked' : 'pushIntro', { area: data.name, location: data.locationName })}
          </p>
          {!data.linked && data.targets.length > 0 && (
            <label style={{ display: 'flex', flexDirection: 'column', gap: 4, fontSize: 12, color: 'var(--acf-999999,#999999)' }}>
              {ts('target')}
              <select value={data.targetId ?? 'new'} disabled={rowsDisabled} onChange={e => { setError(null); reset(e.target.value) }}
                style={{ padding: '8px 10px', fontSize: 14, borderRadius: 6, background: 'var(--ac-111111,#111111)', border: '1px solid var(--ac-444444,#444444)', color: 'var(--acf-eeeeee,#eeeeee)' }}>
                <option value="new">{ts('targetNew')}</option>
                {data.targets.map(x => <option key={x.id} value={x.id}>{ts('targetExisting', { name: x.name })}</option>)}
              </select>
              <span style={textMuted}>{ts(data.targetId ? 'targetExistingHint' : 'targetNewHint')}</span>
            </label>
          )}

          {(data.nameChange || data.image === 'add' || data.image === 'replace' || data.hasPlan) && (
            <Group title={ts('areaGroup')}>
              {data.nameChange && (
                <CheckRow dataKey="name" title={ts('overwriteName')} checked={setsName} disabled={rowsDisabled} onChange={pick('name')}>
                  <Change label={ts('nameLabel')} from={data.nameChange.there} to={data.nameChange.here} />
                </CheckRow>
              )}
              {(data.image === 'add' || data.image === 'replace') && (
                <CheckRow dataKey="image" title={ts(data.image === 'add' ? 'addImage' : 'replaceImage')} checked={setsImage} disabled={rowsDisabled} onChange={pick('image')}>
                  {ts(data.image === 'add' ? 'addImageHint' : 'replaceImageHint')}
                </CheckRow>
              )}
              {data.hasPlan && (
                <CheckRow dataKey="plan" title={ts('savePlan')} checked={savesPlan} disabled={rowsDisabled} onChange={pick('plan')}>
                  {ts('savePlanHint')}
                </CheckRow>
              )}
            </Group>
          )}

          <Group title={ts('roomsGroup')}>
            {data.rooms.length === 0 && <p style={textMuted}>{ts('noRooms')}</p>}
            {rooms.map(r => (
              <CheckRow key={r.id} dataKey={`room:${r.name}`} title={ts(r.status === 'new' ? 'addRoom' : 'overwriteRoom', { name: r.name })}
                checked={picked(r.id, r.status === 'new')} disabled={rowsDisabled} onChange={pick(r.id)}>
                {r.status === 'new' && ts('beds', { count: r.beds })}
                {r.status === 'link' && <span style={{ display: 'block' }}>{ts('willLink')}</span>}
                {r.status !== 'new' && r.thereName !== r.name && <Change label={ts('nameLabel')} from={r.thereName} to={r.name} />}
                {r.status !== 'new' && r.thereBeds !== r.beds && <Change label={ts('bedsLabel')} from={r.thereBeds} to={r.beds} />}
                {r.thereArea && <span style={{ display: 'block' }}>{ts('otherArea', { area: r.thereArea })}</span>}
              </CheckRow>
            ))}
            {unchanged.length > 0 && <p style={textMuted}>{ts('sameRooms', { names: unchanged.map(r => r.name).join(', ') })}</p>}
          </Group>

          {!hasWork && !loading && <p style={textMuted}>{ts('nothingToPush')}</p>}
          <p style={textMuted}>{ts('pushScope')}</p>
          {data.hubPush && <p style={textWarn}>{ts('hubPush')}{setsImage && ` ${ts('hubLicense')}`}</p>}
          {data.pulled && <p style={textWarn}>{ts('pulled')}</p>}
        </>
      )}
    </SyncDialog>
  )
}
