export type BlockWidth = 'full' | '1/2' | '1/3' | '1/4'

interface BaseBlock {
  id: string
  width: BlockWidth
  border: boolean
  heading?: string
}

export interface RichTextBlock extends BaseBlock {
  type: 'richtext'
  content: string
}

// Was beim Klick auf das Bild eines Bild-/Portrait-Blocks passiert:
// 'static' = nichts, 'lightbox' = Bild groß (unbeschnitten) im Overlay, 'link' = Verlinkung.
export type ImageClickAction = 'static' | 'lightbox' | 'link'
// Portrait kennt zusätzlich 'hub': Das Bild führt zum Weblink (link), Social Media steht als eigene Schaltflächen
// darunter (links), Name und Text verlinken nicht.
export type PortraitClickAction = ImageClickAction | 'hub'

// Ein Bild im Bild-Block. Ein Block zeigt 1–4 Bilder nebeneinander (images). Ältere Blöcke kennen nur die Felder
// url/alt/caption/clickAction/link für ein Bild: imagesOf() liest beides, der Editor hält diese Felder mit dem ersten
// Bild synchron, damit ältere Stände den Block weiter anzeigen.
export interface ImageItem {
  id: string
  url: string
  alt: string
  caption?: string
  clickAction?: ImageClickAction
  // Nur bei clickAction === 'link' — interner Pfad oder vollständige externe URL (wie Portrait).
  link?: string
  // Ausschnitt, nur wenn der Block ein Format (Zuschnitt) hat — wie beim Portrait in px bzw. als Faktor.
  offsetX?: number
  offsetY?: number
  zoom?: number
}

export type ImageSize = 'full' | 'large' | 'medium' | 'small'
export type ImageAlign = 'left' | 'center' | 'right'
// 'original' = nicht beschneiden (wie bisher), sonst festes Seitenverhältnis mit Ausschnitt je Bild.
export type ImageFormat = 'original' | 'square' | 'portrait' | 'landscape' | 'wide' | 'custom'
export type ImageShadow = 'none' | 'soft' | 'strong'
// Lage des Textes zum Bild; auf schmalen Bildschirmen steht er immer darunter.
export type ImageTextPosition = 'none' | 'left' | 'right'
export const MAX_IMAGES_PER_BLOCK = 4

export interface ImageBlock extends BaseBlock {
  type: 'image'
  // Erstes Bild (ältere Stände); bei neuen Blöcken Spiegel von images[0].
  url: string
  alt: string
  caption?: string
  // Fehlt bei Blöcken, die vor Einführung der Auswahl angelegt wurden (= 'static').
  clickAction?: ImageClickAction
  // Nur bei clickAction === 'link' — interner Pfad oder vollständige externe URL (wie Portrait).
  link?: string
  images?: ImageItem[]
  // Alle folgenden fehlen bei älteren Blöcken: volle Breite, mittig, unbeschnitten, ohne Rahmen/Schatten/Text.
  size?: ImageSize
  align?: ImageAlign
  imageFormat?: ImageFormat
  // Nur bei imageFormat === 'custom' — CSS aspect-ratio-Syntax, z.B. "16/9".
  customRatio?: string
  frame?: boolean
  shadow?: ImageShadow
  textPosition?: ImageTextPosition
  text?: string
}

export interface CenteredTextBlock extends BaseBlock {
  type: 'centered-text'
  text: string
}

export type PortraitImageFormat = 'square' | 'rectangle' | 'custom'

export interface PortraitBlock extends BaseBlock {
  type: 'portrait'
  imageUrl: string
  title: string
  text: string
  titlePosition: 'above' | 'below'
  // Vorgänger von clickAction (true = 'link'). Wird vom Editor weiter mitgepflegt, damit
  // ältere Stände, die clickAction noch nicht kennen, verlinkte Portraits weiter verlinken.
  clickable: boolean
  // Fehlt bei älteren Blöcken — dann gilt clickable (siehe resolveClickAction).
  clickAction?: PortraitClickAction
  // Bei 'link' und 'hub': entweder interner Pfad/Slug (z.B. "/events/sommerlarp") oder
  // vollständige externe URL (https://...) — wird beim Rendern danach unterschieden.
  link?: string
  // Nur bei 'hub': Schaltflächen unter dem Text. Heißt wie im Social-Media-Block "links", damit die Beschriftungen
  // genauso übersetzt werden. Bleibt beim Wechsel des Klickverhaltens gespeichert, wird dann aber nicht angezeigt.
  links?: SocialLink[]
  imageFormat: PortraitImageFormat
  // Nur bei imageFormat === 'custom' — CSS aspect-ratio-Syntax, z.B. "16/9".
  customRatio?: string
  imageOffsetX: number
  imageOffsetY: number
  imageZoom: number
}

export interface EventsListBlock extends BaseBlock {
  type: 'events-list'
  // Ausgewählte Veranstaltungen; fehlt die Angabe, zeigt der Block automatisch alle
  eventIds?: string[]
}

// Anreißer-Kachel, verlinkt zur separaten Shop-Storefront (/shop, eigene SPA/eigener
// Cart-State des Shop-Addons — bewusst kein Iframe und keine Produktdaten hier im Kern, siehe
// docs/addon-plugins.md). Rendert unabhängig davon, ob das Addon tatsächlich installiert ist
// (genau wie events-list unabhängig davon rendert, ob es Veranstaltungen gibt) — ein Admin, der
// den Block ohne installiertes Shop-Addon einsetzt, bekommt beim Klick eine 404.
export interface ShopTeaserBlock extends BaseBlock {
  type: 'shop'
  text?: string
}

export type SocialPlatform = 'facebook' | 'instagram' | 'threads' | 'discord' | 'email' | 'custom'

export interface SocialLink {
  id: string
  platform: SocialPlatform
  url: string
  label?: string
  logoUrl?: string
}

export interface SocialLinksBlock extends BaseBlock {
  type: 'social-links'
  links: SocialLink[]
}

export interface GalleryBlock extends BaseBlock {
  type: 'gallery'
  slug: string
}

export type Block = RichTextBlock | ImageBlock | CenteredTextBlock | PortraitBlock | EventsListBlock | SocialLinksBlock | GalleryBlock | ShopTeaserBlock
export type BlockType = Block['type']

// Einzige Stelle, die das Klickverhalten bestimmt (Editor und Renderer) — inkl. Rückfall auf
// das alte Portrait-Feld "clickable" für Blöcke ohne clickAction.
export function resolveClickAction(block: ImageBlock): ImageClickAction
export function resolveClickAction(block: PortraitBlock): PortraitClickAction
export function resolveClickAction(block: ImageBlock | PortraitBlock): PortraitClickAction {
  if (block.clickAction) return block.clickAction
  return block.type === 'portrait' && block.clickable ? 'link' : 'static'
}

// Schaltflächen eines Portraits im Modus 'hub': nur Einträge mit Adresse, in jedem anderen Modus keine.
export function portraitHubLinks(block: PortraitBlock): SocialLink[] {
  if (resolveClickAction(block) !== 'hub') return []
  return (block.links ?? []).filter(link => link.url?.trim())
}

// Bilder eines Bild-Blocks, auch für ältere Blöcke ohne images (dann genau eins aus den Einzelfeldern).
export function imagesOf(block: ImageBlock): ImageItem[] {
  if (block.images?.length) return block.images
  return [{ id: `${block.id}-1`, url: block.url, alt: block.alt, caption: block.caption, clickAction: block.clickAction, link: block.link }]
}

// CSS-Seitenverhältnis zum Format; undefined = nicht beschneiden.
export function imageAspectRatio(format: ImageFormat | undefined, customRatio?: string): string | undefined {
  switch (format) {
    case 'square': return '1/1'
    case 'portrait': return '3/4'
    case 'landscape': return '4/3'
    case 'wide': return '16/9'
    case 'custom': return customRatio?.trim() || '4/3'
    default: return undefined
  }
}

/** Seite mit dieser Adresse ist die Events-Seite. Dort steht immer mindestens eine Veranstaltungsliste. */
export const EVENTS_PAGE_SLUG = 'events'

/** Blöcke der Events-Seite: Fehlt die Veranstaltungsliste (ältere Seiten), steht sie automatisch am Ende. */
export function withEventsList(blocks: Block[]): Block[] {
  if (blocks.some(b => b.type === 'events-list')) return blocks
  return [...blocks, { id: 'events-list', type: 'events-list', width: 'full', border: false }]
}

export function parseBlocks(content: string): Block[] {
  if (!content?.trim()) return []
  try {
    const parsed = JSON.parse(content)
    if (Array.isArray(parsed)) return parsed
  } catch {}
  // Legacy: HTML string → single richtext block
  return [{ id: 'legacy', type: 'richtext', width: 'full', border: false, content }]
}
