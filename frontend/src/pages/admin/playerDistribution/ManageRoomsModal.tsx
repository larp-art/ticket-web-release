import { useState } from 'react'
import { useMutation, useQueryClient } from '@tanstack/react-query'
import { useTranslation } from 'react-i18next'
import { apiClient } from '../../../api/client'
import MaterialIcon from '../../../components/MaterialIcon'
import Modal, { modalButtonClass } from '../../../components/ui/Modal'
import { useIsMobile } from '../../../hooks/useIsMobile'
import { EMPTY_ROOM_FORM } from './helpers'
import type { Position, Room, RoomFormData } from './types'

const rfInp = 'bg-ac-sunken border border-ac-line rounded px-2 py-[5px] text-sm text-fg-strong outline-none focus:border-ac-accent'

// Eigene Komponente auf Modulebene, sonst verlieren die Felder bei jeder Eingabe den Fokus
function RoomFormRow({ f, setF, positions }: {
  f: RoomFormData
  setF: (v: RoomFormData) => void
  positions: Position[]
}) {
  const { t } = useTranslation()
  const isMobile = useIsMobile()
  return (
    <div className="grid gap-[6px]" style={{ gridTemplateColumns: isMobile ? 'minmax(0,1fr) 64px' : '1fr 60px 140px' }}>
      <input className={rfInp} placeholder={t('admin.playerDistribution.roomNamePlaceholder')} value={f.name}
        onChange={e => setF({ ...f, name: e.target.value })} />
      <input className={rfInp} type="number" min={1} placeholder={t('admin.playerDistribution.beds')} value={f.bedCount}
        onChange={e => setF({ ...f, bedCount: Number(e.target.value) })} />
      <select className={rfInp} value={f.positionId}
        onChange={e => setF({ ...f, positionId: e.target.value })}
        style={isMobile ? { gridColumn: '1 / -1' } : undefined}>
        <option value="">{t('admin.playerDistribution.areaPlaceholder')}</option>
        {positions.map(p => <option key={p.id} value={p.id}>{p.name}</option>)}
      </select>
      <input className={rfInp} placeholder={t('admin.playerDistribution.positionDetailPlaceholder')} value={f.positionDetail}
        onChange={e => setF({ ...f, positionDetail: e.target.value })}
        style={{ gridColumn: '1 / -1' }} />
    </div>
  )
}

/** Zimmer anlegen, bearbeiten und löschen */
export function ManageRoomsModal({ slug, rooms, positions, onClose }: {
  slug: string
  rooms: Room[]
  positions: Position[]
  onClose: () => void
}) {
  const { t } = useTranslation()
  const qc = useQueryClient()
  const key = ['distribution', slug]
  const [form, setForm] = useState<RoomFormData>(EMPTY_ROOM_FORM)
  const [editId, setEditId] = useState<string | null>(null)
  const [editForm, setEditForm] = useState<RoomFormData>(EMPTY_ROOM_FORM)
  const isMobile = useIsMobile()

  const createMut = useMutation({
    mutationFn: () => apiClient.post(`/events/${slug}/distribution/rooms`, {
      name: form.name, bedCount: Number(form.bedCount),
      positionId: form.positionId || null, positionDetail: form.positionDetail || null,
    }),
    onSuccess: () => { qc.invalidateQueries({ queryKey: key }); setForm(EMPTY_ROOM_FORM) },
  })
  const updateMut = useMutation({
    mutationFn: () => apiClient.put(`/events/${slug}/distribution/rooms/${editId}`, {
      name: editForm.name, bedCount: Number(editForm.bedCount),
      positionId: editForm.positionId || null, positionDetail: editForm.positionDetail || null,
    }),
    onSuccess: () => { qc.invalidateQueries({ queryKey: key }); setEditId(null) },
  })
  const deleteMut = useMutation({
    mutationFn: (id: string) => apiClient.delete(`/events/${slug}/distribution/rooms/${id}`),
    onSuccess: () => qc.invalidateQueries({ queryKey: key }),
  })

  return (
    <Modal title={t('admin.playerDistribution.manageRoomsTitle')} size="md" closeOnBackdrop={false} closeOnEscape={false} onClose={onClose}
      footer={<button type="button" onClick={onClose} className={modalButtonClass('secondary')}>{t('admin.playerDistribution.close')}</button>}>
      <div className="flex flex-col gap-[16px]">
        <div className="flex flex-col gap-[6px]">
          {rooms.length === 0 && <p className="text-fg-faint text-[13px]">{t('admin.playerDistribution.noRoomsYet')}</p>}
          {rooms.map(r => {
            const posName = positions.find(p => p.id === r.positionId)?.name
            return (
              <div key={r.id}>
                {editId === r.id ? (
                  <div className="p-[10px] bg-ac-sunken rounded-[8px] border border-ac-line-soft flex flex-col gap-[8px]">
                    <RoomFormRow f={editForm} setF={setEditForm} positions={positions} />
                    <div className="flex gap-[8px]">
                      <button onClick={() => updateMut.mutate()} className="py-[4px] px-[14px] bg-[#4466ff] border-0 rounded-[6px] text-white cursor-pointer text-[13px]">{t('admin.playerDistribution.save')}</button>
                      <button onClick={() => setEditId(null)} className="py-[4px] px-[10px] bg-ac-line-soft border border-ac-line-strong rounded-[6px] text-fg-soft cursor-pointer text-[13px]">{t('admin.playerDistribution.cancel')}</button>
                    </div>
                  </div>
                ) : (
                  <div className="flex items-center gap-[8px] py-[6px] px-[4px] border-b border-b-ac-overlay">
                    <span className="flex-1 text-fg-normal text-[13px]">
                      {r.name}
                      {posName && <span className="text-fg-faint ml-[6px]">({posName})</span>}
                      {r.positionDetail && <span className="text-fg-faint ml-[4px]">{r.positionDetail}</span>}
                    </span>
                    <span className="text-fg-dim text-[11px] whitespace-nowrap">{r.bedCount} {t('admin.playerDistribution.slotsAbbrev')}</span>
                    {r.x != null && <span className="text-fg-muted inline-flex"><MaterialIcon name="location_on" size={14} title={t('admin.playerDistribution.onMap')} /></span>}
                    <button onClick={() => { setEditId(r.id); setEditForm({ name: r.name, bedCount: r.bedCount, positionId: r.positionId || '', positionDetail: r.positionDetail || '' }) }}
                      className="bg-ac-line-soft border border-ac-line-mid rounded-[6px] text-fg-muted cursor-pointer text-[12px]" style={{ padding: isMobile ? '7px 10px' : '3px 8px' }}>✎</button>
                    <button onClick={() => deleteMut.mutate(r.id)}
                      className="bg-ac-line-soft border border-ac-line-mid rounded-[6px] text-fg-danger-strong cursor-pointer text-[12px]" style={{ padding: isMobile ? '7px 10px' : '3px 8px' }}>✕</button>
                  </div>
                )}
              </div>
            )
          })}
        </div>
        <div className="p-[12px] bg-ac-sunken rounded-[8px] border border-ac-line-soft flex flex-col gap-[8px]">
          <p className="m-0 text-[11px] text-fg-faint">{t('admin.playerDistribution.newRoomTitle')}</p>
          <RoomFormRow f={form} setF={setForm} positions={positions} />
          <button onClick={() => { if (form.name.trim()) createMut.mutate() }}
            className="self-start py-[6px] px-[16px] bg-[#4466ff] border-0 rounded-[8px] text-white cursor-pointer">
            + {t('admin.playerDistribution.add')}
          </button>
        </div>
      </div>
    </Modal>
  )
}
