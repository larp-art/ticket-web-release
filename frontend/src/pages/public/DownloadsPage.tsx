import { useQuery } from '@tanstack/react-query'
import { useTranslation } from 'react-i18next'
import { apiClient } from '../../api/client'

interface PublicDownload {
  id: string
  title: string
  description: string | null
  category: string
  fileName: string
  contentType: string
  fileSizeBytes: number
  createdAt: string
}

export function formatFileSize(bytes: number, lang: string): string {
  if (bytes < 1024) return `${bytes} B`
  if (bytes < 1024 * 1024) return `${Math.round(bytes / 1024)} KB`
  return `${(bytes / 1024 / 1024).toLocaleString(lang, { maximumFractionDigits: 1 })} MB`
}

export function fileIcon(fileName: string): string {
  const ext = fileName.split('.').pop()?.toLowerCase() ?? ''
  if (ext === 'pdf') return '📕'
  if (['doc', 'docx', 'odt', 'rtf', 'txt', 'epub'].includes(ext)) return '📄'
  if (['xls', 'xlsx', 'ods', 'csv'].includes(ext)) return '📊'
  if (['ppt', 'pptx', 'odp'].includes(ext)) return '📽️'
  if (['jpg', 'jpeg', 'png', 'webp', 'gif'].includes(ext)) return '🖼️'
  if (['mp3', 'ogg', 'm4a'].includes(ext)) return '🎵'
  if (ext === 'zip') return '🗜️'
  return '📎'
}

// Öffentliche Download-Seite (/downloads): veröffentlichte Dateien der Download-Mediathek,
// nach Kategorie gruppiert. Ein Klick lädt die Datei unter ihrem Originalnamen herunter.
export default function DownloadsPage() {
  const { t, i18n } = useTranslation()
  const { data: items = [], isLoading } = useQuery({
    queryKey: ['downloads'],
    queryFn: () => apiClient.get<PublicDownload[]>('/downloads').then(r => r.data),
  })

  const groups = items.reduce<Record<string, PublicDownload[]>>((acc, item) => {
    (acc[item.category || ''] ??= []).push(item)
    return acc
  }, {})

  return (
    <div className="bg-bg min-h-[80vh]">
      <div className="max-w-[900px] mx-auto px-8 py-12">
        <h1 className="font-heading text-[2rem] mb-[0.4rem] text-content">{t('public.downloads.title')}</h1>
        <p className="text-muted mb-10 text-[0.95rem]">{t('public.downloads.subtitle')}</p>

        {isLoading && <p className="text-muted">{t('public.loading')}</p>}
        {!isLoading && items.length === 0 && <p className="text-muted">{t('public.downloads.empty')}</p>}

        {Object.entries(groups).map(([category, files]) => (
          <section key={category} className="mb-8">
            {category && <h2 className="font-heading text-[1.25rem] mb-3 text-content">{category}</h2>}
            <div className="grid gap-3">
              {files.map(f => (
                <a key={f.id} href={`/api/downloads/${f.id}/file`} download={f.fileName}
                  className="flex items-center gap-4 bg-surface rounded-lg border border-border px-5 py-4 no-underline transition-all duration-150 hover:-translate-y-0.5 hover:shadow-lg">
                  <span className="text-[1.8rem]" aria-hidden="true">{fileIcon(f.fileName)}</span>
                  <span className="flex-1 min-w-0">
                    <span className="block text-content font-semibold">{f.title}</span>
                    {f.description && <span className="block text-muted text-sm mt-[2px]">{f.description}</span>}
                    <span className="block text-muted text-xs mt-1">
                      {f.fileName.split('.').pop()?.toUpperCase()} · {formatFileSize(f.fileSizeBytes, i18n.language)}
                    </span>
                  </span>
                  <span className="text-red font-semibold text-sm whitespace-nowrap">↓ {t('public.downloads.download')}</span>
                </a>
              ))}
            </div>
          </section>
        ))}
      </div>
    </div>
  )
}
