import { useNavigate } from 'react-router-dom'
import { useTranslation } from 'react-i18next'
import { isNewItem } from '../../../components/locationSync/LocationPullDialog'
import { useDialogs } from '../../../components/ui/DialogProvider'
import { useIsMobile } from '../../../hooks/useIsMobile'
import { useDistribution } from './DistributionContext'

/** Hinweise unter dem Kopf: Neuerungen im Hub und gespeicherte Informationen der Location */
export function LocationBanners({ onOpenSync }: { onOpenSync: () => void }) {
  const { t } = useTranslation()
  const navigate = useNavigate()
  const isMobile = useIsMobile()
  const { confirm } = useDialogs()
  const { locationDiff, perms, hideNewsMut } = useDistribution()
  if (!locationDiff) return null
  const showStored = locationDiff.hasChanges && !locationDiff.hidden
  const added = showStored ? locationDiff.items.filter(isNewItem).length : 0
  const changed = showStored ? locationDiff.items.length - added : 0

  return (
    <>
      {/* ── Neuerungen im Hub zur Location: geladen wird im Location-Modul ── */}
      {locationDiff.hubNews && locationDiff.locationId && (
        <div data-testid="location-hub-banner" className="bg-ac-indigo-bg border-b border-b-ac-indigo-line-soft py-[8px] px-[16px] flex items-center gap-[12px] shrink-0 flex-wrap">
          <span className="text-fg-indigo text-[13px]">
            ◆ {locationDiff.hubNews.kind === 'update'
              ? t('admin.locationSync.hubBannerUpdate', { name: locationDiff.locationName ?? '' })
              : t('admin.locationSync.hubBannerVariants', { name: locationDiff.locationName ?? '', count: locationDiff.hubNews.count })}
          </span>
          {perms?.isAdmin || perms?.canEditLocations ? (
            <button onClick={() => navigate(`/admin/locations?location=${locationDiff.locationId}`)} data-testid="location-hub-banner-open"
              className="bg-[#4466ff] border border-[#4466ff] rounded-[6px] text-white text-[12px] cursor-pointer" style={{ padding: isMobile ? '8px 14px' : '3px 12px' }}>
              {t('admin.locationSync.hubBannerOpen')}
            </button>
          ) : (
            <span className="text-fg-muted text-[12px]">{t('admin.locationSync.hubBannerNoRight')}</span>
          )}
        </div>
      )}

      {/* ── Gespeicherte Informationen der Location: Neues auffällig, reine Abweichungen (z. B. bewusst behalten) nur dezent ── */}
      {showStored && (
        <div data-testid="location-banner" className="py-[8px] px-[16px] flex items-center gap-[12px] shrink-0 flex-wrap" style={{ background: added ? 'var(--ac-warning-bg)' : 'var(--ac-sunken)', borderBottom: `1px solid ${added ? 'var(--ac-warning-bg-strong)' : 'var(--ac-overlay)'}` }}>
          <span className="text-[13px]" style={{ color: added ? 'var(--ac-fg-warning-bright)' : 'var(--ac-fg-muted)' }}>
            {added ? '⚡ ' : ''}{t('admin.locationSync.bannerStored', { name: locationDiff.locationName ?? '' })}:{' '}
            {[added && t('admin.locationSync.bannerNew', { count: added }), changed && t('admin.locationSync.bannerChanged', { count: changed })].filter(Boolean).join(' · ')}
          </span>
          <button onClick={onOpenSync}
            className="rounded-[6px] text-[12px] cursor-pointer" style={{ padding: isMobile ? '8px 14px' : '3px 12px', background: added ? '#4466ff' : 'var(--ac-overlay)', border: `1px solid ${added ? '#4466ff' : 'var(--ac-line-strong)'}`, color: added ? '#ffffff' : 'var(--ac-fg-normal)' }}>
            {t('admin.locationSync.bannerOpen')}
          </button>
          <button onClick={async () => { if (await confirm({ message: t('admin.locationSync.bannerHideConfirm') })) hideNewsMut.mutate() }}
            disabled={hideNewsMut.isPending} data-testid="location-banner-hide" title={t('admin.locationSync.bannerHideHint')}
            className="ml-auto bg-transparent border border-ac-line-strong rounded-[6px] text-fg-soft text-[12px] cursor-pointer" style={{ padding: isMobile ? '8px 14px' : '3px 12px' }}>
            {t('admin.locationSync.bannerHide')}
          </button>
        </div>
      )}
    </>
  )
}
