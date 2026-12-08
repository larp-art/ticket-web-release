import { useRef, useState } from 'react'
import { useQuery, useMutation, useQueryClient } from '@tanstack/react-query'
import { useTranslation } from 'react-i18next'
import { uploadErrorText, uploadProblem } from '../utils/uploadCheck'
import { mediaApi } from '../api/media'
import type { MediaFile } from '../api/media'

interface Props {
  onSelect: (url: string, displayName: string) => void
  onClose: () => void
  filter?: 'image' | 'all'
}

export default function MediaPickerModal({ onSelect, onClose, filter = 'image' }: Props) {
  const { t } = useTranslation()
  const qc = useQueryClient()
  const fileRef = useRef<HTMLInputElement>(null)
  const [uploading, setUploading] = useState(false)
  const [error, setError] = useState<string | null>(null)
  const [confirmDelete, setConfirmDelete] = useState<string | null>(null)

  const { data: files, isLoading } = useQuery({
    queryKey: ['media'],
    queryFn: mediaApi.list,
  })

  const deleteMutation = useMutation({
    mutationFn: mediaApi.delete,
    onSuccess: () => {
      qc.invalidateQueries({ queryKey: ['media'] })
      setConfirmDelete(null)
    },
  })

  const renameMutation = useMutation({
    mutationFn: ({ fileName, displayName }: { fileName: string; displayName: string }) =>
      mediaApi.rename(fileName, displayName),
    onSuccess: () => qc.invalidateQueries({ queryKey: ['media'] }),
  })

  const visible = files?.filter(f => filter === 'all' || f.isImage) ?? []

  async function handleFileChange(e: React.ChangeEvent<HTMLInputElement>) {
    const file = e.target.files?.[0]
    if (!file) return
    setError(null)
    setUploading(true)
    try {
      const problem = await uploadProblem(file, t, { otherFiles: filter !== 'image' })
      if (problem) { setError(problem); return }
      const result = await mediaApi.upload(file)
      qc.invalidateQueries({ queryKey: ['media'] })
      onSelect(result.url, result.displayName)
    } catch (err) {
      setError(uploadErrorText(err, t, t('admin.mediaPickerModal.uploadFailed')))
    } finally {
      setUploading(false)
      if (fileRef.current) fileRef.current.value = ''
    }
  }

  return (
    <div style={{
      position: 'fixed', inset: 0, zIndex: 1000,
      background: 'rgba(0,0,0,0.7)', display: 'flex', alignItems: 'center', justifyContent: 'center',
    }} onClick={e => { if (e.target === e.currentTarget) onClose() }}>
      <div style={{
        background: 'var(--ac-141414,#141414)', borderRadius: 10, width: 'min(900px, 95vw)',
        maxHeight: '85vh', display: 'flex', flexDirection: 'column',
        border: '1px solid var(--ac-2a2a2a,#2a2a2a)', boxShadow: '0 8px 40px rgba(0,0,0,0.5)',
      }}>
        {/* Header */}
        <div style={{
          display: 'flex', alignItems: 'center', justifyContent: 'space-between',
          padding: '1rem 1.25rem', borderBottom: '1px solid var(--ac-2a2a2a,#2a2a2a)',
        }}>
          <h2 style={{ fontSize: '1.05rem', color: 'var(--acf-e8e8e8,#e8e8e8)' }}>{t('admin.mediaPickerModal.title')}</h2>
          <div style={{ display: 'flex', gap: '0.75rem', alignItems: 'center' }}>
            {error && <span style={{ fontSize: '0.85rem', color: 'var(--acf-ff6666,#ff6666)' }}>{error}</span>}
            <button
              onClick={() => fileRef.current?.click()}
              disabled={uploading}
              style={{
                padding: '0.45rem 1rem', background: '#8b0000', color: '#fff',
                border: 'none', borderRadius: 5, cursor: 'pointer', fontSize: '0.9rem', fontWeight: 600,
              }}>
              {uploading ? t('admin.mediaPickerModal.uploading') : `+ ${t('admin.mediaPickerModal.upload')}`}
            </button>
            <button onClick={onClose} style={{
              background: 'transparent', border: 'none', color: 'var(--acf-888888,#888888)',
              fontSize: '1.4rem', cursor: 'pointer', lineHeight: 1, padding: '0 0.2rem',
            }}>×</button>
          </div>
          <input ref={fileRef} type="file"
            accept={filter === 'image' ? 'image/*' : 'image/*,.pdf'}
            style={{ display: 'none' }} onChange={handleFileChange} />
        </div>

        {/* Grid */}
        <div style={{ overflowY: 'auto', padding: '1rem', flex: 1 }}>
          {isLoading && <p style={{ color: 'var(--acf-888888,#888888)' }}>{t('admin.mediaPickerModal.loading')}</p>}
          {!isLoading && visible.length === 0 && (
            <p style={{ color: 'var(--acf-888888,#888888)', textAlign: 'center', marginTop: '2rem' }}>
              {t('admin.mediaPickerModal.empty')}
            </p>
          )}
          <div style={{
            display: 'grid',
            gridTemplateColumns: 'repeat(auto-fill, minmax(160px, 1fr))',
            gap: '0.75rem',
          }}>
            {visible.map(file => (
              <FileCard
                key={file.fileName}
                file={file}
                onSelect={() => onSelect(file.url, file.displayName)}
                onDelete={() => setConfirmDelete(file.fileName)}
                onRename={(displayName) => renameMutation.mutate({ fileName: file.fileName, displayName })}
              />
            ))}
          </div>
        </div>
      </div>

      {/* Delete confirmation */}
      {confirmDelete && (
        <div style={{
          position: 'fixed', inset: 0, zIndex: 1100,
          background: 'rgba(0,0,0,0.6)', display: 'flex', alignItems: 'center', justifyContent: 'center',
        }}>
          <div style={{
            background: 'var(--ac-1a1a1a,#1a1a1a)', borderRadius: 8, padding: '1.5rem',
            border: '1px solid var(--ac-333333,#333333)', maxWidth: 360, textAlign: 'center',
          }}>
            <p style={{ marginBottom: '1rem' }}>{t('admin.mediaPickerModal.deleteConfirm')}</p>
            <p style={{ fontSize: '0.8rem', color: 'var(--acf-888888,#888888)', marginBottom: '1.25rem', wordBreak: 'break-all' }}>
              {confirmDelete}
            </p>
            <div style={{ display: 'flex', gap: '0.75rem', justifyContent: 'center' }}>
              <button onClick={() => setConfirmDelete(null)}
                style={{ padding: '0.45rem 1rem', background: 'var(--ac-333333,#333333)', border: '1px solid var(--ac-444444,#444444)', borderRadius: 5, color: 'var(--acf-e8e8e8,#e8e8e8)', cursor: 'pointer' }}>
                {t('admin.mediaPickerModal.cancel')}
              </button>
              <button onClick={() => deleteMutation.mutate(confirmDelete)}
                disabled={deleteMutation.isPending}
                style={{ padding: '0.45rem 1rem', background: '#8b0000', border: 'none', borderRadius: 5, color: '#fff', cursor: 'pointer' }}>
                {t('admin.mediaPickerModal.delete')}
              </button>
            </div>
          </div>
        </div>
      )}
    </div>
  )
}

function FileCard({
  file, onSelect, onDelete, onRename,
}: {
  file: MediaFile
  onSelect: () => void
  onDelete: () => void
  onRename: (name: string) => void
}) {
  const { t } = useTranslation()
  const [hover, setHover] = useState(false)
  const [editing, setEditing] = useState(false)
  const [editValue, setEditValue] = useState(file.displayName)

  function commitRename() {
    const trimmed = editValue.trim()
    if (trimmed && trimmed !== file.displayName) onRename(trimmed)
    setEditing(false)
  }

  return (
    <div
      onMouseEnter={() => setHover(true)}
      onMouseLeave={() => { setHover(false) }}
      style={{
        position: 'relative', borderRadius: 6, overflow: 'hidden',
        border: `1px solid ${hover ? 'var(--ac-8b0000,#8b0000)' : 'var(--ac-2a2a2a,#2a2a2a)'}`,
        background: 'var(--ac-111111,#111111)', cursor: 'pointer', transition: 'border-color 0.15s',
      }}>
      {/* Preview */}
      <div style={{ width: '100%', aspectRatio: '1', background: 'var(--ac-1a1a1a,#1a1a1a)', display: 'flex', alignItems: 'center', justifyContent: 'center' }}>
        {file.isImage
          ? <img src={file.url} alt={file.displayName} style={{ width: '100%', height: '100%', objectFit: 'cover' }} />
          : <span style={{ fontSize: '2rem' }}>📄</span>
        }
      </div>

      {/* Hover overlay */}
      {hover && !editing && (
        <div style={{
          position: 'absolute', top: 0, left: 0, right: 0, bottom: 28,
          background: 'rgba(0,0,0,0.65)',
          display: 'flex', flexDirection: 'column', alignItems: 'center', justifyContent: 'center', gap: '0.5rem',
        }}>
          <button onClick={onSelect} style={{
            padding: '0.35rem 0.9rem', background: '#8b0000', border: 'none',
            borderRadius: 4, color: '#fff', cursor: 'pointer', fontSize: '0.85rem', fontWeight: 600,
          }}>{t('admin.mediaPickerModal.select')}</button>
          <button onClick={e => { e.stopPropagation(); onDelete() }} style={{
            padding: '0.25rem 0.7rem', background: 'transparent', border: '1px solid var(--ac-5a1010,#5a1010)',
            borderRadius: 4, color: 'var(--acf-ff6666,#ff6666)', cursor: 'pointer', fontSize: '0.75rem',
          }}>{t('admin.mediaPickerModal.delete')}</button>
        </div>
      )}

      {/* Filename — click to rename */}
      <div style={{ padding: '0.3rem 0.4rem', borderTop: '1px solid var(--ac-222222,#222222)', background: 'var(--ac-0d0d0d,#0d0d0d)' }}>
        {editing ? (
          <input
            autoFocus
            value={editValue}
            onChange={e => setEditValue(e.target.value)}
            onBlur={commitRename}
            onKeyDown={e => { if (e.key === 'Enter') commitRename(); if (e.key === 'Escape') setEditing(false) }}
            onClick={e => e.stopPropagation()}
            style={{
              width: '100%', background: 'var(--ac-1a1a1a,#1a1a1a)', border: '1px solid var(--ac-8b0000,#8b0000)',
              borderRadius: 3, color: 'var(--acf-e8e8e8,#e8e8e8)', fontSize: '0.72rem', padding: '0.15rem 0.3rem',
              boxSizing: 'border-box',
            }}
          />
        ) : (
          <div
            title={`${file.displayName}\n${t('admin.mediaPickerModal.renameHint')}`}
            onClick={e => { e.stopPropagation(); setEditValue(file.displayName); setEditing(true) }}
            style={{
              fontSize: '0.72rem', color: 'var(--acf-888888,#888888)', overflow: 'hidden',
              textOverflow: 'ellipsis', whiteSpace: 'nowrap', cursor: 'text',
            }}
          >
            {file.displayName}
          </div>
        )}
      </div>
    </div>
  )
}
