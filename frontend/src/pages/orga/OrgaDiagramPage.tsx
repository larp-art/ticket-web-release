import { useEffect, useRef, useState } from 'react'
import { useQuery, useQueryClient } from '@tanstack/react-query'
import { Link, useNavigate, useParams } from 'react-router-dom'
import { useTranslation } from 'react-i18next'
import { apiClient } from '../../api/client'
import { useTheme } from '../../context/ThemeContext'
import { useIsMobile } from '../../hooks/useIsMobile'
import { useOrgaImage } from './orgaApi'

// draw.io-Editor (diagrams.net) im Einbettungsmodus. Für einen selbst gehosteten Editor hier die
// Adresse ändern und die CSP frame-src in nginx/nginx.conf.template entsprechend anpassen.
const DRAWIO_URL = 'https://embed.diagrams.net'

interface DiagramItem {
  id: string
  areaId: string
  areaTitle: string
  areaKind: string
  type: string
  title: string
  diagramXml: string | null
  fileName: string | null
  updatedAt: string
}

type DrawioMessage =
  | { event: 'init' }
  | { event: 'autosave'; xml: string }
  | { event: 'save'; xml: string; exit?: boolean }
  | { event: 'export'; data: string; xml: string }
  | { event: 'exit'; modified?: boolean }
  | { event: string; [key: string]: unknown }

// Ablauf (Einbettungsprotokoll "proto=json"):
//  init     → Diagramm laden (autosave an)
//  autosave → XML speichern (ohne neues Vorschaubild, günstig)
//  save     → PNG mit eingebettetem XML exportieren lassen → export → XML + Vorschau speichern
//  exit     → ggf. letzten Stand sichern, zurück zum Themenbereich
export default function OrgaDiagramPage() {
  const { t, i18n } = useTranslation()
  const { id } = useParams<{ id: string }>()
  const navigate = useNavigate()
  const qc = useQueryClient()
  const { isLight } = useTheme()
  const frameRef = useRef<HTMLIFrameElement>(null)
  const pendingXml = useRef<string | null>(null)
  // "Speichern & Beenden" gedrückt? (selbst gemerkt statt aus der Export-Antwort gelesen)
  const exitAfterSave = useRef(false)
  const autosaveTimer = useRef<ReturnType<typeof setTimeout> | null>(null)
  const [status, setStatus] = useState<'loading' | 'ready' | 'saving' | 'saved' | 'error'>('loading')
  const [error, setError] = useState<string | null>(null)
  const isMobile = useIsMobile()
  // Handy: Editor erst auf ausdrücklichen Wunsch laden (Desktop-Werkzeug), bis dahin Hinweis und Vorschaubild
  const [editOnMobile, setEditOnMobile] = useState(false)

  // Immer frisch vom Server laden und erst dann den Editor füttern — ein zwischengespeicherter Stand (z.B. vom letzten Öffnen in
  // diesem Tab) würde sonst als veraltetes Diagramm geladen und beim nächsten automatischen Speichern zurückgeschrieben.
  const { data: item, isLoading, isFetchedAfterMount } = useQuery({
    queryKey: ['orga-item', id],
    queryFn: () => apiClient.get<DiagramItem>(`/orga/items/${id}`).then(r => r.data),
    refetchOnWindowFocus: false,
    staleTime: 0,
    gcTime: 0,
    refetchOnMount: 'always',
  })

  const backTo = item ? `/admin/orga/areas/${item.areaId}` : '/admin/orga'
  const showHint = isMobile && !editOnMobile
  const { data: previewSrc } = useOrgaImage(item?.fileName ? item.id : null, showHint)

  const post = (msg: object) => frameRef.current?.contentWindow?.postMessage(JSON.stringify(msg), new URL(DRAWIO_URL).origin)

  async function saveXml(xml: string, previewPng?: string) {
    if (!item) return
    setStatus('saving')
    try {
      await apiClient.put(`/orga/items/${item.id}/diagram`, { xml, previewPng: previewPng ?? null })
      pendingXml.current = null
      setStatus('saved')
      setError(null)
      if (previewPng) qc.invalidateQueries({ queryKey: ['orga-image', item.id] })
      qc.invalidateQueries({ queryKey: ['orga-area', item.areaId] })
      qc.invalidateQueries({ queryKey: ['orga-dashboard'] })
      post({ action: 'status', message: t('orga.diagram.saved'), modified: false })
    } catch (err) {
      setStatus('error')
      const e = err as { response?: { data?: { error?: string } } }
      setError(e?.response?.data?.error ?? t('orga.saveFailed'))
    }
  }

  useEffect(() => {
    if (!item || !isFetchedAfterMount) return
    apiClient.post(`/orga/items/${item.id}/used`).catch(() => {})
    const origin = new URL(DRAWIO_URL).origin

    async function onMessage(e: MessageEvent) {
      // Nur Nachrichten genau dieses Editor-Fensters annehmen
      if (e.origin !== origin || e.source !== frameRef.current?.contentWindow || typeof e.data !== 'string') return
      let msg: DrawioMessage
      try { msg = JSON.parse(e.data) } catch { return }

      switch (msg.event) {
        case 'init':
          post({ action: 'load', xml: item!.diagramXml ?? '', autosave: 1, title: item!.title })
          setStatus('ready')
          break
        case 'autosave': {
          pendingXml.current = (msg as { xml: string }).xml
          if (autosaveTimer.current) clearTimeout(autosaveTimer.current)
          autosaveTimer.current = setTimeout(() => { if (pendingXml.current) saveXml(pendingXml.current) }, 1500)
          break
        }
        case 'save': {
          const m = msg as { xml: string; exit?: boolean }
          pendingXml.current = m.xml
          exitAfterSave.current = !!m.exit
          post({ action: 'export', format: 'xmlpng', spinKey: 'saving' })
          break
        }
        case 'export': {
          const m = msg as { data: string; xml: string }
          if (autosaveTimer.current) clearTimeout(autosaveTimer.current)
          await saveXml(m.xml || pendingXml.current || '', m.data)
          if (exitAfterSave.current) { exitAfterSave.current = false; navigate(backTo) }
          break
        }
        case 'exit':
          if (autosaveTimer.current) clearTimeout(autosaveTimer.current)
          if (pendingXml.current) await saveXml(pendingXml.current)
          navigate(backTo)
          break
      }
    }
    window.addEventListener('message', onMessage)
    return () => window.removeEventListener('message', onMessage)
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [item, isFetchedAfterMount])

  // Warnung beim Schließen des Tabs, solange ein automatisches Speichern aussteht
  useEffect(() => {
    const onBeforeUnload = (e: BeforeUnloadEvent) => { if (pendingXml.current) e.preventDefault() }
    window.addEventListener('beforeunload', onBeforeUnload)
    return () => window.removeEventListener('beforeunload', onBeforeUnload)
  }, [])

  if (isLoading || !isFetchedAfterMount) return <div className="p-8" style={{ color: 'var(--at-muted)' }}>{t('orga.loading')}</div>
  if (!item || item.type !== 'drawio') return <div className="p-8" style={{ color: 'var(--at-muted)' }}>{t('orga.item.notFound')}</div>

  // draw.io kennt viele Sprachen und fällt bei einer unbekannten selbst auf Englisch zurück
  const lang = encodeURIComponent(i18n.language)
  const ui = isLight ? 'kennedy' : 'dark'
  const src = `${DRAWIO_URL}/?embed=1&proto=json&spin=1&saveAndExit=1&noSaveBtn=0&libraries=1&lang=${lang}&ui=${ui}`
  const areaLabel = item.areaKind === 'generic' ? item.areaTitle : `${t(`orga.kinds.${item.areaKind}Prefix`)}: ${item.areaTitle}`
  const statusText = status === 'loading' ? t('orga.diagram.loading')
    : status === 'saving' ? t('orga.text.saving')
    : status === 'saved' ? t('orga.text.saved')
    : status === 'error' ? (error ?? t('orga.saveFailed'))
    : t('orga.diagram.hint')

  return (
    <div className="flex flex-col" style={{ flex: 1, minHeight: 0 }}>
      <div className="flex items-center gap-3 px-4 py-2 flex-wrap" style={{ borderBottom: '1px solid var(--at-border)' }}>
        <Link to={backTo} className="text-sm no-underline" style={{ color: 'var(--at-muted)' }}>← {areaLabel}</Link>
        <span className="font-semibold">📐 {item.title}</span>
        {!showHint && <span className="ml-auto text-xs" style={{ color: status === 'error' ? 'var(--acf-ff8888,#ff8888)' : 'var(--at-muted)' }}>{statusText}</span>}
      </div>
      {showHint ? (
        <div className="p-4 flex flex-col items-center gap-4 text-center">
          <p className="m-0 text-sm max-w-[340px]" style={{ color: 'var(--at-muted)' }}>{t('orga.diagram.mobileHint')}</p>
          {previewSrc
            ? <img src={previewSrc} alt={item.title} className="max-w-full rounded" style={{ border: '1px solid var(--at-border)', background: 'var(--ac-ffffff,#ffffff)' }} />
            : <p className="m-0 text-xs" style={{ color: 'var(--at-muted)' }}>{t('orga.diagram.noPreview')}</p>}
          <button type="button" onClick={() => setEditOnMobile(true)} className="px-4 py-2 rounded text-sm cursor-pointer bg-transparent"
            style={{ border: '1px solid var(--at-border)', color: 'var(--at-text)' }}>
            {t('orga.diagram.openAnyway')}
          </button>
        </div>
      ) : (
        <iframe ref={frameRef} src={src} title={item.title} className="flex-1 w-full border-0" />
      )}
    </div>
  )
}
