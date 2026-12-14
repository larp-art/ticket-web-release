import { useRef, useState } from 'react'
import { useQuery, useMutation, useQueryClient } from '@tanstack/react-query'
import { useTranslation } from 'react-i18next'
import { uploadErrorText, uploadProblem } from '../utils/uploadCheck'
import { mediaApi } from '../api/media'
import type { MediaFile } from '../api/media'
import Modal from './ui/Modal'
import { useDialogs } from './ui/DialogProvider'

interface Props {
  onSelect: (url: string, displayName: string) => void
  onClose: () => void
  filter?: 'image' | 'all'
}

export default function MediaPickerModal({ onSelect, onClose, filter = 'image' }: Props) {
  const { t } = useTranslation()
  const { confirm } = useDialogs()
  const qc = useQueryClient()
  const fileRef = useRef<HTMLInputElement>(null)
  const [uploading, setUploading] = useState(false)
  const [error, setError] = useState<string | null>(null)

  const { data: files, isLoading } = useQuery({
    queryKey: ['media'],
    queryFn: mediaApi.list,
  })

  const deleteMutation = useMutation({
    mutationFn: mediaApi.delete,
    onSuccess: () => qc.invalidateQueries({ queryKey: ['media'] }),
  })

  const renameMutation = useMutation({
    mutationFn: ({ fileName, displayName }: { fileName: string; displayName: string }) =>
      mediaApi.rename(fileName, displayName),
    onSuccess: () => qc.invalidateQueries({ queryKey: ['media'] }),
  })

  const visible = files?.filter(f => filter === 'all' || f.isImage) ?? []

  async function handleDelete(fileName: string) {
    const ok = await confirm({
      message: <>{t('admin.mediaPickerModal.deleteConfirm')}<span className="block mt-3 text-[length:0.8rem] text-fg-muted break-all">{fileName}</span></>,
      confirmLabel: t('admin.mediaPickerModal.delete'),
      cancelLabel: t('admin.mediaPickerModal.cancel'),
      danger: true,
    })
    if (ok) deleteMutation.mutate(fileName)
  }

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
    <Modal title={t('admin.mediaPickerModal.title')} onClose={onClose} size="xl" bare>
      {/* Hochladen und Fehler über dem Raster; Titel und × stehen in der Kopfzeile des Fensters */}
      <div className="flex gap-3 items-center justify-end flex-wrap px-5 pt-3">
        {error && <span className="text-[length:0.85rem] text-fg-danger-strong">{error}</span>}
        <button
          onClick={() => fileRef.current?.click()}
          disabled={uploading}
          className="py-[0.45rem] px-4 bg-[#8b0000] text-white border-none rounded-[5px] cursor-pointer text-[length:0.9rem] font-semibold">
          {uploading ? t('admin.mediaPickerModal.uploading') : `+ ${t('admin.mediaPickerModal.upload')}`}
        </button>
        <input ref={fileRef} type="file"
          accept={filter === 'image' ? 'image/*' : 'image/*,.pdf'}
          className="hidden" onChange={handleFileChange} />
      </div>

      {/* Grid */}
      <div className="overflow-y-auto p-4 flex-1 min-h-0">
        {isLoading && <p className="text-fg-muted">{t('admin.mediaPickerModal.loading')}</p>}
        {!isLoading && visible.length === 0 && (
          <p className="text-fg-muted text-center mt-8">
            {t('admin.mediaPickerModal.empty')}
          </p>
        )}
        <div className="grid grid-cols-[repeat(auto-fill,minmax(160px,1fr))] gap-3">
          {visible.map(file => (
            <FileCard
              key={file.fileName}
              file={file}
              onSelect={() => onSelect(file.url, file.displayName)}
              onDelete={() => handleDelete(file.fileName)}
              onRename={(displayName) => renameMutation.mutate({ fileName: file.fileName, displayName })}
            />
          ))}
        </div>
      </div>
    </Modal>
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
      className="relative rounded-[6px] overflow-hidden bg-ac-sunken cursor-pointer [transition:border-color_0.15s]" style={{ border: `1px solid ${hover ? 'var(--ac-danger-strong)' : 'var(--ac-line-soft)'}` }}>
      {/* Preview */}
      <div className="w-full aspect-square bg-ac-raised flex items-center justify-center">
        {file.isImage
          ? <img src={file.url} alt={file.displayName} className="w-full h-full object-cover" />
          : <span className="text-[length:2rem]">📄</span>
        }
      </div>

      {/* Hover overlay */}
      {hover && !editing && (
        <div className="absolute top-0 left-0 right-0 bottom-[28px] bg-[color:rgba(0,0,0,0.65)] flex flex-col items-center justify-center gap-2">
          <button onClick={onSelect} className="py-[0.35rem] px-[0.9rem] bg-[#8b0000] border-none rounded-[4px] text-white cursor-pointer text-[length:0.85rem] font-semibold">{t('admin.mediaPickerModal.select')}</button>
          <button onClick={e => { e.stopPropagation(); onDelete() }} className="py-1 px-[0.7rem] bg-transparent border border-ac-danger-deep rounded-[4px] text-fg-danger-strong cursor-pointer text-[length:0.75rem]">{t('admin.mediaPickerModal.delete')}</button>
        </div>
      )}

      {/* Filename — click to rename */}
      <div className="py-[0.3rem] px-[0.4rem] border-t border-t-ac-overlay bg-ac-bg">
        {editing ? (
          <input
            autoFocus
            value={editValue}
            onChange={e => setEditValue(e.target.value)}
            onBlur={commitRename}
            onKeyDown={e => { if (e.key === 'Enter') commitRename(); if (e.key === 'Escape') setEditing(false) }}
            onClick={e => e.stopPropagation()}
            className="w-full bg-ac-raised! border! border-ac-danger-strong! rounded-[3px] text-fg-strong! text-[length:0.72rem]! py-[0.15rem] px-[0.3rem] box-border"
          />
        ) : (
          <div
            title={`${file.displayName}\n${t('admin.mediaPickerModal.renameHint')}`}
            onClick={e => { e.stopPropagation(); setEditValue(file.displayName); setEditing(true) }}
            className="text-[length:0.72rem] text-fg-muted overflow-hidden text-ellipsis whitespace-nowrap cursor-text"
          >
            {file.displayName}
          </div>
        )}
      </div>
    </div>
  )
}
