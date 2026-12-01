import { useRef, useState } from 'react'
import { useQuery, useMutation, useQueryClient } from '@tanstack/react-query'
import { useTranslation } from 'react-i18next'
import { uploadErrorText, uploadProblem } from '../../utils/uploadCheck'
import { mediaApi } from '../../api/media'
import type { MediaFile } from '../../api/media'
import { useIsMobile } from '../../hooks/useIsMobile'

function formatBytes(bytes: number) {
  if (bytes < 1024) return `${bytes} B`
  if (bytes < 1024 * 1024) return `${(bytes / 1024).toFixed(1)} KB`
  return `${(bytes / (1024 * 1024)).toFixed(1)} MB`
}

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
    <div style={{ padding: isMobile ? '1rem' : '2rem', maxWidth: 1100, margin: '0 auto', width: '100%' }}>
      {/* Header */}
      <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'flex-start', marginBottom: '1.5rem', ...(isMobile && { flexWrap: 'wrap', gap: '0.75rem' }) }}>
        <div>
          <h1 style={{ fontSize: '1.4rem', fontWeight: 700, marginBottom: '0.25rem' }}>{t('admin.mediathek.title')}</h1>
          <p style={{ color: 'var(--acf-666666,#666666)', fontSize: '0.85rem' }}>
            {t('admin.mediathek.fileCount', { count: files.length })} · {t('admin.mediathek.totalSize', { size: formatBytes(totalSize) })}
          </p>
        </div>
        <div style={{ display: 'flex', gap: '0.75rem', alignItems: 'center', ...(isMobile && { flexWrap: 'wrap' }) }}>
          {uploadErrors.length > 0 && (
            <div role="alert" data-testid="media-errors" style={{ color: 'var(--acf-ff6666,#ff6666)', fontSize: '0.85rem', overflowWrap: 'anywhere', minWidth: 0 }}>
              {uploadErrors.map((error, i) => <div key={i}>{error}</div>)}
            </div>
          )}
          <button
            onClick={() => fileRef.current?.click()}
            disabled={uploading}
            style={{
              padding: '0.55rem 1.25rem', background: '#4466ff', color: '#fff',
              border: 'none', borderRadius: 5, cursor: 'pointer', fontWeight: 600, fontSize: '0.9rem',
            }}>
            {uploading ? t('admin.mediathek.uploading') : `+ ${t('admin.mediathek.upload')}`}
          </button>
          <input ref={fileRef} type="file" multiple accept="image/*,.pdf"
            style={{ display: 'none' }} onChange={handleUpload} />
        </div>
      </div>

      {/* Filter + Search */}
      <div style={{ display: 'flex', gap: '0.75rem', marginBottom: '1.5rem', flexWrap: 'wrap' }}>
        <input
          value={search}
          onChange={e => setSearch(e.target.value)}
          placeholder={t('admin.mediathek.searchPlaceholder')}
          style={{
            flex: 1, minWidth: 200, padding: '0.5rem 0.75rem', ...(isMobile && { flexBasis: '100%' }),
            background: 'var(--ac-1a1a1a,#1a1a1a)', border: '1px solid var(--ac-333333,#333333)', borderRadius: 5,
            color: 'var(--acf-e8e8e8,#e8e8e8)', fontSize: '0.9rem',
          }}
        />
        {(['all', 'public', 'private'] as const).map(f => (
          <button key={f} onClick={() => setFilter(f)} style={{
            padding: '0.5rem 1rem', borderRadius: 5, fontSize: '0.85rem', cursor: 'pointer', ...(isMobile && { flex: 1, padding: '0.5rem 0.4rem', minHeight: 40 }),
            background: filter === f ? 'var(--ac-333333,#333333)' : 'transparent',
            border: `1px solid ${filter === f ? 'var(--ac-555555,#555555)' : 'var(--ac-333333,#333333)'}`,
            color: filter === f ? 'var(--acf-e8e8e8,#e8e8e8)' : 'var(--acf-666666,#666666)',
          }}>
            {f === 'all' ? t('admin.mediathek.filterAll') : f === 'public' ? t('admin.mediathek.filterPublic') : t('admin.mediathek.filterPrivate')}
          </button>
        ))}
      </div>

      {/* Grid */}
      {isLoading && <p style={{ color: 'var(--acf-666666,#666666)' }}>{t('admin.common.loading')}</p>}
      {!isLoading && filtered.length === 0 && (
        <p style={{ color: 'var(--acf-666666,#666666)', textAlign: 'center', marginTop: '3rem' }}>
          {files.length === 0 ? t('admin.mediathek.empty') : t('admin.mediathek.noMatches')}
        </p>
      )}

      <div style={{
        display: 'grid',
        gridTemplateColumns: isMobile ? 'repeat(auto-fill, minmax(140px, 1fr))' : 'repeat(auto-fill, minmax(200px, 1fr))',
        gap: isMobile ? '0.75rem' : '1rem',
      }}>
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
        <div style={{
          position: 'fixed', inset: 0, zIndex: 1000,
          background: 'rgba(0,0,0,0.7)', display: 'flex', alignItems: 'center', justifyContent: 'center',
        }}>
          <div style={{
            background: 'var(--ac-1a1a1a,#1a1a1a)', borderRadius: 8, padding: '1.75rem',
            border: '1px solid var(--ac-333333,#333333)', maxWidth: 400, width: '90%', textAlign: 'center',
            maxHeight: '85vh', overflowY: 'auto',
          }}>
            <p style={{ marginBottom: '0.5rem', fontWeight: 600 }}>{t('admin.mediathek.deleteTitle')}</p>
            <p style={{ fontSize: '0.85rem', color: 'var(--acf-888888,#888888)', marginBottom: '1.5rem', wordBreak: 'break-all' }}>
              {confirmDelete.displayName}
            </p>
            <p style={{ fontSize: '0.8rem', color: 'var(--acf-ff8888,#ff8888)', marginBottom: '1.5rem' }}>
              {t('admin.mediathek.deleteWarning')}
            </p>
            <div style={{ display: 'flex', gap: '0.75rem', justifyContent: 'center' }}>
              <button onClick={() => setConfirmDelete(null)}
                style={{ padding: '0.5rem 1.25rem', background: 'var(--ac-333333,#333333)', border: '1px solid var(--ac-444444,#444444)', borderRadius: 5, color: 'var(--acf-e8e8e8,#e8e8e8)', cursor: 'pointer' }}>
                {t('admin.mediathek.cancel')}
              </button>
              <button
                onClick={() => deleteMutation.mutate(confirmDelete.fileName)}
                disabled={deleteMutation.isPending}
                style={{ padding: '0.5rem 1.25rem', background: '#8b0000', border: 'none', borderRadius: 5, color: '#fff', cursor: 'pointer', fontWeight: 600 }}>
                {deleteMutation.isPending ? t('admin.mediathek.deleting') : t('admin.mediathek.confirmDelete')}
              </button>
            </div>
          </div>
        </div>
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
  const { t, i18n } = useTranslation()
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
    <div style={{
      background: 'var(--ac-141414,#141414)', borderRadius: 8, border: '1px solid var(--ac-2a2a2a,#2a2a2a)',
      overflow: 'hidden', display: 'flex', flexDirection: 'column',
    }}>
      {/* Preview */}
      <div style={{
        width: '100%', aspectRatio: '4/3', background: 'var(--ac-0f0f0f,#0f0f0f)',
        display: 'flex', alignItems: 'center', justifyContent: 'center', overflow: 'hidden',
      }}>
        {file.isImage
          ? <img src={file.url} alt={file.displayName}
              style={{ width: '100%', height: '100%', objectFit: 'cover' }} />
          : <div style={{ textAlign: 'center' }}>
              <div style={{ fontSize: '2.5rem', marginBottom: '0.25rem' }}>
                {isPdf ? '📄' : '📎'}
              </div>
              <div style={{ fontSize: '0.7rem', color: 'var(--acf-555555,#555555)', textTransform: 'uppercase', letterSpacing: '0.05em' }}>
                {ext}
              </div>
            </div>
        }
      </div>

      {/* Info */}
      <div style={{ padding: '0.6rem 0.75rem', flex: 1, display: 'flex', flexDirection: 'column', gap: '0.4rem' }}>
        {/* Editable name */}
        {editing ? (
          <input
            autoFocus
            value={editValue}
            onChange={e => setEditValue(e.target.value)}
            onBlur={commitRename}
            onKeyDown={e => { if (e.key === 'Enter') commitRename(); if (e.key === 'Escape') { setEditValue(file.displayName); setEditing(false) } }}
            style={{
              width: '100%', background: 'var(--ac-222222,#222222)', border: '1px solid var(--ac-4466ff,#4466ff)',
              borderRadius: 3, color: 'var(--acf-e8e8e8,#e8e8e8)', fontSize: '0.8rem', padding: '0.2rem 0.4rem',
              boxSizing: 'border-box',
            }}
          />
        ) : (
          <div
            onClick={() => { setEditValue(file.displayName); setEditing(true) }}
            title={t('admin.mediathek.renameHint')}
            style={{
              fontSize: '0.82rem', color: 'var(--acf-cccccc,#cccccc)', fontWeight: 500,
              overflow: 'hidden', textOverflow: 'ellipsis', whiteSpace: 'nowrap',
              cursor: 'text',
            }}>
            {file.displayName}
          </div>
        )}

        {/* Meta */}
        <div style={{ fontSize: '0.72rem', color: 'var(--acf-555555,#555555)' }}>
          {formatBytes(file.size)} · {new Date(file.uploadedAt).toLocaleDateString(i18n.language)}
        </div>

        {/* Actions */}
        <div style={{ display: 'flex', gap: '0.4rem', marginTop: '0.25rem', flexWrap: 'wrap' }}>
          <button
            onClick={onToggleVisibility}
            title={file.isPublic ? t('admin.mediathek.makePrivate') : t('admin.mediathek.makePublic')}
            style={{
              padding: '0.25rem 0.5rem', fontSize: '0.72rem', borderRadius: 4, cursor: 'pointer',
              border: `1px solid ${file.isPublic ? 'var(--ac-2a4a2a,#2a4a2a)' : 'var(--ac-4a2a2a,#4a2a2a)'}`,
              background: file.isPublic ? 'rgba(0,180,0,0.08)' : 'rgba(180,0,0,0.08)',
              color: file.isPublic ? 'var(--acf-44dd44,#44dd44)' : 'var(--acf-dd4444,#dd4444)',
              whiteSpace: 'nowrap', ...btnMobile,
            }}>
            {file.isPublic ? `🌐 ${t('admin.mediathek.public')}` : `🔒 ${t('admin.mediathek.private')}`}
          </button>
          <a href={file.url} target="_blank" rel="noopener noreferrer"
            style={{
              padding: '0.25rem 0.5rem', fontSize: '0.72rem', borderRadius: 4,
              border: '1px solid var(--ac-333333,#333333)', background: 'transparent', color: 'var(--acf-666666,#666666)',
              textDecoration: 'none', display: 'inline-flex', alignItems: 'center', ...btnMobile,
            }}>
            {t('admin.mediathek.open')}
          </a>
          <button
            onClick={onDelete}
            style={{
              padding: '0.25rem 0.5rem', fontSize: '0.72rem', borderRadius: 4, cursor: 'pointer',
              border: '1px solid var(--ac-3a1a1a,#3a1a1a)', background: 'transparent', color: 'var(--acf-884444,#884444)',
              marginLeft: 'auto', ...btnMobile,
            }}>
            {t('admin.mediathek.delete')}
          </button>
        </div>
      </div>
    </div>
  )
}
