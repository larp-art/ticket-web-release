import { useTranslation } from 'react-i18next'
import { useTheme } from '../../../context/ThemeContext'
import { useTickets } from './ticketsContext'
import type { CategoryCounts } from './useEventTickets'
import { SeatBadge } from './ui'

const sum = (counts: Record<string, number>) => Object.values(counts).reduce((a, b) => a + b, 0)

/** Platzanzeige je Ticketkategorie */
export function SeatPanel({ counts }: { counts: CategoryCounts }) {
  const { t } = useTranslation()
  const { data } = useTickets()
  const { applicationEvent } = counts
  if (data.totalCapacity == null) return null
  return (
    <div className="flex-[2] py-2 px-4 rounded-[6px] border" style={{ borderColor: data.showFreeSlots ? 'var(--ac-accent)' : 'var(--ac-line-strong)', background: data.showFreeSlots ? 'var(--ac-info-bg)' : 'var(--ac-raised)' }}>
      <div className="flex justify-between gap-[12px] text-[length:0.72rem] text-fg-muted mb-[6px]">
        <span className="uppercase tracking-[0.05em]">{t('admin.eventTickets.slotDisplay')}</span>
        <span>{t('admin.eventTickets.slotDisplayLegend')}</span>
      </div>
      <table className="w-full border-collapse text-[length:0.82rem]">
        <tbody>
          {Object.entries(data.categories).map(([catId, catName]) => {
            const cap = data.categoryCapacities?.[catId]
            const booked = counts.booked[catId] ?? 0
            const waiting = counts.waitlisted[catId] ?? 0
            const pending = counts.pending[catId] ?? 0
            // Rot: echt überbucht (mehr bestätigte als Plätze). Gelb: nur über die Warteliste überbucht
            // (belegt + wartend > Plätze). Volle Kategorie ohne Warteliste: nur fett, ohne Farbe.
            const over = cap != null && booked > cap
            const waitOver = !over && cap != null && waiting > 0 && booked + waiting > cap
            const full = cap != null && booked === cap
            const color = over ? 'var(--ac-attention)' : waitOver ? 'var(--ac-warning-light)' : 'var(--ac-inverse)'
            return (
              <tr key={catId} style={over ? { background: 'color-mix(in srgb, var(--ac-attention) 9%, transparent)' } : waitOver ? { background: 'color-mix(in srgb, var(--ac-warning-light) 8%, transparent)' } : undefined}
                title={over ? t('admin.eventTickets.overbookedTitle', { count: booked - cap! })
                  : waitOver ? t('admin.eventTickets.waitlistOverTitle', { count: booked + waiting - cap! }) : undefined}>
                <td className="pr-[12px] pb-[2px] whitespace-nowrap" style={{ color: over ? 'var(--ac-fg-attention)' : waitOver ? 'var(--ac-fg-warning)' : 'var(--ac-fg-soft)' }}>{catName}</td>
                {/* Hinweise in eigener Spalte, damit die Zahlen rechts bündig bleiben */}
                <td className="text-right whitespace-nowrap pr-[10px]">
                  {over && <SeatBadge color="var(--ac-attention)">{t('admin.eventTickets.overbooked', { count: booked - cap! })}</SeatBadge>}
                  {waiting > 0 && <SeatBadge color="var(--ac-warning-light)">{t('admin.eventTickets.waitlistedCount', { count: waiting })}</SeatBadge>}
                </td>
                <td className="text-right whitespace-nowrap tabular-nums" style={{ color, fontWeight: over || waitOver || full ? 700 : 400 }}>
                  {/* Bewerbungsveranstaltung: "belegt" enthält die eingegangenen schon nicht (bestätigt / alle Bewerbungen / Plätze) */}
                  {applicationEvent ? booked : booked - pending}/{applicationEvent ? booked + pending + waiting : booked + waiting}{cap != null ? `/${cap}` : ''}
                </td>
              </tr>
            )
          })}
        </tbody>
        <tfoot>
          <tr className="border-t border-t-ac-line">
            <td className="text-fg-muted pr-[12px] pt-[4px] text-[length:0.78rem]">{t('admin.eventTickets.total')}</td>
            <td />
            <td className="text-fg-strong text-right pt-[4px] font-semibold tabular-nums">
              {(() => {
                const booked = sum(counts.booked)
                const pending = sum(counts.pending)
                const waiting = sum(counts.waitlisted)
                return applicationEvent
                  ? `${booked}/${booked + pending + waiting}/${data.totalCapacity}`
                  : `${booked - pending}/${booked + waiting}/${data.totalCapacity}`
              })()}
            </td>
          </tr>
        </tfoot>
      </table>
    </div>
  )
}

/** Belegung der Zusatzbuchungen, bei Überbuchung mit Knopf zum Auflösen */
export function AddonCapacityPanel() {
  const { t } = useTranslation()
  const { isLight } = useTheme()
  const { data, rights, mutations } = useTickets()
  if (Object.keys(data.additionalBookings).length === 0) return null
  return (
    <div className="flex-1 py-2 px-4 rounded-[6px] border" style={{ borderColor: isLight ? '#cccccc' : 'var(--ac-line-strong)', background: isLight ? '#f5f5f5' : 'var(--ac-raised)' }}>
      <div className="text-[length:0.72rem] text-fg-muted uppercase tracking-[0.05em] mb-[6px]">
        {t('admin.eventTickets.addonBookings')}
      </div>
      <table className="w-full border-collapse text-[length:0.82rem]">
        <tbody>
          {Object.entries(data.additionalBookings).map(([id, name]) => {
            const cap = data.addonCapacities?.[id]
            const bookedCount = cap?.bookedCount ?? 0
            const waitlistedCount = cap?.waitlistedCount ?? 0
            // Farben wie in der Platzanzeige: rot = echt überbucht, gelb = nur mit der Warteliste über der Grenze, voll = fett
            const total = cap?.totalCapacity ?? null
            const overCount = total != null ? bookedCount - total : 0
            const over = overCount > 0
            const waitOver = !over && total != null && waitlistedCount > 0 && bookedCount + waitlistedCount > total
            const full = total != null && bookedCount === total
            const color = over ? 'var(--ac-attention)' : waitOver ? 'var(--ac-warning-light)' : (isLight ? '#222222' : 'var(--ac-inverse)')
            return (
              <tr key={id} style={over ? { background: 'color-mix(in srgb, var(--ac-attention) 9%, transparent)' } : waitOver ? { background: 'color-mix(in srgb, var(--ac-warning-light) 8%, transparent)' } : undefined}
                title={over ? t('admin.eventTickets.overbookedTitle', { count: overCount })
                  : waitOver ? t('admin.eventTickets.waitlistOverTitle', { count: bookedCount + waitlistedCount - total! }) : undefined}>
                <td className="pr-[12px] pb-[2px] whitespace-nowrap" style={{ color: over ? 'var(--ac-fg-attention)' : waitOver ? 'var(--ac-fg-warning)' : (isLight ? '#555555' : 'var(--ac-fg-soft)') }}>{name}</td>
                <td className="text-right whitespace-nowrap pr-[10px]">
                  {over && <SeatBadge color="var(--ac-attention)">{t('admin.eventTickets.overbooked', { count: overCount })}</SeatBadge>}
                  {waitlistedCount > 0 && <SeatBadge color={isLight ? '#a07a10' : 'var(--ac-warning-light)'}>{t('admin.eventTickets.waitlistedCount', { count: waitlistedCount })}</SeatBadge>}
                  {over && rights.canOverbook && (
                    <button onClick={() => mutations.resolveAddonOverbooking(id, name)} title={t('admin.eventTickets.addonResolveTitle', { count: overCount })}
                      className="ml-[4px] text-[length:0.68rem] font-normal py-0 px-[5px] rounded-[4px] border border-ac-attention/53 bg-transparent text-fg-attention cursor-pointer">
                      {t('admin.eventTickets.addonResolveShort')}
                    </button>
                  )}
                </td>
                <td className="text-right whitespace-nowrap tabular-nums" style={{ color, fontWeight: over || waitOver || full ? 700 : 400 }}>
                  {bookedCount}{total != null ? `/${total}` : ''}
                </td>
              </tr>
            )
          })}
        </tbody>
      </table>
    </div>
  )
}
