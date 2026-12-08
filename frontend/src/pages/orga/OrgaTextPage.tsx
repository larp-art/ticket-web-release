import { useEffect, useRef, useState } from 'react'
import { useQuery, useQueryClient } from '@tanstack/react-query'
import { Link, useParams } from 'react-router-dom'
import { useTranslation } from 'react-i18next'
import { apiClient } from '../../api/client'
import RichTextEditor from '../../components/RichTextEditor'
import { inputStyle, primaryBtn, apiError } from './OrgaDialogs'
import { uiLocale } from '../../utils/format'

interface TextItem {
  id: string
  areaId: string
  areaTitle: string
  areaKind: string
  type: string
  title: string
  description: string | null
  textHtml: string | null
  updatedAt: string
}

// Textdokument im Orga-Bereich (Plot-Texte, Charakterbeschreibungen …). Speichert automatisch
// kurz nach der letzten Änderung und zusätzlich per Knopf/Strg+S.
export default function OrgaTextPage() {
  const { t } = useTranslation()
  const { id } = useParams<{ id: string }>()
  const qc = useQueryClient()
  const [title, setTitle] = useState('')
  const [html, setHtml] = useState('')
  const [dirty, setDirty] = useState(false)
  const [status, setStatus] = useState<'idle' | 'saving' | 'saved' | 'error'>('idle')
  const [error, setError] = useState<string | null>(null)
  const loadedRef = useRef(false)

  // Immer frisch vom Server laden und erst den frischen Stand in den Editor übernehmen — sonst landete beim erneuten Öffnen ein
  // zwischengespeicherter (älterer) Text im Editor, und das automatische Speichern schriebe ihn zurück.
  const { data: item, isLoading, isFetchedAfterMount } = useQuery({
    queryKey: ['orga-item', id],
    queryFn: () => apiClient.get<TextItem>(`/orga/items/${id}`).then(r => r.data),
    refetchOnWindowFocus: false,
    staleTime: 0,
    gcTime: 0,
    refetchOnMount: 'always',
  })

  useEffect(() => {
    if (item && isFetchedAfterMount && !loadedRef.current) {
      loadedRef.current = true
      setTitle(item.title)
      setHtml(item.textHtml ?? '')
      apiClient.post(`/orga/items/${item.id}/used`).catch(() => {})
    }
  }, [item, isFetchedAfterMount])

  async function save() {
    if (!item || !title.trim()) return
    setStatus('saving')
    try {
      await apiClient.put(`/orga/items/${item.id}`, { type: 'text', title: title.trim(), description: item.description, textHtml: html })
      setDirty(false)
      setStatus('saved')
      setError(null)
      qc.invalidateQueries({ queryKey: ['orga-area', item.areaId] })
      qc.invalidateQueries({ queryKey: ['orga-dashboard'] })
    } catch (err) {
      setStatus('error')
      setError(apiError(err, t('orga.saveFailed')))
    }
  }

  // Automatisch speichern 1,5 s nach der letzten Änderung
  useEffect(() => {
    if (!dirty) return
    const timer = setTimeout(save, 1500)
    return () => clearTimeout(timer)
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [dirty, html, title])

  // Strg+S und Warnung beim Verlassen mit ungespeicherten Änderungen
  useEffect(() => {
    const onKey = (e: KeyboardEvent) => {
      if ((e.ctrlKey || e.metaKey) && e.key === 's') { e.preventDefault(); save() }
    }
    const onBeforeUnload = (e: BeforeUnloadEvent) => { if (dirty) e.preventDefault() }
    window.addEventListener('keydown', onKey)
    window.addEventListener('beforeunload', onBeforeUnload)
    return () => { window.removeEventListener('keydown', onKey); window.removeEventListener('beforeunload', onBeforeUnload) }
  })

  if (isLoading || !isFetchedAfterMount) return <div className="p-8" style={{ color: 'var(--at-muted)' }}>{t('orga.loading')}</div>
  if (!item || item.type !== 'text') return <div className="p-8" style={{ color: 'var(--at-muted)' }}>{t('orga.item.notFound')}</div>

  const areaLabel = item.areaKind === 'generic' ? item.areaTitle : `${t(`orga.kinds.${item.areaKind}Prefix`)}: ${item.areaTitle}`
  const statusText = status === 'saving' ? t('orga.text.saving')
    : dirty ? t('orga.text.unsaved')
    : status === 'saved' ? t('orga.text.saved')
    : t('orga.text.lastChanged', { date: new Date(item.updatedAt).toLocaleString(uiLocale()) })

  return (
    <div className="w-full max-w-[1000px] mx-auto p-4 sm:p-8 flex flex-col gap-3">
      <Link to={`/admin/orga/areas/${item.areaId}`} className="text-sm no-underline" style={{ color: 'var(--at-muted)' }}>← {areaLabel}</Link>
      <div className="flex items-center gap-3 flex-wrap">
        <input value={title} onChange={e => { setTitle(e.target.value); setDirty(true) }}
          className="flex-1 min-w-[240px] max-md:min-w-0 max-md:basis-full px-3 py-2 rounded text-[1.3rem] font-semibold" style={inputStyle} />
        <span className="text-xs" style={{ color: status === 'error' ? 'var(--acf-ff8888,#ff8888)' : 'var(--at-muted)' }}>{statusText}</span>
        <button onClick={save} disabled={!dirty || status === 'saving'} className={primaryBtn} style={{ background: 'var(--at-accent)' }}>
          {t('orga.save')}
        </button>
      </div>
      {error && <p className="text-sm text-[color:var(--acf-ff8888,#ff8888)] m-0">{error}</p>}
      <RichTextEditor value={html} onChange={v => { setHtml(v); setDirty(true) }} minHeight={500} />
    </div>
  )
}
