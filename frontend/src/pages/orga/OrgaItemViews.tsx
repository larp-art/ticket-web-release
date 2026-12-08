import { useTranslation } from 'react-i18next'
import Lightbox from 'yet-another-react-lightbox'
import 'yet-another-react-lightbox/styles.css'
import { ITEM_ICON, formatSize, useOrgaImage, type OrgaItemSummary } from './orgaApi'
import { uiLocale } from '../../utils/format'

// Ein Item als Listenzeile (Text) — Klick öffnet es; stopPropagation, damit der Klick nicht
// zusätzlich das umgebende Widget (→ Themenbereich) öffnet.
export function ItemRow({ item, onOpen, actions }: {
  item: OrgaItemSummary
  onOpen: (item: OrgaItemSummary) => void
  actions?: React.ReactNode
}) {
  const { t } = useTranslation()
  return (
    <div className="flex items-center gap-2 px-2 py-[6px] max-md:py-2 rounded group/item hover:bg-[var(--at-surface2)]">
      <button type="button" onClick={e => { e.stopPropagation(); onOpen(item) }}
        className="flex items-center gap-2 flex-1 min-w-0 text-left bg-transparent border-0 p-0 cursor-pointer"
        style={{ color: 'var(--at-text)' }}
        title={t(`orga.itemTypes.${item.type}`)}>
        <span aria-hidden="true">{ITEM_ICON[item.type]}</span>
        <span className="truncate text-sm">{item.title}</span>
        {item.description && <span className="truncate text-xs hidden sm:inline" style={{ color: 'var(--at-muted)' }}>· {item.description}</span>}
      </button>
      <span className="text-[0.7rem] whitespace-nowrap" style={{ color: 'var(--at-muted)' }}>
        {new Date(item.lastUsedAt ?? item.updatedAt).toLocaleDateString(uiLocale())}
      </span>
      {actions}
    </div>
  )
}

// Ein Item als Kachel — Bilder mit Vorschau, sonst großes Symbol.
export function ItemTile({ item, onOpen, actions, size = 'sm' }: {
  item: OrgaItemSummary
  onOpen: (item: OrgaItemSummary) => void
  actions?: React.ReactNode
  size?: 'sm' | 'lg'
}) {
  const { t } = useTranslation()
  // Bilder und draw.io-Diagramme (PNG-Vorschau, sobald einmal gespeichert)
  const hasPreview = item.type === 'image' || (item.type === 'drawio' && !!item.fileName)
  const { data: src } = useOrgaImage(hasPreview ? item.id : null)
  return (
    <div className="relative rounded overflow-hidden flex flex-col"
      style={{ border: '1px solid var(--at-border)', background: 'var(--at-surface2)' }}>
      <button type="button" onClick={e => { e.stopPropagation(); onOpen(item) }}
        className="flex flex-col items-stretch text-left bg-transparent border-0 p-0 cursor-pointer w-full"
        style={{ color: 'var(--at-text)' }} title={item.title}>
        <span className="flex items-center justify-center overflow-hidden"
          style={{ aspectRatio: size === 'lg' ? '4/3' : '1/1', background: 'var(--at-bg)' }}>
          {src
            ? <img src={src} alt="" className="w-full h-full object-cover" />
            : <span className={size === 'lg' ? 'text-[2.4rem]' : 'text-[1.6rem]'} aria-hidden="true">{ITEM_ICON[item.type]}</span>}
        </span>
        <span className={`px-2 py-1 truncate ${size === 'lg' ? 'text-sm' : 'text-[0.72rem]'}`}>{item.title}</span>
        {size === 'lg' && (
          <span className="px-2 pb-2 text-[0.7rem] truncate" style={{ color: 'var(--at-muted)' }}>
            {t(`orga.itemTypes.${item.type}`)}{item.fileSizeBytes ? ` · ${formatSize(item.fileSizeBytes)}` : ''}
          </span>
        )}
      </button>
      {actions && <div className="flex gap-1 justify-end px-1 pb-1">{actions}</div>}
    </div>
  )
}

export function OrgaImageLightbox({ item, onClose }: { item: OrgaItemSummary | null; onClose: () => void }) {
  const { data: src } = useOrgaImage(item?.id ?? null)
  return (
    <Lightbox open={!!item && !!src} close={onClose}
      slides={src ? [{ src, alt: item?.title }] : []}
      carousel={{ finite: true }}
      render={{ buttonPrev: () => null, buttonNext: () => null }} />
  )
}
