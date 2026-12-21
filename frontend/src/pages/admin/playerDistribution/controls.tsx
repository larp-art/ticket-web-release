import { useTranslation } from 'react-i18next'
import { useIsMobile } from '../../../hooks/useIsMobile'
import { uploadErrorText } from '../../../utils/uploadCheck'
import { useDistribution } from './DistributionContext'
import { SEARCH_COLOR, UploadRejected } from './helpers'
import { btnBase } from './styles'

// Bedienelemente, die in Block- und Kartenansicht gleich vorkommen

export function SearchInput() {
  const { t } = useTranslation()
  const isMobile = useIsMobile()
  const { searchTerm, setSearchTerm } = useDistribution()
  return (
    <input
      placeholder={t('admin.playerDistribution.searchParticipants')}
      value={searchTerm}
      onChange={e => setSearchTerm(e.target.value)}
      className="bg-ac-sunken! border! rounded-[6px] text-fg-normal! [outline:none]" style={{ padding: isMobile ? '8px 10px' : '4px 10px', fontSize: isMobile ? 16 : 12, width: isMobile ? '100%' : 180, borderColor: searchTerm ? SEARCH_COLOR : 'var(--at-border)' }}
    />
  )
}

export function PlanUploadButton() {
  const { t } = useTranslation()
  const { planMut, planFileRef } = useDistribution()
  return (
    <button onClick={() => planFileRef.current?.click()} disabled={planMut.isPending} data-testid="plan-upload"
      className="py-[8px] px-[20px] bg-[#4466ff] border-0 rounded-[8px] text-white cursor-pointer" style={{ opacity: planMut.isPending ? 0.6 : 1 }}>
      {planMut.isPending ? t('admin.playerDistribution.loading') : t('admin.playerDistribution.uploadPlan')}
    </button>
  )
}

export function DrawPlanButton() {
  const { t } = useTranslation()
  const { drawPlanMut, selectedPosition, data } = useDistribution()
  const planArea = selectedPosition ?? data.positions[0]
  return (
    <button onClick={() => drawPlanMut.mutate(planArea?.id)} disabled={drawPlanMut.isPending} style={btnBase} data-testid="draw-plan">
      ✎ {t('admin.playerDistribution.drawPlan')}
    </button>
  )
}

export function PlanError() {
  const { t } = useTranslation()
  const { planMut } = useDistribution()
  if (!planMut.isError) return null
  return (
    <p role="alert" className="m-0 text-[13px] text-fg-danger wrap-anywhere">
      {/* Fehler vom Server haben eine Antwort, die eigene Prüfung bringt ihren Text mit */}
      {planMut.error instanceof UploadRejected ? planMut.error.message : uploadErrorText(planMut.error, t, t('admin.playerDistribution.uploadPlanFailed'))}
    </p>
  )
}

/** Unsichtbares Dateifeld hinter „Grundriss hochladen“ */
export function PlanFileInput() {
  const { planMut, planFileRef, selectedPosition, data } = useDistribution()
  return (
    <input ref={planFileRef} type="file" accept="image/*" className="hidden" data-testid="plan-file"
      onChange={e => {
        const file = e.target.files?.[0]
        // Gewähltes Areal ohne Bild, sonst das erste ohne Bild, sonst ein neues
        const target = selectedPosition && !selectedPosition.backgroundImageUrl ? selectedPosition : data.positions.find(p => !p.backgroundImageUrl)
        if (file) planMut.mutate({ file, positionId: target?.id })
        e.target.value = ''
      }} />
  )
}
