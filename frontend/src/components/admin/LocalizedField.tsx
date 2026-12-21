import { createContext, Fragment, useContext, useEffect, useRef, useState, type ReactNode } from 'react'
import { useTranslation } from 'react-i18next'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { apiClient } from '../../api/client'
import FlagIcon from '../FlagIcon'
import { FALLBACK_LANGUAGE, useLanguages } from '../../i18n/languages'
import { forgetContentTranslations } from '../../i18n/content'
import { normalizeSource } from '../../utils/pageTexts'

// Übersetzen am Feld, einheitlich für jeden selbst gepflegten Text (Titel, Beschreibung, Kategorie, Zusatzbuchung,
// Formularfeld, Vorlagentext …):
//
//   <Translatable source={name} inputClassName={inputCls}>
//     <input value={name} onChange={…} className={inputCls} />
//   </Translatable>
//
// Neben dem Feld steht der Sprachschalter: bei einer weiteren Sprache zwei Knöpfe (DE | EN), ab zwei weiteren Sprachen
// eine Auswahlliste. In der Ausgangssprache (Deutsch) erscheint das Feld selbst, in jeder anderen Sprache die Übersetzung
// dieses Texts. Alle Felder folgen dem Hauptschalter der Oberfläche: Wer ihn umstellt, stellt alle Felder um; der
// Schalter am Feld gilt nur für dieses eine Feld.
// Gespeichert werden Übersetzungen sofort (kurz nach dem Tippen) in den Inhaltsübersetzungen, dieselben wie unter
// Einstellungen → Sprachen & Texte → Eigene Inhalte. Die Übersetzung hängt am Ausgangstext: Wird er geändert, braucht er
// eine neue. Bei nur einer Sprache gibt es keinen Schalter.

interface Translation { language: string; source: string; value: string }

const QUERY_KEY = ['texts-content-translations']
/** Übersetzungen speichern sich so kurz nach dem letzten Tastendruck */
export const TRANSLATION_SAVE_DELAY = 700
const SAVE_DELAY = TRANSLATION_SAVE_DELAY
const normalize = normalizeSource

/**
 * Sprache, in der die übersetzbaren Felder darunter stehen (Seiten-Editor: Umschalter oben über der Seite). Ohne: die
 * Sprache der Oberfläche. Der Schalter am einzelnen Feld gilt weiter nur für dieses Feld.
 */
export const EditLanguageContext = createContext<string | null>(null)

/** Alle Übersetzungen eigener Inhalte (eine Abfrage, geteilt von allen Feldern einer Seite) */
export function useContentTranslations(enabled = true) {
  const { data, isLoading } = useQuery({
    queryKey: QUERY_KEY,
    queryFn: () => apiClient.get<Translation[]>('/texts/admin/content/translations').then(r => r.data),
    staleTime: 60_000,
    enabled,
  })
  return {
    loaded: data != null,
    loading: isLoading,
    /** Gespeicherte Übersetzung des Ausgangstexts in der Sprache, '' ohne */
    stored: (language: string, source: string) => {
      const key = normalize(source ?? '')
      return data?.find(x => x.language === language && x.source === key)?.value ?? ''
    },
  }
}

/** Übersetzung speichern; ein leerer Wert löscht sie (dann gilt wieder der Ausgangstext) */
export function useSaveContentTranslation() {
  const qc = useQueryClient()
  return useMutation({
    mutationFn: (change: { lang: string; key: string; value: string }) =>
      apiClient.put('/texts/admin/content', [{ language: change.lang, source: change.key, value: change.value.trim() === '' ? null : change.value }]),
    onSuccess: async () => {
      forgetContentTranslations()
      await qc.invalidateQueries({ queryKey: QUERY_KEY })
      await qc.invalidateQueries({ queryKey: ['texts-admin-content'] })
    },
  })
}

interface CoreProps {
  /** Ausgangstext (Deutsch), an dem die Übersetzungen hängen */
  source: string
  /** Eingabe für die gewählte Sprache: das Feld selbst (lang = Ausgangssprache) oder dieselbe Eingabe für die Übersetzung */
  render: (lang: string, translation: { value: string; onChange: (value: string) => void; disabled: boolean } | null) => ReactNode
  /** Mehrzeilige oder große Felder: Schalter rechts über dem Feld statt daneben */
  multiline?: boolean
  /** Früheres englisches Speicherfeld, in dem noch ein nicht übernommener Text steht (siehe EnglishFieldsImport) */
  legacyEn?: { value: string; onChange: (value: string) => void }
  className?: string
}

function TranslatableCore({ source, render, multiline, legacyEn, className = '' }: CoreProps) {
  const { t, i18n } = useTranslation()
  const { languages } = useLanguages()
  const forced = useContext(EditLanguageContext)
  const wanted = forced ?? i18n.language
  const main = languages.some(l => l.code === wanted) ? wanted : FALLBACK_LANGUAGE
  // Eigene Wahl am Feld gilt, bis der Hauptschalter umgestellt wird
  const [own, setOwn] = useState<{ lang: string; main: string } | null>(null)
  const lang = own && own.main === main && languages.some(l => l.code === own.lang) ? own.lang : main
  const key = normalize(source ?? '')
  const others = languages.filter(l => l.code !== FALLBACK_LANGUAGE)
  const translations = useContentTranslations(others.length > 0)
  const data = translations.loaded
  const stored = (language: string) => translations.stored(language, key)

  // Entwurf der gerade bearbeiteten Übersetzung; verfällt, sobald Sprache oder Ausgangstext wechseln
  const [draft, setDraft] = useState<{ lang: string; key: string; value: string } | null>(null)
  const pending = useRef<{ lang: string; key: string; value: string; timer: ReturnType<typeof setTimeout> } | null>(null)
  const save = useSaveContentTranslation()
  const flush = () => {
    const job = pending.current
    if (!job) return
    clearTimeout(job.timer)
    pending.current = null
    save.mutate({ lang: job.lang, key: job.key, value: job.value })
  }
  // Beim Verlassen der Seite nichts Getipptes verlieren
  const flushRef = useRef(flush)
  flushRef.current = flush
  useEffect(() => () => flushRef.current(), [])

  if (others.length === 0) return <>{render(FALLBACK_LANGUAGE, null)}</>

  const useLegacy = lang === 'en' && legacyEn != null && legacyEn.value.trim() !== ''
  const translationValue = draft && draft.lang === lang && draft.key === key ? draft.value : stored(lang)
  const editTranslation = (value: string) => {
    if (pending.current && (pending.current.lang !== lang || pending.current.key !== key)) flush()
    if (pending.current) clearTimeout(pending.current.timer)
    setDraft({ lang, key, value })
    pending.current = { lang, key, value, timer: setTimeout(flush, SAVE_DELAY) }
  }
  const choose = (code: string) => { flush(); setOwn({ lang: code, main }) }

  const missing = (code: string) => code !== FALLBACK_LANGUAGE && key !== ''
    && !(code === 'en' && legacyEn != null && legacyEn.value.trim() !== '')
    && (draft && draft.lang === code && draft.key === key ? draft.value : stored(code)).trim() === ''
  const dot = <span className="text-[0.55rem] text-fg-danger-dim" title={t('admin.common.translationMissing')}>●</span>
  const frame = 'shrink-0 rounded border border-ac-fill-dim'

  const switcher = others.length === 1 ? (
    <div role="group" className={`inline-flex overflow-hidden ${frame}`}>
      {languages.map((l, index) => (
        <button key={l.code} type="button" onClick={() => choose(l.code)}
          title={l.name} aria-label={t('admin.common.editLanguage', { language: l.name })} aria-pressed={lang === l.code}
          className={`flex items-center gap-[0.3rem] px-2 py-[0.3rem] text-[0.7rem] font-semibold leading-none cursor-pointer ${
            index > 0 ? 'border-l border-ac-fill-dim' : ''} ${
            lang === l.code ? 'bg-ac-line text-fg-strong' : 'bg-transparent text-fg-muted'
          }`}>
          <FlagIcon code={l.code} size={14} />
          {l.code.toUpperCase()}
          {missing(l.code) && dot}
        </button>
      ))}
    </div>
  ) : (
    // Die Auswahlliste ist selbst das umrandete Feld (Farben wie alle Eingaben des Admin-Bereichs), die Flagge liegt darin
    <span className="relative inline-flex shrink-0 items-center">
      <span className="pointer-events-none absolute left-2 flex items-center"><FlagIcon code={lang} size={14} /></span>
      <select value={lang} onChange={e => choose(e.target.value)} aria-label={t('admin.common.fieldLanguage')}
        className="rounded border border-ac-fill-dim py-[0.25rem] pl-7 pr-1 !text-[0.75rem] font-semibold leading-tight cursor-pointer">
        {languages.map(l => (
          <option key={l.code} value={l.code}>{l.code.toUpperCase()}{missing(l.code) ? ' ●' : ''}</option>
        ))}
      </select>
    </span>
  )

  // Eigener Schlüssel je Sprache: Eingaben mit innerem Zustand (RichTextEditor) fangen mit dem richtigen Text neu an
  const input = (
    <Fragment key={`${lang}:${data ? 1 : 0}`}>
      {lang === FALLBACK_LANGUAGE
        ? render(lang, null)
        : useLegacy
          ? render(lang, { value: legacyEn!.value, onChange: legacyEn!.onChange, disabled: false })
          : render(lang, { value: translationValue, onChange: editTranslation, disabled: key === '' })}
    </Fragment>
  )

  if (multiline) return (
    <div className={className}>
      <div className="flex justify-end mb-1">{switcher}</div>
      {input}
    </div>
  )
  return (
    <div className={`flex items-center gap-2 ${className}`}>
      <div className="flex-1 min-w-0">{input}</div>
      {switcher}
    </div>
  )
}

/** Beliebiges Eingabefeld übersetzbar machen: children ist das Feld selbst, die Übersetzung bekommt ein schlichtes Feld. */
export function Translatable({ source, children, multiline, inputClassName = '', className, disabled }: {
  source: string | null | undefined
  children: ReactNode
  multiline?: boolean
  /** Klassen des Felds, damit die Übersetzung genauso aussieht */
  inputClassName?: string
  className?: string
  disabled?: boolean
}) {
  const { t } = useTranslation()
  return (
    <TranslatableCore source={source ?? ''} multiline={multiline} className={className}
      render={(_, translation) => {
        if (!translation) return children
        const common = {
          value: translation.value,
          disabled: disabled || translation.disabled,
          placeholder: translation.disabled ? t('admin.common.translationNeedsSource') : t('admin.common.translationPlaceholder'),
          className: inputClassName,
        }
        return multiline
          ? <textarea {...common} rows={3} onChange={e => translation.onChange(e.target.value)} />
          : <input {...common} onChange={e => translation.onChange(e.target.value)} />
      }} />
  )
}

interface LocalizedFieldProps {
  de: string
  en: string
  onDeChange: (value: string) => void
  onEnChange: (value: string) => void
  renderInput: (value: string, onChange: (value: string) => void, lang: string) => ReactNode
  multiline?: boolean
  /**
   * Feld, das kein einzelner Text ist (Seiteninhalt aus Blöcken; deren Texte werden unter Sprachen & Texte übersetzt):
   * kein Sprachschalter, außer es steht noch eine frühere englische Fassung im alten Feld.
   */
  legacyOnly?: boolean
}

/**
 * Wie Translatable, für Felder mit eigener Eingabe-Komponente (z. B. RichTextEditor): renderInput zeichnet sie für den
 * Ausgangstext und genauso für jede Übersetzung. en/onEnChange sind das frühere englische Speicherfeld (Title/TitleEn).
 */
export default function LocalizedField({ de, en, onDeChange, onEnChange, renderInput, multiline, legacyOnly }: LocalizedFieldProps) {
  const [legacyLang, setLegacyLang] = useState<'de' | 'en'>('de')
  const [hadLegacy, setHadLegacy] = useState(false)
  if (legacyOnly && !hadLegacy && (en ?? '').trim() !== '') setHadLegacy(true)
  if (legacyOnly) {
    if (!hadLegacy) return <>{renderInput(de, onDeChange, 'de')}</>
    return (
      <div>
        <div className="flex justify-end mb-1">
          <div role="group" className="inline-flex overflow-hidden rounded border border-ac-fill-dim">
            {(['de', 'en'] as const).map(code => (
              <button key={code} type="button" onClick={() => setLegacyLang(code)} aria-pressed={legacyLang === code}
                className={`flex items-center gap-[0.3rem] px-2 py-[0.3rem] text-[0.7rem] font-semibold leading-none cursor-pointer ${
                  legacyLang === code ? 'bg-ac-line text-fg-strong' : 'bg-transparent text-fg-muted'}`}>
                <FlagIcon code={code} size={14} />
                {code.toUpperCase()}
              </button>
            ))}
          </div>
        </div>
        {legacyLang === 'de' ? renderInput(de, onDeChange, 'de') : renderInput(en, onEnChange, 'en')}
      </div>
    )
  }
  return (
    <TranslatableCore source={de} multiline={multiline} legacyEn={{ value: en ?? '', onChange: onEnChange }}
      render={(lang, translation) => (translation
        ? renderInput(translation.value, translation.disabled ? () => {} : translation.onChange, lang)
        : renderInput(de, onDeChange, lang))} />
  )
}
