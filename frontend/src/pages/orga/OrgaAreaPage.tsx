import { useRef, useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { Link, useNavigate, useParams } from 'react-router-dom'
import { useTranslation } from 'react-i18next'
import { uploadErrorText } from '../../utils/uploadCheck'
import { apiClient } from '../../api/client'
import { usePluginInstalled } from '../../hooks/usePlugins'
import {
  ADD_ORDER, ITEM_ICON, KIND_ICON, accentOf, openItem, useOrgaEvents,
  type ItemType, type OrgaAreaDetail, type OrgaItemSummary, type OrgaWidget,
} from './orgaApi'
import { AreaDialog, ItemDialog, apiError, primaryBtn, type AreaFormValue, type ItemFormValue } from './OrgaDialogs'
import { ItemRow, ItemTile, OrgaImageLightbox } from './OrgaItemViews'
import OrgaFinancePanel from './OrgaFinancePanel'
import OrgaRolesPanel from './OrgaRolesPanel'

const UPLOAD_ACCEPT = '.pdf,.doc,.docx,.odt,.rtf,.txt,.md,.xls,.xlsx,.ods,.csv,.ppt,.pptx,.odp,.jpg,.jpeg,.png,.webp,.gif,.mp3,.ogg,.m4a,.zip,.epub'

// Themenbereich: alle Items (Liste oder Kacheln), Hinzufügen je nach Art, Dateien per Knopf
// oder Drag & Drop auf die Seite.
export default function OrgaAreaPage() {
  const { t } = useTranslation()
  const { id } = useParams<{ id: string }>()
  const navigate = useNavigate()
  const qc = useQueryClient()
  const plannerInstalled = usePluginInstalled('Planner')
  const { data: events = [] } = useOrgaEvents()
  const fileRef = useRef<HTMLInputElement>(null)

  const [view, setView] = useState<'list' | 'tiles'>('tiles')
  const [editingArea, setEditingArea] = useState(false)
  const [newType, setNewType] = useState<ItemType | null>(null)
  const [editingItem, setEditingItem] = useState<OrgaItemSummary | null>(null)
  const [image, setImage] = useState<OrgaItemSummary | null>(null)
  const [error, setError] = useState<string | null>(null)
  const [uploading, setUploading] = useState(false)
  const [dragOver, setDragOver] = useState(false)

  const { data: area, isLoading } = useQuery({
    queryKey: ['orga-area', id],
    queryFn: () => apiClient.get<OrgaAreaDetail>(`/orga/areas/${id}`).then(r => r.data),
  })
  // Für "Verschieben in anderen Themenbereich"
  const { data: allAreas = [] } = useQuery({
    queryKey: ['orga-dashboard', ''],
    queryFn: () => apiClient.get<OrgaWidget[]>('/orga/dashboard').then(r => r.data),
  })

  const refresh = () => {
    qc.invalidateQueries({ queryKey: ['orga-area', id] })
    qc.invalidateQueries({ queryKey: ['orga-dashboard'] })
  }

  const updateArea = useMutation({
    mutationFn: (v: AreaFormValue) => apiClient.put(`/orga/areas/${id}`, { ...v, sortOrder: area?.sortOrder }),
    onSuccess: () => { refresh(); setEditingArea(false) },
    onError: err => setError(apiError(err, t('orga.saveFailed'))),
  })
  const deleteArea = useMutation({
    mutationFn: () => apiClient.delete(`/orga/areas/${id}`),
    onSuccess: () => { qc.invalidateQueries({ queryKey: ['orga-dashboard'] }); navigate('/admin/orga') },
  })
  const createItem = useMutation({
    mutationFn: ({ type, v }: { type: ItemType; v: ItemFormValue }) =>
      apiClient.post<{ id: string }>(`/orga/areas/${id}/items`, {
        type, title: v.title, description: v.description, url: v.url,
        plannerBoardId: v.plannerBoardId || null, textHtml: type === 'text' ? '' : null,
      }).then(r => r.data),
    onSuccess: (data, { type }) => {
      refresh()
      setNewType(null)
      if (type === 'text') navigate(`/admin/orga/items/${data.id}`)
      if (type === 'drawio') navigate(`/admin/orga/diagrams/${data.id}`)
    },
    onError: err => setError(apiError(err, t('orga.saveFailed'))),
  })
  const updateItem = useMutation({
    mutationFn: ({ item, v }: { item: OrgaItemSummary; v: ItemFormValue }) =>
      apiClient.put(`/orga/items/${item.id}`, {
        type: item.type, title: v.title, description: v.description, url: v.url,
        plannerBoardId: v.plannerBoardId || null, areaId: v.areaId,
        // Text bleibt beim Umbenennen unverändert — Inhalt wird im Editor gespeichert
        textHtml: null,
      }),
    onSuccess: () => { refresh(); setEditingItem(null) },
    onError: err => setError(apiError(err, t('orga.saveFailed'))),
  })
  const deleteItem = useMutation({
    mutationFn: (itemId: string) => apiClient.delete(`/orga/items/${itemId}`),
    onSuccess: refresh,
  })

  async function upload(files: FileList | File[] | null) {
    if (!files || files.length === 0) return
    setUploading(true)
    setError(null)
    try {
      for (const file of Array.from(files)) {
        const data = new FormData()
        data.append('file', file)
        await apiClient.post(`/orga/areas/${id}/items/upload`, data, { headers: { 'Content-Type': 'multipart/form-data' } })
      }
    } catch (err) {
      setError(uploadErrorText(err, t, t('orga.uploadFailed')))
    } finally {
      setUploading(false)
      if (fileRef.current) fileRef.current.value = ''
      refresh()
    }
  }

  if (isLoading) return <div className="p-8" style={{ color: 'var(--at-muted)' }}>{t('orga.loading')}</div>
  if (!area) return <div className="p-8" style={{ color: 'var(--at-muted)' }}>{t('orga.area.notFound')}</div>

  const accent = accentOf(area.color)
  const areaTitle = area.kind === 'generic' ? area.title : `${t(`orga.kinds.${area.kind}Prefix`)}: ${area.title}`
  const open = (item: OrgaItemSummary) => openItem(item, { navigate, showImage: setImage, onUsed: refresh })
  const addTypes = ADD_ORDER[area.kind].filter(x => x !== 'planner' || plannerInstalled)

  const itemActions = (item: OrgaItemSummary) => (
    <>
      <button type="button" title={t('orga.edit')} onClick={e => { e.stopPropagation(); setError(null); setEditingItem(item) }}
        className="bg-transparent border-0 cursor-pointer text-xs px-1 max-md:text-base max-md:px-2 max-md:py-1" style={{ color: 'var(--at-muted)' }}>✎</button>
      <button type="button" title={t('orga.delete')}
        onClick={e => { e.stopPropagation(); if (confirm(t('orga.item.deleteConfirm', { title: item.title }))) deleteItem.mutate(item.id) }}
        className="bg-transparent border-0 cursor-pointer text-xs px-1 text-[color:var(--acf-ee6666,#ee6666)] max-md:text-base max-md:px-2 max-md:py-1">✕</button>
    </>
  )

  return (
    <div className="w-full max-w-[1200px] mx-auto p-4 sm:p-8"
      onDragOver={e => { if (e.dataTransfer.types.includes('Files')) { e.preventDefault(); setDragOver(true) } }}
      onDragLeave={e => { if (e.currentTarget === e.target) setDragOver(false) }}
      onDrop={e => { if (e.dataTransfer.files.length) { e.preventDefault(); setDragOver(false); upload(e.dataTransfer.files) } }}>
      <Link to="/admin/orga" className="text-sm no-underline" style={{ color: 'var(--at-muted)' }}>← {t('orga.nav.dashboard')}</Link>

      <div className="mt-3 mb-5 pl-4" style={{ borderLeft: `4px solid ${accent}` }}>
        <div className="flex items-start gap-3 flex-wrap">
          <div className="flex-1 min-w-[240px]">
            <h1 className="m-0 text-[1.6rem]"><span aria-hidden="true">{KIND_ICON[area.kind]}</span> {areaTitle}</h1>
            {area.description && <p className="mt-1 mb-0 text-sm" style={{ color: 'var(--at-muted)' }}>{area.description}</p>}
            <div className="flex gap-2 flex-wrap mt-2">
              {area.eventIds.length === 0
                ? <span className="text-xs px-2 py-[2px] rounded-full" style={{ background: 'var(--at-surface2)', color: 'var(--at-muted)' }}>{t('orga.area.allEvents')}</span>
                : area.eventIds.map(eid => (
                  <span key={eid} className="text-xs px-2 py-[2px] rounded-full" style={{ background: 'var(--at-surface2)', color: 'var(--at-text)' }}>
                    {events.find(e => e.id === eid)?.title ?? '…'}
                  </span>
                ))}
            </div>
          </div>
          <div className="flex gap-2">
            <button onClick={() => { setError(null); setEditingArea(true) }} className="px-3 py-2 rounded text-sm cursor-pointer bg-transparent"
              style={{ border: '1px solid var(--at-border)', color: 'var(--at-text)' }}>{t('orga.edit')}</button>
            {area.canDelete && (
              <button onClick={() => { if (confirm(t('orga.area.deleteConfirm', { title: areaTitle, count: area.items.length }))) deleteArea.mutate() }}
                className="px-3 py-2 rounded text-sm cursor-pointer" style={{ background: 'var(--ac-3a1515,#3a1515)', border: '1px solid var(--ac-663333,#663333)', color: 'var(--acf-ff8888,#ff8888)' }}>
                {t('orga.delete')}
              </button>
            )}
          </div>
        </div>
      </div>

      {area.kind === 'finance' && <OrgaFinancePanel areaId={area.id} />}
      {area.kind === 'roles' && <OrgaRolesPanel areaId={area.id} areaTitle={area.title} />}
      {(area.kind === 'finance' || area.kind === 'roles') && <h2 className="text-[1.05rem] mt-2 mb-1">{t('orga.finance.documents')}</h2>}
      <p className="text-xs mb-2" style={{ color: 'var(--at-muted)' }}>{t(`orga.kinds.${area.kind}Hint`)}</p>
      <div className="flex gap-2 flex-wrap items-center mb-4">
        {addTypes.map(type => type === 'upload' ? (
          <button key="upload" onClick={() => fileRef.current?.click()} disabled={uploading} className={primaryBtn} style={{ background: 'var(--at-accent)' }}>
            {uploading ? t('orga.uploading') : `⬆ ${t('orga.item.upload')}`}
          </button>
        ) : (
          <button key={type} onClick={() => { setError(null); setNewType(type) }}
            className="px-3 py-2 rounded text-sm cursor-pointer" style={{ border: '1px solid var(--at-border)', background: 'var(--at-surface)', color: 'var(--at-text)' }}>
            {ITEM_ICON[type]} {t(`orga.itemTypes.${type}`)}
          </button>
        ))}
        <input ref={fileRef} type="file" multiple accept={UPLOAD_ACCEPT} className="hidden" onChange={e => upload(e.target.files)} />
        <div className="ml-auto flex gap-1">
          {(['list', 'tiles'] as const).map(m => (
            <button key={m} onClick={() => setView(m)} title={t(`orga.dashboard.mode_${m}`)} className="w-8 h-8 max-md:w-9 max-md:h-9 rounded cursor-pointer"
              style={{ border: '1px solid var(--at-border)', background: view === m ? 'var(--at-surface2)' : 'transparent', color: view === m ? 'var(--at-text)' : 'var(--at-muted)' }}>
              {m === 'list' ? '☰' : '▦'}
            </button>
          ))}
        </div>
      </div>
      {error && !newType && !editingItem && !editingArea && <p className="text-sm text-[color:var(--acf-ff8888,#ff8888)]">{error}</p>}

      <div className="rounded-lg p-3 min-h-[200px]"
        style={{ border: dragOver ? `2px dashed ${accent}` : '1px solid var(--at-border)', background: 'var(--at-surface)' }}>
        {area.items.length === 0 ? (
          <p className="text-sm text-center py-10 m-0" style={{ color: 'var(--at-muted)' }}>{t('orga.area.empty')}</p>
        ) : view === 'list' ? (
          <div className="flex flex-col">
            {area.items.map(item => <ItemRow key={item.id} item={item} onOpen={open} actions={itemActions(item)} />)}
          </div>
        ) : (
          <div className="grid gap-3 grid-cols-2 sm:grid-cols-3 md:grid-cols-4 lg:grid-cols-5">
            {area.items.map(item => <ItemTile key={item.id} item={item} onOpen={open} size="lg" actions={itemActions(item)} />)}
          </div>
        )}
      </div>

      {editingArea && (
        <AreaDialog onClose={() => setEditingArea(false)} saving={updateArea.isPending} error={error}
          initial={{ kind: area.kind, title: area.title, description: area.description ?? '', color: area.color, eventIds: area.eventIds }}
          onSave={v => updateArea.mutate(v)} />
      )}
      {newType && (
        <ItemDialog type={newType} currentAreaId={area.id} onClose={() => setNewType(null)} saving={createItem.isPending} error={error}
          onSave={v => createItem.mutate({ type: newType, v })} />
      )}
      {editingItem && (
        <ItemDialog type={editingItem.type} item={editingItem} currentAreaId={area.id} onClose={() => setEditingItem(null)}
          areas={allAreas.map(a => ({ id: a.id, title: a.kind === 'generic' ? a.title : `${t(`orga.kinds.${a.kind}Prefix`)}: ${a.title}` }))}
          saving={updateItem.isPending} error={error} onSave={v => updateItem.mutate({ item: editingItem, v })} />
      )}
      <OrgaImageLightbox item={image} onClose={() => setImage(null)} />
    </div>
  )
}
