import { useState } from 'react'
import { useTranslation } from 'react-i18next'
import RichTextEditor from './RichTextEditor'
import MediaPickerModal from './MediaPickerModal'
import { usePluginInstalled } from '../hooks/usePlugins'
import { useAddonWidgetCatalogs } from '../hooks/useAddonWidgets'
import { AddonWidgetEditor } from './AddonWidget'
import { usePublishedEvents } from './EventsList'
import { eventDate, eventEnded } from '../utils/eventDate'
import { parseBlocks, withEventsList, imageAspectRatio, imageGalleryOf, imagesOf, GALLERY_AUTOPLAY_MAX, GALLERY_AUTOPLAY_MIN, MAX_GALLERY_IMAGES, MAX_IMAGES_PER_BLOCK, resolveClickAction } from '../types/blocks'
import type { AddonWidgetBlock, Block, BlockType, BlockWidth, CenteredTextBlock, EventsListBlock, GalleryBlock, ImageAlign, ImageBlock, ImageClickAction, ImageFormat, ImageGalleryBlock, ImageGalleryColumns, ImageGalleryDisplay, ImageGalleryFormat, ImageGalleryItem, ImageItem, ImageShadow, ImageSize, ImageTextPosition, PortraitBlock, PortraitClickAction, PortraitImageFormat, RichTextBlock, ShopTeaserBlock, SocialLink, SocialLinksBlock, SocialPlatform } from '../types/blocks'
import { uiLocale } from '../utils/format'
import { useDialogs } from './ui/DialogProvider'

const BLOCK_TYPES: BlockType[] = ['richtext', 'image', 'image-gallery', 'centered-text', 'portrait', 'events-list', 'social-links', 'gallery', 'shop', 'addon-widget']
const WIDTH_VALUES: BlockWidth[] = ['full', '1/2', '1/3', '1/4']

interface Props {
  value: string
  onChange: (value: string) => void
  /** Events-Seite: mindestens eine Veranstaltungsliste bleibt immer stehen */
  eventsPage?: boolean
}

function uuid(): string {
  return 'xxxxxxxx-xxxx-4xxx-yxxx-xxxxxxxxxxxx'.replace(/[xy]/g, c => {
    const r = Math.random() * 16 | 0
    return (c === 'x' ? r : (r & 0x3 | 0x8)).toString(16)
  })
}

function newBlock(type: BlockType): Block {
  const base = { id: uuid(), width: 'full' as BlockWidth, border: false }
  switch (type) {
    case 'richtext': return { ...base, type: 'richtext', content: '' }
    case 'image': return { ...base, type: 'image', url: '', alt: '', clickAction: 'static', link: '' }
    case 'centered-text': return { ...base, type: 'centered-text', text: '' }
    case 'portrait': return {
      ...base, width: '1/4' as BlockWidth, type: 'portrait', imageUrl: '', title: '', text: '', titlePosition: 'below',
      clickable: false, clickAction: 'static', link: '', imageFormat: 'rectangle', customRatio: '3/4', imageOffsetX: 0, imageOffsetY: 0, imageZoom: 1,
    }
    case 'events-list': return { ...base, type: 'events-list' }
    case 'social-links': return { ...base, type: 'social-links', links: [] }
    case 'gallery': return { ...base, type: 'gallery', slug: '' }
    case 'image-gallery': return {
      ...base, type: 'image-gallery', images: [], display: 'tiles', columns: 4, format: 'square', lightbox: true, showCaptions: true, autoplaySeconds: 0,
    }
    case 'shop': return { ...base, type: 'shop', text: '' }
    case 'addon-widget': return { ...base, type: 'addon-widget', addon: '', widget: '', params: {} }
  }
}

export default function BlockEditor({ value, onChange, eventsPage = false }: Props) {
  const { t } = useTranslation()
  const { confirm } = useDialogs()
  // Auf älteren Events-Seiten ist die Liste noch kein gespeicherter Block; sie wird es mit der ersten Änderung
  const blocks = eventsPage ? withEventsList(parseBlocks(value)) : parseBlocks(value)
  const isLastEventsList = (block: Block) => eventsPage && block.type === 'events-list'
    && blocks.filter(b => b.type === 'events-list').length === 1
  // "shop" nur anbieten, wenn das Shop-Addon auf dieser Instanz tatsächlich installiert ist —
  // sonst würde ein Admin einen Block hinzufügen, der für Besucher:innen zu einer 404 führt.
  const shopInstalled = usePluginInstalled('Shop')
  // "addon-widget" nur, wenn mindestens ein installiertes Addon einen Katalog mit Widgets anbietet.
  const { catalogs: widgetCatalogs } = useAddonWidgetCatalogs()
  const availableTypes = BLOCK_TYPES.filter(type => (type !== 'shop' || shopInstalled)
    && (type !== 'addon-widget' || widgetCatalogs.length > 0))

  function update(next: Block[]) {
    onChange(JSON.stringify(next))
  }

  function addBlock(type: BlockType) {
    update([...blocks, newBlock(type)])
  }

  function updateBlock<B extends Block>(id: string, patch: BlockPatch<B>) {
    update(blocks.map(b => b.id === id ? { ...b, ...patch } as Block : b))
  }

  async function removeBlock(id: string) {
    if (!(await confirm({ message: t('admin.blockEditor.deleteBlockConfirm'), danger: true }))) return
    update(blocks.filter(b => b.id !== id))
  }

  function moveBlock(id: string, dir: 'up' | 'down') {
    const idx = blocks.findIndex(b => b.id === id)
    const swap = dir === 'up' ? idx - 1 : idx + 1
    if (swap < 0 || swap >= blocks.length) return
    const nb = [...blocks]
    ;[nb[idx], nb[swap]] = [nb[swap], nb[idx]]
    update(nb)
  }

  return (
    <div>
      {blocks.length === 0 && (
        <div className="p-8 text-center border border-dashed border-border rounded text-muted mb-4">
          {t('admin.blockEditor.empty')}
        </div>
      )}

      {blocks.map((block, idx) => (
        <div key={block.id} className="border border-border rounded-lg mb-3 overflow-hidden bg-surface">
          {/* Kopfzeile (Handy: Überschrift-Feld in eigener Zeile, größere Knöpfe) */}
          <div className="flex items-center gap-[0.4rem] flex-wrap px-[0.6rem] py-[0.4rem] bg-ac-sunken border-b border-border">
            <span className="text-[0.75rem] font-bold text-muted mr-1">
              {t(`admin.blockEditor.types.${block.type}`)}
            </span>

            {WIDTH_VALUES.map(w => (
              <button key={w} onClick={() => updateBlock(block.id, { width: w })}
                title={w}
                className={`px-[0.45rem] py-[0.15rem] max-md:min-w-9 max-md:min-h-8 text-[0.75rem] rounded cursor-pointer border border-border ${
                  block.width === w ? 'bg-red text-white' : 'bg-transparent text-muted'
                }`}>
                {t(`admin.blockEditor.widths.${w}`)}
              </button>
            ))}

            <label className="flex items-center gap-[0.3rem] text-[0.75rem] text-muted cursor-pointer ml-1">
              <input type="checkbox" checked={block.border}
                onChange={e => updateBlock(block.id, { border: e.target.checked })} />
              {t('admin.blockEditor.border')}
            </label>

            <input
              placeholder={t('admin.blockEditor.headingPlaceholder')}
              value={block.heading ?? ''}
              onChange={e => updateBlock(block.id, { heading: e.target.value || undefined })}
              className="ml-2 px-[0.5rem] py-[0.15rem] text-xs bg-bg border border-border rounded text-content w-[220px] max-md:ml-0 max-md:w-auto max-md:flex-1 max-md:min-w-[60%] max-md:py-[0.35rem]"
            />

            <div className="ml-auto flex gap-[0.25rem]">
              <button onClick={() => moveBlock(block.id, 'up')} disabled={idx === 0}
                className={`px-[0.4rem] py-[0.15rem] max-md:min-w-9 max-md:min-h-9 bg-transparent border border-border rounded text-[0.75rem] ${idx === 0 ? 'text-fg-dim cursor-default' : 'text-muted cursor-pointer'}`}>▲</button>
              <button onClick={() => moveBlock(block.id, 'down')} disabled={idx === blocks.length - 1}
                className={`px-[0.4rem] py-[0.15rem] max-md:min-w-9 max-md:min-h-9 bg-transparent border border-border rounded text-[0.75rem] ${idx === blocks.length - 1 ? 'text-fg-dim cursor-default' : 'text-muted cursor-pointer'}`}>▼</button>
              <button onClick={() => removeBlock(block.id)} disabled={isLastEventsList(block)}
                title={isLastEventsList(block) ? t('admin.blockEditor.eventsList.fixed') : undefined}
                className={`px-[0.4rem] py-[0.15rem] max-md:min-w-9 max-md:min-h-9 bg-transparent border border-border rounded text-[0.75rem] ${
                  isLastEventsList(block) ? 'text-fg-dim cursor-default' : 'cursor-pointer text-fg-danger-strong'}`}>×</button>
            </div>
          </div>

          {/* Inhalt */}
          <div className="p-3">
            <BlockFields block={block} onUpdate={patch => updateBlock(block.id, patch)} />
          </div>
        </div>
      ))}

      {/* Block hinzufügen */}
      <div className="flex gap-2 flex-wrap items-center mt-[0.25rem]">
        <span className="text-xs text-muted">{t('admin.blockEditor.addBlock')}</span>
        {availableTypes.map(type => (
          <button key={type} onClick={() => addBlock(type)}
            className="px-[0.7rem] py-[0.3rem] max-md:min-h-9 bg-surface border border-border rounded text-content cursor-pointer text-xs">
            {t(`admin.blockEditor.types.${type}`)}
          </button>
        ))}
      </div>
    </div>
  )
}

const inputCls = "w-full px-[0.6rem] py-[0.4rem] bg-bg border border-border rounded text-content text-sm"

// Änderung an einem Block einer bestimmten Art: nur Felder dieser Art, id und type bleiben fest. Mit der Blockart als
// Typargument fängt die Typprüfung z. B. ein Bildfeld ab, das versehentlich an einen Textblock geschrieben würde.
type BlockPatch<B extends Block> = Partial<Omit<B, 'id' | 'type'>>
type BlockUpdater = <B extends Block>(p: BlockPatch<B>) => void

function BlockFields({ block, onUpdate }: { block: Block; onUpdate: BlockUpdater }) {
  const { t } = useTranslation()
  switch (block.type) {
    case 'richtext':
      return <RichTextEditor value={block.content} onChange={content => onUpdate<RichTextBlock>({ content })} />

    case 'image':
      return <ImageBlockFields block={block} onUpdate={onUpdate} />

    case 'centered-text':
      return <RichTextEditor value={block.text} onChange={text => onUpdate<CenteredTextBlock>({ text })} />

    case 'portrait':
      return (
        <div className="flex flex-col gap-2">
          <ImageUrlField value={block.imageUrl} onChange={url => onUpdate<PortraitBlock>({ imageUrl: url })} placeholder={t('admin.blockEditor.imageUrlPlaceholder')} />
          <PortraitCropFields block={block} onUpdate={onUpdate} />
          <input placeholder={t('admin.blockEditor.namePlaceholder')} value={block.title}
            onChange={e => onUpdate<PortraitBlock>({ title: e.target.value })} className={inputCls} />
          <div className="flex items-center gap-2">
            <span className="text-xs text-muted whitespace-nowrap">{t('admin.blockEditor.titlePositionLabel')}</span>
            <select value={block.titlePosition}
              onChange={e => onUpdate<PortraitBlock>({ titlePosition: e.target.value as 'above' | 'below' })}
              className={`${inputCls} w-auto`}>
              <option value="above">{t('admin.blockEditor.titleAbove')}</option>
              <option value="below">{t('admin.blockEditor.titleBelow')}</option>
            </select>
          </div>
          <RichTextEditor value={block.text} onChange={text => onUpdate<PortraitBlock>({ text })} minHeight={120} />
          <ClickActionField actions={PORTRAIT_CLICK_ACTIONS} action={resolveClickAction(block)} link={block.link}
            onChange={p => onUpdate<PortraitBlock>({ ...p, ...(p.clickAction ? { clickable: p.clickAction === 'link' } : {}) })} />
          {resolveClickAction(block) === 'hub' && (
            <div className="flex flex-col gap-2">
              <span className="text-xs text-muted">{t('admin.blockEditor.clickAction.hubButtons')}</span>
              <SocialLinksEditor links={block.links ?? []} onChange={links => onUpdate<PortraitBlock>({ links })} />
            </div>
          )}
        </div>
      )

    case 'events-list':
      return <EventsListFields blockId={block.id} eventIds={block.eventIds} onChange={eventIds => onUpdate<EventsListBlock>({ eventIds })} />

    case 'social-links':
      return <SocialLinksEditor links={block.links} onChange={links => onUpdate<SocialLinksBlock>({ links })} />

    case 'gallery':
      return (
        <div className="flex flex-col gap-2">
          <p className="text-[0.85rem] text-muted" dangerouslySetInnerHTML={{ __html: t('admin.blockEditor.galleryHint') }} />
          <input placeholder={t('admin.blockEditor.gallerySlugPlaceholder')} value={block.slug}
            onChange={e => onUpdate<GalleryBlock>({ slug: e.target.value })} className={inputCls} />
        </div>
      )

    case 'image-gallery':
      return <ImageGalleryFields block={block} onUpdate={onUpdate} />

    case 'addon-widget':
      return <AddonWidgetEditor block={block} onUpdate={patch => onUpdate<AddonWidgetBlock>(patch)} />

    case 'shop':
      return (
        <div className="flex flex-col gap-2">
          <p className="text-[0.85rem] text-muted">{t('admin.blockEditor.shopHint')}</p>
          <input placeholder={t('admin.blockEditor.shopTextPlaceholder')} value={block.text ?? ''}
            onChange={e => onUpdate<ShopTeaserBlock>({ text: e.target.value })} className={inputCls} />
        </div>
      )
  }
}

// Veranstaltungsliste: alle automatisch oder eine Auswahl aus den veröffentlichten Veranstaltungen. Ausgewählte, die gerade nicht
// veröffentlicht sind, bleiben gemerkt und erscheinen wieder, sobald sie es sind.
function EventsListFields({ blockId, eventIds, onChange }: {
  blockId: string
  eventIds: string[] | undefined
  onChange: (eventIds: string[] | undefined) => void
}) {
  const { t } = useTranslation()
  const { data: events, isLoading, isError } = usePublishedEvents()
  const hidden = events ? (eventIds ?? []).filter(id => !events.some(e => e.id === id)) : []

  const toggle = (id: string, checked: boolean) =>
    onChange(checked ? [...(eventIds ?? []), id] : (eventIds ?? []).filter(x => x !== id))

  return (
    <div className="flex flex-col gap-2 text-sm" data-testid="events-list-fields">
      {[false, true].map(selection => (
        <label key={String(selection)} className="flex items-start gap-2 cursor-pointer max-md:min-h-9">
          <input type="radio" name={`events-${blockId}`} className="mt-1" checked={(eventIds !== undefined) === selection}
            onChange={() => onChange(selection ? [] : undefined)} />
          <span>
            {t(`admin.blockEditor.eventsList.${selection ? 'selected' : 'all'}`)}
            <span className="block text-xs text-muted">{t(`admin.blockEditor.eventsList.${selection ? 'selectedHint' : 'allHint'}`)}</span>
          </span>
        </label>
      ))}

      {eventIds && (
        <div className="flex flex-col gap-1 p-3 bg-bg border border-border rounded">
          {isLoading && <p className="text-muted">{t('public.loading')}</p>}
          {isError && <p className="text-muted">{t('admin.blockEditor.eventsList.loadFailed')}</p>}
          {events?.length === 0 && <p className="text-muted">{t('admin.blockEditor.eventsList.none')}</p>}
          <div className="flex flex-col gap-1 max-h-[280px] overflow-y-auto">
            {events?.map(event => (
              <label key={event.id} className="flex items-start gap-2 cursor-pointer max-md:min-h-9">
                <input type="checkbox" className="mt-1" checked={eventIds.includes(event.id)} onChange={e => toggle(event.id, e.target.checked)} />
                <span className="min-w-0 break-words">
                  {event.title}
                  <span className="text-xs text-muted"> · {eventDate(event.startDate).toLocaleDateString(uiLocale())}
                    {eventEnded(event) && ` · ${t('admin.blockEditor.eventsList.past')}`}</span>
                </span>
              </label>
            ))}
          </div>
          {events && events.length > 0 && eventIds.length === 0 && (
            <p className="text-xs text-muted">{t('admin.blockEditor.eventsList.nothingSelected')}</p>
          )}
          {hidden.length > 0 && (
            <p className="text-xs text-muted">
              {t('admin.blockEditor.eventsList.hidden', { count: hidden.length })}{' '}
              <button type="button" onClick={() => onChange(eventIds.filter(id => !hidden.includes(id)))}
                className="p-0 bg-transparent border-0 underline text-muted text-xs cursor-pointer">
                {t('admin.blockEditor.eventsList.removeHidden')}
              </button>
            </p>
          )}
        </div>
      )}
    </div>
  )
}

const CLICK_ACTIONS: { value: ImageClickAction; icon: string }[] = [
  { value: 'static', icon: '🖼️' },
  { value: 'lightbox', icon: '🔍' },
  { value: 'link', icon: '🔗' },
]
// Portrait: zusätzlich "Hub" (Bild = Weblink, Social Media als eigene Schaltflächen, siehe types/blocks.ts)
const PORTRAIT_CLICK_ACTIONS: { value: PortraitClickAction; icon: string }[] = [...CLICK_ACTIONS, { value: 'hub', icon: '🌐' }]

// Auswahl "Was passiert beim Klick aufs Bild?" für Bild- und Portrait-Blöcke: Karten
// (Icon, Titel, eine Zeile Erklärung) statt Checkbox/Dropdown — alle Möglichkeiten sind ohne
// Aufklappen sichtbar, das Linkfeld erscheint nur bei "Link" und "Hub".
// Portrait hält dabei das alte Feld "clickable" synchron (siehe Kommentar in types/blocks.ts, Aufrufer).
// compact: schmale Spalte (mehrere Bilder nebeneinander) — nur Symbol und Titel, die Erklärung steht im Tooltip.
function ClickActionField<A extends PortraitClickAction>({ actions, action, link, onChange, compact }: {
  actions: { value: A; icon: string }[]
  action: A
  link: string | undefined
  onChange: (p: { clickAction?: A; link?: string }) => void
  compact?: boolean
}) {
  const { t } = useTranslation()

  function select(next: A) {
    onChange({ clickAction: next })
  }

  return (
    <div className="flex flex-col gap-2">
      <span className="text-xs text-muted">{t('admin.blockEditor.clickAction.label')}</span>
      <div role="radiogroup" aria-label={t('admin.blockEditor.clickAction.label')}
        className={`grid gap-2 ${compact ? 'grid-cols-3' : actions.length > 3 ? 'grid-cols-1 sm:grid-cols-2 xl:grid-cols-4' : 'grid-cols-1 sm:grid-cols-3'}`}>
        {actions.map(({ value, icon }) => {
          const selected = action === value
          return (
            <button key={value} type="button" role="radio" aria-checked={selected}
              onClick={() => select(value)}
              title={compact ? t(`admin.blockEditor.clickAction.${value}Desc`) : undefined}
              className={`flex items-start gap-2 text-left px-3 py-2 rounded cursor-pointer border ${
                selected ? 'border-red bg-surface' : 'border-border bg-bg'
              }`}>
              <span className="text-[1.1rem] leading-none mt-[2px]" aria-hidden="true">{icon}</span>
              <span className="flex flex-col gap-[2px]">
                <span className={`text-sm font-semibold ${selected ? 'text-red' : 'text-content'}`}>
                  {t(`admin.blockEditor.clickAction.${value}`)}
                </span>
                {!compact && (
                  <span className="text-xs text-muted leading-snug">
                    {t(`admin.blockEditor.clickAction.${value}Desc`)}
                  </span>
                )}
              </span>
            </button>
          )
        })}
      </div>
      {(action === 'link' || action === 'hub') && (
        <div>
          <input placeholder={t('admin.blockEditor.linkPlaceholder')} value={link ?? ''}
            onChange={e => onChange({ link: e.target.value })} className={inputCls} />
          <p className="text-xs text-muted mt-1">
            {t(action === 'hub' ? 'admin.blockEditor.clickAction.hubLinkHint' : 'admin.blockEditor.linkHint')}
          </p>
        </div>
      )}
    </div>
  )
}

const PLATFORM_KEYS = ['facebook', 'instagram', 'threads', 'discord', 'email', 'custom'] as const

function SocialLinksEditor({ links, onChange }: {
  links: SocialLink[]
  onChange: (links: SocialLink[]) => void
}) {
  const { t } = useTranslation()
  function addLink() {
    onChange([...links, { id: uuid(), platform: 'facebook' as SocialPlatform, url: '', label: '' }])
  }
  function updateLink(id: string, patch: Partial<SocialLink>) {
    onChange(links.map(l => l.id === id ? { ...l, ...patch } : l))
  }
  function removeLink(id: string) {
    onChange(links.filter(l => l.id !== id))
  }

  return (
    <div className="flex flex-col gap-2">
      {links.map(link => (
        <div key={link.id} className="grid gap-[0.4rem] p-[0.6rem] bg-bg rounded border border-border">
          <div className="grid items-center gap-[0.4rem] grid-cols-[130px_1fr_auto]">
            <select value={link.platform} className={inputCls}
              onChange={e => updateLink(link.id, { platform: e.target.value as SocialPlatform })}>
              {PLATFORM_KEYS.map(v => <option key={v} value={v}>{t(`admin.blockEditor.platforms.${v}`)}</option>)}
            </select>
            <input placeholder={t('admin.blockEditor.labelPlaceholder')} value={link.label ?? ''} className={inputCls}
              onChange={e => updateLink(link.id, { label: e.target.value })} />
            <button onClick={() => removeLink(link.id)}
              className="px-[0.6rem] py-[0.3rem] bg-transparent border border-ac-danger-deep rounded text-fg-danger-strong cursor-pointer text-[0.85rem]">
              ×
            </button>
          </div>
          <input placeholder={t(link.platform === 'email' ? 'admin.blockEditor.emailPlaceholder' : 'admin.blockEditor.urlPlaceholder')} value={link.url} className={inputCls}
            onChange={e => updateLink(link.id, { url: e.target.value })} />
          {link.platform === 'custom' && (
            <input placeholder={t('admin.blockEditor.logoUrlPlaceholder')} value={link.logoUrl ?? ''} className={inputCls}
              onChange={e => updateLink(link.id, { logoUrl: e.target.value })} />
          )}
        </div>
      ))}
      <button onClick={addLink}
        className="px-[0.8rem] py-[0.35rem] bg-surface border border-border rounded text-content cursor-pointer text-[0.85rem] self-start">
        {t('admin.blockEditor.addLink')}
      </button>
    </div>
  )
}

const FORMAT_VALUES: PortraitImageFormat[] = ['square', 'rectangle', 'custom']

function PortraitCropFields({ block, onUpdate }: {
  block: PortraitBlock
  onUpdate: (p: BlockPatch<PortraitBlock>) => void
}) {
  const { t } = useTranslation()
  if (!block.imageUrl) return null

  // Fallbacks für Blöcke, die vor Einführung dieser Felder angelegt wurden.
  const format = block.imageFormat ?? 'rectangle'
  const offsetX = block.imageOffsetX ?? 0
  const offsetY = block.imageOffsetY ?? 0
  const zoom = block.imageZoom ?? 1

  const aspectRatio =
    format === 'square' ? '1/1' :
    format === 'custom' ? (block.customRatio || '3/4') :
    '3/4'

  return (
    <div className="p-3 bg-bg border border-border rounded flex flex-col gap-2">
      <div className="flex items-center gap-2">
        <span className="text-xs text-muted whitespace-nowrap">{t('admin.blockEditor.formatLabel')}</span>
        <select value={format} className={`${inputCls} w-auto`}
          onChange={e => onUpdate({ imageFormat: e.target.value as PortraitImageFormat })}>
          {FORMAT_VALUES.map(v => <option key={v} value={v}>{t(`admin.blockEditor.formats.${v}`)}</option>)}
        </select>
        {format === 'custom' && (
          <input placeholder={t('admin.blockEditor.customRatioPlaceholder')} value={block.customRatio ?? ''}
            onChange={e => onUpdate({ customRatio: e.target.value })}
            className={`${inputCls} w-[100px]`} />
        )}
      </div>

      <CropControls url={block.imageUrl} aspectRatio={aspectRatio} offsetX={offsetX} offsetY={offsetY} zoom={zoom}
        onChange={p => onUpdate({
          ...(p.offsetX !== undefined ? { imageOffsetX: p.offsetX } : {}),
          ...(p.offsetY !== undefined ? { imageOffsetY: p.offsetY } : {}),
          ...(p.zoom !== undefined ? { imageZoom: p.zoom } : {}),
        })} />
    </div>
  )
}

// Vorschau des Ausschnitts plus Regler für Verschiebung und Zoom (Portrait und Bild-Block).
function CropControls({ url, aspectRatio, offsetX, offsetY, zoom, onChange }: {
  url: string
  aspectRatio: string
  offsetX: number
  offsetY: number
  zoom: number
  onChange: (p: { offsetX?: number; offsetY?: number; zoom?: number }) => void
}) {
  const { t } = useTranslation()
  return (
    <>
      <div className="overflow-hidden rounded border border-border max-w-[200px]" style={{ aspectRatio }}>
        <img src={url} alt="" className="w-full h-full object-cover block"
          style={{
            objectPosition: `calc(50% + ${offsetX}px) calc(50% + ${offsetY}px)`,
            transform: `scale(${zoom})`,
          }} />
      </div>

      <OffsetSlider label={t('admin.blockEditor.xOffset')} value={offsetX} onChange={v => onChange({ offsetX: v })} />
      <OffsetSlider label={t('admin.blockEditor.yOffset')} value={offsetY} onChange={v => onChange({ offsetY: v })} />

      <div className="flex items-center gap-2">
        <span className="text-xs text-muted whitespace-nowrap w-[70px]">{t('admin.blockEditor.zoom')}</span>
        <input type="range" min={1} max={3} step={0.1} value={zoom}
          onChange={e => onChange({ zoom: +e.target.value })} className="flex-1" />
        <span className="text-xs text-muted w-[45px] text-right">{Math.round(zoom * 100)}%</span>
      </div>
    </>
  )
}

const IMAGE_SIZES: ImageSize[] = ['full', 'large', 'medium', 'small']
const IMAGE_ALIGNS: ImageAlign[] = ['left', 'center', 'right']
const IMAGE_FORMATS: ImageFormat[] = ['original', 'square', 'portrait', 'landscape', 'wide', 'custom']
const IMAGE_SHADOWS: ImageShadow[] = ['none', 'soft', 'strong']
const TEXT_POSITIONS: ImageTextPosition[] = ['none', 'right', 'left']

function ChoiceButtons<T extends string>({ values, value, label, onChange, disabled }: {
  values: T[]
  value: T
  label: (v: T) => string
  onChange: (v: T) => void
  disabled?: boolean
}) {
  return (
    <div className="flex flex-wrap gap-1">
      {values.map(v => (
        <button key={v} type="button" disabled={disabled} aria-pressed={value === v} onClick={() => onChange(v)}
          className={`px-[0.55rem] py-[0.2rem] text-xs rounded border border-border ${
            disabled ? 'opacity-40 cursor-default' : 'cursor-pointer'} ${
            value === v ? 'bg-red text-white' : 'bg-transparent text-muted'}`}>
          {label(v)}
        </button>
      ))}
    </div>
  )
}

// Bild-Block: 1–4 Bilder nebeneinander (je Bild Quelle, Texte, Ausschnitt, Klickverhalten), dazu Darstellung und Text
// daneben. Die Einzelfelder url/alt/caption/clickAction/link werden mit dem ersten Bild synchron gehalten (ältere Stände).
function ImageBlockFields({ block, onUpdate }: {
  block: ImageBlock
  onUpdate: (p: BlockPatch<ImageBlock>) => void
}) {
  const { t } = useTranslation()
  const items = imagesOf(block)
  const ratio = imageAspectRatio(block.imageFormat, block.customRatio)
  const format = block.imageFormat ?? 'original'
  const textPosition = block.textPosition ?? 'none'

  function setItems(next: ImageItem[]) {
    const first = next[0]
    onUpdate({
      images: next,
      url: first?.url ?? '', alt: first?.alt ?? '', caption: first?.caption,
      clickAction: first?.clickAction ?? 'static', link: first?.link ?? '',
    })
  }
  const updateItem = (id: string, patch: Partial<ImageItem>) => setItems(items.map(i => i.id === id ? { ...i, ...patch } : i))
  const moveItem = (idx: number, dir: -1 | 1) => {
    const next = [...items]
    ;[next[idx], next[idx + dir]] = [next[idx + dir], next[idx]]
    setItems(next)
  }
  const sectionCls = 'p-3 bg-bg border border-border rounded flex flex-col gap-2'
  const labelCls = 'text-xs text-muted whitespace-nowrap w-[90px]'

  return (
    <div className="flex flex-col gap-3">
      <div className={`grid gap-3 ${items.length > 1 ? 'md:grid-cols-2' : ''}`}>
        {items.map((item, idx) => (
          <div key={item.id} data-image-item={idx} className={sectionCls}>
            {items.length > 1 && (
              <div className="flex items-center gap-1">
                <span className="text-xs font-semibold text-muted mr-auto">{t('admin.blockEditor.imageN', { n: idx + 1 })}</span>
                <button type="button" onClick={() => moveItem(idx, -1)} disabled={idx === 0}
                  title={t('admin.blockEditor.moveImageLeft')}
                  className={`px-[0.4rem] py-[0.1rem] bg-transparent border border-border rounded text-[0.75rem] ${idx === 0 ? 'text-fg-dim cursor-default' : 'text-muted cursor-pointer'}`}>◀</button>
                <button type="button" onClick={() => moveItem(idx, 1)} disabled={idx === items.length - 1}
                  title={t('admin.blockEditor.moveImageRight')}
                  className={`px-[0.4rem] py-[0.1rem] bg-transparent border border-border rounded text-[0.75rem] ${idx === items.length - 1 ? 'text-fg-dim cursor-default' : 'text-muted cursor-pointer'}`}>▶</button>
                <button type="button" onClick={() => setItems(items.filter(i => i.id !== item.id))}
                  title={t('admin.blockEditor.removeImage')} aria-label={t('admin.blockEditor.removeImage')}
                  className="px-[0.4rem] py-[0.1rem] bg-transparent border border-border rounded text-[0.75rem] cursor-pointer text-fg-danger-strong">×</button>
              </div>
            )}
            <ImageUrlField value={item.url} onChange={url => updateItem(item.id, { url })} placeholder={t('admin.blockEditor.imageUrlPlaceholder')} />
            <input placeholder={t('admin.blockEditor.altTextPlaceholder')} value={item.alt}
              onChange={e => updateItem(item.id, { alt: e.target.value })} className={inputCls} />
            <input placeholder={t('admin.blockEditor.captionPlaceholder')} value={item.caption ?? ''}
              onChange={e => updateItem(item.id, { caption: e.target.value })} className={inputCls} />
            {ratio && item.url && (
              <CropControls url={item.url} aspectRatio={ratio} offsetX={item.offsetX ?? 0} offsetY={item.offsetY ?? 0} zoom={item.zoom ?? 1}
                onChange={p => updateItem(item.id, p)} />
            )}
            <ClickActionField actions={CLICK_ACTIONS} action={item.clickAction ?? 'static'} link={item.link} onChange={p => updateItem(item.id, p)}
              compact={items.length > 1} />
          </div>
        ))}
      </div>
      {items.length < MAX_IMAGES_PER_BLOCK && (
        <button type="button"
          onClick={() => setItems([...items, { id: uuid(), url: '', alt: '', clickAction: items[items.length - 1]?.clickAction ?? 'static', link: '' }])}
          className="px-[0.8rem] py-[0.35rem] bg-surface border border-border rounded text-content cursor-pointer text-[0.85rem] self-start">
          {t('admin.blockEditor.addImage')}
        </button>
      )}

      <div className={sectionCls}>
        <span className="text-xs font-semibold text-muted">{t('admin.blockEditor.appearance')}</span>
        <div className="flex items-center gap-2 flex-wrap">
          <span className={labelCls}>{t('admin.blockEditor.sizeLabel')}</span>
          <ChoiceButtons values={IMAGE_SIZES} value={block.size ?? 'full'} label={v => t(`admin.blockEditor.sizes.${v}`)}
            onChange={size => onUpdate({ size })} />
        </div>
        <div className="flex items-center gap-2 flex-wrap">
          <span className={labelCls}>{t('admin.blockEditor.alignLabel')}</span>
          <ChoiceButtons values={IMAGE_ALIGNS} value={block.align ?? 'center'} label={v => t(`admin.blockEditor.aligns.${v}`)}
            onChange={align => onUpdate({ align })} disabled={textPosition !== 'none'} />
          {textPosition !== 'none' && <span className="text-xs text-muted">{t('admin.blockEditor.alignWithTextHint')}</span>}
        </div>
        <div className="flex items-center gap-2 flex-wrap">
          <span className={labelCls}>{t('admin.blockEditor.formatLabel')}</span>
          <select value={format} className={inputCls.replace('w-full', 'w-auto')}
            onChange={e => onUpdate({ imageFormat: e.target.value as ImageFormat })}>
            {IMAGE_FORMATS.map(v => <option key={v} value={v}>{t(`admin.blockEditor.imageFormats.${v}`)}</option>)}
          </select>
          {format === 'custom' && (
            <input placeholder={t('admin.blockEditor.customRatioPlaceholder')} value={block.customRatio ?? ''}
              onChange={e => onUpdate({ customRatio: e.target.value })} className={`${inputCls} w-[100px]`} />
          )}
        </div>
        <div className="flex items-center gap-2 flex-wrap">
          <span className={labelCls}>{t('admin.blockEditor.shadowLabel')}</span>
          <ChoiceButtons values={IMAGE_SHADOWS} value={block.shadow ?? 'none'} label={v => t(`admin.blockEditor.shadows.${v}`)}
            onChange={shadow => onUpdate({ shadow })} />
          <label className="flex items-center gap-[0.3rem] text-xs text-muted cursor-pointer ml-2">
            <input type="checkbox" checked={!!block.frame} onChange={e => onUpdate({ frame: e.target.checked })} />
            {t('admin.blockEditor.imageFrame')}
          </label>
        </div>
      </div>

      <div className={sectionCls}>
        <div className="flex items-center gap-2 flex-wrap">
          <span className="text-xs font-semibold text-muted mr-2">{t('admin.blockEditor.textPositionLabel')}</span>
          <ChoiceButtons values={TEXT_POSITIONS} value={textPosition} label={v => t(`admin.blockEditor.textPositions.${v}`)}
            onChange={pos => onUpdate({ textPosition: pos })} />
        </div>
        {textPosition !== 'none' && (
          <>
            <RichTextEditor value={block.text ?? ''} onChange={text => onUpdate({ text })} minHeight={120} />
            <p className="text-xs text-muted">{t('admin.blockEditor.textBesideHint')}</p>
          </>
        )}
      </div>
    </div>
  )
}

const GALLERY_DISPLAYS: ImageGalleryDisplay[] = ['tiles', 'carousel']
const GALLERY_COLUMNS: ImageGalleryColumns[] = [2, 3, 4, 5, 6]
const GALLERY_FORMATS: ImageGalleryFormat[] = ['square', 'landscape', 'portrait', 'original']
// Sekunden zur Auswahl; 0 = aus
const GALLERY_AUTOPLAY = [0, 2, 3, 4, 5, 6, 8, 10, 15, 20, GALLERY_AUTOPLAY_MAX].filter(s => s === 0 || s >= GALLERY_AUTOPLAY_MIN)

// Galerie: beliebig viele Bilder aus der Mediathek (höchstens MAX_GALLERY_IMAGES) in fester Reihenfolge, als Kacheln oder
// Karussell. Je Bild Alt-Text und Bildunterschrift; Zuschnitt und Klickverhalten gelten für alle Bilder gemeinsam.
function ImageGalleryFields({ block, onUpdate }: {
  block: ImageGalleryBlock
  onUpdate: (p: BlockPatch<ImageGalleryBlock>) => void
}) {
  const { t } = useTranslation()
  const [picking, setPicking] = useState(false)
  const gallery = imageGalleryOf(block)
  const { images } = gallery
  const free = MAX_GALLERY_IMAGES - images.length
  const autoplayValues = GALLERY_AUTOPLAY.includes(gallery.autoplaySeconds) ? GALLERY_AUTOPLAY
    : [...GALLERY_AUTOPLAY, gallery.autoplaySeconds].sort((a, b) => a - b)

  const setImages = (next: ImageGalleryItem[]) => onUpdate({ images: next })
  const updateImage = (idx: number, patch: Partial<ImageGalleryItem>) => setImages(images.map((image, i) => i === idx ? { ...image, ...patch } : image))
  const moveImage = (idx: number, dir: -1 | 1) => {
    const next = [...images]
    ;[next[idx], next[idx + dir]] = [next[idx + dir], next[idx]]
    setImages(next)
  }
  const sectionCls = 'p-3 bg-bg border border-border rounded flex flex-col gap-2'
  const labelCls = 'text-xs text-muted whitespace-nowrap w-[90px]'
  const checkCls = 'flex items-center gap-[0.3rem] text-xs text-muted cursor-pointer max-md:min-h-9'
  const moveCls = (disabled: boolean) => `px-[0.4rem] py-[0.1rem] max-md:min-w-9 max-md:min-h-9 bg-transparent border border-border rounded text-[0.75rem] ${disabled ? 'text-fg-dim cursor-default' : 'text-muted cursor-pointer'}`

  return (
    <div className="flex flex-col gap-3" data-testid="image-gallery-fields">
      <div className={sectionCls}>
        <span className="text-xs font-semibold text-muted">{t('admin.blockEditor.appearance')}</span>
        <div className="flex items-center gap-2 flex-wrap">
          <span className={labelCls}>{t('admin.blockEditor.imageGallery.displayLabel')}</span>
          <ChoiceButtons values={GALLERY_DISPLAYS} value={gallery.display} label={v => t(`admin.blockEditor.imageGallery.displays.${v}`)}
            onChange={display => onUpdate({ display })} />
        </div>
        {gallery.display === 'tiles' ? (
          <div className="flex items-center gap-2 flex-wrap">
            <span className={labelCls}>{t('admin.blockEditor.imageGallery.columnsLabel')}</span>
            <ChoiceButtons values={GALLERY_COLUMNS.map(String)} value={String(gallery.columns)} label={v => v}
              onChange={v => onUpdate({ columns: Number(v) as ImageGalleryColumns })} />
            <span className="text-xs text-muted">{t('admin.blockEditor.imageGallery.columnsHint')}</span>
          </div>
        ) : (
          <div className="flex items-center gap-2 flex-wrap">
            <span className={labelCls}>{t('admin.blockEditor.imageGallery.autoplayLabel')}</span>
            <select value={gallery.autoplaySeconds} className={inputCls.replace('w-full', 'w-auto')}
              onChange={e => onUpdate({ autoplaySeconds: Number(e.target.value) })}>
              {autoplayValues.map(s => (
                <option key={s} value={s}>
                  {s === 0 ? t('admin.blockEditor.imageGallery.autoplayOff') : t('admin.blockEditor.imageGallery.autoplayEvery', { n: s })}
                </option>
              ))}
            </select>
            <span className="text-xs text-muted">{t('admin.blockEditor.imageGallery.autoplayHint')}</span>
          </div>
        )}
        <div className="flex items-center gap-2 flex-wrap">
          <span className={labelCls}>{t('admin.blockEditor.formatLabel')}</span>
          <select value={gallery.format} className={inputCls.replace('w-full', 'w-auto')}
            onChange={e => onUpdate({ format: e.target.value as ImageGalleryFormat })}>
            {GALLERY_FORMATS.map(v => <option key={v} value={v}>{t(`admin.blockEditor.imageFormats.${v}`)}</option>)}
          </select>
          {gallery.display === 'carousel' && gallery.format === 'original' && (
            <span className="text-xs text-muted">{t('admin.blockEditor.imageGallery.originalCarouselHint')}</span>
          )}
        </div>
        <div className="flex items-center gap-x-4 gap-y-1 flex-wrap">
          <label className={checkCls}>
            <input type="checkbox" checked={gallery.lightbox} onChange={e => onUpdate({ lightbox: e.target.checked })} />
            {t('admin.blockEditor.imageGallery.lightbox')}
          </label>
          <label className={checkCls}>
            <input type="checkbox" checked={gallery.showCaptions} onChange={e => onUpdate({ showCaptions: e.target.checked })} />
            {t('admin.blockEditor.imageGallery.showCaptions')}
          </label>
        </div>
      </div>

      <div className={sectionCls}>
        <span className="text-xs font-semibold text-muted">{t('admin.blockEditor.imageGallery.images', { n: images.length, max: MAX_GALLERY_IMAGES })}</span>
        {images.length === 0 && <p className="text-xs text-muted m-0">{t('admin.blockEditor.imageGallery.empty')}</p>}
        {images.map((image, idx) => (
          <div key={idx} data-gallery-image={idx} className="grid grid-cols-[64px_1fr_auto] max-md:grid-cols-[64px_1fr] gap-2 items-start">
            <img src={image.url} alt="" loading="lazy" className="w-16 h-16 rounded border border-border object-cover bg-surface" />
            <div className="grid gap-[0.4rem] md:grid-cols-2 min-w-0">
              <input placeholder={t('admin.blockEditor.altTextPlaceholder')} value={image.alt ?? ''}
                onChange={e => updateImage(idx, { alt: e.target.value })} className={inputCls} />
              <input placeholder={t('admin.blockEditor.captionPlaceholder')} value={image.caption ?? ''}
                onChange={e => updateImage(idx, { caption: e.target.value })} className={inputCls} />
            </div>
            <div className="flex gap-1 max-md:col-span-2 max-md:justify-end">
              <button type="button" onClick={() => moveImage(idx, -1)} disabled={idx === 0}
                title={t('admin.blockEditor.imageGallery.moveUp')} aria-label={t('admin.blockEditor.imageGallery.moveUp')}
                className={moveCls(idx === 0)}>▲</button>
              <button type="button" onClick={() => moveImage(idx, 1)} disabled={idx === images.length - 1}
                title={t('admin.blockEditor.imageGallery.moveDown')} aria-label={t('admin.blockEditor.imageGallery.moveDown')}
                className={moveCls(idx === images.length - 1)}>▼</button>
              <button type="button" onClick={() => setImages(images.filter((_, i) => i !== idx))}
                title={t('admin.blockEditor.removeImage')} aria-label={t('admin.blockEditor.removeImage')}
                className="px-[0.4rem] py-[0.1rem] max-md:min-w-9 max-md:min-h-9 bg-transparent border border-border rounded text-[0.75rem] cursor-pointer text-fg-danger-strong">×</button>
            </div>
          </div>
        ))}
        {free > 0 ? (
          <button type="button" onClick={() => setPicking(true)}
            className="px-[0.8rem] py-[0.35rem] bg-surface border border-border rounded text-content cursor-pointer text-[0.85rem] self-start">
            {t('admin.blockEditor.imageGallery.addImages')}
          </button>
        ) : (
          <p className="text-xs text-muted m-0">{t('admin.blockEditor.imageGallery.maxReached', { max: MAX_GALLERY_IMAGES })}</p>
        )}
      </div>

      {picking && (
        <MediaPickerModal multiple max={free} onClose={() => setPicking(false)}
          onSelectMany={files => { setImages([...images, ...files.map(file => ({ url: file.url, alt: '', caption: '' }))]); setPicking(false) }} />
      )}
    </div>
  )
}

function OffsetSlider({ label, value, onChange }: { label: string; value: number; onChange: (v: number) => void }) {
  return (
    <div className="flex items-center gap-2">
      <span className="text-xs text-muted whitespace-nowrap w-[70px]">{label}</span>
      <input type="range" min={-300} max={300} step={5} value={value}
        onChange={e => onChange(+e.target.value)} className="flex-1" />
      <input type="number" min={-300} max={300} step={5} value={value}
        onChange={e => onChange(+e.target.value)}
        className="w-[60px] px-1 py-[2px] bg-bg border border-border rounded text-content text-xs" />
    </div>
  )
}

function ImageUrlField({ value, onChange, placeholder }: {
  value: string
  onChange: (url: string) => void
  placeholder: string
}) {
  const { t } = useTranslation()
  const [open, setOpen] = useState(false)
  return (
    <>
      <div className="flex gap-[0.4rem] items-center">
        <input placeholder={placeholder} value={value}
          onChange={e => onChange(e.target.value)} className={`${inputCls} flex-1`} />
        <button onClick={() => setOpen(true)}
          className="px-[0.7rem] py-[0.4rem] bg-ac-raised border border-border rounded text-muted cursor-pointer text-xs whitespace-nowrap">
          📂 {t('admin.blockEditor.mediaLibrary')}
        </button>
      </div>
      {value && (
        <img src={value} alt="" className="rounded object-contain mt-[2px] max-h-[100px] max-w-[200px]" />
      )}
      {open && (
        <MediaPickerModal onSelect={url => { onChange(url); setOpen(false) }} onClose={() => setOpen(false)} />
      )}
    </>
  )
}
