// Texte einer Seite aus Blöcken, die übersetzt werden: dieselbe Regel für die Anzeige (BlockRenderer), den Übersetzer im
// Seiten-Editor (BlockTranslator) und den Server (Services/EnglishFieldsImport.cs, BlockTextProperties). Übersetzt wird je
// Ausgangstext (Einstellungen → Sprachen & Texte → Eigene Inhalte), nicht je Stelle: Derselbe Text ist überall gleich übersetzt.

/** Eigenschaften eines Blocks (und der Einträge in images/links), die Text für Menschen sind */
export const BLOCK_TEXTS = ['heading', 'content', 'text', 'title', 'caption', 'alt', 'label'] as const
export const BLOCK_TEXT_LISTS = ['images', 'links'] as const

export type BlockTextField = typeof BLOCK_TEXTS[number]

export interface BlockText {
  field: BlockTextField
  /** Liste und Position (Bild 2, Link 1) oder null für ein Feld des Blocks selbst */
  list: typeof BLOCK_TEXT_LISTS[number] | null
  index: number
  source: string
  /** Formatierter Text (Rich-Text-Editor) statt einer Zeile */
  rich: boolean
}

/** Schlüssel einer Übersetzung: wie TextCatalog.ContentKey auf dem Server */
export const normalizeSource = (source: string) => source.trim().replace(/\r\n/g, '\n')

// Formatierte Felder je Blockart; alles andere ist eine Zeile (Name, Bildunterschrift, Shop-Text …)
const RICH: Record<string, readonly string[]> = {
  richtext: ['content'], 'centered-text': ['text'], portrait: ['text'], image: ['text'],
}

/** Leer, auch als leerer Absatz aus dem Rich-Text-Editor („<p></p>“) */
export function isBlankText(value: string | null | undefined): boolean {
  if (!value) return true
  return value.replace(/<[^>]*>/g, '').replace(/&nbsp;/g, ' ').trim() === ''
}

/** Texte eines Blocks in der Reihenfolge des Editors; Leeres fehlt */
export function blockTexts(value: object): BlockText[] {
  const block = value as { type?: string; textPosition?: string; showCaptions?: boolean; [key: string]: unknown }
  const out: BlockText[] = []
  const rich = RICH[block.type ?? ''] ?? []
  const images = Array.isArray(block.images) && block.images.length > 0
  for (const field of BLOCK_TEXTS) {
    // Bild-Block: alt/caption am Block spiegeln das erste Bild (ältere Stände), die Bilder selbst zählen
    if (block.type === 'image' && images && (field === 'alt' || field === 'caption')) continue
    // Text neben dem Bild erscheint nur mit gewählter Lage
    if (block.type === 'image' && field === 'text' && (block.textPosition ?? 'none') === 'none') continue
    const value = block[field]
    if (typeof value === 'string' && !isBlankText(value)) out.push({ field, list: null, index: 0, source: value, rich: rich.includes(field) })
  }
  for (const list of BLOCK_TEXT_LISTS) {
    // Portrait: Schaltflächen gibt es nur mit dem Klickverhalten „Hub“
    if (block.type === 'portrait' && list === 'links' && block.clickAction !== 'hub') continue
    const items = block[list]
    if (!Array.isArray(items)) continue
    items.forEach((item, index) => {
      if (!item || typeof item !== 'object') return
      for (const field of BLOCK_TEXTS) {
        // Galerie: Bildunterschriften erscheinen nur, wenn sie eingeschaltet sind
        if (block.type === 'image-gallery' && field === 'caption' && block.showCaptions === false) continue
        const value = (item as Record<string, unknown>)[field]
        if (typeof value === 'string' && !isBlankText(value)) out.push({ field, list, index, source: value, rich: false })
      }
    })
  }
  return out
}

/** Texte je Block, jeder Ausgangstext nur beim ersten Vorkommen (gleicher Text = eine Übersetzung) */
export function pageTexts(blocks: object[]): BlockText[][] {
  const seen = new Set<string>()
  return blocks.map(block => blockTexts(block).filter(text => {
    const key = normalizeSource(text.source)
    if (seen.has(key)) return false
    seen.add(key)
    return true
  }))
}
