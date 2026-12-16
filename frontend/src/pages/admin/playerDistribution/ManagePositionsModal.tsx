import { useRef, useState, type CSSProperties } from 'react'
import { useMutation, useQueryClient } from '@tanstack/react-query'
import { useTranslation } from 'react-i18next'
import { apiClient } from '../../../api/client'
import Modal, { modalButtonClass } from '../../../components/ui/Modal'
import { LocationPushDialog } from '../../../components/locationSync/LocationPushDialog'
import { useIsMobile } from '../../../hooks/useIsMobile'
import { imageUploadHint, uploadErrorText, uploadProblem } from '../../../utils/uploadCheck'
import type { Position } from './types'

/** Areale anlegen, umbenennen, löschen und ihren Grundriss hochladen */
export function ManagePositionsModal({ slug, positions, canPushToLocation, onClose }: {
  slug: string
  positions: Position[]
  /** Die Veranstaltung hat eine Location, und die Person darf Locations bearbeiten */
  canPushToLocation: boolean
  onClose: () => void
}) {
  const { t } = useTranslation()
  const qc = useQueryClient()
  const key = ['distribution', slug]
  const [name, setName] = useState('')
  const [editId, setEditId] = useState<string | null>(null)
  const [editName, setEditName] = useState('')
  const [uploadingPosId, setUploadingPosId] = useState<string | null>(null)
  const [pushId, setPushId] = useState<string | null>(null)
  const fileRef = useRef<HTMLInputElement>(null)

  const createMut = useMutation({
    mutationFn: (n: string) => apiClient.post(`/events/${slug}/distribution/positions`, { name: n }),
    onSuccess: () => { qc.invalidateQueries({ queryKey: key }); setName('') },
  })
  const updateMut = useMutation({
    mutationFn: ({ id, n }: { id: string; n: string }) =>
      apiClient.put(`/events/${slug}/distribution/positions/${id}`, { name: n }),
    onSuccess: () => { qc.invalidateQueries({ queryKey: key }); setEditId(null) },
  })
  const deleteMut = useMutation({
    mutationFn: (id: string) => apiClient.delete(`/events/${slug}/distribution/positions/${id}`),
    onSuccess: () => qc.invalidateQueries({ queryKey: key }),
  })
  const [bgError, setBgError] = useState<string | null>(null)
  // Grundriss eines mit der Location verknüpften Areals: liegt automatisch auch dort
  const [bgSavedAtLocation, setBgSavedAtLocation] = useState(false)
  const uploadBgMut = useMutation({
    onMutate: () => { setBgError(null); setBgSavedAtLocation(false) },
    onError: err => setBgError(uploadErrorText(err, t, t('admin.playerDistribution.uploadPlanFailed'))),
    mutationFn: async ({ id, file }: { id: string; file: File }) => {
      const problem = await uploadProblem(file, t)
      if (problem) { setBgError(problem); return }
      const fd = new FormData(); fd.append('file', file)
      return apiClient.post<{ url: string; savedAtLocation?: boolean }>(`/events/${slug}/distribution/positions/${id}/background`, fd, {
        headers: { 'Content-Type': 'multipart/form-data' },
      })
    },
    onSuccess: res => { setBgSavedAtLocation(!!res?.data.savedAtLocation); qc.invalidateQueries({ queryKey: key }) },
  })
  const clearBgMut = useMutation({
    mutationFn: (id: string) => apiClient.delete(`/events/${slug}/distribution/positions/${id}/background`),
    onSuccess: () => qc.invalidateQueries({ queryKey: key }),
  })

  const isMobile = useIsMobile()
  const inp = 'w-full bg-ac-sunken border border-ac-line rounded px-3 py-[6px] text-sm text-fg-strong outline-none focus:border-ac-accent'
  const iconBtn: CSSProperties = { padding: isMobile ? '7px 10px' : '3px 8px', background: 'var(--ac-line-soft)', border: '1px solid var(--ac-line-mid)', borderRadius: 6, cursor: 'pointer', fontSize: 12, color: 'var(--ac-fg-muted)' }

  return (
    <Modal title={t('admin.playerDistribution.manageAreasTitle')} size="md" closeOnBackdrop={false} closeOnEscape={false}
      // Solange das Übernehmen-Fenster offen ist, schließt Esc nur dieses (es hört selbst darauf), nicht auch die Areale
      onClose={pushId ? undefined : onClose}
      footer={<button type="button" onClick={onClose} className={modalButtonClass('secondary')}>{t('admin.playerDistribution.close')}</button>}>
      <div className="flex flex-col gap-[16px]">
        <div className="flex flex-col gap-[8px]">
          {positions.length === 0 && <p className="text-fg-faint text-[13px]">{t('admin.playerDistribution.noAreasYet')}</p>}
          {positions.map(p => (
            <div key={p.id} className="flex gap-[6px] items-center py-[6px] px-[4px] border-b border-b-ac-overlay">
              {/* Thumbnail */}
              {p.backgroundImageUrl
                ? <img src={p.backgroundImageUrl} className="w-[36px] h-[24px] object-cover rounded-[4px] shrink-0" />
                : <div className="w-[36px] h-[24px] bg-ac-overlay rounded-[4px] flex items-center justify-center shrink-0">
                    <span className="text-[11px] text-fg-dim">🗺</span>
                  </div>
              }
              {editId === p.id ? (
                <>
                  <input className={inp} value={editName} onChange={e => setEditName(e.target.value)} style={{ flex: 1 }} />
                  <button onClick={() => updateMut.mutate({ id: p.id, n: editName })} style={{ ...iconBtn, color: 'var(--ac-fg-info)' }}>✓</button>
                  <button onClick={() => setEditId(null)} style={iconBtn}>✕</button>
                </>
              ) : (
                <>
                  <span className="flex-1 min-w-0 flex flex-col items-start gap-[4px] text-fg-normal text-[13px] wrap-anywhere">
                    {p.name}
                    {canPushToLocation && (
                      <button type="button" data-push-area={p.name} onClick={() => setPushId(p.id)} aria-label={t('admin.locationSync.pushButtonFor', { name: p.name })}
                        style={{ ...iconBtn, padding: isMobile ? '7px 10px' : '2px 8px', fontSize: 12, color: 'var(--ac-fg-info)' }}>
                        ↑ {t('admin.locationSync.pushButton')}
                      </button>
                    )}
                  </span>
                  <button onClick={() => { setEditId(p.id); setEditName(p.name) }} style={iconBtn} title={t('admin.playerDistribution.rename')}>✎</button>
                  <button onClick={() => { setUploadingPosId(p.id); fileRef.current?.click() }} style={iconBtn} title={t('admin.playerDistribution.uploadBackground')}>🖼</button>
                  {p.backgroundImageUrl && (
                    <button onClick={() => clearBgMut.mutate(p.id)} style={{ ...iconBtn, color: 'var(--ac-fg-danger-strong)' }} title={t('admin.playerDistribution.removeBackground')}>⌫</button>
                  )}
                  <button onClick={() => deleteMut.mutate(p.id)} style={{ ...iconBtn, color: 'var(--ac-fg-danger-strong)' }}>✕</button>
                </>
              )}
            </div>
          ))}
        </div>
        {bgError && <p role="alert" data-testid="area-image-error" className="m-0 text-[13px] text-fg-danger wrap-anywhere">{bgError}</p>}
        {bgSavedAtLocation && <p data-testid="area-image-saved-at-location" className="m-0 text-[13px] text-fg-success-soft">✓ {t('admin.locationSync.floorPlanSavedAtLocation')}</p>}
        <p className="m-0 text-[12px] text-fg-muted">{imageUploadHint(t)}</p>
        <input ref={fileRef} type="file" accept="image/*" className="hidden"
          onChange={e => {
            const file = e.target.files?.[0]
            if (file && uploadingPosId) uploadBgMut.mutate({ id: uploadingPosId, file })
            e.target.value = ''
          }} />
        <div className="flex gap-[8px]">
          <input className={inp} placeholder={t('admin.playerDistribution.areaNamePlaceholder')} value={name} onChange={e => setName(e.target.value)}
            onKeyDown={e => { if (e.key === 'Enter' && name.trim()) createMut.mutate(name.trim()) }} />
          <button onClick={() => { if (name.trim()) createMut.mutate(name.trim()) }}
            className="py-[6px] px-[16px] bg-[#4466ff] border-0 rounded-[8px] text-white cursor-pointer whitespace-nowrap">
            + {t('admin.playerDistribution.add')}
          </button>
        </div>
      </div>
      {/* Im Fenster statt daneben: liegt so im selben Portal über der Areal-Verwaltung */}
      {pushId && <LocationPushDialog slug={slug} positionId={pushId} onClose={() => setPushId(null)} />}
    </Modal>
  )
}
