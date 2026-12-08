import { useState, useEffect, useRef } from 'react'
import { useQuery, useMutation, useQueryClient } from '@tanstack/react-query'
import { useTranslation } from 'react-i18next'
import { imageUploadHint, uploadErrorText, uploadProblem } from '../../utils/uploadCheck'
import { apiClient } from '../../api/client'
import BackToDashboard from '../../components/admin/BackToDashboard'
import { useAuth } from '../../context/AuthContext'
import type { Location } from '../../types'
import { LOCATION_TYPE_OPTIONS } from '../../types'
import { AddonDockLink, useAddonSlot, useAddonText } from '../../hooks/useAddonDock'
import { useIsMobile } from '../../hooks/useIsMobile'
import LocationHubPanel from './LocationHubPanel'
import FileRightsEditor from './FileRightsEditor'
import LocationReportsPanel from './LocationReportsPanel'
import { CreateLocationFlow, HubCatalogDialog, useHubSources, type PullInput } from './LocationHubDialogs'
import { errorText } from '../../utils/errorText'

/** Dateien, die ein Location-Hub annimmt (wie LocationHubSync.HubFileTypes). */
const HUB_FILE = /\.(pdf|jpe?g|png|webp)$/i

/** what3words: "///gelb.haus.baum", "gelb.haus.baum" oder Link → drei Wörter; leer → ''; sonst null (ungültig). Wie What3Words.Normalize im Backend. */
export function normalizeWhat3Words(s: string): string | null {
  let v = s.trim()
  if (!v) return ''
  const m = v.match(/^(?:https?:\/\/)?(?:www\.)?(?:what3words\.com|w3w\.co)\/([^/?#\s]+)/i)
  if (m) v = decodeURIComponent(m[1])
  v = v.replace(/^\/+/, '').trim().toLowerCase()
  return /^\p{L}+\p{M}*\.\p{L}+\p{M}*\.\p{L}+\p{M}*$/u.test(v) && v.length <= 100 ? v : null
}

/** "52.3759, 9.732" → Koordinaten; leer → null; sonst "invalid". */
function parseCoordinates(s: string): { lat: number; lng: number } | null | 'invalid' {
  if (!s.trim()) return null
  const m = s.trim().match(/^(-?\d{1,2}(?:[.,]\d+)?)\s*[,;\s]\s*(-?\d{1,3}(?:[.,]\d+)?)$/)
  if (!m) return 'invalid'
  const lat = +m[1].replace(',', '.'), lng = +m[2].replace(',', '.')
  return Math.abs(lat) <= 90 && Math.abs(lng) <= 180 && !(lat === 0 && lng === 0) ? { lat, lng } : 'invalid'
}

/** Koordinaten aus einem Google-Maps-Link (wie LocationGeo.FromMapsUrl im Backend, Kurzfassung). */
function coordinatesFromMapsUrl(url: string): string {
  const u = decodeURIComponent(url)
  const pin = u.match(/!3d(-?\d+\.\d+)!4d(-?\d+\.\d+)/), at = u.match(/\/@(-?\d+\.\d+),(-?\d+\.\d+)/), embed = u.match(/!2d(-?\d+\.\d+)!3d(-?\d+\.\d+)/)
  if (pin) return `${pin[1]}, ${pin[2]}`
  if (at) return `${at[1]}, ${at[2]}`
  if (embed) return `${embed[2]}, ${embed[1]}`
  return ''
}

const inputCls = "block w-full px-[0.55rem] py-[0.55rem] mt-[2px] bg-[color:var(--ac-0f0f0f,#0f0f0f)] border border-[color:var(--ac-444444,#444444)] rounded text-[color:var(--acf-e8e8e8,#e8e8e8)] text-sm"
const btnCls = "px-5 py-2 bg-[#4466ff] text-white border-0 rounded text-sm font-semibold cursor-pointer"

interface LocArea { id: string; name: string; sortOrder: number; backgroundImageUrl?: string | null; floorPlanLicense?: string | null; floorPlanAuthor?: string | null; floorPlanAiGenerated?: boolean; rooms: LocRoom[] }
interface LocRoom { id: string; name: string; capacity: number; notes?: string; sortOrder: number }

export default function LocationsAdminPage() {
  const addonTools = useAddonSlot('admin.settings.locations')
  const addonText = useAddonText()
  const { t } = useTranslation()
  const qc = useQueryClient()
  const [selected, setSelected] = useState<Location | null>(null)
  // Handy: entweder Liste oder Details einer Location (mit Zurück-Knopf)
  const isMobile = useIsMobile()
  const [newLink, setNewLink] = useState({ name: '', url: '', notes: '' })
  const [creating, setCreating] = useState(false)
  const [newLocation, setNewLocation] = useState({ name: '', address: '', description: '', coordinates: '' })
  // Anlegen: erst Abgleich mit dem Hub (gibt es die Location dort schon?), dann "Push to …?"
  const [createInput, setCreateInput] = useState<PullInput | null>(null)
  const [showCatalog, setShowCatalog] = useState(false)
  // Mehrfachauswahl für "Push to …"
  const [multi, setMulti] = useState(false)
  const [picked, setPicked] = useState<Set<string>>(new Set())
  const [pushMessage, setPushMessage] = useState<string | null>(null)
  const { data: hubSources } = useHubSources()
  const defaultHub = hubSources?.[0]
  const [newAreaName, setNewAreaName] = useState('')
  const [newRoomForm, setNewRoomForm] = useState<Record<string, { name: string; capacity: string; notes: string }>>({})
  const [editingRoom, setEditingRoom] = useState<{ areaId: string; roomId: string; name: string; capacity: string; notes: string } | null>(null)

  const [editForm, setEditForm] = useState({ name: '', address: '', description: '', types: 0, maxCapacity: '', googleMapsUrl: '', coordinates: '', what3words: '' })
  const [w3wBusy, setW3wBusy] = useState(false)
  const [w3wError, setW3wError] = useState<string | null>(null)
  const { data: w3wInfo } = useQuery({
    queryKey: ['what3words-info'],
    queryFn: () => apiClient.get<{ enabled: boolean }>('/locations/what3words').then(r => r.data).catch(() => ({ enabled: false })),
    staleTime: 300_000,
  })

  useEffect(() => {
    if (selected) setEditForm({
      name: selected.name,
      address: selected.address ?? '',
      description: selected.description ?? '',
      types: selected.types ?? 0,
      maxCapacity: selected.maxCapacity?.toString() ?? '',
      googleMapsUrl: (() => {
        const raw = selected.googleMapsUrl ?? ''
        return raw.match(/src="([^"]+)"/)?.[1] ?? raw
      })(),
      coordinates: selected.latitude != null && selected.longitude != null ? `${selected.latitude}, ${selected.longitude}` : '',
      what3words: selected.what3Words ? `///${selected.what3Words}` : '',
    })
  }, [selected])
  const coords = parseCoordinates(editForm.coordinates)
  const w3w = normalizeWhat3Words(editForm.what3words)

  // Umrechnen über die what3words-API (nur wenn eingerichtet): Koordinaten → drei Wörter oder umgekehrt
  async function convertWhat3Words(direction: 'fromCoords' | 'toCoords') {
    setW3wBusy(true); setW3wError(null)
    try {
      const q = direction === 'fromCoords' && coords && coords !== 'invalid' ? `lat=${coords.lat}&lng=${coords.lng}` : `words=${encodeURIComponent(w3w ?? '')}`
      const r = (await apiClient.get<{ words: string; lat: number; lng: number }>(`/locations/what3words/convert?${q}`)).data
      setEditForm(f => direction === 'fromCoords' ? { ...f, what3words: `///${r.words}` } : { ...f, coordinates: `${r.lat}, ${r.lng}` })
    } catch (err: unknown) {
      setW3wError((err as { response?: { data?: { error?: string } } })?.response?.data?.error ?? t('admin.locations.what3wordsFailed'))
    } finally {
      setW3wBusy(false)
    }
  }

  const { data: locations } = useQuery({
    queryKey: ['admin-locations'],
    queryFn: () => apiClient.get<Location[]>('/locations').then(r => r.data),
  })
  const inactiveCount = (locations ?? []).filter(l => l.inactive).length
  // Eigene Locations, zu denen es beim Hub eine neue erweiterte Fassung gibt (Hinweis in der Liste)
  const { data: hubNotices } = useQuery({
    queryKey: ['location-hub-notices'],
    queryFn: () => apiClient.get<{ locationId: string; hubId: string; count: number }[]>('/location-hubs/notices').then(r => r.data),
    staleTime: 60_000,
  })
  const noticeIds = new Set((hubNotices ?? []).map(n => n.locationId))

  /** Liste neu laden und die Location öffnen (nach Anlegen oder Ziehen). */
  const openLocation = async (id: string) => {
    await qc.invalidateQueries({ queryKey: ['admin-locations'] })
    const list = await qc.fetchQuery({ queryKey: ['admin-locations'], queryFn: () => apiClient.get<Location[]>('/locations').then(r => r.data) })
    const found = list.find(l => l.id === id)
    if (found) { setSelected(found); setCreating(false) }
    qc.invalidateQueries({ queryKey: ['location-areas', id] })
    qc.invalidateQueries({ queryKey: ['location-hubs-state', id] })
  }
  const newCoords = parseCoordinates(newLocation.coordinates)
  const startCreate = () => {
    const c = newCoords && newCoords !== 'invalid' ? newCoords : null
    setCreateInput({ name: newLocation.name.trim(), address: newLocation.address.trim(), description: newLocation.description.trim(), latitude: c?.lat ?? null, longitude: c?.lng ?? null })
  }

  const pushMany = useMutation({
    mutationFn: () => apiClient.post<{ queued: number; skippedPulled: number; hubStatus: string }>(`/location-hubs/${defaultHub!.id}/push`, { locationIds: [...picked] }).then(r => r.data),
    onSuccess: r => {
      setPushMessage(t('admin.locationPull.pushManyDone', { count: r.queued, hub: defaultHub?.name })
        + (r.skippedPulled > 0 ? ' ' + t('admin.locationPull.pushManySkipped', { count: r.skippedPulled }) : '')
        + (r.hubStatus !== 'active' ? ' ' + t('admin.locationPull.pushManyWaiting', { hub: defaultHub?.name }) : ''))
      setPicked(new Set())
      setMulti(false)
      qc.invalidateQueries({ queryKey: ['admin-locations'] })
    },
  })

  const updateLocation = useMutation({
    mutationFn: () => apiClient.put(`/locations/${selected!.id}`, {
      name: editForm.name,
      address: editForm.address || null,
      description: editForm.description || null,
      types: editForm.types,
      maxCapacity: editForm.maxCapacity ? +editForm.maxCapacity : null,
      googleMapsUrl: editForm.googleMapsUrl || null,
      latitude: coords && coords !== 'invalid' ? coords.lat : null,
      longitude: coords && coords !== 'invalid' ? coords.lng : null,
      what3words: w3w || null,
    }),
    onSuccess: () => {
      // Eingabe als Link oder ohne /// in der einheitlichen Form zeigen
      setEditForm(f => ({ ...f, what3words: w3w ? `///${w3w}` : '' }))
      qc.invalidateQueries({ queryKey: ['admin-locations'] })
    }
  })
  const refreshFiles = () => {
    qc.invalidateQueries({ queryKey: ['admin-locations'] })
    if (selected) qc.invalidateQueries({ queryKey: ['location-areas', selected.id] })
  }

  const addLink = useMutation({
    mutationFn: (data: typeof newLink) =>
      apiClient.post(`/locations/${selected!.id}/links`, { ...data, sortOrder: 0 }),
    onSuccess: () => { qc.invalidateQueries({ queryKey: ['admin-locations'] }); setNewLink({ name: '', url: '', notes: '' }) }
  })

  const { data: areas } = useQuery({
    queryKey: ['location-areas', selected?.id],
    queryFn: () => apiClient.get<LocArea[]>(`/locations/${selected!.id}/areas`).then(r => r.data),
    enabled: !!selected,
  })

  const createArea = useMutation({
    mutationFn: () => apiClient.post(`/locations/${selected!.id}/areas`, { name: newAreaName }),
    onSuccess: () => { qc.invalidateQueries({ queryKey: ['location-areas', selected?.id] }); setNewAreaName('') },
  })

  const deleteArea = useMutation({
    mutationFn: (areaId: string) => apiClient.delete(`/locations/${selected!.id}/areas/${areaId}`),
    onSuccess: () => qc.invalidateQueries({ queryKey: ['location-areas', selected?.id] }),
  })

  const [uploadingAreaId, setUploadingAreaId] = useState<string | null>(null)
  const areaBgFileRef = useRef<HTMLInputElement>(null)

  // Grund, warum ein Grundriss nicht hochgeladen wurde, steht beim Areal
  const [areaBgError, setAreaBgError] = useState<{ areaId: string; text: string } | null>(null)
  const uploadAreaBg = useMutation({
    mutationFn: async ({ areaId, file }: { areaId: string; file: File }) => {
      const problem = await uploadProblem(file, t)
      if (problem) { setAreaBgError({ areaId, text: problem }); return }
      const fd = new FormData(); fd.append('file', file)
      return apiClient.post(`/locations/${selected!.id}/areas/${areaId}/background`, fd, {
        headers: { 'Content-Type': 'multipart/form-data' },
      })
    },
    onMutate: () => setAreaBgError(null),
    onError: (err, { areaId }) => setAreaBgError({ areaId, text: uploadErrorText(err, t, t('admin.locations.uploadFailed')) }),
    onSuccess: () => qc.invalidateQueries({ queryKey: ['location-areas', selected?.id] }),
  })

  const clearAreaBg = useMutation({
    mutationFn: (areaId: string) => apiClient.delete(`/locations/${selected!.id}/areas/${areaId}/background`),
    onSuccess: () => qc.invalidateQueries({ queryKey: ['location-areas', selected?.id] }),
  })

  const createRoom = useMutation({
    mutationFn: ({ areaId, name, capacity, notes }: { areaId: string; name: string; capacity: number; notes: string }) =>
      apiClient.post(`/locations/${selected!.id}/areas/${areaId}/rooms`, { name, capacity, notes: notes || null }),
    onSuccess: (_d, { areaId }) => {
      qc.invalidateQueries({ queryKey: ['location-areas', selected?.id] })
      setNewRoomForm(f => ({ ...f, [areaId]: { name: '', capacity: '2', notes: '' } }))
    },
  })

  const updateRoom = useMutation({
    mutationFn: ({ areaId, roomId, name, capacity, notes }: { areaId: string; roomId: string; name: string; capacity: number; notes: string }) =>
      apiClient.put(`/locations/${selected!.id}/areas/${areaId}/rooms/${roomId}`, { name, capacity, notes: notes || null }),
    onSuccess: () => { qc.invalidateQueries({ queryKey: ['location-areas', selected?.id] }); setEditingRoom(null) },
  })

  const deleteRoom = useMutation({
    mutationFn: ({ areaId, roomId }: { areaId: string; roomId: string }) =>
      apiClient.delete(`/locations/${selected!.id}/areas/${areaId}/rooms/${roomId}`),
    onSuccess: () => qc.invalidateQueries({ queryKey: ['location-areas', selected?.id] }),
  })

  const [deleteLocationError, setDeleteLocationError] = useState<string | null>(null)
  const [confirmDeleteLocation, setConfirmDeleteLocation] = useState(false)
  // Was am Löschen hängt (Veranstaltungen, Berichte, Hubs): erst laden, dann nachfragen
  const { data: deleteInfo } = useQuery({
    queryKey: ['location-delete-info', selected?.id],
    queryFn: () => apiClient.get<{ events: { id: string; name: string }[]; reports: number; hubs: string[] }>(`/locations/${selected!.id}/delete-info`).then(r => r.data),
    enabled: confirmDeleteLocation && !!selected,
    gcTime: 0,
  })

  const deleteLocation = useMutation({
    // Die Rückfrage nennt Veranstaltungen, Berichte und Hubs: mit dem Ja ist das bestätigt
    mutationFn: (id: string) => apiClient.delete(`/locations/${id}`, { params: { force: true } }),
    onSuccess: () => {
      qc.invalidateQueries({ queryKey: ['admin-locations'] })
      setSelected(null)
      setConfirmDeleteLocation(false)
    },
    onError: (err: unknown) => {
      const res = (err as { response?: { status?: number; data?: { error?: string } } })?.response
      setDeleteLocationError(res?.data?.error
        ?? (res?.status === 403 ? t('admin.locations.deleteAdminOnly')
          : res?.status ? t('admin.locations.deleteFailedStatus', { status: res.status }) : t('admin.locations.deleteFailed')))
      setConfirmDeleteLocation(false)
    },
  })

  // Inaktiv: bleibt erhalten, wird aber standardmäßig ausgeblendet und im Event-Editor nicht mehr angeboten
  const [showInactive, setShowInactive] = useState(false)
  const setInactive = useMutation({
    mutationFn: (inactive: boolean) => apiClient.put(`/locations/${selected!.id}/inactive`, { inactive }),
    // selected nicht neu setzen: das würde das Bearbeitungsformular mit ungespeicherten Eingaben zurücksetzen
    onSuccess: () => qc.invalidateQueries({ queryKey: ['admin-locations'] }),
  })
  // Autor: Name für alle, Anmeldeadresse nur für Admins (liefert das Backend so)
  const { data: author } = useQuery({
    queryKey: ['location-author', selected?.id],
    queryFn: () => apiClient.get<{ known: boolean; deleted: boolean; name: string | null; email: string | null }>(`/locations/${selected!.id}/author`).then(r => r.data),
    enabled: !!selected?.id,
  })
  const selectedInactive = (locations ?? []).find(l => l.id === selected?.id)?.inactive ?? selected?.inactive ?? false
  // Meldungen gehören zur geöffneten Location
  useEffect(() => { setDeleteLocationError(null); setConfirmDeleteLocation(false); setInactive.reset() }, [selected?.id]) // eslint-disable-line react-hooks/exhaustive-deps

  const [docError, setDocError] = useState<string | null>(null)
  const [docUploading, setDocUploading] = useState(false)
  const { isAdmin, user } = useAuth()
  const [confirmDeleteDocId, setConfirmDeleteDocId] = useState<string | null>(null)

  const deleteDoc = useMutation({
    mutationFn: (docId: string) => apiClient.delete(`/locations/${selected!.id}/documents/${docId}`),
    onSuccess: () => {
      qc.invalidateQueries({ queryKey: ['admin-locations'] })
      setConfirmDeleteDocId(null)
    },
    onError: () => {
      setDocError(t('admin.locations.deleteFailed'))
      setConfirmDeleteDocId(null)
    },
  })
  const uploadDoc = async (e: React.ChangeEvent<HTMLInputElement>) => {
    const file = e.target.files?.[0]
    e.target.value = ''
    if (!file || !selected) return
    setDocError(null)
    setDocUploading(true)
    const fd = new FormData()
    fd.append('file', file)
    try {
      await apiClient.post(`/locations/${selected.id}/documents`, fd, {
        headers: { 'Content-Type': 'multipart/form-data' }
      })
      qc.invalidateQueries({ queryKey: ['admin-locations'] })
    } catch (err: unknown) {
      setDocError(uploadErrorText(err, t, t('admin.locations.uploadFailed')))
    } finally {
      setDocUploading(false)
    }
  }

  const downloadDoc = (docId: string, fileName: string) => {
    apiClient.get(`/locations/${selected!.id}/documents/${docId}/download`, { responseType: 'blob' })
      .then(res => {
        const url = URL.createObjectURL(res.data as Blob)
        const a = document.createElement('a')
        a.href = url; a.download = fileName; a.click()
      })
  }

  // Inaktiv setzen: nur wer die Location angelegt hat, oder Admins (wie im Backend)
  const canSetInactive = isAdmin || (!!selected?.createdByUserId && selected.createdByUserId === user?.id)
  // Inaktive nur mit Filter; die geöffnete Location bleibt sichtbar, auch wenn sie gerade inaktiv gesetzt wurde
  const visibleLocations = (locations ?? []).filter(l => showInactive || !l.inactive || l.id === selected?.id)

  return (
    <div className="w-full max-w-[1100px] mx-auto p-4 sm:p-8">
      <BackToDashboard />
      <div className="flex flex-wrap justify-between items-center gap-3 my-4 mb-8">
        <h1>{t('admin.locations.title')}</h1>
        <div className="flex gap-2 flex-wrap justify-end">
          {/* Werkzeuge der Addons, die unter Locations andocken (z. B. Kartenwerkstatt) — derselbe Eintrag wie im Menü */}
          {addonTools.map(i => (
            <AddonDockLink key={`${i.addon}:${i.id}`} item={i} title={addonText(i.description) || undefined}
              className="px-5 py-2 bg-[color:var(--ac-22302a,#22302a)] border border-[color:var(--ac-3d5a48,#3d5a48)] rounded text-sm font-semibold no-underline text-[color:var(--acf-ffffff,#ffffff)] hover:border-[color:var(--ac-5d8a6e,#5d8a6e)]">
              {i.icon ? `${i.icon} ` : ''}{addonText(i.label)}
            </AddonDockLink>
          ))}
          {defaultHub && (
            <button onClick={() => setShowCatalog(true)} className={`${btnCls} bg-[color:var(--ac-2a2a3a,#2a2a3a)] !text-[color:var(--acf-ffffff,#ffffff)] border border-[color:var(--ac-444466,#444466)]`} data-open-catalog>
              ↓ {t('admin.locationPull.fromHub', { hub: defaultHub.name })}
            </button>
          )}
          {defaultHub && (
            <button onClick={() => { setMulti(m => !m); setPicked(new Set()); setPushMessage(null) }}
              className={`${btnCls} ${multi ? 'bg-[color:var(--ac-333344,#333344)]' : 'bg-[color:var(--ac-2a2a3a,#2a2a3a)]'} !text-[color:var(--acf-ffffff,#ffffff)] border border-[color:var(--ac-444466,#444466)]`} data-multi>
              ↑ {multi ? t('admin.locationPull.multiDone') : t('admin.locationPull.multiStart', { hub: defaultHub.name })}
            </button>
          )}
          <button onClick={() => { setCreating(true); setSelected(null) }} className={btnCls}>+ {t('admin.locations.new')}</button>
        </div>
      </div>

      {creating && (
        <form onSubmit={e => { e.preventDefault(); if (newCoords !== 'invalid') startCreate() }}
          className="bg-[color:var(--ac-1a1a1a,#1a1a1a)] rounded-lg p-6 mb-8 border border-[color:var(--ac-444444,#444444)]">
          <h2 className="mb-4">{t('admin.locations.newLocationTitle')}</h2>
          <div className="grid gap-3">
            <input placeholder={t('admin.locations.namePlaceholder')} value={newLocation.name}
              onChange={e => setNewLocation(l => ({ ...l, name: e.target.value }))} required className={inputCls} />
            <input placeholder={t('admin.locations.addressPlaceholder')} value={newLocation.address}
              onChange={e => setNewLocation(l => ({ ...l, address: e.target.value }))} className={inputCls} />
            <textarea placeholder={t('admin.locations.descriptionPlaceholder')} value={newLocation.description}
              onChange={e => setNewLocation(l => ({ ...l, description: e.target.value }))}
              className={`${inputCls} min-h-[60px]`} />
            <div>
              <input placeholder={t('admin.locationPull.coordinatesPlaceholder')} value={newLocation.coordinates}
                onChange={e => {
                  const v = e.target.value
                  const fromLink = /^https?:/i.test(v.trim()) ? coordinatesFromMapsUrl(v) : ''
                  setNewLocation(l => ({ ...l, coordinates: fromLink || v }))
                }} className={inputCls} data-new-coordinates />
              <p className="text-[color:var(--acf-666666,#666666)] text-xs mt-1 mb-0">{newCoords === 'invalid' ? <span className="text-[color:var(--acf-ff8888,#ff8888)]">⚠ {t('admin.locations.coordinatesInvalid')}</span>
                : t('admin.locationPull.coordinatesHint', { hub: defaultHub?.name ?? 'Larp-Locations' })}</p>
            </div>
          </div>
          <div className="flex gap-3 mt-4">
            <button type="submit" className={btnCls}>{t('admin.locations.create')}</button>
            <button type="button" onClick={() => setCreating(false)} className={`${btnCls} bg-[color:var(--ac-333333,#333333)] !text-[color:var(--acf-ffffff,#ffffff)]`}>{t('admin.locations.cancel')}</button>
          </div>
        </form>
      )}

      {createInput && (
        <CreateLocationFlow input={createInput} onCancel={() => setCreateInput(null)}
          onCreated={id => { setCreateInput(null); setNewLocation({ name: '', address: '', description: '', coordinates: '' }); openLocation(id) }} />
      )}
      {showCatalog && <HubCatalogDialog onClose={() => setShowCatalog(false)} onOpenLocation={id => { setShowCatalog(false); openLocation(id) }} />}

      {multi && (
        <div className="flex flex-wrap items-center gap-3 bg-[color:var(--ac-1a1a24,#1a1a24)] border border-[color:var(--ac-333355,#333355)] rounded-lg px-4 py-3 mb-4" data-multi-bar>
          <span className="text-sm text-[color:var(--acf-cccccc,#cccccc)]">{t('admin.locationPull.multiHint', { count: picked.size, hub: defaultHub?.name })}</span>
          <button className={btnCls} disabled={picked.size === 0 || pushMany.isPending || !defaultHub} onClick={() => pushMany.mutate()} data-push-many>
            ↑ {t('admin.locationHubs.pushTo', { hub: defaultHub?.name })}{picked.size > 0 ? ` (${picked.size})` : ''}
          </button>
          {pushMany.isError && <span className="text-[color:var(--acf-ff8888,#ff8888)] text-sm">{errorText(pushMany.error) ?? t('admin.locationHubs.pushFailed')}</span>}
        </div>
      )}
      {pushMessage && <p className="text-[color:var(--acf-88ff88,#88ff88)] text-sm mb-4" data-push-message>{pushMessage}</p>}

      <div className="grid gap-6 grid-cols-1 md:grid-cols-[280px_1fr]">
        <div className={isMobile && selected ? 'hidden' : undefined}>
          {inactiveCount > 0 && (
            <label className="flex items-center gap-2 mb-3 text-sm text-[color:var(--acf-aaaaaa,#aaaaaa)] cursor-pointer" data-show-inactive>
              <input type="checkbox" checked={showInactive} onChange={e => setShowInactive(e.target.checked)} />
              {t('admin.locations.showInactive', { count: inactiveCount })}
            </label>
          )}
          {visibleLocations.map(loc => (
            <div key={loc.id} className="flex items-stretch gap-2 mb-2">
              {multi && (
                <label className={`flex items-center px-2 rounded border border-[color:var(--ac-333333,#333333)] bg-[color:var(--ac-1a1a1a,#1a1a1a)] ${loc.isPulled ? 'opacity-40' : 'cursor-pointer'}`}
                  title={loc.isPulled ? t('admin.locationPull.pulledNoPush') : undefined}>
                  <input type="checkbox" disabled={loc.isPulled} checked={picked.has(loc.id)} data-pick={loc.name}
                    onChange={e => setPicked(s => { const n = new Set(s); if (e.target.checked) n.add(loc.id); else n.delete(loc.id); return n })} />
                </label>
              )}
              <button onClick={() => setSelected(loc)}
                className="block w-full text-left px-4 py-3 rounded text-[color:var(--acf-e8e8e8,#e8e8e8)] cursor-pointer min-w-0"
                style={{
                  background: selected?.id === loc.id ? 'var(--ac-2a2a4a,#2a2a4a)' : 'var(--ac-1a1a1a,#1a1a1a)',
                  border: `1px solid ${selected?.id === loc.id ? 'var(--ac-4466ff,#4466ff)' : 'var(--ac-333333,#333333)'}`,
                  opacity: loc.inactive ? 0.6 : 1,
                }}>
                <strong>{loc.name}</strong>
                {loc.inactive && <span className="ml-2 text-[11px] px-1.5 rounded bg-[color:var(--ac-333333,#333333)] text-[color:var(--acf-bbbbbb,#bbbbbb)]" data-inactive-badge>{t('admin.locations.inactiveBadge')}</span>}
                {loc.isPulled && <span className="ml-2 text-[11px] text-[color:var(--acf-9999cc,#9999cc)]" title={t('admin.locationPull.pulledBadgeTitle')}>↓ {defaultHub?.name ?? 'Hub'}</span>}
                {noticeIds.has(loc.id) && <span className="ml-2 text-[11px] px-1.5 rounded bg-[#4466ff] text-white font-semibold" data-variant-badge
                  title={t('admin.locationVariants.listBadgeTitle', { hub: defaultHub?.name ?? 'Hub' })}>{t('admin.locationVariants.listBadge')}</span>}
                {loc.address && <p className="text-[color:var(--acf-888888,#888888)] text-xs mt-[2px]">{loc.address}</p>}
              </button>
            </div>
          ))}
        </div>

        {selected && (
          <div className="min-w-0">
            <button onClick={() => setSelected(null)}
              className="md:hidden mb-3 px-0 py-2 bg-transparent border-0 text-[color:var(--acf-888888,#888888)] text-sm cursor-pointer">
              ← {t('admin.locations.backToList')}
            </button>
            <h2 className={author ? 'mb-1' : 'mb-6'}>
              {selected.name}
              {selectedInactive && <span className="ml-3 align-middle text-xs px-2 py-0.5 rounded bg-[color:var(--ac-333333,#333333)] text-[color:var(--acf-bbbbbb,#bbbbbb)] font-normal">{t('admin.locations.inactiveBadge')}</span>}
            </h2>
            {author && (
              <p className="text-sm text-[color:var(--acf-888888,#888888)] mb-6" data-location-author>
                {!author.known ? t('admin.locations.authorUnknown')
                  : author.deleted ? t('admin.locations.authorDeleted')
                  : <>
                      {t('admin.locations.authorLabel')} <span className="text-[color:var(--acf-cccccc,#cccccc)]">{author.name ?? t('admin.locations.authorNoName')}</span>
                      {author.email && author.email !== author.name && <span className="text-[color:var(--acf-888888,#888888)]"> ({author.email})</span>}
                    </>}
              </p>
            )}

            <section className="bg-[color:var(--ac-1a1a1a,#1a1a1a)] rounded-lg p-5 mb-6 border border-[color:var(--ac-333333,#333333)]">
              <h3 className="mb-4 text-[color:var(--acf-aaaaaa,#aaaaaa)]">{t('admin.locations.baseDataTitle')}</h3>
              <div className="grid gap-[0.6rem]">
                <input placeholder={t('admin.locations.namePlaceholder')} value={editForm.name}
                  onChange={e => setEditForm(f => ({ ...f, name: e.target.value }))} className={inputCls} />
                <input placeholder={t('admin.locations.addressPlaceholder')} value={editForm.address}
                  onChange={e => setEditForm(f => ({ ...f, address: e.target.value }))} className={inputCls} />
                <textarea placeholder={t('admin.locations.descriptionPlaceholder')} value={editForm.description}
                  onChange={e => setEditForm(f => ({ ...f, description: e.target.value }))}
                  className={`${inputCls} min-h-[60px] resize-y`} />
                <div>
                  <p className="text-xs text-[color:var(--acf-888888,#888888)] mb-1">{t('admin.locations.typeLabel')}</p>
                  <div className="flex gap-4 flex-wrap">
                    {LOCATION_TYPE_OPTIONS.map(opt => (
                      <label key={opt.value} className="flex items-center gap-[0.4rem] cursor-pointer">
                        <input type="checkbox"
                          checked={(editForm.types & opt.value) !== 0}
                          onChange={e => setEditForm(f => ({
                            ...f,
                            types: e.target.checked ? f.types | opt.value : f.types & ~opt.value
                          }))} />
                        <span className="text-sm">{t(`admin.locationTypes.${opt.labelKey}`)}</span>
                      </label>
                    ))}
                  </div>
                </div>
                <input type="number" placeholder={t('admin.locations.maxParticipants')} value={editForm.maxCapacity}
                  onChange={e => setEditForm(f => ({ ...f, maxCapacity: e.target.value }))}
                  className={`${inputCls} w-[200px]`} />
                <div>
                  <p className="text-xs text-[color:var(--acf-888888,#888888)] mb-1">
                    {t('admin.locations.mapsEmbedLabel')}
                    <span className="ml-2 text-[color:var(--acf-555555,#555555)]">
                      {t('admin.locations.mapsEmbedHint')}
                    </span>
                  </p>
                  <input placeholder={t('admin.locations.mapsEmbedPlaceholder')} value={editForm.googleMapsUrl}
                    onChange={e => {
                      let val = e.target.value
                      const match = val.match(/src="([^"]+)"/)
                      if (match) val = match[1]
                      // Koordinaten aus dem Link übernehmen, solange keine eingetragen sind
                      setEditForm(f => ({ ...f, googleMapsUrl: val, coordinates: f.coordinates.trim() ? f.coordinates : coordinatesFromMapsUrl(val) }))
                    }} className={inputCls} />
                  {editForm.googleMapsUrl && !editForm.googleMapsUrl.includes('/maps/embed') && (
                    <p className="text-[color:var(--acf-ff8888,#ff8888)] text-xs mt-1">
                      ⚠ {t('admin.locations.mapsEmbedWarning')}
                    </p>
                  )}
                </div>
                <div>
                  <p className="text-xs text-[color:var(--acf-888888,#888888)] mb-1">
                    {t('admin.locations.coordinatesLabel')}
                    <span className="ml-2 text-[color:var(--acf-555555,#555555)]">{t('admin.locations.coordinatesHint')}</span>
                  </p>
                  <div className="flex flex-wrap items-center gap-3">
                    <input placeholder="52.3759, 9.7320" value={editForm.coordinates} inputMode="decimal"
                      onChange={e => setEditForm(f => ({ ...f, coordinates: e.target.value }))} className={`${inputCls} w-[240px]`} />
                    {coords && coords !== 'invalid' && (
                      <a href={`https://www.google.com/maps/search/?api=1&query=${coords.lat},${coords.lng}`} target="_blank" rel="noopener noreferrer"
                        className="text-[color:var(--acf-8888ff,#8888ff)] text-sm">{t('admin.locations.coordinatesCheck')}</a>
                    )}
                  </div>
                  {coords === 'invalid' && <p className="text-[color:var(--acf-ff8888,#ff8888)] text-xs mt-1">⚠ {t('admin.locations.coordinatesInvalid')}</p>}
                </div>
                <div>
                  <p className="text-xs text-[color:var(--acf-888888,#888888)] mb-1">
                    {t('admin.locations.what3wordsLabel')}
                    <span className="ml-2 text-[color:var(--acf-555555,#555555)]">{t('admin.locations.what3wordsHint')}</span>
                  </p>
                  <div className="flex flex-wrap items-center gap-3">
                    <input placeholder={t('admin.locations.what3wordsPlaceholder')} value={editForm.what3words} autoCapitalize="none" spellCheck={false}
                      onChange={e => setEditForm(f => ({ ...f, what3words: e.target.value }))} className={`${inputCls} w-[240px]`} data-what3words />
                    {w3w && (
                      <a href={`https://what3words.com/${w3w}`} target="_blank" rel="noopener noreferrer" className="text-[color:var(--acf-8888ff,#8888ff)] text-sm">
                        {t('admin.locations.what3wordsOpen')}
                      </a>
                    )}
                    {w3wInfo?.enabled && coords && coords !== 'invalid' && (
                      <button type="button" disabled={w3wBusy} onClick={() => convertWhat3Words('fromCoords')}
                        className="bg-transparent border-0 p-0 text-[color:var(--acf-8888ff,#8888ff)] text-sm cursor-pointer disabled:opacity-50">{t('admin.locations.what3wordsFromCoords')}</button>
                    )}
                    {w3wInfo?.enabled && w3w && (
                      <button type="button" disabled={w3wBusy} onClick={() => convertWhat3Words('toCoords')}
                        className="bg-transparent border-0 p-0 text-[color:var(--acf-8888ff,#8888ff)] text-sm cursor-pointer disabled:opacity-50">{t('admin.locations.what3wordsToCoords')}</button>
                    )}
                  </div>
                  {w3w === null && <p className="text-[color:var(--acf-ff8888,#ff8888)] text-xs mt-1">⚠ {t('admin.locations.what3wordsInvalid')}</p>}
                  {w3wError && <p className="text-[color:var(--acf-ff8888,#ff8888)] text-xs mt-1">{w3wError}</p>}
                </div>
              </div>
              <div className="flex items-center gap-3 mt-3 flex-wrap">
                <button onClick={() => updateLocation.mutate()} className={btnCls}
                  disabled={updateLocation.isPending || coords === 'invalid' || w3w === null}>
                  {updateLocation.isPending ? t('admin.locations.saving') : t('admin.locations.save')}
                </button>
                {updateLocation.isSuccess && <span style={{ background: '#1a6b1a', color: '#fff', fontSize: '0.78rem', padding: '0.2rem 0.6rem', borderRadius: 12, fontWeight: 600 }}>✓ {t('admin.locations.saved')}</span>}
                {canSetInactive && <button onClick={() => setInactive.mutate(!selectedInactive)} disabled={setInactive.isPending}
                  title={t('admin.locations.inactiveHint')} data-toggle-inactive
                  className="px-4 py-2 bg-[color:var(--ac-222222,#222222)] border border-[color:var(--ac-555555,#555555)] rounded text-[color:var(--acf-cccccc,#cccccc)] text-sm font-semibold cursor-pointer disabled:opacity-50">
                  {selectedInactive ? t('admin.locations.setActive') : t('admin.locations.setInactive')}
                </button>}
                {setInactive.isError && <span className="text-[color:var(--acf-ff8888,#ff8888)] text-sm">{t('admin.locations.inactiveFailed')}</span>}
                {!isAdmin ? null : !confirmDeleteLocation ? (
                  <button
                    onClick={() => { setConfirmDeleteLocation(true); setDeleteLocationError(null) }}
                    className="px-4 py-2 bg-[color:var(--ac-2a0a0a,#2a0a0a)] border border-[color:var(--ac-6a1a1a,#6a1a1a)] rounded text-[color:var(--acf-ff8888,#ff8888)] text-sm font-semibold cursor-pointer">
                    {t('admin.locations.deleteLocation')}
                  </button>
                ) : (
                  <span className="flex items-center gap-2 flex-wrap basis-full" data-delete-confirm>
                    <span className="text-[color:var(--acf-ff8888,#ff8888)] text-sm basis-full">
                      {t('admin.locations.reallyDelete')}
                      {deleteInfo && deleteInfo.events.length > 0 && <span className="block" data-delete-events>⚠ {t('admin.locations.deleteUsedByEvents', { count: deleteInfo.events.length, names: deleteInfo.events.map(e => e.name).join(', ') })}</span>}
                      {deleteInfo && deleteInfo.reports > 0 && <span className="block" data-delete-reports>{t('admin.locations.deleteWithReports', { count: deleteInfo.reports })}</span>}
                      {deleteInfo && deleteInfo.hubs.length > 0 && <span className="block" data-delete-hubs>{t('admin.locations.deleteStaysInHub', { hub: deleteInfo.hubs.join(', ') })}</span>}
                    </span>
                    <button
                      onClick={() => deleteLocation.mutate(selected!.id)}
                      disabled={deleteLocation.isPending || !deleteInfo}
                      className="px-3 py-1.5 bg-[#6a1a1a] border border-[#aa2a2a] rounded text-[#ff9999] text-sm font-bold cursor-pointer disabled:opacity-50">
                      {t('admin.locations.yesDelete')}
                    </button>
                    <button onClick={() => setConfirmDeleteLocation(false)}
                      className="px-3 py-1.5 bg-[color:var(--ac-222222,#222222)] border border-[color:var(--ac-444444,#444444)] rounded text-[color:var(--acf-aaaaaa,#aaaaaa)] text-sm cursor-pointer">
                      {t('admin.locations.cancel')}
                    </button>
                  </span>
                )}
                {deleteLocationError && <span className="text-[color:var(--acf-ff8888,#ff8888)] text-sm">{deleteLocationError}</span>}
              </div>
            </section>

            <LocationHubPanel key={selected.id} locationId={selected.id} onPulled={() => openLocation(selected.id)} onOpenLocation={openLocation} />

            <LocationReportsPanel key={`reports-${selected.id}`} locationId={selected.id}
              locations={(locations ?? []).map(l => ({ id: l.id, name: l.name }))} />

            <section className="mb-8">
              <h3 className="mb-3 text-[color:var(--acf-aaaaaa,#aaaaaa)]">{t('admin.locations.documentsTitle')}</h3>
              <label aria-busy={docUploading} className={`inline-block px-[0.8rem] py-[0.4rem] bg-[color:var(--ac-333333,#333333)] rounded text-sm ${docUploading ? 'opacity-70 cursor-wait' : 'cursor-pointer'}`}>
                {docUploading ? t('admin.locations.uploadingFile') : t('admin.locations.uploadFile')}
                <input type="file" onChange={uploadDoc} disabled={docUploading} className="hidden"
                  accept=".pdf,.png,.jpg,.jpeg,.gif,.webp,.doc,.docx,.xls,.xlsx,.ppt,.pptx,.odt,.ods,.odp,.rtf,.txt,.csv,.dwg,.dxf" />
              </label>
              {docError && <p className="text-[color:var(--acf-ff8888,#ff8888)] text-sm mt-2 mb-0">{docError}</p>}
              <div className="mt-3 grid gap-2">
                {locations?.find(l => l.id === selected.id)?.documents.map(doc => (
                  <div key={doc.id}
                    className="flex flex-wrap justify-between items-center gap-y-1 bg-[color:var(--ac-1a1a1a,#1a1a1a)] px-4 py-[0.6rem] rounded border border-[color:var(--ac-333333,#333333)] max-md:gap-x-3 max-md:py-2">
                    <span className="text-sm min-w-0 max-md:break-all">{doc.fileName}</span>
                    <span className="flex items-center gap-3 max-md:flex-wrap">
                      <button onClick={() => downloadDoc(doc.id, doc.fileName)}
                        className="bg-transparent border-0 text-[color:var(--acf-8888ff,#8888ff)] cursor-pointer text-[0.85rem] max-md:py-2">
                        {t('admin.locations.download')}
                      </button>
                      {isAdmin && (confirmDeleteDocId !== doc.id ? (
                        <button onClick={() => { setConfirmDeleteDocId(doc.id); setDocError(null) }}
                          className="bg-transparent border-0 text-[color:var(--acf-ff8888,#ff8888)] cursor-pointer text-[0.85rem] max-md:py-2">
                          {t('admin.locations.deleteDocument')}
                        </button>
                      ) : (
                        <span className="flex items-center gap-2">
                          <span className="text-[color:var(--acf-ff8888,#ff8888)] text-sm">{t('admin.locations.reallyDelete')}</span>
                          <button
                            onClick={() => deleteDoc.mutate(doc.id)}
                            disabled={deleteDoc.isPending}
                            className="px-3 py-1 bg-[#6a1a1a] border border-[#aa2a2a] rounded text-[#ff9999] text-sm font-bold cursor-pointer disabled:opacity-50">
                            {t('admin.locations.yesDelete')}
                          </button>
                          <button onClick={() => setConfirmDeleteDocId(null)}
                            className="px-3 py-1 bg-[color:var(--ac-222222,#222222)] border border-[color:var(--ac-444444,#444444)] rounded text-[color:var(--acf-aaaaaa,#aaaaaa)] text-sm cursor-pointer">
                            {t('admin.locations.cancel')}
                          </button>
                        </span>
                      ))}
                    </span>
                    {HUB_FILE.test(doc.fileName) && (
                      <div className="basis-full">
                        <FileRightsEditor url={`/locations/${selected.id}/documents/${doc.id}/rights`} value={doc} onSaved={refreshFiles} />
                      </div>
                    )}
                  </div>
                ))}
              </div>
            </section>

            <section className="mb-8">
              <h3 className="mb-1 text-[color:var(--acf-aaaaaa,#aaaaaa)]">{t('admin.locations.areasTitle')}</h3>
              <p className="text-[0.8rem] text-[color:var(--acf-888888,#888888)] mt-0 mb-3">{t('admin.locations.uploadFloorplan')}: {imageUploadHint(t)}</p>

              <input ref={areaBgFileRef} type="file" accept="image/*" style={{ display: 'none' }}
                onChange={e => {
                  const file = e.target.files?.[0]
                  if (file && uploadingAreaId) uploadAreaBg.mutate({ areaId: uploadingAreaId, file })
                  e.target.value = ''
                }} />

              {areas?.map(area => (
                <div key={area.id} className="bg-[color:var(--ac-1a1a1a,#1a1a1a)] rounded-lg border border-[color:var(--ac-333333,#333333)] mb-4 overflow-hidden">
                  <div className="flex justify-between items-center px-4 py-3 bg-[color:var(--ac-222222,#222222)] max-md:flex-wrap max-md:gap-x-3 max-md:gap-y-1">
                    <div className="flex items-center gap-3 min-w-0">
                      {area.backgroundImageUrl
                        ? <img src={area.backgroundImageUrl} className="w-9 h-6 object-cover rounded flex-shrink-0" />
                        : <div className="w-9 h-6 bg-[color:var(--ac-2a2a2a,#2a2a2a)] rounded flex items-center justify-center flex-shrink-0">
                            <span className="text-[11px] text-[color:var(--acf-555555,#555555)]">🗺</span>
                          </div>}
                      <strong className="text-[0.95rem]">{area.name}</strong>
                    </div>
                    <div className="flex items-center gap-3 max-md:flex-wrap">
                      <button onClick={() => { setUploadingAreaId(area.id); areaBgFileRef.current?.click() }} disabled={uploadAreaBg.isPending}
                        className="disabled:opacity-60 text-[color:var(--acf-8888ff,#8888ff)] text-xs border-0 bg-transparent cursor-pointer max-md:py-2 max-md:text-sm" title={t('admin.locations.uploadFloorplan')}>
                        {uploadAreaBg.isPending && uploadAreaBg.variables.areaId === area.id ? t('admin.locations.uploadingFile')
                          : area.backgroundImageUrl ? t('admin.locations.replaceFloorplan') : t('admin.locations.uploadFloorplan')}
                      </button>
                      {area.backgroundImageUrl && (
                        <button onClick={() => clearAreaBg.mutate(area.id)}
                          className="text-[color:var(--acf-ff6666,#ff6666)] text-xs border-0 bg-transparent cursor-pointer max-md:py-2 max-md:text-sm" title={t('admin.locations.removeFloorplan')}>
                          {t('admin.locations.removeFloorplan')}
                        </button>
                      )}
                      <button onClick={() => deleteArea.mutate(area.id)}
                        className="text-[color:var(--acf-ff6666,#ff6666)] text-xs border-0 bg-transparent cursor-pointer max-md:py-2 max-md:text-sm">{t('admin.locations.delete')}</button>
                    </div>
                  </div>
                  {areaBgError?.areaId === area.id && (
                    <p role="alert" data-testid="floorplan-error" className="text-[color:var(--acf-ff8888,#ff8888)] text-sm px-4 pt-2 m-0" style={{ overflowWrap: 'anywhere' }}>{areaBgError.text}</p>
                  )}
                  {area.backgroundImageUrl && (
                    <div className="px-4 pt-2">
                      <FileRightsEditor key={area.backgroundImageUrl} url={`/locations/${selected.id}/areas/${area.id}/background/rights`}
                        value={{ license: area.floorPlanLicense, author: area.floorPlanAuthor, aiGenerated: area.floorPlanAiGenerated }} onSaved={refreshFiles} />
                    </div>
                  )}

                  <div className="px-4 py-3 grid gap-2">
                    {area.rooms.map(room => (
                      editingRoom?.roomId === room.id ? (
                        <div key={room.id} className="bg-[color:var(--ac-111111,#111111)] rounded p-3 grid gap-2">
                          <div className="grid grid-cols-[1fr_80px] gap-2">
                            <input value={editingRoom.name}
                              onChange={e => setEditingRoom(r => r && ({ ...r, name: e.target.value }))}
                              placeholder={t('admin.locations.roomNamePlaceholder')} className={inputCls} />
                            <input type="number" min={1} value={editingRoom.capacity}
                              onChange={e => setEditingRoom(r => r && ({ ...r, capacity: e.target.value }))}
                              placeholder={t('admin.locations.bedsPlaceholder')} className={inputCls} />
                          </div>
                          <input value={editingRoom.notes}
                            onChange={e => setEditingRoom(r => r && ({ ...r, notes: e.target.value }))}
                            placeholder={t('admin.locations.notesPlaceholder')} className={inputCls} />
                          <div className="flex gap-2">
                            <button onClick={() => updateRoom.mutate({
                              areaId: editingRoom.areaId, roomId: editingRoom.roomId,
                              name: editingRoom.name, capacity: +editingRoom.capacity, notes: editingRoom.notes
                            })} className={`${btnCls} text-xs py-1 max-md:py-2`} disabled={updateRoom.isPending}>{t('admin.locations.save')}</button>
                            <button onClick={() => setEditingRoom(null)}
                              className={`${btnCls} bg-[color:var(--ac-333333,#333333)] !text-[color:var(--acf-ffffff,#ffffff)] text-xs py-1 max-md:py-2`}>{t('admin.locations.cancel')}</button>
                          </div>
                        </div>
                      ) : (
                        <div key={room.id}
                          className="flex justify-between items-center bg-[color:var(--ac-111111,#111111)] rounded px-3 py-2 border border-[color:var(--ac-252525,#252525)] max-md:gap-3">
                          {/* Handy: Name, darunter Betten und Notizen */}
                          <div className="min-w-0">
                            <span className="text-sm max-md:block">{room.name}</span>
                            <span className="text-[color:var(--acf-666666,#666666)] text-xs ml-3 max-md:ml-0">{room.capacity} {t('admin.locations.bedsLabel')}</span>
                            {room.notes && <span className="text-[color:var(--acf-555555,#555555)] text-xs ml-2">· {room.notes}</span>}
                          </div>
                          <div className="flex gap-3 shrink-0">
                            <button onClick={() => setEditingRoom({
                              areaId: area.id, roomId: room.id,
                              name: room.name, capacity: String(room.capacity), notes: room.notes ?? ''
                            })} className="text-[color:var(--acf-8888ff,#8888ff)] text-xs border-0 bg-transparent cursor-pointer max-md:py-2 max-md:text-sm">{t('admin.locations.edit')}</button>
                            <button onClick={() => deleteRoom.mutate({ areaId: area.id, roomId: room.id })}
                              className="text-[color:var(--acf-ff6666,#ff6666)] text-xs border-0 bg-transparent cursor-pointer max-md:py-2 max-md:text-sm">{t('admin.locations.delete')}</button>
                          </div>
                        </div>
                      )
                    ))}

                    {/* Neuer Raum */}
                    <div className="mt-1">
                      <div className="grid grid-cols-[1fr_80px] gap-2">
                        <input
                          placeholder={t('admin.locations.newRoomPlaceholder')}
                          value={newRoomForm[area.id]?.name ?? ''}
                          onChange={e => setNewRoomForm(f => ({ ...f, [area.id]: { ...f[area.id] ?? { capacity: '2', notes: '' }, name: e.target.value } }))}
                          className={inputCls} />
                        <input type="number" min={1}
                          placeholder={t('admin.locations.bedsPlaceholder')}
                          value={newRoomForm[area.id]?.capacity ?? '2'}
                          onChange={e => setNewRoomForm(f => ({ ...f, [area.id]: { ...f[area.id] ?? { name: '', notes: '' }, capacity: e.target.value } }))}
                          className={inputCls} />
                      </div>
                      <div className="flex gap-2 mt-2">
                        <input
                          placeholder={t('admin.locations.notesPlaceholder')}
                          value={newRoomForm[area.id]?.notes ?? ''}
                          onChange={e => setNewRoomForm(f => ({ ...f, [area.id]: { ...f[area.id] ?? { name: '', capacity: '2' }, notes: e.target.value } }))}
                          className={`${inputCls} !mt-0 flex-1`} />
                        <button
                          onClick={() => {
                            const f = newRoomForm[area.id]
                            if (!f?.name?.trim()) return
                            createRoom.mutate({ areaId: area.id, name: f.name, capacity: +(f.capacity || 2), notes: f.notes })
                          }}
                          disabled={!newRoomForm[area.id]?.name?.trim() || createRoom.isPending}
                          className={`${btnCls} text-xs py-1 whitespace-nowrap`}>
                          + {t('admin.locations.addRoom')}
                        </button>
                      </div>
                    </div>
                  </div>
                </div>
              ))}

              {/* Neues Areal */}
              <form onSubmit={e => { e.preventDefault(); if (newAreaName.trim()) createArea.mutate() }}
                className="flex gap-2 mt-2">
                <input placeholder={t('admin.locations.newAreaPlaceholder')}
                  value={newAreaName}
                  onChange={e => setNewAreaName(e.target.value)}
                  className={`${inputCls} !mt-0 flex-1`} />
                <button type="submit" disabled={!newAreaName.trim() || createArea.isPending}
                  className={`${btnCls} whitespace-nowrap`}>+ {t('admin.locations.addArea')}</button>
              </form>
            </section>

            <section>
              <h3 className="mb-3 text-[color:var(--acf-aaaaaa,#aaaaaa)]">{t('admin.locations.linksTitle')}</h3>
              <form onSubmit={e => { e.preventDefault(); addLink.mutate(newLink) }}
                className="grid grid-cols-1 md:grid-cols-2 gap-2 mb-3">
                <input placeholder={t('admin.locations.namePlaceholder')} value={newLink.name}
                  onChange={e => setNewLink(l => ({ ...l, name: e.target.value }))} required className={inputCls} />
                <input placeholder={t('admin.locations.urlPlaceholder')} type="url" value={newLink.url}
                  onChange={e => setNewLink(l => ({ ...l, url: e.target.value }))} required className={inputCls} />
                <input placeholder={t('admin.locations.notesPlaceholder')} value={newLink.notes}
                  onChange={e => setNewLink(l => ({ ...l, notes: e.target.value }))} className={inputCls} />
                <button type="submit" className={btnCls}>{t('admin.locations.addLink')}</button>
              </form>
              <div className="grid gap-2">
                {locations?.find(l => l.id === selected.id)?.links.map(link => (
                  <div key={link.id}
                    className="flex justify-between items-center bg-[color:var(--ac-1a1a1a,#1a1a1a)] px-4 py-[0.6rem] rounded border border-[color:var(--ac-333333,#333333)]">
                    <div>
                      <a href={link.url} target="_blank" rel="noreferrer" className="text-[color:var(--acf-8888ff,#8888ff)]">{link.name}</a>
                      {link.notes && <p className="text-[color:var(--acf-666666,#666666)] text-xs">{link.notes}</p>}
                    </div>
                  </div>
                ))}
              </div>
            </section>
          </div>
        )}
      </div>
    </div>
  )
}
