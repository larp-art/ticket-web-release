import { useEffect, useRef, useState } from 'react'
import { useTranslation } from 'react-i18next'
import RichTextEditor from '../RichTextEditor'
import { parseBlocks } from '../../types/blocks'
import { isBlankText, normalizeSource, pageTexts, type BlockText } from '../../utils/pageTexts'
import { TRANSLATION_SAVE_DELAY, useContentTranslations, useSaveContentTranslation } from './LocalizedField'
import { useDialogs } from '../ui/DialogProvider'

// Seiten-Editor in einer anderen Sprache als Deutsch: dieselben Blöcke, nur ihre Texte. Aufbau, Bilder und Einstellungen
// gelten für alle Sprachen und werden in der Ausgangssprache bearbeitet. Jedes Textfeld ist mit dem deutschen Text vorbelegt
// (so erscheint er auch, solange es keine Übersetzung gibt) und wird Stück für Stück angepasst. Gespeichert wird wie beim
// Schalter am Feld kurz nach dem Tippen in den Inhaltsübersetzungen (Einstellungen → Sprachen & Texte → Eigene Inhalte).

const inputCls = 'w-full px-[0.6rem] py-[0.4rem] bg-bg border border-border rounded text-content text-sm'

export default function BlockTranslator({ source, lang, sourceName }: {
  /** Inhalt der Seite in der Ausgangssprache (Blöcke als JSON) */
  source: string
  lang: string
  /** Name der Ausgangssprache (Deutsch) */
  sourceName: string
}) {
  const { t } = useTranslation()
  const translations = useContentTranslations()
  const blocks = parseBlocks(source)
  const texts = pageTexts(blocks)

  if (blocks.length === 0) return (
    <div className="p-8 text-center border border-dashed border-border rounded text-muted">{t('admin.blockEditor.empty')}</div>
  )
  if (!translations.loaded) return <p className="text-sm text-muted">{t('admin.pages.translate.loading')}</p>

  return (
    <div data-testid="block-translator">
      {blocks.map((block, index) => (
        <div key={block.id} className="border border-border rounded-lg mb-3 overflow-hidden bg-surface">
          <div className="flex items-center gap-[0.4rem] flex-wrap px-[0.6rem] py-[0.4rem] bg-ac-sunken border-b border-border">
            <span className="text-[0.75rem] font-bold text-muted mr-1">{t(`admin.blockEditor.types.${block.type}`)}</span>
            <span className="text-[0.7rem] text-muted">{t(`admin.blockEditor.widths.${block.width}`)}</span>
          </div>
          <div className="p-3 flex flex-col gap-3">
            {texts[index].length === 0
              ? <p className="text-xs text-muted m-0">{t('admin.pages.translate.noTexts')}</p>
              : texts[index].map(text => (
                <TranslationField key={`${lang}:${normalizeSource(text.source)}`} lang={lang} text={text}
                  stored={translations.stored(lang, text.source)} sourceName={sourceName} />
              ))}
          </div>
        </div>
      ))}
    </div>
  )
}

function fieldLabel(t: (key: string, options?: Record<string, unknown>) => string, text: BlockText) {
  const field = t(`admin.pages.translate.fields.${text.field}`)
  if (!text.list) return field
  const item = t(text.list === 'images' ? 'admin.pages.translate.image' : 'admin.pages.translate.link', { n: text.index + 1 })
  return `${item} · ${field}`
}

/** Lesbarer Ausgangstext zum Vergleichen (formatierter Text ohne Auszeichnung, Absätze als Zeilen) */
function plain(source: string, rich: boolean) {
  if (!rich) return source
  const withBreaks = source.replace(/<\/(p|h[1-6]|li)>/gi, '\n').replace(/<br\s*\/?>/gi, '\n')
  return (new DOMParser().parseFromString(withBreaks, 'text/html').body.textContent ?? '').replace(/\n{3,}/g, '\n\n').trim()
}

function TranslationField({ lang, text, stored, sourceName }: {
  lang: string
  text: BlockText
  /** Gespeicherte Übersetzung, '' ohne */
  stored: string
  sourceName: string
}) {
  const { t } = useTranslation()
  const { confirm } = useDialogs()
  const save = useSaveContentTranslation()
  const key = normalizeSource(text.source)
  // Getipptes bis zum Speichern; null = es gilt, was gespeichert ist (oder der Ausgangstext)
  const [draft, setDraft] = useState<string | null>(null)
  const pending = useRef<{ value: string; timer: ReturnType<typeof setTimeout> } | null>(null)
  const flush = () => {
    const job = pending.current
    if (!job) return
    clearTimeout(job.timer)
    pending.current = null
    save.mutate({ lang, key, value: isBlankText(job.value) ? '' : job.value })
  }
  const flushRef = useRef(flush)
  flushRef.current = flush
  useEffect(() => () => flushRef.current(), [])

  const translated = stored.trim() !== ''
  const value = draft ?? (translated ? stored : text.source)
  const edit = (next: string) => {
    if (pending.current) clearTimeout(pending.current.timer)
    setDraft(next)
    pending.current = { value: next, timer: setTimeout(() => flushRef.current(), TRANSLATION_SAVE_DELAY) }
  }
  const reset = async () => {
    if (!(await confirm({ message: t('admin.pages.translate.resetConfirm', { source: sourceName }), danger: true }))) return
    if (pending.current) clearTimeout(pending.current.timer)
    pending.current = null
    setDraft(null)
    save.mutate({ lang, key, value: '' })
  }
  // Noch nicht gespeichert: Getipptes weicht vom gespeicherten Stand ab (leer gilt als „keine Übersetzung“)
  const dirty = draft != null && (isBlankText(draft) ? translated : draft !== stored)
  const status = dirty ? 'saving' : translated ? 'done' : 'copied'

  return (
    <div className="flex flex-col gap-1" data-testid="translation-field">
      <div className="flex items-center gap-2 flex-wrap">
        <span className="text-xs font-semibold text-muted">{fieldLabel(t, text)}</span>
        <span className={`text-[0.7rem] px-[0.4rem] py-[0.05rem] rounded border ${status === 'copied'
          ? 'border-ac-warning-strong text-fg-warning'
          : 'border-ac-success-strong text-fg-success'}`}>
          {status === 'copied' ? t('admin.pages.translate.copied', { source: sourceName })
            : status === 'saving' ? t('admin.pages.translate.saving') : `✓ ${t('admin.pages.translate.done')}`}
        </span>
        {save.isError && <span className="text-[0.7rem] text-fg-danger-strong">{t('admin.pages.translate.saveFailed')}</span>}
        {translated && (
          <button type="button" onClick={reset}
            className="ml-auto px-[0.45rem] py-[0.1rem] text-[0.7rem] bg-transparent border border-border rounded text-muted cursor-pointer">
            {t('admin.pages.translate.reset', { source: sourceName })}
          </button>
        )}
      </div>
      {text.rich
        ? <RichTextEditor value={value} onChange={edit} minHeight={120} />
        : <input value={value} onChange={e => edit(e.target.value)} className={inputCls} />}
      <details className="text-xs text-muted">
        <summary className="cursor-pointer">{t('admin.pages.translate.showSource', { source: sourceName })}</summary>
        <p className="mt-1 mb-0 whitespace-pre-line wrap-anywhere">{plain(text.source, text.rich)}</p>
      </details>
    </div>
  )
}
