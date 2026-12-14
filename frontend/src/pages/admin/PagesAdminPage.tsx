import { useState, useEffect } from 'react'
import { useTranslation } from 'react-i18next'
import { useTheme } from '../../context/ThemeContext'
import { useQuery, useMutation, useQueryClient } from '@tanstack/react-query'
import { Link } from 'react-router-dom'
import { apiClient } from '../../api/client'
import { useDialogs } from '../../components/ui/DialogProvider'
import BlockEditor from '../../components/BlockEditor'
import { EVENTS_PAGE_SLUG, parseBlocks } from '../../types/blocks'
import HeroImageField from '../../components/admin/HeroImageField'
import LocalizedField, { EditLanguageContext, useContentTranslations } from '../../components/admin/LocalizedField'
import BlockTranslator from '../../components/admin/BlockTranslator'
import FlagIcon from '../../components/FlagIcon'
import { FALLBACK_LANGUAGE, useLanguages } from '../../i18n/languages'
import { pageTexts } from '../../utils/pageTexts'
import { useIsMobile } from '../../hooks/useIsMobile'

interface Page {
  id: string
  slug: string
  title: string
  titleEn?: string | null
  layout: 0 | 1 | 2
  pageClass: 0 | 1 | 2
  heroImageUrl?: string
  heroImageOffsetY?: number
  content?: string
  contentEn?: string | null
  isPublished: boolean
  showInNav: boolean
  showInFooter: boolean
  navUrl?: string
  sortOrder: number
}

const emptyForm = {
  slug: '', title: '', titleEn: '', layout: 0 as 0 | 1 | 2, pageClass: 0 as 0 | 1 | 2,
  heroImageUrl: '', heroImageOffsetY: 0, content: '', contentEn: '', isPublished: false, showInNav: false, showInFooter: false, navUrl: '', sortOrder: 0,
}

const toForm = (p: Page): typeof emptyForm => ({
  slug: p.slug,
  title: p.title,
  titleEn: p.titleEn ?? '',
  layout: p.layout,
  pageClass: p.pageClass ?? 0,
  heroImageUrl: p.heroImageUrl ?? '',
  heroImageOffsetY: p.heroImageOffsetY ?? 0,
  content: p.content ?? '',
  contentEn: p.contentEn ?? '',
  isPublished: p.isPublished,
  showInNav: p.showInNav ?? false,
  showInFooter: p.showInFooter ?? false,
  navUrl: p.navUrl ?? '',
  sortOrder: p.sortOrder,
})

const inputCls = "block w-full mt-1 px-[0.55rem] py-[0.55rem] bg-ac-raised border border-ac-line-strong rounded text-fg-strong text-sm"
const labelCls = "text-xs text-muted"
const btnCls = "px-5 py-2 bg-red text-white border-0 rounded text-sm font-semibold cursor-pointer"

export default function PagesAdminPage() {
  const { t } = useTranslation()
  const { confirm, alert } = useDialogs()
  const qc = useQueryClient()
  const [selected, setSelected] = useState<Page | null>(null)
  // Handy: entweder Seitenliste oder Editor der gewählten Seite (mit Zurück-Knopf)
  const isMobile = useIsMobile()
  const [form, setForm] = useState(emptyForm)
  const [creating, setCreating] = useState(false)
  const [newForm, setNewForm] = useState({ title: '', slug: '', layout: 0 as 0 | 1 | 2, pageClass: 0 as 0 | 1 | 2 })
  // Sprache der bearbeiteten Fassung (Umschalter über dem Editor): Deutsch = die Seite selbst, sonst ihre Übersetzung.
  // Bleibt beim Wechsel der Seite stehen, damit sich mehrere Seiten nacheinander übersetzen lassen.
  const { languages } = useLanguages()
  const [pageLang, setPageLang] = useState(FALLBACK_LANGUAGE)
  const editLang = languages.some(l => l.code === pageLang) ? pageLang : FALLBACK_LANGUAGE
  const multilingual = languages.some(l => l.code !== FALLBACK_LANGUAGE)
  const sourceName = languages.find(l => l.code === FALLBACK_LANGUAGE)?.name ?? FALLBACK_LANGUAGE
  const translations = useContentTranslations(multilingual)
  // Ältere Seiten mit eigener englischer Fassung (früheres Feld ContentEn): sie gilt statt der Übersetzungen
  const legacyEnContent = (code: string) => code === 'en' && form.contentEn.trim() !== ''
  const missingIn = (code: string) => {
    if (code === FALLBACK_LANGUAGE || !translations.loaded) return 0
    let n = 0
    if (form.title.trim() !== '' && !(code === 'en' && form.titleEn.trim() !== '') && translations.stored(code, form.title).trim() === '') n++
    if (!legacyEnContent(code))
      n += pageTexts(parseBlocks(form.content)).flat().filter(text => translations.stored(code, text.source).trim() === '').length
    return n
  }
  // Übersetzungen hängen am deutschen Text: ungespeicherte Änderungen daran erst speichern
  const sourceUnsaved = selected != null && (form.title !== selected.title || form.content !== (selected.content ?? ''))

  const LAYOUTS = [
    { value: 0, label: t('admin.pages.layouts.stage') },
    { value: 1, label: t('admin.pages.layouts.simple') },
    { value: 2, label: t('admin.pages.layouts.gallery') },
  ]

  useEffect(() => {
    if (selected) setForm(toForm(selected))
  }, [selected])

  const { data: pages } = useQuery({
    queryKey: ['admin-pages'],
    queryFn: () => apiClient.get<Page[]>('/pages/admin').then(r => r.data),
  })

  const homePages = [...(pages ?? [])].filter(p => (p.pageClass ?? 0) === 2).sort((a, b) => a.sortOrder - b.sortOrder)
  const mainPages = [...(pages ?? [])].filter(p => (p.pageClass ?? 0) === 0).sort((a, b) => a.sortOrder - b.sortOrder)
  const subPages = [...(pages ?? [])].filter(p => (p.pageClass ?? 0) === 1).sort((a, b) => a.sortOrder - b.sortOrder)

  const createPage = useMutation({
    mutationFn: () => apiClient.post('/pages', {
      ...newForm, heroImageUrl: null, content: '', isPublished: false,
      showInNav: false, navUrl: null,
      sortOrder: newForm.pageClass === 0 ? mainPages.length : subPages.length,
    }),
    onSuccess: () => {
      qc.invalidateQueries({ queryKey: ['admin-pages'] })
      setCreating(false)
      setNewForm({ title: '', slug: '', layout: 0, pageClass: 0 })
    },
  })

  const savePage = useMutation({
    mutationFn: () => apiClient.put(`/pages/${selected!.id}`, {
      ...form,
      heroImageUrl: form.heroImageUrl || null,
      content: form.content || null,
      contentEn: form.contentEn || null,
      navUrl: form.navUrl || null,
    }),
    onSuccess: () => qc.invalidateQueries({ queryKey: ['admin-pages'] }),
  })

  const deletePage = useMutation({
    mutationFn: (id: string) => apiClient.delete(`/pages/${id}`),
    onSuccess: () => { qc.invalidateQueries({ queryKey: ['admin-pages'] }); setSelected(null) },
  })

  // Kopiert wird der gespeicherte Stand. Die Kopie öffnet sich, außer im Editor stehen noch ungespeicherte Änderungen.
  const duplicatePage = useMutation({
    mutationFn: (id: string) => apiClient.post<Page>(`/pages/${id}/duplicate`).then(r => r.data),
    onSuccess: copy => {
      const saved = selected && pages?.find(p => p.id === selected.id)
      const { sortOrder: _a, ...current } = form
      const { sortOrder: _b, ...stored } = saved ? toForm(saved) : form
      void _a
      void _b
      if (!selected || JSON.stringify(current) === JSON.stringify(stored)) { savePage.reset(); setCreating(false); setSelected(copy) }
      qc.invalidateQueries({ queryKey: ['admin-pages'] })
    },
    onError: () => alert(t('admin.pages.duplicateFailed')),
  })

  async function moveOrder(page: Page, direction: 'up' | 'down') {
    const list = page.pageClass === 2 ? homePages : page.pageClass === 1 ? subPages : mainPages
    const idx = list.findIndex(p => p.id === page.id)
    const swapIdx = direction === 'up' ? idx - 1 : idx + 1
    if (swapIdx < 0 || swapIdx >= list.length) return
    const reordered = [...list]
    const [moved] = reordered.splice(idx, 1)
    reordered.splice(swapIdx, 0, moved)
    await apiClient.put('/pages/admin/reorder', reordered.map(p => p.id))
    qc.invalidateQueries({ queryKey: ['admin-pages'] })
  }

  const autoSlug = (title: string) =>
    title.toLowerCase().replace(/ä/g, 'ae').replace(/ö/g, 'oe').replace(/ü/g, 'ue').replace(/ß/g, 'ss').replace(/[^a-z0-9]+/g, '-').replace(/^-|-$/g, '')

  return (
    <div className="w-full max-w-[1100px] mx-auto p-4 sm:p-8">
      <div className="flex flex-wrap justify-between items-center gap-3 mb-3">
        <h1 className="font-heading">{t('admin.pages.title')}</h1>
        <button onClick={() => { setCreating(true); setSelected(null) }} className={btnCls}>+ {t('admin.pages.newPage')}</button>
      </div>
      <p className="text-[0.85rem] text-muted mb-8">
        {t('admin.pages.homeSlugHint')} <strong className="text-content">home</strong> {t('admin.pages.homeSlugHint2')}
      </p>

      {creating && (
        <form onSubmit={e => { e.preventDefault(); createPage.mutate() }}
          className="bg-surface rounded-lg p-6 mb-8 border border-border">
          <h2 className="mb-4 text-base">{t('admin.pages.newPageTitle')}</h2>
          <div className="grid grid-cols-1 md:grid-cols-2 gap-3">
            <label>
              <span className={labelCls}>{t('admin.pages.pageClass')}</span>
              <select value={newForm.pageClass} className={inputCls}
                onChange={e => setNewForm(f => ({ ...f, pageClass: +e.target.value as 0 | 1 | 2 }))}>
                <option value={2}>{t('admin.pages.classHome')}</option>
                <option value={0}>{t('admin.pages.classMain')}</option>
                <option value={1}>{t('admin.pages.classSub')}</option>
              </select>
            </label>
            <label>
              <span className={labelCls}>{t('admin.pages.layout')}</span>
              <select value={newForm.layout} className={inputCls}
                onChange={e => setNewForm(f => ({ ...f, layout: +e.target.value as 0 | 1 | 2 }))}>
                {LAYOUTS.map(l => <option key={l.value} value={l.value}>{l.label}</option>)}
              </select>
            </label>
            <label>
              <span className={labelCls}>{t('admin.pages.pageTitle')}</span>
              <input value={newForm.title} required className={inputCls}
                onChange={e => setNewForm(f => ({ ...f, title: e.target.value, slug: autoSlug(e.target.value) }))} />
            </label>
            <label>
              <span className={labelCls}>{t('admin.pages.slug')}</span>
              <input value={newForm.slug} required className={inputCls}
                onChange={e => setNewForm(f => ({ ...f, slug: e.target.value }))} />
            </label>
          </div>
          <div className="flex gap-3 mt-4">
            <button type="submit" className={btnCls}>{t('admin.pages.create')}</button>
            <button type="button" onClick={() => setCreating(false)} className={`${btnCls} bg-ac-line !text-fg-bright`}>{t('admin.pages.cancel')}</button>
          </div>
        </form>
      )}

      <div className="grid gap-6 items-start grid-cols-1 md:grid-cols-[280px_1fr]">
        {/* Seitenlisten */}
        <div className={isMobile && selected ? 'hidden' : undefined}>
          <p className="text-[0.75rem] text-muted uppercase tracking-[0.08em] mb-2">
            {t('admin.pages.homeSection')}
          </p>
          {homePages.length > 1 && (
            <p className="text-xs text-fg-caution mb-2">
              {t('admin.pages.onlyOneHomeWarning')}
            </p>
          )}
          <PageList pages={homePages} selected={selected} onSelect={setSelected} onMove={moveOrder}
            onDuplicate={p => duplicatePage.mutate(p.id)} duplicating={duplicatePage.isPending} />

          <p className="text-[0.75rem] text-muted uppercase tracking-[0.08em] mt-6 mb-2">
            {t('admin.pages.mainSection')}
          </p>
          <PageList pages={mainPages} selected={selected} onSelect={setSelected} onMove={moveOrder}
            onDuplicate={p => duplicatePage.mutate(p.id)} duplicating={duplicatePage.isPending} />

          <p className="text-[0.75rem] text-muted uppercase tracking-[0.08em] mt-6 mb-2">
            {t('admin.pages.subSection')}
          </p>
          <PageList pages={subPages} selected={selected} onSelect={setSelected} onMove={moveOrder}
            onDuplicate={p => duplicatePage.mutate(p.id)} duplicating={duplicatePage.isPending} />
        </div>

        {/* Editor */}
        {selected && (
          <EditLanguageContext.Provider value={editLang}>
          <div className="grid gap-4 min-w-0">
            <button onClick={() => setSelected(null)}
              className="md:hidden justify-self-start px-0 py-2 bg-transparent border-0 text-muted text-sm cursor-pointer">
              ← {t('admin.pages.backToList')}
            </button>
            {multilingual && (
              <div className="flex items-center gap-3 flex-wrap" data-testid="page-language">
                <span className={labelCls}>{t('admin.pages.translate.language')}</span>
                <div role="group" className="inline-flex flex-wrap overflow-hidden rounded border border-ac-fill-dim">
                  {languages.map((l, index) => {
                    const missing = missingIn(l.code)
                    return (
                      <button key={l.code} type="button" onClick={() => setPageLang(l.code)} aria-pressed={editLang === l.code}
                        title={missing > 0 ? t('admin.pages.translate.missing', { count: missing }) : l.name}
                        className={`flex items-center gap-[0.4rem] px-3 py-[0.4rem] text-[0.8rem] font-semibold leading-none cursor-pointer max-md:min-h-9 ${
                          index > 0 ? 'border-l border-ac-fill-dim' : ''} ${
                          editLang === l.code ? 'bg-ac-line text-fg-strong' : 'bg-transparent text-fg-muted'}`}>
                        <FlagIcon code={l.code} size={16} />
                        {l.name}
                        {missing > 0 && <span className="text-[0.65rem] text-fg-danger-dim">● {missing}</span>}
                      </button>
                    )
                  })}
                </div>
              </div>
            )}
            {editLang !== FALLBACK_LANGUAGE && (
              <div className="text-[0.85rem] rounded border border-ac-fill-dim px-3 py-2 text-muted" data-testid="translate-hint">
                {t('admin.pages.translate.hint', { language: languages.find(l => l.code === editLang)?.name ?? editLang, source: sourceName })}
                {sourceUnsaved && (
                  <p className="mt-1 mb-0 text-fg-caution">{t('admin.pages.translate.unsaved', { source: sourceName })}</p>
                )}
              </div>
            )}
            <div className="grid grid-cols-1 md:grid-cols-2 gap-3">
              <label>
                <span className={labelCls}>{t('admin.pages.pageClass')}</span>
                <select value={form.pageClass} className={inputCls}
                  onChange={e => setForm(f => ({ ...f, pageClass: +e.target.value as 0 | 1 | 2 }))}>
                  <option value={2}>{t('admin.pages.classHome')}</option>
                  <option value={0}>{t('admin.pages.classMain')}</option>
                  <option value={1}>{t('admin.pages.classSub')}</option>
                </select>
                {form.pageClass === 2 && homePages.some(p => p.id !== selected?.id) && (
                  <p className="text-xs text-fg-caution mt-1">
                    {t('admin.pages.homeWillBecomeMain', { title: homePages.find(p => p.id !== selected?.id)?.title })}
                  </p>
                )}
              </label>
              <label>
                <span className={labelCls}>{t('admin.pages.layout')}</span>
                <select value={form.layout} className={inputCls}
                  onChange={e => setForm(f => ({ ...f, layout: +e.target.value as 0 | 1 | 2 }))}>
                  {LAYOUTS.map(l => <option key={l.value} value={l.value}>{l.label}</option>)}
                </select>
              </label>
              <label>
                <span className={labelCls}>{t('admin.pages.pageTitle')}</span>
                <LocalizedField de={form.title} en={form.titleEn}
                  onDeChange={v => setForm(f => ({ ...f, title: v }))} onEnChange={v => setForm(f => ({ ...f, titleEn: v }))}
                  renderInput={(value, onChange) => (
                    <input value={value} className={inputCls} onChange={e => onChange(e.target.value)} />
                  )} />
              </label>
              <label>
                <span className={labelCls}>{t('admin.pages.slugPlain')}</span>
                <input value={form.slug} className={inputCls} onChange={e => setForm(f => ({ ...f, slug: e.target.value }))} />
              </label>
              <label>
                <span className={labelCls}>{t('admin.pages.order')}</span>
                <input type="number" value={form.sortOrder} className={inputCls}
                  onChange={e => setForm(f => ({ ...f, sortOrder: +e.target.value }))} />
              </label>
            </div>

            {form.layout === 0 && (
              <HeroImageField
                value={form.heroImageUrl}
                onChange={url => setForm(f => ({ ...f, heroImageUrl: url }))}
                offsetY={form.heroImageOffsetY}
                onOffsetChange={offset => setForm(f => ({ ...f, heroImageOffsetY: offset }))}
              />
            )}

            <div>
              <span className={labelCls}>{t('admin.pages.contentLabel')}</span>
              <div className="mt-2">
                {editLang === FALLBACK_LANGUAGE ? (
                  <LocalizedField legacyOnly de={form.content} en={form.contentEn}
                    onDeChange={v => setForm(f => ({ ...f, content: v }))} onEnChange={v => setForm(f => ({ ...f, contentEn: v }))}
                    renderInput={(value, onChange, lang) => (
                      // Events-Seite: Ein leerer englischer Inhalt übernimmt den deutschen samt Veranstaltungsliste
                      <BlockEditor value={value} onChange={onChange}
                        eventsPage={form.slug.trim() === EVENTS_PAGE_SLUG && (lang === 'de' || value.trim() !== '')} />
                    )} />
                ) : legacyEnContent(editLang) ? (
                  <div className="flex flex-col gap-2">
                    <p className="text-xs text-muted m-0">{t('admin.pages.translate.legacy')}</p>
                    <BlockEditor value={form.contentEn} onChange={v => setForm(f => ({ ...f, contentEn: v }))}
                      eventsPage={form.slug.trim() === EVENTS_PAGE_SLUG} />
                  </div>
                ) : (
                  <BlockTranslator source={form.content} lang={editLang} sourceName={sourceName} />
                )}
              </div>
            </div>

            <div className="flex gap-4 items-center flex-wrap">
              <label className="flex items-center gap-2 cursor-pointer max-md:min-h-9">
                <input type="checkbox" checked={form.isPublished}
                  onChange={e => setForm(f => ({ ...f, isPublished: e.target.checked }))} />
                <span className="text-sm">{t('admin.pages.published')}</span>
              </label>
              {form.pageClass === 0 && (
                <label className="flex items-center gap-2 cursor-pointer max-md:min-h-9">
                  <input type="checkbox" checked={form.showInNav}
                    onChange={e => setForm(f => ({ ...f, showInNav: e.target.checked }))} />
                  <span className="text-sm">{t('admin.pages.showInMenu')}</span>
                </label>
              )}
              {form.pageClass === 0 && form.showInNav && (
                <label className="flex items-center gap-2 max-md:w-full">
                  <span className="text-[0.85rem] text-muted whitespace-nowrap">{t('admin.pages.menuUrl')}</span>
                  <input value={form.navUrl} placeholder={t('admin.pages.menuUrlPlaceholder')}
                    onChange={e => setForm(f => ({ ...f, navUrl: e.target.value }))}
                    className={`${inputCls} mt-0 w-[220px] max-md:w-auto max-md:flex-1 max-md:min-w-0`} />
                </label>
              )}
              {form.pageClass !== 2 && (
                <label className="flex items-center gap-2 cursor-pointer max-md:min-h-9">
                  <input type="checkbox" checked={form.showInFooter}
                    onChange={e => setForm(f => ({ ...f, showInFooter: e.target.checked }))} />
                  <span className="text-sm">{t('admin.pages.showInFooter')}</span>
                </label>
              )}
              <button onClick={() => savePage.mutate()} className={btnCls} disabled={savePage.isPending}>
                {savePage.isPending ? t('admin.pages.saving') : t('admin.pages.save')}
              </button>
              {savePage.isSuccess && <span className="bg-[#1a6b1a] text-white text-[length:0.78rem] py-[0.2rem] px-[0.6rem] rounded-[12px] font-semibold">✓ {t('admin.pages.saved')}</span>}
              <Link to={`/${selected.slug}`} target="_blank"
                className="ml-auto text-gold text-[0.85rem]">
                {t('admin.pages.preview')}
              </Link>
              <button onClick={async () => { if (await confirm({ message: t('admin.pages.deleteConfirm'), danger: true })) deletePage.mutate(selected.id) }}
                className={`${btnCls} bg-ac-danger-deep !text-fg-bright`}>
                {t('admin.pages.delete')}
              </button>
            </div>
          </div>
          </EditLanguageContext.Provider>
        )}
      </div>
    </div>
  )
}

function PageList({ pages, selected, onSelect, onMove, onDuplicate, duplicating }: {
  pages: Page[]
  selected: Page | null
  onSelect: (p: Page) => void
  onMove: (p: Page, dir: 'up' | 'down') => void
  onDuplicate: (p: Page) => void
  duplicating: boolean
}) {
  const { t } = useTranslation()
  const { isLight } = useTheme()
  const liveColor    = isLight ? '#1a7a1a' : 'var(--ac-success-solid)'
  const entwurfColor = 'var(--at-muted)'

  if (pages.length === 0) return (
    <p className="text-xs py-2 text-at-muted">{t('admin.pages.noPages')}</p>
  )
  return (
    <>
      {pages.map((p, idx) => {
        const isSelected = selected?.id === p.id
        return (
          <div key={p.id} className="flex gap-[0.4rem] mb-2 items-stretch">
            <div className="flex flex-col gap-[2px]">
              <button onClick={() => onMove(p, 'up')} disabled={idx === 0}
                className={`flex-1 px-[0.4rem] border rounded-t text-[0.7rem] ${idx === 0 ? 'cursor-default' : 'cursor-pointer'} bg-at-surface border-at-border`}
                style={{ color: idx === 0 ? 'var(--at-border)' : 'var(--at-muted)' }}>
                ▲
              </button>
              <button onClick={() => onMove(p, 'down')} disabled={idx === pages.length - 1}
                className={`flex-1 px-[0.4rem] border rounded-b text-[0.7rem] ${idx === pages.length - 1 ? 'cursor-default' : 'cursor-pointer'} bg-at-surface border-at-border`}
                style={{ color: idx === pages.length - 1 ? 'var(--at-border)' : 'var(--at-muted)' }}>
                ▼
              </button>
            </div>
            <button onClick={() => onSelect(p)} className="flex-1 min-w-0 break-words text-left px-4 py-3 rounded cursor-pointer"
              style={{
                background: isSelected ? 'var(--ac-indigo-line-soft)' : 'var(--at-surface)',
                border: `1px solid ${isSelected ? 'var(--ac-accent)' : 'var(--at-border)'}`,
                color: isSelected ? 'var(--ac-fg-info-soft)' : 'var(--at-text)',
              }}>
              <strong className="font-heading text-sm">{p.title}</strong>
              <div className="flex gap-2 mt-1 items-center">
                <span className="text-[0.75rem]" style={{ color: isSelected ? 'var(--ac-fg-info)' : 'var(--at-muted)' }}>/{p.slug}</span>
                <span className="text-[0.7rem]" style={{ color: p.isPublished ? liveColor : entwurfColor }}>
                  {p.isPublished ? `● ${t('admin.pages.live')}` : `○ ${t('admin.pages.draft')}`}
                </span>
              </div>
            </button>
            <button onClick={() => onDuplicate(p)} disabled={duplicating} data-testid="duplicate-page"
              title={t('admin.pages.duplicate')} aria-label={t('admin.pages.duplicateOf', { title: p.title })}
              className="px-[0.6rem] rounded border cursor-pointer disabled:opacity-50 disabled:cursor-default bg-at-surface border-at-border text-at-muted">
              <svg width="15" height="15" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2" strokeLinejoin="round" aria-hidden="true">
                <rect x="9" y="9" width="12" height="12" rx="2" /><path d="M5 15H4a1 1 0 0 1-1-1V4a1 1 0 0 1 1-1h10a1 1 0 0 1 1 1v1" />
              </svg>
            </button>
          </div>
        )
      })}
    </>
  )
}
