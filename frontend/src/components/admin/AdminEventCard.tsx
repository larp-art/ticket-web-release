import { useTranslation } from 'react-i18next'
import { TicketEventSummary, countActiveRegistrations } from '../../hooks/useTicketManagementEvents'
import { useIsMobile } from '../../hooks/useIsMobile'
import { eventDate } from '../../utils/eventDate'
import { uiLocale } from '../../utils/format'

interface Props {
  event: TicketEventSummary
  onClick: () => void
}

export default function AdminEventCard({ event: ev, onClick }: Props) {
  const { t } = useTranslation()
  const activeCount = countActiveRegistrations(ev)
  // Handy: schmaler Rand, ohne Trennstrich und „Öffnen“-Knopf (die ganze Karte ist anklickbar)
  const isMobile = useIsMobile()

  return (
    <div
      onClick={onClick}
      className="bg-ac-surface border border-ac-line-soft rounded-[10px] cursor-pointer flex items-center [transition:border-color_0.15s] hover:border-ac-accent" style={{ padding: isMobile ? '0.9rem 1rem' : '1.1rem 1.4rem', gap: isMobile ? 12 : 20 }}
    >
      <div className="shrink-0 text-center min-w-[54px]">
        <div className="text-[22px] font-bold text-fg-strong leading-none">
          {eventDate(ev.startDate).toLocaleDateString(uiLocale(), { day: '2-digit' })}
        </div>
        <div className="text-[11px] text-fg-faint mt-[2px]">
          {eventDate(ev.startDate).toLocaleDateString(uiLocale(), { month: 'short', year: '2-digit' })}
        </div>
      </div>

      {!isMobile && <div className="w-[1px] h-[40px] bg-ac-overlay shrink-0" />}

      <div className="flex-1 min-w-0">
        <div className="text-[length:1rem] font-semibold text-fg-strong mb-[2px] wrap-anywhere">
          {ev.title}
        </div>
        <div className="text-[length:0.8rem] text-fg-faint">
          {eventDate(ev.startDate).toLocaleDateString(uiLocale())}
          {' – '}
          {eventDate(ev.endDate).toLocaleDateString(uiLocale())}
        </div>
      </div>

      <div className="shrink-0 text-right">
        <div className="text-[20px] font-bold" style={{ color: activeCount > 0 ? 'var(--ac-fg-info)' : 'var(--ac-fg-dim)' }}>
          {activeCount}
        </div>
        <div className="text-[10px] text-fg-dim mt-[1px]">{t('admin.common.participants')}</div>
      </div>

      {isMobile ? <span aria-hidden className="text-fg-info text-[20px] shrink-0">›</span> : <div className="shrink-0 py-[6px] px-[16px] bg-ac-info-bg-strong border border-ac-info-strong rounded-[8px] text-fg-info text-[13px] font-semibold">
        {t('admin.common.open')} →
      </div>}
    </div>
  )
}
