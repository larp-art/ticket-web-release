import { useMemo, useRef, useState } from 'react'
import { Link } from 'react-router-dom'
import { useTranslation } from 'react-i18next'
import { keepPreviousData, useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { apiClient } from '../../api/client'
import { errorText } from '../../utils/errorText'
import { loadLanguageSetup, loadOverrides } from '../../i18n/config'
import { forgetContentTranslations } from '../../i18n/content'
import { BUNDLED_LANGUAGES } from '../../i18n/languages'
import { bundledTexts, flattenTexts, type FlatTexts } from '../../i18n/overrides'
import { btnCls, inpCls } from './settingsShared'

// Einstellungen → Sprachen & Texte (TextsController):
//  · Sprachen: welche Sprachen die Instanz anbietet, welche die Standardsprache ist, eigene Sprachen anlegen
//  · Texte: jeden Text der Oberfläche und des Servers (Meldungen, E-Mails, Dokumente) je Sprache anpassen
//  · Eigene Inhalte: selbst gepflegte Texte (Ticketarten, Feldnamen, Vorlagen …) übersetzen
// Angepasst wird immer nur die Abweichung vom mitgelieferten Text; „Zurücksetzen“ stellt ihn wieder her.

type Area = 'ui' | 'server'
interface OverrideRow { area: Area; language: string; key: string; value: string }
interface Catalog { server: Record<string, FlatTexts>; overrides: OverrideRow[] }
interface AdminLanguage { code: string; name: string; builtIn: boolean; enabled: boolean }
interface AdminLanguages { default: string; languages: AdminLanguage[] }
interface ContentData {
  sources: { source: string; origins: { kind: string; context: string | null }[]; html: boolean }[]
  translations: { language: string; source: string; value: string }[]
}

const REFERENCE = 'de'
const PAGE_SIZE = 40

// Gruppen für den Filter: aus Bereich und erstem Schlüsselteil
const GROUPS = ['all', 'public', 'admin', 'mail', 'server'] as const
type Group = typeof GROUPS[number]
const PUBLIC_UI = new Set(['public', 'auth', 'common', 'nav', 'footer', 'upload', 'maintenance'])

function groupOf(area: Area, key: string): Exclude<Group, 'all'> {
  const head = key.split('.', 1)[0]
  if (area === 'server') return head.startsWith('mail') ? 'mail' : 'server'
  return PUBLIC_UI.has(head) ? 'public' : 'admin'
}

const tabCls = (active: boolean) =>
  `px-4 py-2 text-sm border-0 border-b-2 bg-transparent cursor-pointer ${active ? 'border-red text-content font-semibold' : 'border-transparent text-muted'}`
const smallBtn = 'px-3 py-1 text-xs rounded border border-[color:var(--ac-444444,#444444)] bg-transparent text-content cursor-pointer disabled:opacity-40'

export default function SettingsLanguagesPage() {
  const { t } = useTranslation()
  const [tab, setTab] = useState<'languages' | 'texts' | 'content' | 'mails'>('languages')

  const languages = useQuery({
    queryKey: ['texts-admin-languages'],
    queryFn: () => apiClient.get<AdminLanguages>('/texts/admin/languages').then(r => r.data),
  })

  return (
    <div className={`w-full ${tab === 'mails' ? 'max-w-[1600px]' : 'max-w-[1200px]'} mx-auto p-4 sm:p-8`}>
      <Link to="/admin/settings" className="text-muted text-sm no-underline">← {t('admin.settings.title')}</Link>
      <h1 className="font-heading my-4">{t('admin.texts.title')}</h1>
      <p className="text-muted text-sm mb-6 max-w-[800px]">{t('admin.texts.intro')}</p>

      <div className="flex gap-1 border-b border-border mb-6" role="tablist">
        {(['languages', 'texts', 'content', 'mails'] as const).map(id => (
          <button key={id} role="tab" aria-selected={tab === id} className={tabCls(tab === id)} onClick={() => setTab(id)}>
            {t(`admin.texts.tabs.${id}`)}
          </button>
        ))}
      </div>

      {languages.data && tab === 'languages' && <LanguagesTab data={languages.data} />}
      {languages.data && tab === 'texts' && <TextsTab languages={languages.data} />}
      {languages.data && tab === 'content' && <ContentTab languages={languages.data} />}
      {languages.data && tab === 'mails' && <MailsTab languages={languages.data} />}
    </div>
  )
}

// ── Sprachen ──

function LanguagesTab({ data }: { data: AdminLanguages }) {
  const { t } = useTranslation()
  const qc = useQueryClient()
  const [rows, setRows] = useState<AdminLanguage[]>(data.languages)
  const [def, setDef] = useState(data.default)
  const [code, setCode] = useState('')
  const [name, setName] = useState('')
  const [message, setMessage] = useState<{ text: string; error: boolean } | null>(null)

  const save = useMutation({
    mutationFn: () => apiClient.put('/texts/admin/languages', { default: def, languages: rows }),
    onSuccess: async () => {
      setMessage({ text: t('admin.texts.languages.saved'), error: false })
      await qc.invalidateQueries({ queryKey: ['texts-admin-languages'] })
      await loadLanguageSetup()
    },
    onError: err => setMessage({ text: errorText(err) ?? t('admin.texts.saveFailed'), error: true }),
  })

  const add = () => {
    const c = code.trim().toLowerCase()
    if (!/^[a-z]{2,3}(-[a-z0-9]{2,8})?$/.test(c)) return setMessage({ text: t('admin.texts.languages.invalidCode'), error: true })
    if (rows.some(r => r.code === c)) return setMessage({ text: t('admin.texts.languages.exists'), error: true })
    setRows([...rows, { code: c, name: name.trim() || c, builtIn: false, enabled: false }])
    setCode(''); setName(''); setMessage(null)
  }

  return (
    <section className="max-w-[760px]">
      <p className="text-muted text-sm mb-4">{t('admin.texts.languages.help')}</p>
      <table className="w-full text-sm border-collapse mb-4">
        <thead>
          <tr className="text-left text-muted text-xs uppercase">
            <th className="py-2 pr-3">{t('admin.texts.languages.language')}</th>
            <th className="py-2 pr-3">{t('admin.texts.languages.code')}</th>
            <th className="py-2 pr-3">{t('admin.texts.languages.offered')}</th>
            <th className="py-2 pr-3">{t('admin.texts.languages.default')}</th>
            <th />
          </tr>
        </thead>
        <tbody>
          {rows.map(row => (
            <tr key={row.code} className="border-t border-border">
              <td className="py-2 pr-3">
                {row.builtIn ? row.name : (
                  <input className={inpCls} value={row.name} aria-label={t('admin.texts.languages.language')}
                    onChange={e => setRows(rows.map(r => r.code === row.code ? { ...r, name: e.target.value } : r))} />
                )}
                {row.builtIn && <span className="ml-2 text-xs text-muted">{t('admin.texts.languages.builtIn')}</span>}
              </td>
              <td className="py-2 pr-3 font-mono text-xs">{row.code}</td>
              <td className="py-2 pr-3">
                <input type="checkbox" checked={row.enabled || row.code === def} disabled={row.code === def}
                  aria-label={t('admin.texts.languages.offered')}
                  onChange={e => setRows(rows.map(r => r.code === row.code ? { ...r, enabled: e.target.checked } : r))} />
              </td>
              <td className="py-2 pr-3">
                <input type="radio" name="default-language" checked={row.code === def} aria-label={t('admin.texts.languages.default')}
                  onChange={() => { setDef(row.code); setRows(rows.map(r => r.code === row.code ? { ...r, enabled: true } : r)) }} />
              </td>
              <td className="py-2 text-right">
                {!row.builtIn && row.code !== def && (
                  <button className={smallBtn} onClick={() => setRows(rows.filter(r => r.code !== row.code))}>{t('admin.texts.languages.remove')}</button>
                )}
              </td>
            </tr>
          ))}
        </tbody>
      </table>

      <div className="flex flex-wrap gap-2 items-end mb-6">
        <label className="text-xs text-muted flex flex-col gap-1">
          {t('admin.texts.languages.code')}
          <input className={`${inpCls} w-24`} value={code} placeholder="pl" onChange={e => setCode(e.target.value)} />
        </label>
        <label className="text-xs text-muted flex flex-col gap-1">
          {t('admin.texts.languages.language')}
          <input className={inpCls} value={name} placeholder="Polski" onChange={e => setName(e.target.value)} />
        </label>
        <button className={smallBtn} onClick={add}>{t('admin.texts.languages.add')}</button>
      </div>
      <p className="text-muted text-xs mb-4">{t('admin.texts.languages.addHelp')}</p>

      <button className={btnCls} disabled={save.isPending} onClick={() => save.mutate()}>{t('admin.texts.save')}</button>
      {message && <p className="text-sm mt-3" style={{ color: message.error ? '#e57373' : '#81c784' }} role="status">{message.text}</p>}
    </section>
  )
}

// ── Texte ──

interface TextRow { area: Area; key: string; group: Exclude<Group, 'all'>; reference: string; shipped: string | undefined }

function TextsTab({ languages }: { languages: AdminLanguages }) {
  const { t } = useTranslation()
  const qc = useQueryClient()
  const [language, setLanguage] = useState(languages.default)
  const [group, setGroup] = useState<Group>('all')
  const [search, setSearch] = useState('')
  const [only, setOnly] = useState<'all' | 'changed' | 'missing'>('all')
  const [page, setPage] = useState(0)
  const [message, setMessage] = useState<{ text: string; error: boolean } | null>(null)
  const fileInput = useRef<HTMLInputElement>(null)

  const catalog = useQuery({
    queryKey: ['texts-admin-catalog'],
    queryFn: () => apiClient.get<Catalog>('/texts/admin/catalog').then(r => r.data),
  })

  const overrides = useMemo(() => {
    const map = new Map<string, string>()
    for (const o of catalog.data?.overrides ?? []) map.set(`${o.area}|${o.language}|${o.key}`, o.value)
    return map
  }, [catalog.data])

  // Alle Texte: Oberfläche (mitgeliefert im Browser) und Server (vom Server geliefert). Maßgeblich ist Deutsch.
  const rows = useMemo<TextRow[]>(() => {
    if (!catalog.data) return []
    const uiReference = flattenTexts(bundledTexts(REFERENCE))
    const uiShipped = flattenTexts(bundledTexts(language))
    const serverReference = catalog.data.server[REFERENCE] ?? {}
    const serverShipped = catalog.data.server[language] ?? {}
    const ui = Object.keys(uiReference).map<TextRow>(key => ({
      area: 'ui', key, group: groupOf('ui', key),
      reference: overrides.get(`ui|${REFERENCE}|${key}`) ?? uiReference[key], shipped: uiShipped[key],
    }))
    const server = Object.keys(serverReference).sort().map<TextRow>(key => ({
      area: 'server', key, group: groupOf('server', key),
      reference: overrides.get(`server|${REFERENCE}|${key}`) ?? serverReference[key], shipped: serverShipped[key],
    }))
    return [...ui, ...server]
  }, [catalog.data, language, overrides])

  const valueOf = (row: TextRow) => overrides.get(`${row.area}|${language}|${row.key}`)

  const filtered = useMemo(() => {
    const needle = search.trim().toLowerCase()
    return rows.filter(row => {
      if (group !== 'all' && row.group !== group) return false
      const own = valueOf(row)
      if (only === 'changed' && own === undefined) return false
      if (only === 'missing' && (own !== undefined || row.shipped !== undefined)) return false
      if (!needle) return true
      return row.key.toLowerCase().includes(needle) || row.reference.toLowerCase().includes(needle)
        || (own ?? row.shipped ?? '').toLowerCase().includes(needle)
    })
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [rows, group, search, only, overrides, language])

  const missingCount = useMemo(
    () => rows.filter(r => r.shipped === undefined && valueOf(r) === undefined).length,
    // eslint-disable-next-line react-hooks/exhaustive-deps
    [rows, overrides, language])

  const refresh = async () => {
    await qc.invalidateQueries({ queryKey: ['texts-admin-catalog'] })
    await loadOverrides(language, true)
  }

  const save = useMutation({
    mutationFn: (changes: { area: Area; language: string; key: string; value: string | null }[]) => apiClient.put('/texts/admin/texts', changes),
    onSuccess: async () => { setMessage(null); await refresh() },
    onError: err => setMessage({ text: errorText(err) ?? t('admin.texts.saveFailed'), error: true }),
  })

  const commit = (row: TextRow, text: string) => {
    const current = valueOf(row)
    // Unverändert gegenüber dem mitgelieferten Text = keine Anpassung nötig
    const next = text === '' || text === row.shipped ? null : text
    if ((current ?? null) === next) return
    save.mutate([{ area: row.area, language, key: row.key, value: next }])
  }

  const exportFile = () => {
    const texts: Record<Area, Record<string, { [REFERENCE]: string; text: string }>> = { ui: {}, server: {} }
    for (const row of rows) texts[row.area][row.key] = { [REFERENCE]: row.reference, text: valueOf(row) ?? row.shipped ?? '' }
    const blob = new Blob([JSON.stringify({ language, reference: REFERENCE, texts }, null, 2)], { type: 'application/json' })
    const link = document.createElement('a')
    link.href = URL.createObjectURL(blob)
    link.download = t('admin.texts.texts.exportFileName', { language })
    link.click()
    URL.revokeObjectURL(link.href)
  }

  const importFile = async (file: File) => {
    try {
      const parsed = JSON.parse(await file.text()) as { texts?: Partial<Record<Area, Record<string, { text?: string } | string>>> }
      const known = new Map(rows.map(r => [`${r.area}|${r.key}`, r]))
      const changes: { area: Area; language: string; key: string; value: string | null }[] = []
      for (const area of ['ui', 'server'] as const) {
        for (const [key, entry] of Object.entries(parsed.texts?.[area] ?? {})) {
          const row = known.get(`${area}|${key}`)
          const text = typeof entry === 'string' ? entry : entry?.text
          if (!row || typeof text !== 'string') continue
          const next = text === '' || text === row.shipped ? null : text
          if ((valueOf(row) ?? null) !== next) changes.push({ area, language, key, value: next })
        }
      }
      if (changes.length === 0) return setMessage({ text: t('admin.texts.texts.importNothing'), error: false })
      if (!window.confirm(t('admin.texts.texts.importConfirm', { count: changes.length, language }))) return
      await save.mutateAsync(changes)
      setMessage({ text: t('admin.texts.texts.imported', { count: changes.length }), error: false })
    } catch {
      setMessage({ text: t('admin.texts.texts.importFailed'), error: true })
    }
  }

  const pages = Math.max(1, Math.ceil(filtered.length / PAGE_SIZE))
  const current = Math.min(page, pages - 1)
  const visible = filtered.slice(current * PAGE_SIZE, (current + 1) * PAGE_SIZE)
  const isBundled = BUNDLED_LANGUAGES.some(l => l.code === language)

  return (
    <section>
      <div className="flex flex-wrap gap-3 items-end mb-3">
        <label className="text-xs text-muted flex flex-col gap-1">
          {t('admin.texts.texts.language')}
          <select className={inpCls} value={language} onChange={e => { setLanguage(e.target.value); setPage(0) }}>
            {languages.languages.map(l => <option key={l.code} value={l.code}>{l.name} ({l.code})</option>)}
          </select>
        </label>
        <label className="text-xs text-muted flex flex-col gap-1">
          {t('admin.texts.texts.group')}
          <select className={inpCls} value={group} onChange={e => { setGroup(e.target.value as Group); setPage(0) }}>
            {GROUPS.map(g => <option key={g} value={g}>{t(`admin.texts.groups.${g}`)}</option>)}
          </select>
        </label>
        <label className="text-xs text-muted flex flex-col gap-1">
          {t('admin.texts.texts.show')}
          <select className={inpCls} value={only} onChange={e => { setOnly(e.target.value as typeof only); setPage(0) }}>
            <option value="all">{t('admin.texts.texts.showAll')}</option>
            <option value="changed">{t('admin.texts.texts.showChanged')}</option>
            {!isBundled && <option value="missing">{t('admin.texts.texts.showMissing')}</option>}
          </select>
        </label>
        <label className="text-xs text-muted flex flex-col gap-1 grow min-w-[220px]">
          {t('admin.texts.texts.search')}
          <input className={inpCls} value={search} placeholder={t('admin.texts.texts.searchPlaceholder')}
            onChange={e => { setSearch(e.target.value); setPage(0) }} />
        </label>
        <button className={smallBtn} onClick={exportFile}>{t('admin.texts.texts.export')}</button>
        <button className={smallBtn} onClick={() => fileInput.current?.click()}>{t('admin.texts.texts.import')}</button>
        <input ref={fileInput} type="file" accept="application/json,.json" hidden
          onChange={e => { const f = e.target.files?.[0]; e.target.value = ''; if (f) void importFile(f) }} />
      </div>

      <p className="text-muted text-xs mb-3">
        {t('admin.texts.texts.count', { count: filtered.length })}
        {!isBundled && ` · ${t('admin.texts.texts.missing', { count: missingCount })}`}
        {' · '}{t('admin.texts.texts.help', { name: '{{name}}' })}
      </p>
      {message && <p className="text-sm mb-3" style={{ color: message.error ? '#e57373' : '#81c784' }} role="status">{message.text}</p>}

      <div className="flex flex-col gap-2">
        {visible.map(row => (
          <TextEditorRow key={`${language}|${row.area}|${row.key}`} row={row} own={valueOf(row)}
            showReference={language !== REFERENCE || valueOf(row) !== undefined} onCommit={text => commit(row, text)} />
        ))}
        {catalog.data && visible.length === 0 && <p className="text-muted text-sm">{t('admin.texts.texts.none')}</p>}
      </div>

      {pages > 1 && (
        <div className="flex items-center gap-3 mt-4 text-sm">
          <button className={smallBtn} disabled={current === 0} onClick={() => setPage(current - 1)}>←</button>
          <span className="text-muted">{t('admin.texts.texts.page', { page: current + 1, pages })}</span>
          <button className={smallBtn} disabled={current >= pages - 1} onClick={() => setPage(current + 1)}>→</button>
        </div>
      )}
    </section>
  )
}

function TextEditorRow({ row, own, showReference, onCommit }: {
  row: TextRow; own: string | undefined; showReference: boolean; onCommit: (text: string) => void
}) {
  const { t } = useTranslation()
  const initial = own ?? row.shipped ?? ''
  const [text, setText] = useState(initial)
  const changed = own !== undefined
  const lines = Math.min(8, Math.max(1, Math.ceil(Math.max(text.length, row.reference.length) / 70), text.split('\n').length))

  return (
    <div className="bg-surface border border-border rounded px-3 py-2" data-text-key={row.key}>
      <div className="flex flex-wrap items-center gap-2 mb-1">
        <code className="text-[0.7rem] text-muted break-all">{row.key}</code>
        <span className="text-[0.65rem] text-muted border border-border rounded px-1">{t(`admin.texts.groups.${row.group}`)}</span>
        {changed && <span className="text-[0.65rem] rounded px-1" style={{ background: '#e6a700', color: '#000' }}>{t('admin.texts.texts.changed')}</span>}
        {row.shipped === undefined && !changed && <span className="text-[0.65rem] rounded px-1" style={{ background: '#8b0000', color: '#fff' }}>{t('admin.texts.texts.untranslated')}</span>}
        {changed && (
          <button className={`${smallBtn} ml-auto`} onClick={() => { setText(row.shipped ?? ''); onCommit('') }}>{t('admin.texts.texts.reset')}</button>
        )}
      </div>
      {showReference && <div className="text-xs text-muted mb-1 whitespace-pre-wrap break-words">{row.reference}</div>}
      <textarea className={`${inpCls} w-full font-[inherit]`} rows={lines} value={text} aria-label={row.key}
        onChange={e => setText(e.target.value)} onBlur={() => onCommit(text)} />
    </div>
  )
}

// ── Eigene Inhalte ──

function ContentTab({ languages }: { languages: AdminLanguages }) {
  const { t } = useTranslation()
  const qc = useQueryClient()
  const targets = languages.languages.filter(l => l.code !== REFERENCE)
  const [language, setLanguage] = useState(targets[0]?.code ?? '')
  const [search, setSearch] = useState('')
  const [onlyMissing, setOnlyMissing] = useState(false)
  const [page, setPage] = useState(0)
  const [error, setError] = useState<string | null>(null)

  const content = useQuery({
    queryKey: ['texts-admin-content'],
    queryFn: () => apiClient.get<ContentData>('/texts/admin/content').then(r => r.data),
  })

  const translations = useMemo(() => {
    const map = new Map<string, string>()
    for (const tr of content.data?.translations ?? []) if (tr.language === language) map.set(tr.source, tr.value)
    return map
  }, [content.data, language])

  const save = useMutation({
    mutationFn: (change: { source: string; value: string | null }) => apiClient.put('/texts/admin/content', [{ language, ...change }]),
    onSuccess: async () => { setError(null); forgetContentTranslations(); await qc.invalidateQueries({ queryKey: ['texts-admin-content'] }) },
    onError: err => setError(errorText(err) ?? t('admin.texts.saveFailed')),
  })

  if (targets.length === 0) return <p className="text-muted text-sm">{t('admin.texts.content.noTarget')}</p>

  const sources = content.data?.sources ?? []
  const known = new Set(sources.map(s => s.source.trim().replace(/\r\n/g, '\n')))
  const orphans = [...translations.keys()].filter(source => !known.has(source))
  const needle = search.trim().toLowerCase()
  const filtered = sources.filter(s => {
    const key = s.source.trim().replace(/\r\n/g, '\n')
    if (onlyMissing && translations.has(key)) return false
    return !needle || s.source.toLowerCase().includes(needle) || (translations.get(key) ?? '').toLowerCase().includes(needle)
  })
  const pages = Math.max(1, Math.ceil(filtered.length / PAGE_SIZE))
  const current = Math.min(page, pages - 1)

  return (
    <section>
      <p className="text-muted text-sm mb-4 max-w-[800px]">{t('admin.texts.content.help')}</p>
      <div className="flex flex-wrap gap-3 items-end mb-3">
        <label className="text-xs text-muted flex flex-col gap-1">
          {t('admin.texts.texts.language')}
          <select className={inpCls} value={language} onChange={e => { setLanguage(e.target.value); setPage(0) }}>
            {targets.map(l => <option key={l.code} value={l.code}>{l.name} ({l.code})</option>)}
          </select>
        </label>
        <label className="text-xs text-muted flex flex-col gap-1 grow min-w-[220px]">
          {t('admin.texts.texts.search')}
          <input className={inpCls} value={search} onChange={e => { setSearch(e.target.value); setPage(0) }} />
        </label>
        <label className="text-sm flex items-center gap-2 pb-2">
          <input type="checkbox" checked={onlyMissing} onChange={e => { setOnlyMissing(e.target.checked); setPage(0) }} />
          {t('admin.texts.content.onlyMissing')}
        </label>
      </div>
      <p className="text-muted text-xs mb-3">
        {t('admin.texts.content.count', { count: filtered.length, translated: sources.filter(s => translations.has(s.source.trim().replace(/\r\n/g, '\n'))).length, total: sources.length })}
      </p>
      {error && <p className="text-sm mb-3" style={{ color: '#e57373' }} role="alert">{error}</p>}

      <div className="flex flex-col gap-2">
        {filtered.slice(current * PAGE_SIZE, (current + 1) * PAGE_SIZE).map(s => {
          const key = s.source.trim().replace(/\r\n/g, '\n')
          return (
            <ContentRow key={`${language}|${key}`} source={s.source} html={s.html}
              origins={s.origins.map(o => t(`admin.texts.origins.${o.kind}`, { defaultValue: o.kind }) + (o.context ? ` · ${o.context}` : ''))}
              value={translations.get(key)} onCommit={value => save.mutate({ source: s.source, value })} />
          )
        })}
        {content.data && filtered.length === 0 && <p className="text-muted text-sm">{t('admin.texts.content.none')}</p>}
      </div>

      {pages > 1 && (
        <div className="flex items-center gap-3 mt-4 text-sm">
          <button className={smallBtn} disabled={current === 0} onClick={() => setPage(current - 1)}>←</button>
          <span className="text-muted">{t('admin.texts.texts.page', { page: current + 1, pages })}</span>
          <button className={smallBtn} disabled={current >= pages - 1} onClick={() => setPage(current + 1)}>→</button>
        </div>
      )}

      {orphans.length > 0 && (
        <div className="mt-8">
          <h2 className="text-sm font-semibold mb-1">{t('admin.texts.content.orphansTitle')}</h2>
          <p className="text-muted text-xs mb-3">{t('admin.texts.content.orphansHelp')}</p>
          <div className="flex flex-col gap-2">
            {orphans.map(source => (
              <div key={source} className="bg-surface border border-border rounded px-3 py-2 text-sm flex gap-3 items-start">
                <div className="grow min-w-0">
                  <div className="text-muted text-xs whitespace-pre-wrap break-words">{source}</div>
                  <div className="whitespace-pre-wrap break-words">{translations.get(source)}</div>
                </div>
                <button className={smallBtn} onClick={() => save.mutate({ source, value: null })}>{t('admin.texts.content.removeOrphan')}</button>
              </div>
            ))}
          </div>
        </div>
      )}
    </section>
  )
}

function ContentRow({ source, origins, html, value, onCommit }: {
  source: string; origins: string[]; html: boolean; value: string | undefined; onCommit: (value: string | null) => void
}) {
  const { t } = useTranslation()
  const [text, setText] = useState(value ?? '')
  const lines = Math.min(10, Math.max(1, Math.ceil(source.length / 70), source.split('\n').length))
  return (
    <div className="bg-surface border border-border rounded px-3 py-2">
      <div className="flex flex-wrap gap-2 items-center mb-1">
        <span className="text-[0.7rem] text-muted">{origins.join(' | ')}</span>
        {html && <span className="text-[0.65rem] text-muted border border-border rounded px-1">{t('admin.texts.content.html')}</span>}
        {value === undefined && <span className="text-[0.65rem] rounded px-1" style={{ background: '#8b0000', color: '#fff' }}>{t('admin.texts.texts.untranslated')}</span>}
      </div>
      <div className="text-xs text-muted mb-1 whitespace-pre-wrap break-words">{source}</div>
      <textarea className={`${inpCls} w-full font-[inherit]`} rows={lines} value={text} aria-label={source.slice(0, 80)}
        onChange={e => setText(e.target.value)}
        onBlur={() => { if (text !== (value ?? '')) onCommit(text.trim() === '' ? null : text) }} />
    </div>
  )
}

// ── E-Mails: links die Textbausteine der gewählten Mail, rechts die Mail mit Beispieldaten ──

interface MailPreview { subject: string; html: string; keys: string[] }

function MailsTab({ languages }: { languages: AdminLanguages }) {
  const { t, i18n } = useTranslation()
  const qc = useQueryClient()
  const [language, setLanguage] = useState(languages.default)
  const [mail, setMail] = useState('registration')
  const [showKeys, setShowKeys] = useState(false)
  const [error, setError] = useState<string | null>(null)

  const mails = useQuery({
    queryKey: ['texts-admin-mails', i18n.language],
    queryFn: () => apiClient.get<{ id: string; name: string }[]>('/texts/admin/mails').then(r => r.data),
  })
  const preview = useQuery({
    queryKey: ['texts-admin-mail', mail, language, showKeys],
    queryFn: () => apiClient.get<MailPreview>(`/texts/admin/mails/${mail}`, { params: { language, keys: showKeys } }).then(r => r.data),
    // Beim Umschalten und nach dem Speichern bleibt die alte Vorschau stehen, bis die neue da ist
    placeholderData: keepPreviousData,
  })
  const catalog = useQuery({
    queryKey: ['texts-admin-catalog'],
    queryFn: () => apiClient.get<Catalog>('/texts/admin/catalog').then(r => r.data),
  })

  const overrides = useMemo(() => {
    const map = new Map<string, string>()
    for (const o of catalog.data?.overrides ?? []) if (o.area === 'server') map.set(`${o.language}|${o.key}`, o.value)
    return map
  }, [catalog.data])

  // Die Bausteine in der Reihenfolge, in der sie in der Mail vorkommen
  const rows = useMemo<TextRow[]>(() => {
    if (!catalog.data) return []
    const reference = catalog.data.server[REFERENCE] ?? {}
    const shipped = catalog.data.server[language] ?? {}
    return (preview.data?.keys ?? []).filter(key => key in reference).map(key => ({
      area: 'server', key, group: groupOf('server', key),
      reference: overrides.get(`${REFERENCE}|${key}`) ?? reference[key], shipped: shipped[key],
    }))
  }, [catalog.data, preview.data, language, overrides])

  const save = useMutation({
    mutationFn: (change: { key: string; value: string | null }) =>
      apiClient.put('/texts/admin/texts', [{ area: 'server', language, ...change }]),
    onSuccess: async () => {
      setError(null)
      await qc.invalidateQueries({ queryKey: ['texts-admin-catalog'] })
      await qc.invalidateQueries({ queryKey: ['texts-admin-mail'] })
    },
    onError: err => setError(errorText(err) ?? t('admin.texts.saveFailed')),
  })

  const commit = (row: TextRow, text: string) => {
    const current = overrides.get(`${language}|${row.key}`)
    const next = text === '' || text === row.shipped ? null : text
    if ((current ?? null) !== next) save.mutate({ key: row.key, value: next })
  }

  return (
    <section>
      <p className="text-muted text-sm mb-4 max-w-[800px]">{t('admin.texts.mails.help')}</p>
      <div className="flex flex-wrap gap-3 items-end mb-4">
        <label className="text-xs text-muted flex flex-col gap-1">
          {t('admin.texts.mails.mail')}
          <select className={inpCls} value={mail} onChange={e => setMail(e.target.value)}>
            {(mails.data ?? []).map(m => <option key={m.id} value={m.id}>{m.name}</option>)}
          </select>
        </label>
        <label className="text-xs text-muted flex flex-col gap-1">
          {t('admin.texts.texts.language')}
          <select className={inpCls} value={language} onChange={e => setLanguage(e.target.value)}>
            {languages.languages.map(l => <option key={l.code} value={l.code}>{l.name} ({l.code})</option>)}
          </select>
        </label>
      </div>
      {error && <p className="text-sm mb-3" style={{ color: '#e57373' }} role="alert">{error}</p>}

      <div className="grid gap-6 items-start lg:grid-cols-2">
        <div className="min-w-0" data-mail-blocks>
          <h2 className="text-sm font-semibold mb-1">{t('admin.texts.mails.blocks', { count: rows.length })}</h2>
          <p className="text-muted text-xs mb-3">{t('admin.texts.mails.blocksHelp', { name: '{{name}}' })}</p>
          <div className="flex flex-col gap-2 lg:max-h-[760px] lg:overflow-y-auto lg:pr-1">
            {rows.map(row => {
              const own = overrides.get(`${language}|${row.key}`)
              return (
                <TextEditorRow key={`${language}|${row.key}`} row={row} own={own}
                  showReference={language !== REFERENCE || own !== undefined} onCommit={text => commit(row, text)} />
              )
            })}
            {preview.data && catalog.data && rows.length === 0 && <p className="text-muted text-sm">{t('admin.texts.texts.none')}</p>}
          </div>
        </div>

        <div className="min-w-0 lg:sticky lg:top-4" data-mail-preview>
          <div className="flex flex-wrap items-center gap-3 mb-2">
            <button type="button" role="switch" aria-checked={showKeys} onClick={() => setShowKeys(!showKeys)}
              className="flex items-center gap-2 bg-transparent border-0 p-0 text-sm text-content cursor-pointer">
              <span aria-hidden className="relative inline-block w-9 h-5 rounded-full border border-border transition-colors"
                style={{ background: showKeys ? '#8b0000' : 'transparent' }}>
                <span className="absolute top-[2px] w-[14px] h-[14px] rounded-full transition-all"
                  style={{ left: showKeys ? 18 : 2, background: showKeys ? '#fff' : '#888' }} />
              </span>
              {t('admin.texts.mails.showKeys')}
            </button>
            <button className={`${smallBtn} ml-auto`} onClick={() => preview.refetch()}>{t('admin.texts.mails.reload')}</button>
          </div>
          {preview.data && (
            <>
              <p className="text-sm mb-2 break-words"><span className="text-muted">{t('admin.texts.mails.subject')}</span> <strong>{preview.data.subject}</strong></p>
              {/* sandbox ohne Rechte: Die Vorschau ist reines HTML, Skripte und Formulare laufen nicht */}
              <iframe title={t('admin.texts.mails.previewTitle')} sandbox="" srcDoc={preview.data.html}
                className="w-full h-[720px] bg-white border border-border rounded" />
            </>
          )}
        </div>
      </div>
    </section>
  )
}
