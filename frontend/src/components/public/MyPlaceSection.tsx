import { useState } from 'react'
import { useTranslation } from 'react-i18next'
import { useQuery } from '@tanstack/react-query'
import { apiClient } from '../../api/client'
import type { ApiError } from '../../types'
import { errorText } from '../../utils/errorText'
import { AreaMap, targetOf, type WayfindingArea, type WayfindingPlace } from '../admin/WayfindingMap'

// „Meine Buchung“: der eigene Platz auf dem Plan, mit Detailplan aus dem Addon Zeltplaner (Server: TicketPortalController.SitePlan).
// Ohne Addon oder ohne Platz liefert der Server 404, dann bleibt der Abschnitt weg. Gruppenplaner der Fläche öffnen von hier den
// Detailplaner; die Freigabe dafür stellt der Server befristet aus.

interface MyPlace { area: WayfindingArea; place: WayfindingPlace; groupPlanner: boolean }

export default function MyPlaceSection({ email, code }: { email: string; code: string }) {
  const { t } = useTranslation()
  const [open, setOpen] = useState(false)
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState<string | null>(null)
  const q = useQuery({
    queryKey: ['my-booking-site-plan', email, code],
    queryFn: () => apiClient.get<MyPlace>('/ticket-portal/my-booking/site-plan', { params: { email, code } }).then(r => r.data),
    retry: false,
    staleTime: 60_000,
  })
  if (!q.data) return null
  const { area, place, groupPlanner } = q.data
  const target = targetOf(place, area)

  async function openPlanner() {
    setBusy(true)
    setError(null)
    // Neuer Tab, damit „Meine Buchung“ offen bleibt (ohne Code in der Adresse ginge sie sonst verloren). Das Fenster entsteht
    // schon beim Klick, nach dem Warten auf den Server hielte der Browser es für ein Werbefenster.
    const tab = window.open('', '_blank')
    try {
      const res = await apiClient.post<{ url: string }>('/ticket-portal/my-booking/tent-planner', { email, code })
      // Nur Pfade der eigenen Seite (der Server liefert sie so), keine fremden Adressen
      const url = res.data.url
      if (!url.startsWith('/') || url.startsWith('//')) { tab?.close(); return }
      if (tab) { tab.opener = null; tab.location.href = url } else window.location.assign(url)
    } catch (e: unknown) {
      tab?.close()
      setError(errorText(e) ?? ((e as ApiError).response?.status === 429 ? t('public.myBooking.place.tooMany') : t('public.myBooking.place.plannerFailed')))
    } finally {
      setBusy(false)
    }
  }

  return (
    <div className="mt-4 pt-4 border-t border-border" data-testid="my-place">
      <div className="flex items-center gap-2 flex-wrap">
        <div className="min-w-0">
          <h3 className="font-heading text-[1rem] m-0">{t('public.myBooking.place.title')}</h3>
          <p className="text-sm m-0 text-muted wrap-anywhere">{area.name} · {place.label}</p>
        </div>
        <span className="ml-auto flex gap-2 flex-wrap">
          {groupPlanner && (
            <button type="button" onClick={openPlanner} disabled={busy} data-testid="open-tent-planner"
              className="px-4 py-2 bg-red rounded text-white text-sm font-semibold border-0 cursor-pointer disabled:opacity-60">
              {busy ? t('public.myBooking.place.opening') : t('public.myBooking.place.planTents')}
            </button>
          )}
          <button type="button" onClick={() => setOpen(o => !o)} aria-expanded={open} data-testid="toggle-my-place"
            className="px-4 py-2 rounded text-sm border border-border bg-transparent cursor-pointer">
            {open ? t('public.myBooking.place.hide') : t('public.myBooking.place.show')}
          </button>
        </span>
      </div>
      {groupPlanner && <p className="text-[0.8rem] text-muted mt-1 mb-0">{t('public.myBooking.place.plannerHint')}</p>}
      {error && <p className="text-sm text-[#f66] mt-1 mb-0">{error}</p>}
      {open && (
        <div className="mt-3 flex flex-col gap-2 rounded-[8px] p-2 text-[#e8e8e8] bg-[#141414] h-[min(70vh,640px)]">
          <AreaMap area={area} target={target} highlightShapeId={place.shapeId} highlightRoomId={place.roomId}
            areaSelect={null} notOnMap={!target} />
        </div>
      )}
    </div>
  )
}
