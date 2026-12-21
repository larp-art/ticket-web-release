import { useRef, useState } from 'react'
import { useQuery, useMutation, useQueryClient } from '@tanstack/react-query'
import { useTranslation } from 'react-i18next'
import { uploadErrorText, uploadProblem } from '../utils/uploadCheck'
import { mediaApi } from '../api/media'
import type { MediaFile } from '../api/media'
import Modal, { modalButtonClass } from './ui/Modal'
import { useDialogs } from './ui/DialogProvider'

export interface MediaSelection {
  url: string
  displayName: string
}

type Props = {
  onClose: () => void
  filter?: 'image' | 'all'
} & (
  | { multiple?: false; onSelect: (url: string, displayName: string) => void }
  // Mehrfachauswahl: Dateien an- und abwählen, „Übernehmen“ liefert sie in der Reihenfolge der Auswahl (höchstens max)
  | { multiple: true; onSelectMany: (files: MediaSelection[]) => void; max?: number }
)

export default function MediaPickerModal(props: Props) {
  const { onClose, filter = 'image' } = props
  const { t } = useTranslation()
  const { confirm } = useDialogs()
  const qc = useQueryClient()
  const fileRef = useRef<HTMLInputElement>(null)
  const [uploading, setUploading] = useState(false)
  const [error, setError] = useState<string | null>(null)
  const [picked, setPicked] = useState<MediaSelection[]>([])
  const max = props.multiple ? props.max ?? Infinity : 1
  const full = picked.length >= max

  function choose(file: MediaSelection) {
    if (!props.multiple) { props.onSelect(file.url, file.displayName); return }
    setPicked(list => list.some(f => f.url === file.url) ? list.filter(f => f.url !== file.url)
      : list.length >= max ? list : [...list, file])
  }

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
    // Einzelauswahl: eine Datei, die danach sofort gewählt ist. Mehrfachauswahl: alle hochladen und in die Auswahl legen.
    const files = Array.from(e.target.files ?? []).slice(0, props.multiple ? undefined : 1)
    if (files.length === 0) return
    setError(null)
    setUploading(true)
    try {
      for (const file of files) {
        const problem = await uploadProblem(file, t, { otherFiles: filter !== 'image' })
        if (problem) { setError(problem); return }
        const result = await mediaApi.upload(file)
        qc.invalidateQueries({ queryKey: ['media'] })
        if (props.multiple) setPicked(list => list.length >= max || list.some(f => f.url === result.url) ? list : [...list, { url: result.url, displayName: result.displayName }])
        else props.onSelect(result.url, result.displayName)
      }
    } catch (err) {
      setError(uploadErrorText(err, t, t('admin.mediaPickerModal.uploadFailed')))
    } finally {
      setUploading(false)
      if (fileRef.current) fileRef.current.value = ''
    }
  }

  return (
    <Modal title={t('admin.mediaPickerModal.title')} onClose={onClose} size="xl" bare
      footer={props.multiple ? (
        <>
          <span className="mr-auto self-center text-[length:0.85rem] text-fg-muted" data-testid="media-picked">
            {t('admin.mediaPickerModal.picked', { count: picked.length })}
            {full && ` · ${t('admin.mediaPickerModal.pickLimit', { max })}`}
          </span>
          <button type="button" onClick={onClose} className={modalButtonClass('secondary')}>{t('admin.mediaPickerModal.cancel')}</button>
          <button type="button" disabled={picked.length === 0} onClick={() => props.onSelectMany(picked)} className={modalButtonClass('primary')}>
            {t('admin.mediaPickerModal.apply')}
          </button>
        </>
      ) : undefined}>
      {/* Hochladen und Fehler über dem Raster; Titel und × stehen in der Kopfzeile des Fensters */}
      <div className="flex gap-3 items-center justify-end flex-wrap px-5 pt-3">
        {error && <span className="text-[length:0.85rem] text-fg-danger-strong">{error}</span>}
        <button
          onClick={() => fileRef.current?.click()}
          disabled={uploading}
          className="py-[0.45rem] px-4 bg-[#8b0000] text-white border-none rounded-[5px] cursor-pointer text-[length:0.9rem] font-semibold">
          {uploading ? t('admin.mediaPickerModal.uploading') : `+ ${t('admin.mediaPickerModal.upload')}`}
        </button>
        <input ref={fileRef} type="file" multiple={props.multiple}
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
              onSelect={() => choose(file)}
              pickedAs={picked.findIndex(f => f.url === file.url) + 1}
              selectable={!full || picked.some(f => f.url === file.url)}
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
  file, onSelect, onDelete, onRename, pickedAs, selectable,
}: {
  file: MediaFile
  onSelect: () => void
  /** Mehrfachauswahl: Platz in der Auswahl (1, 2, …), 0 = nicht gewählt */
  pickedAs: number
  /** false: Auswahl ist voll, diese Datei kommt nicht mehr dazu */
  selectable: boolean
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
      className="relative rounded-[6px] overflow-hidden bg-ac-sunken cursor-pointer [transition:border-color_0.15s]" style={{ border: `1px solid ${hover || pickedAs > 0 ? 'var(--ac-danger-strong)' : 'var(--ac-line-soft)'}` }}>
      {/* Preview */}
      <div className="w-full aspect-square bg-ac-raised flex items-center justify-center">
        {file.isImage
          ? <img src={file.url} alt={file.displayName} className="w-full h-full object-cover" />
          : <span className="text-[length:2rem]">📄</span>
        }
      </div>

      {pickedAs > 0 && (
        <span className="absolute top-[6px] left-[6px] z-1 min-w-6 h-6 px-[0.35rem] flex items-center justify-center rounded-full bg-[#8b0000] text-white text-[length:0.75rem] font-semibold">
          {pickedAs}
        </span>
      )}

      {/* Hover overlay */}
      {hover && !editing && (
        <div className="absolute top-0 left-0 right-0 bottom-[28px] bg-[color:rgba(0,0,0,0.65)] flex flex-col items-center justify-center gap-2">
          <button onClick={onSelect} disabled={!selectable} className="py-[0.35rem] px-[0.9rem] bg-[#8b0000] border-none rounded-[4px] text-white cursor-pointer text-[length:0.85rem] font-semibold disabled:opacity-50 disabled:cursor-default">{t(pickedAs > 0 ? 'admin.mediaPickerModal.deselect' : 'admin.mediaPickerModal.select')}</button>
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
