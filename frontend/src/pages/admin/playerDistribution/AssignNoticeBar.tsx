import { useTranslation } from 'react-i18next'
import { useIsMobile } from '../../../hooks/useIsMobile'
import { useDistribution } from './DistributionContext'

/** Platz oder Zimmer voll usw.: fest im Fenster, damit es auch bei gescrollter Liste zu sehen ist (Handy: über der Leiste).
 *  Kein gemeinsamer Toast: Der Hinweis verschwindet auch mit Esc oder einer neuen Markierung. */
export function AssignNoticeBar() {
  const { t } = useTranslation()
  const isMobile = useIsMobile()
  const { assignNotice, setAssignNotice } = useDistribution()
  if (!assignNotice) return null
  return (
    <div role="alert" data-testid="assign-notice"
      className="fixed left-[50%] [transform:translateX(-50%)] z-90 box-border w-[max-content] max-w-[min(520px,calc(100vw_-_24px))] flex items-center gap-[12px] pt-[10px] pr-[10px] pb-[10px] pl-[16px] rounded-[8px] text-[14px] font-semibold leading-[1.4] text-fg-danger-soft bg-ac-danger-bg border border-ac-danger-solid shadow-[0_6px_24px_rgba(0,0,0,0.5)]" style={{ bottom: isMobile ? 84 : 28 }}>
      <span className="min-w-0 wrap-anywhere">{assignNotice.text}</span>
      <button type="button" onClick={() => setAssignNotice(null)} aria-label={t('admin.playerDistribution.close')} title={t('admin.playerDistribution.close')}
        className="shrink-0 p-0 [background:none] border-0 text-inherit text-[18px] leading-none cursor-pointer" style={{ width: isMobile ? 40 : 28, height: isMobile ? 40 : 28 }}>×</button>
    </div>
  )
}
