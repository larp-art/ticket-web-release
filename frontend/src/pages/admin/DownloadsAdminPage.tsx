import { useRef, useState } from 'react'
import { useQuery, useMutation, useQueryClient } from '@tanstack/react-query'
import { useTranslation } from 'react-i18next'
import { uploadErrorText } from '../../utils/uploadCheck'
import { apiClient } from '../../api/client'
import BackToDashboard from '../../components/admin/BackToDashboard'
import { formatFileSize, fileIcon } from '../public/DownloadsPage'
import { uiLocale } from '../../utils/format'
import { Translatable } from '../../components/admin/LocalizedField'

interface AdminDownload {
  id: string
  title: string
  description: string | null
  category: string
  fileName: string
  contentType: string
  fileSizeBytes: number
  isPublished: boolean
  sortOrder: number
  createdAt: string
}

interface EditForm { title: string; description: string; category: string; isPublished: boolean; sortOrder: number }

// Muss zur Liste in DownloadsController.AllowedExtensions passen.
const ACCEPT = '.pdf,.doc,.docx,.odt,.rtf,.txt,.xls,.xlsx,.ods,.csv,.ppt,.pptx,.odp,.jpg,.jpeg,.png,.webp,.gif,.mp3,.ogg,.m4a,.zip,.epub'

const inpCls = "w-full px-3 py-2 bg-[color:var(--ac-0f0f0f,#0f0f0f)] border border-[color:var(--ac-444444,#444444)] rounded text-[color:var(--acf-e8e8e8,#e8e8e8)] text-sm"
const btnCls = "px-4 py-2 bg-[#4466ff] text-white border-0 rounded text-sm font-semibold cursor-pointer disabled:opacity-50"

export default function DownloadsAdminPage() {
  const { t } = useTranslation()
  const qc = useQueryClient()
  const fileRef = useRef<HTMLInputElement>(null)
  const [uploadCategory, setUploadCategory] = useState('')
  const [uploading, setUploading] = useState(false)
  const [error, setError] = useState<string | null>(null)
  const [editingId, setEditingId] = useState<string | null>(null)
  const [editForm, setEditForm] = useState<EditForm | null>(null)

  const { data: items = [] } = useQuery({
    queryKey: ['admin-downloads'],
    queryFn: () => apiClient.get<AdminDownload[]>('/downloads/admin').then(r => r.data),
  })
  const categories = [...new Set(items.map(i => i.category).filter(Boolean))].sort()

  async function handleFiles(files: FileList | null) {
    if (!files || files.length === 0) return
    setUploading(true)
    setError(null)
    try {
      for (const file of Array.from(files)) {
        const data = new FormData()
        data.append('file', file)
        if (uploadCategory.trim()) data.append('category', uploadCategory.trim())
        await apiClient.post('/downloads/admin', data, { headers: { 'Content-Type': 'multipart/form-data' } })
      }
    } catch (err) {
      setError(uploadErrorText(err, t, t('admin.downloads.uploadFailed')))
    } finally {
      setUploading(false)
      if (fileRef.current) fileRef.current.value = ''
      qc.invalidateQueries({ queryKey: ['admin-downloads'] })
    }
  }

  const saveMutation = useMutation({
    mutationFn: ({ id, form }: { id: string; form: EditForm }) => apiClient.put(`/downloads/admin/${id}`, form),
    onSuccess: () => { qc.invalidateQueries({ queryKey: ['admin-downloads'] }); setEditingId(null); setEditForm(null) },
  })

  const togglePublished = useMutation({
    mutationFn: (item: AdminDownload) => apiClient.put(`/downloads/admin/${item.id}`, {
      title: item.title, description: item.description, category: item.category,
      isPublished: !item.isPublished, sortOrder: item.sortOrder,
    }),
    onSuccess: () => qc.invalidateQueries({ queryKey: ['admin-downloads'] }),
  })

  const deleteMutation = useMutation({
    mutationFn: (id: string) => apiClient.delete(`/downloads/admin/${id}`),
    onSuccess: () => qc.invalidateQueries({ queryKey: ['admin-downloads'] }),
  })

  // Über apiClient (mit Token), damit auch unveröffentlichte Dateien herunterladbar sind.
  async function download(item: AdminDownload) {
    const res = await apiClient.get(`/downloads/${item.id}/file`, { responseType: 'blob' })
    const url = URL.createObjectURL(res.data as Blob)
    const a = document.createElement('a')
    a.href = url; a.download = item.fileName; a.click()
    URL.revokeObjectURL(url)
  }

  function startEdit(item: AdminDownload) {
    setEditingId(item.id)
    setEditForm({ title: item.title, description: item.description ?? '', category: item.category, isPublished: item.isPublished, sortOrder: item.sortOrder })
  }

  return (
    <div className="w-full max-w-[1000px] mx-auto p-4 sm:p-8">
      <BackToDashboard />
      <div className="flex justify-between items-start gap-4 my-4 mb-6 flex-wrap">
        <div>
          <h1>{t('admin.downloads.title')}</h1>
          <p className="text-[color:var(--acf-888888,#888888)] text-sm mt-1 max-w-[560px]">
            {t('admin.downloads.intro')}{' '}
            <a href="/downloads" target="_blank" rel="noreferrer" className="text-[color:var(--acf-88aaff,#88aaff)]">/downloads</a>
          </p>
        </div>
      </div>

      {/* Hochladen */}
      <div className="bg-[color:var(--ac-141414,#141414)] border border-[color:var(--ac-2a2a2a,#2a2a2a)] rounded-lg p-4 mb-6 flex flex-col gap-3">
        <div className="flex gap-2 flex-wrap items-end">
          <label className="flex flex-col gap-1 flex-1 min-w-[220px]">
            <span className="text-xs text-[color:var(--acf-888888,#888888)]">{t('admin.downloads.categoryForUpload')}</span>
            <Translatable source={uploadCategory} inputClassName={inpCls}>
              <input list="download-categories" value={uploadCategory} onChange={e => setUploadCategory(e.target.value)}
                placeholder={t('admin.downloads.categoryPlaceholder')} className={inpCls} />
            </Translatable>
          </label>
          <button onClick={() => fileRef.current?.click()} disabled={uploading} className={btnCls}>
            {uploading ? t('admin.downloads.uploading') : `+ ${t('admin.downloads.upload')}`}
          </button>
          <input ref={fileRef} type="file" multiple accept={ACCEPT} className="hidden" onChange={e => handleFiles(e.target.files)} />
        </div>
        <p className="text-xs text-[color:var(--acf-666666,#666666)]">{t('admin.downloads.allowedHint')}</p>
        {error && <p className="text-sm text-[color:var(--acf-ff8888,#ff8888)]">{error}</p>}
        <datalist id="download-categories">
          {categories.map(c => <option key={c} value={c} />)}
        </datalist>
      </div>

      {items.length === 0 && <p className="text-[color:var(--acf-666666,#666666)] text-sm">{t('admin.downloads.empty')}</p>}

      <div className="flex flex-col gap-2">
        {items.map(item => (
          <div key={item.id} className="bg-[color:var(--ac-141414,#141414)] border border-[color:var(--ac-2a2a2a,#2a2a2a)] rounded-lg p-3">
            {editingId === item.id && editForm ? (
              <div className="flex flex-col gap-2">
                <Translatable source={editForm.title} inputClassName={inpCls}>
                  <input value={editForm.title} onChange={e => setEditForm(f => f && ({ ...f, title: e.target.value }))}
                    placeholder={t('admin.downloads.titleLabel')} className={inpCls} />
                </Translatable>
                <Translatable source={editForm.description} multiline inputClassName={inpCls}>
                  <textarea value={editForm.description} rows={2}
                    onChange={e => setEditForm(f => f && ({ ...f, description: e.target.value }))}
                    placeholder={t('admin.downloads.descriptionPlaceholder')} className={inpCls} />
                </Translatable>
                <div className="flex gap-2 flex-wrap items-start">
                  <div className="flex-1 min-w-[200px]">
                    <Translatable source={editForm.category} inputClassName={`${inpCls} w-full`}>
                      <input list="download-categories" value={editForm.category}
                        onChange={e => setEditForm(f => f && ({ ...f, category: e.target.value }))}
                        placeholder={t('admin.downloads.categoryPlaceholder')} className={`${inpCls} w-full`} />
                    </Translatable>
                  </div>
                  <label className="flex items-center gap-1 text-xs text-[color:var(--acf-888888,#888888)]">
                    {t('admin.downloads.sortOrder')}
                    <input type="number" value={editForm.sortOrder}
                      onChange={e => setEditForm(f => f && ({ ...f, sortOrder: +e.target.value }))}
                      className="w-[70px] px-2 py-1 bg-[color:var(--ac-0f0f0f,#0f0f0f)] border border-[color:var(--ac-444444,#444444)] rounded text-[color:var(--acf-e8e8e8,#e8e8e8)] text-sm" />
                  </label>
                  <label className="flex items-center gap-2 text-sm text-[color:var(--acf-cccccc,#cccccc)] cursor-pointer">
                    <input type="checkbox" checked={editForm.isPublished}
                      onChange={e => setEditForm(f => f && ({ ...f, isPublished: e.target.checked }))} />
                    {t('admin.downloads.published')}
                  </label>
                </div>
                <div className="flex gap-2">
                  <button onClick={() => saveMutation.mutate({ id: item.id, form: editForm })}
                    disabled={!editForm.title.trim() || saveMutation.isPending} className={btnCls}>
                    {t('admin.downloads.save')}
                  </button>
                  <button onClick={() => { setEditingId(null); setEditForm(null) }}
                    className="px-4 py-2 bg-transparent border border-[color:var(--ac-444444,#444444)] rounded text-[color:var(--acf-aaaaaa,#aaaaaa)] text-sm cursor-pointer">
                    {t('admin.downloads.cancel')}
                  </button>
                </div>
              </div>
            ) : (
              <div className="flex items-center gap-3 flex-wrap">
                <span className="text-[1.4rem]" aria-hidden="true">{fileIcon(item.fileName)}</span>
                {/* Handy: lange Dateinamen umbrechen, Knöpfe in eigener Zeile */}
                <div className="flex-1 min-w-[220px] max-md:min-w-0 [overflow-wrap:anywhere]">
                  <div className="text-[color:var(--acf-e8e8e8,#e8e8e8)] font-semibold text-sm">
                    {item.title}
                    {item.category && <span className="ml-2 text-xs text-[color:var(--acf-88aaff,#88aaff)] font-normal">{item.category}</span>}
                    {!item.isPublished && <span className="ml-2 text-xs text-[color:var(--acf-ffaa88,#ffaa88)] font-normal">{t('admin.downloads.hidden')}</span>}
                  </div>
                  <div className="text-xs text-[color:var(--acf-666666,#666666)]">
                    {item.fileName} · {formatFileSize(item.fileSizeBytes)} · {new Date(item.createdAt).toLocaleDateString(uiLocale())}
                  </div>
                  {item.description && <div className="text-xs text-[color:var(--acf-999999,#999999)] mt-1">{item.description}</div>}
                </div>
                <div className="flex gap-1 flex-wrap">
                  <button onClick={() => download(item)} className="px-3 py-1 max-md:min-h-9 bg-transparent border border-[color:var(--ac-333333,#333333)] rounded text-[0.78rem] text-[color:var(--acf-aaaaaa,#aaaaaa)] cursor-pointer">
                    {t('admin.downloads.download')}
                  </button>
                  <button onClick={() => togglePublished.mutate(item)} className="px-3 py-1 max-md:min-h-9 bg-transparent border border-[color:var(--ac-333333,#333333)] rounded text-[0.78rem] text-[color:var(--acf-aaaaaa,#aaaaaa)] cursor-pointer">
                    {item.isPublished ? t('admin.downloads.hide') : t('admin.downloads.publish')}
                  </button>
                  <button onClick={() => startEdit(item)} className="px-3 py-1 max-md:min-h-9 bg-transparent border border-[color:var(--ac-333333,#333333)] rounded text-[0.78rem] text-[color:var(--acf-aaaaaa,#aaaaaa)] cursor-pointer">
                    {t('admin.downloads.edit')}
                  </button>
                  <button onClick={() => { if (confirm(t('admin.downloads.deleteConfirm', { title: item.title }))) deleteMutation.mutate(item.id) }}
                    className="px-3 py-1 max-md:min-h-9 bg-[color:var(--ac-3a1515,#3a1515)] border border-[color:var(--ac-663333,#663333)] rounded text-[0.78rem] text-[color:var(--acf-ff8888,#ff8888)] cursor-pointer">
                    {t('admin.downloads.delete')}
                  </button>
                </div>
              </div>
            )}
          </div>
        ))}
      </div>
    </div>
  )
}
