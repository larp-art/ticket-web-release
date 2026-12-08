import { useState } from 'react'
import { useTranslation } from 'react-i18next'
import MediaPickerModal from '../MediaPickerModal'
import { heroObjectPosition } from '../../utils/heroImage'

// Bühnen-/Titelbild mit Mediathek-Auswahl, Vorschau und vertikalem Verschieben des Ausschnitts
// (object-position). Genutzt von CMS-Seiten (Bühnen-Layout) und Veranstaltungen (Titelbild der Eventseite).
// label="" blendet die Überschrift aus (wenn die Zeile drumherum schon beschriftet ist), ariaLabel benennt dann das Eingabefeld.
// relativeOffset: Vorschau wie die Eventseite (utils/heroImage, Prozent statt Pixel); CMS-Seiten verschieben weiter in Pixeln.
export default function HeroImageField({ value, onChange, offsetY, onOffsetChange, label, ariaLabel, hint, relativeOffset = false, disabled = false }: {
  value: string
  onChange: (url: string) => void
  offsetY: number
  onOffsetChange: (offset: number) => void
  label?: string
  ariaLabel?: string
  hint?: string
  relativeOffset?: boolean
  disabled?: boolean
}) {
  const { t } = useTranslation()
  const [open, setOpen] = useState(false)
  return (
    <div>
      {label !== '' && <span className="text-xs text-muted">{label ?? t('admin.pages.heroImage')}</span>}
      <div className="flex gap-[0.4rem] items-center mt-1">
        <input value={value} disabled={disabled} aria-label={ariaLabel || label || t('admin.pages.heroImage')}
          className="block flex-1 min-w-0 px-[0.55rem] py-[0.55rem] bg-[color:var(--ac-1a1a1a,#1a1a1a)] border border-[color:var(--ac-444444,#444444)] rounded text-[color:var(--acf-e8e8e8,#e8e8e8)] text-sm mt-0"
          placeholder="https://..." onChange={e => onChange(e.target.value)} />
        <button type="button" onClick={() => setOpen(true)} disabled={disabled}
          className="px-3 py-2 bg-[color:var(--ac-1a1a1a,#1a1a1a)] border border-[color:var(--ac-444444,#444444)] rounded text-[color:var(--acf-aaaaaa,#aaaaaa)] cursor-pointer text-xs whitespace-nowrap">
          📂 {t('admin.pages.mediaLibrary')}
        </button>
        {value && (
          <button type="button" onClick={() => { onChange(''); onOffsetChange(0) }} disabled={disabled}
            title={t('admin.pages.removeImage')} aria-label={t('admin.pages.removeImage')}
            className="px-3 py-2 bg-[color:var(--ac-1a1a1a,#1a1a1a)] border border-[color:var(--ac-444444,#444444)] rounded text-[color:var(--acf-aaaaaa,#aaaaaa)] cursor-pointer text-xs">
            ✕
          </button>
        )}
      </div>
      {hint && <p className="text-[0.78rem] text-[color:var(--acf-888888,#888888)] mt-1 mb-0">{hint}</p>}
      {value && (
        <>
          <img src={value} alt="" className="mt-2 h-[140px] w-full rounded object-cover max-w-full block"
            style={{ objectPosition: relativeOffset ? heroObjectPosition(offsetY) : `50% calc(50% + ${offsetY}px)` }} />
          <div className="flex items-center gap-2 mt-2">
            <span className="text-xs text-muted whitespace-nowrap">{t('admin.pages.moveImage')}</span>
            <input type="range" min={-300} max={300} step={5} value={offsetY} disabled={disabled}
              aria-label={t('admin.pages.moveImage')}
              onChange={e => onOffsetChange(+e.target.value)} className="flex-1 min-w-0" />
            <input type="number" min={-300} max={300} value={offsetY} disabled={disabled}
              onChange={e => onOffsetChange(Math.max(-300, Math.min(300, +e.target.value)))}
              className="w-[70px] px-2 py-1 bg-[color:var(--ac-1a1a1a,#1a1a1a)] border border-[color:var(--ac-444444,#444444)] rounded text-[color:var(--acf-e8e8e8,#e8e8e8)] text-xs" />
            {!relativeOffset && <span className="text-xs text-muted">{t('common.units.px')}</span>}
          </div>
          <p className="text-[0.7rem] text-muted mt-1">
            {t('admin.pages.moveImageHint')}
          </p>
        </>
      )}
      {open && (
        <MediaPickerModal onSelect={url => { onChange(url); setOpen(false) }} onClose={() => setOpen(false)} />
      )}
    </div>
  )
}
