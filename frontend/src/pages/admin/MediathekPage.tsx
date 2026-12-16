import { useRef, useState } from 'react'
import { useQuery, useMutation, useQueryClient } from '@tanstack/react-query'
import { useTranslation } from 'react-i18next'
import { uploadErrorText, uploadProblem } from '../../utils/uploadCheck'
import { mediaApi } from '../../api/media'
import type { MediaFile } from '../../api/media'
import { useIsMobile } from '../../hooks/useIsMobile'
import Modal from '../../components/ui/Modal'
import { formatFileSize as formatBytes, uiLocale } from '../../utils/format'

export default function MediathekPage() {
  const { t } = useTranslation()
  const qc = useQueryClient()
  const fileRef = useRef<HTMLInputElement>(null)
  const [uploading, setUploading] = useState(false)
  const [uploadErrors, setUploadErrors] = useState<string[]>([])
  const [search, setSearch] = useState('')
  const [confirmDelete, setConfirmDelete] = useState<MediaFile | null>(null)
  const [filter, setFilter] = useState<'all' | 'public' | 'private'>('all')
  // Handy: schmalerer Rand, Suche über volle Breite, zwei Kacheln je Zeile
  const isMobile = useIsMobile()

  const { data: files = [], isLoading } = useQuery({
    queryKey: ['media'],
    queryFn: mediaApi.list,
  })

  const renameMutation = useMutation({
    mutationFn: ({ fileName, displayName }: { fileName: string; displayName: string }) =>
      mediaApi.rename(fileName, displayName),
    onSuccess: () => qc.invalidateQueries({ queryKey: ['media'] }),
  })

  const visibilityMutation = useMutation({
    mutationFn: ({ fileName, isPublic }: { fileName: string; isPublic: boolean }) =>
      mediaApi.setVisibility(fileName, isPublic),
    onSuccess: () => qc.invalidateQueries({ queryKey: ['media'] }),
  })

  const deleteMutation = useMutation({
    mutationFn: (fileName: string) => mediaApi.delete(fileName),
    onSuccess: () => {
      qc.invalidateQueries({ queryKey: ['media'] })
      setConfirmDelete(null)
    },
  })

  async function handleUpload(e: React.ChangeEvent<HTMLInputElement>) {
    const filesToUpload = Array.from(e.target.files ?? [])
    if (!filesToUpload.length) return
    setUploadErrors([])
    setUploading(true)
    try {
      // Jede Datei für sich: Eine abgelehnte hält die anderen nicht auf, und bei jeder steht der Grund
      const problems = await Promise.all(filesToUpload.map(async f => {
        const problem = await uploadProblem(f, t, { otherFiles: true })
        if (problem) return problem
        try { await mediaApi.upload(f); return null }
        catch (err) { return `${f.name}: ${uploadErrorText(err, t, t('admin.mediathek.uploadFailed'))}` }
      }))
      setUploadErrors(problems.filter((p): p is string => p !== null))
      qc.invalidateQueries({ queryKey: ['media'] })
    } finally {
      setUploading(false)
      if (fileRef.current) fileRef.current.value = ''
    }
  }

  const filtered = files.filter(f => {
    const matchesSearch = f.displayName.toLowerCase().includes(search.toLowerCase()) ||
      f.fileName.toLowerCase().includes(search.toLowerCase())
    const matchesFilter = filter === 'all' || (filter === 'public' ? f.isPublic : !f.isPublic)
    return matchesSearch && matchesFilter
  })

  const totalSize = files.reduce((sum, f) => sum + f.size, 0)

  return (
    <div className="max-w-[1100px] my-0 mx-auto w-full" style={{ padding: isMobile ? '1rem' : '2rem' }}>
      {/* Header */}
      <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'flex-start', marginBottom: '1.5rem', ...(isMobile && { flexWrap: 'wrap', gap: '0.75rem' }) }}>
        <div>
          <h1 className="text-[length:1.4rem]! font-bold mb-1">{t('admin.mediathek.title')}</h1>
          <p className="text-fg-subtle text-[length:0.85rem]">
            {t('admin.mediathek.fileCount', { count: files.length })} · {t('admin.mediathek.totalSize', { size: formatBytes(totalSize) })}
          </p>
        </div>
        <div style={{ display: 'flex', gap: '0.75rem', alignItems: 'center', ...(isMobile && { flexWrap: 'wrap' }) }}>
          {uploadErrors.length > 0 && (
            <div role="alert" data-testid="media-errors" className="text-fg-danger-strong text-[length:0.85rem] wrap-anywhere min-w-0">
              {uploadErrors.map((error, i) => <div key={i}>{error}</div>)}
            </div>
          )}
          <button
            onClick={() => fileRef.current?.click()}
            disabled={uploading}
            className="py-[0.55rem] px-5 bg-[#4466ff] text-white border-none rounded-[5px] cursor-pointer font-semibold text-[length:0.9rem]">
            {uploading ? t('admin.mediathek.uploading') : `+ ${t('admin.mediathek.upload')}`}
          </button>
          <input ref={fileRef} type="file" multiple accept="image/*,.pdf"
            className="hidden" onChange={handleUpload} />
        </div>
      </div>

      {/* Filter + Search */}
      <div className="flex gap-3 mb-6 flex-wrap">
        <input
          value={search}
          onChange={e => setSearch(e.target.value)}
          placeholder={t('admin.mediathek.searchPlaceholder')}
          style={{
            flex: 1, minWidth: 200, padding: '0.5rem 0.75rem', ...(isMobile && { flexBasis: '100%' }),
            background: 'var(--ac-raised)', border: '1px solid var(--ac-line)', borderRadius: 5,
            color: 'var(--ac-fg-strong)', fontSize: '0.9rem',
          }}
        />
        {(['all', 'public', 'private'] as const).map(f => (
          <button key={f} onClick={() => setFilter(f)} style={{
            padding: '0.5rem 1rem', borderRadius: 5, fontSize: '0.85rem', cursor: 'pointer', ...(isMobile && { flex: 1, padding: '0.5rem 0.4rem', minHeight: 40 }),
            background: filter === f ? 'var(--ac-line)' : 'transparent',
            border: `1px solid ${filter === f ? 'var(--ac-fill-dim)' : 'var(--ac-line)'}`,
            color: filter === f ? 'var(--ac-fg-strong)' : 'var(--ac-fg-subtle)',
          }}>
            {f === 'all' ? t('admin.mediathek.filterAll') : f === 'public' ? t('admin.mediathek.filterPublic') : t('admin.mediathek.filterPrivate')}
          </button>
        ))}
      </div>

      {/* Grid */}
      {isLoading && <p className="text-fg-subtle">{t('admin.common.loading')}</p>}
      {!isLoading && filtered.length === 0 && (
        <p className="text-fg-subtle text-center mt-12">
          {files.length === 0 ? t('admin.mediathek.empty') : t('admin.mediathek.noMatches')}
        </p>
      )}

      <div className="grid" style={{ gridTemplateColumns: isMobile ? 'repeat(auto-fill, minmax(140px, 1fr))' : 'repeat(auto-fill, minmax(200px, 1fr))', gap: isMobile ? '0.75rem' : '1rem' }}>
        {filtered.map(file => (
          <FileCard
            key={file.fileName}
            file={file}
            onRename={displayName => renameMutation.mutate({ fileName: file.fileName, displayName })}
            onToggleVisibility={() => visibilityMutation.mutate({ fileName: file.fileName, isPublic: !file.isPublic })}
            onDelete={() => setConfirmDelete(file)}
          />
        ))}
      </div>

      {/* Delete confirmation dialog */}
      {confirmDelete && (
        <Modal onClose={() => setConfirmDelete(null)} title={t('admin.mediathek.deleteTitle')} size="sm" closeOnBackdrop={false}>
          <div className="text-center">
            <p className="text-[length:0.85rem] text-fg-muted mb-6 break-all">
              {confirmDelete.displayName}
            </p>
            <p className="text-[length:0.8rem] text-fg-danger mb-6">
              {t('admin.mediathek.deleteWarning')}
            </p>
            <div className="flex gap-3 justify-center">
              <button onClick={() => setConfirmDelete(null)}
                className="py-2 px-5 bg-ac-line border border-ac-line-strong rounded-[5px] text-fg-strong cursor-pointer">
                {t('admin.mediathek.cancel')}
              </button>
              <button
                onClick={() => deleteMutation.mutate(confirmDelete.fileName)}
                disabled={deleteMutation.isPending}
                className="py-2 px-5 bg-[#8b0000] border-none rounded-[5px] text-white cursor-pointer font-semibold">
                {deleteMutation.isPending ? t('admin.mediathek.deleting') : t('admin.mediathek.confirmDelete')}
              </button>
            </div>
          </div>
        </Modal>
      )}
    </div>
  )
}

function FileCard({
  file, onRename, onToggleVisibility, onDelete,
}: {
  file: MediaFile
  onRename: (name: string) => void
  onToggleVisibility: () => void
  onDelete: () => void
}) {
  const { t } = useTranslation()
  const [editing, setEditing] = useState(false)
  const [editValue, setEditValue] = useState(file.displayName)
  // Handy: größere Tippflächen für die Aktionen
  const btnMobile: React.CSSProperties = useIsMobile() ? { minHeight: 34, fontSize: '0.78rem' } : {}

  function commitRename() {
    const trimmed = editValue.trim()
    if (trimmed && trimmed !== file.displayName) onRename(trimmed)
    setEditing(false)
  }

  const ext = file.fileName.split('.').pop()?.toLowerCase() ?? ''
  const isPdf = ext === 'pdf'

  return (
    <div className="bg-ac-surface rounded-[8px] border border-ac-line-soft overflow-hidden flex flex-col">
      {/* Preview */}
      <div className="w-full aspect-[4/3] bg-ac-bg flex items-center justify-center overflow-hidden">
        {file.isImage
          ? <img src={file.url} alt={file.displayName}
              className="w-full h-full object-cover" />
          : <div className="text-center">
              <div className="text-[length:2.5rem] mb-1">
                {isPdf ? '📄' : '📎'}
              </div>
              <div className="text-[length:0.7rem] text-fg-faint uppercase tracking-[0.05em]">
                {ext}
              </div>
            </div>
        }
      </div>

      {/* Info */}
      <div className="py-[0.6rem] px-3 flex-1 flex flex-col gap-[0.4rem]">
        {/* Editable name */}
        {editing ? (
          <input
            autoFocus
            value={editValue}
            onChange={e => setEditValue(e.target.value)}
            onBlur={commitRename}
            onKeyDown={e => { if (e.key === 'Enter') commitRename(); if (e.key === 'Escape') { setEditValue(file.displayName); setEditing(false) } }}
            className="w-full bg-ac-overlay! border! border-ac-accent! rounded-[3px] text-fg-strong! text-[length:0.8rem]! py-[0.2rem] px-[0.4rem] box-border"
          />
        ) : (
          <div
            onClick={() => { setEditValue(file.displayName); setEditing(true) }}
            title={t('admin.mediathek.renameHint')}
            className="text-[length:0.82rem] text-fg-normal font-medium overflow-hidden text-ellipsis whitespace-nowrap cursor-text">
            {file.displayName}
          </div>
        )}

        {/* Meta */}
        <div className="text-[length:0.72rem] text-fg-faint">
          {formatBytes(file.size)} · {new Date(file.uploadedAt).toLocaleDateString(uiLocale())}
        </div>

        {/* Actions */}
        <div className="flex gap-[0.4rem] mt-1 flex-wrap">
          <button
            onClick={onToggleVisibility}
            title={file.isPublic ? t('admin.mediathek.makePrivate') : t('admin.mediathek.makePublic')}
            style={{
              padding: '0.25rem 0.5rem', fontSize: '0.72rem', borderRadius: 4, cursor: 'pointer',
              border: `1px solid ${file.isPublic ? 'var(--ac-success-line)' : 'var(--ac-danger-deep)'}`,
              background: file.isPublic ? 'rgba(0,180,0,0.08)' : 'rgba(180,0,0,0.08)',
              color: file.isPublic ? 'var(--ac-fg-success)' : 'var(--ac-fg-danger-deep)',
              whiteSpace: 'nowrap', ...btnMobile,
            }}>
            {file.isPublic ? `🌐 ${t('admin.mediathek.public')}` : `🔒 ${t('admin.mediathek.private')}`}
          </button>
          <a href={file.url} target="_blank" rel="noopener noreferrer"
            style={{
              padding: '0.25rem 0.5rem', fontSize: '0.72rem', borderRadius: 4,
              border: '1px solid var(--ac-line)', background: 'transparent', color: 'var(--ac-fg-subtle)',
              textDecoration: 'none', display: 'inline-flex', alignItems: 'center', ...btnMobile,
            }}>
            {t('admin.mediathek.open')}
          </a>
          <button
            onClick={onDelete}
            style={{
              padding: '0.25rem 0.5rem', fontSize: '0.72rem', borderRadius: 4, cursor: 'pointer',
              border: '1px solid var(--ac-danger-bg-strong)', background: 'transparent', color: 'var(--ac-fg-danger-dim)',
              marginLeft: 'auto', ...btnMobile,
            }}>
            {t('admin.mediathek.delete')}
          </button>
        </div>
      </div>
    </div>
  )
}
