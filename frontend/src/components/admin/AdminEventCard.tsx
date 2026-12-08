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
      style={{
        background: 'var(--ac-141414,#141414)',
        border: '1px solid var(--ac-2a2a2a,#2a2a2a)',
        borderRadius: 10,
        padding: isMobile ? '0.9rem 1rem' : '1.1rem 1.4rem',
        cursor: 'pointer',
        display: 'flex',
        alignItems: 'center',
        gap: isMobile ? 12 : 20,
        transition: 'border-color 0.15s',
      }}
      onMouseEnter={e => (e.currentTarget.style.borderColor = 'var(--ac-4466ff,#4466ff)')}
      onMouseLeave={e => (e.currentTarget.style.borderColor = 'var(--ac-2a2a2a,#2a2a2a)')}
    >
      <div style={{ flexShrink: 0, textAlign: 'center', minWidth: 54 }}>
        <div style={{ fontSize: 22, fontWeight: 700, color: 'var(--acf-e8e8e8,#e8e8e8)', lineHeight: 1 }}>
          {eventDate(ev.startDate).toLocaleDateString(uiLocale(), { day: '2-digit' })}
        </div>
        <div style={{ fontSize: 11, color: 'var(--acf-555555,#555555)', marginTop: 2 }}>
          {eventDate(ev.startDate).toLocaleDateString(uiLocale(), { month: 'short', year: '2-digit' })}
        </div>
      </div>

      {!isMobile && <div style={{ width: 1, height: 40, background: 'var(--ac-222222,#222222)', flexShrink: 0 }} />}

      <div style={{ flex: 1, minWidth: 0 }}>
        <div style={{ fontSize: '1rem', fontWeight: 600, color: 'var(--acf-e8e8e8,#e8e8e8)', marginBottom: 2, overflowWrap: 'anywhere' }}>
          {ev.title}
        </div>
        <div style={{ fontSize: '0.8rem', color: 'var(--acf-555555,#555555)' }}>
          {eventDate(ev.startDate).toLocaleDateString(uiLocale())}
          {' – '}
          {eventDate(ev.endDate).toLocaleDateString(uiLocale())}
        </div>
      </div>

      <div style={{ flexShrink: 0, textAlign: 'right' }}>
        <div style={{ fontSize: 20, fontWeight: 700, color: activeCount > 0 ? 'var(--acf-88aaff,#88aaff)' : 'var(--acf-333333,#333333)' }}>
          {activeCount}
        </div>
        <div style={{ fontSize: 10, color: 'var(--acf-444444,#444444)', marginTop: 1 }}>{t('admin.common.participants')}</div>
      </div>

      {isMobile ? <span aria-hidden style={{ color: 'var(--acf-88aaff,#88aaff)', fontSize: 20, flexShrink: 0 }}>›</span> : <div style={{
        flexShrink: 0, padding: '6px 16px', background: 'var(--ac-1a2a4a,#1a2a4a)',
        border: '1px solid var(--ac-2a4a8a,#2a4a8a)', borderRadius: 8,
        color: 'var(--acf-88aaff,#88aaff)', fontSize: 13, fontWeight: 600,
      }}>
        {t('admin.common.open')} →
      </div>}
    </div>
  )
}
