import { useState } from 'react'
import { useParams, Link } from 'react-router-dom'
import { useQuery, useMutation, useQueryClient } from '@tanstack/react-query'
import { useTranslation } from 'react-i18next'
import DOMPurify from 'dompurify'
import { apiClient } from '../../api/client'
import { errorText } from '../../utils/errorText'
import { applicationState } from '../../utils/applicationState'
import ApplicationDecision from '../../components/admin/ApplicationDecision'
import { uiLocale } from '../../utils/format'

interface Application {
  id: string
  name: string
  title?: string | null
  email: string
  category: string
  characterType: string
  description: string
  imageUrls?: string[]
  status: string
  isAdmitted?: boolean
  otherAdmitted?: boolean
  reviewNote?: string
  createdAt: string
  registrationId?: string
}

const STATUS_COLOR: Record<string, string> = {
  Pending: 'var(--acf-ffcc44,#ffcc44)',
  Accepted: 'var(--acf-88ff88,#88ff88)',
  Admitted: 'var(--acf-88ff88,#88ff88)',
  AdmissionOpen: 'var(--acf-88aaff,#88aaff)',
  Rejected: 'var(--acf-ff6666,#ff6666)',
}

export default function CharacterApplicationDetailPage() {
  const { t } = useTranslation()
  const { id } = useParams<{ id: string }>()
  const qc = useQueryClient()
  const [lightboxUrl, setLightboxUrl] = useState<string | null>(null)

  const { data: app, isLoading } = useQuery<Application>({
    queryKey: ['character-application', id],
    queryFn: () => apiClient.get<Application>(`/character-applications/${id}`).then(r => r.data),
    enabled: !!id,
  })

  // Entscheidung oder Zulassung. Auch nach einem Fehler neu laden, dann hat sich meist inzwischen etwas geändert.
  const decisionMutation = useMutation({
    mutationFn: async (request: { admitted: boolean } | { decision: string; note?: string; admit?: boolean }) => {
      if ('admitted' in request) await apiClient.put(`/character-applications/${id}/admission`, request)
      else await apiClient.patch(`/character-applications/${id}/status`, request)
    },
    // Der Server nennt den Grund, z. B. volle Ticketart in einer Bewerbungsveranstaltung
    onError: (err: unknown) => {
      const message = (err as { response?: { data?: { error?: string } } })?.response?.data?.error
      if (message) alert(message)
    },
    onSettled: () => qc.invalidateQueries({ queryKey: ['character-application', id] }),
  })

  if (isLoading) return <div className="p-8 text-admin-muted">{t('admin.common.loading')}</div>
  if (!app) return <div className="p-8 text-admin-muted">{t('admin.characterApplication.notFound')}</div>

  const state = applicationState(app, !!app.registrationId)
  const stColor = STATUS_COLOR[state] ?? 'var(--ac-aaaaaa,#aaaaaa)'
  const stLabel = t(`admin.characterApplication.status.${state}`, { defaultValue: state })
  const images = app.imageUrls ?? []

  return (
    <div className="w-full max-w-[1100px] mx-auto p-4 sm:p-8">
      <Link to={app.registrationId ? `/admin/tickets` : '/admin/tickets'}
        style={{ padding: '6px 16px', background: 'var(--ac-232323,#232323)', border: '1px solid var(--ac-444444,#444444)', borderRadius: 7, color: 'var(--acf-e0e0e0,#e0e0e0)', textDecoration: 'none', fontSize: 13, fontWeight: 500 }}>← {t('admin.characterApplication.backToTickets')}</Link>

      <div className="flex flex-wrap items-center gap-x-4 gap-y-2 mt-4 mb-6">
        <h1 className="text-[1.4rem] font-bold">{t('admin.characterApplication.title')}</h1>
        <span className="px-3 py-1 rounded text-[0.8rem] font-semibold"
          style={{ background: `color-mix(in srgb, ${stColor} 13%, transparent)`, color: stColor, border: `1px solid color-mix(in srgb, ${stColor} 27%, transparent)` }}>
          {stLabel}
        </span>
      </div>

      {/* Stammdaten */}
      <div className="bg-admin-surface rounded-lg border border-admin-border p-5 max-md:p-4 mb-5">
        <h2 className="text-[1rem] font-semibold mb-4 text-admin-muted">{t('admin.characterApplication.detailsTitle')}</h2>
        <div className="grid grid-cols-1 md:grid-cols-2 gap-x-8 gap-y-2 max-md:gap-y-3 text-[0.88rem]">
          {app.title && <Row label={t('admin.characterApplication.titleField')} value={app.title} />}
          <Row label={t('admin.characterApplication.name')} value={app.name} />
          <Row label={t('admin.characterApplication.email')} value={app.email} />
          <Row label={t('admin.characterApplication.category')} value={app.category} />
          <Row label={t('admin.characterApplication.characterType')} value={app.characterType} />
          <Row label={t('admin.characterApplication.submittedAt')} value={new Date(app.createdAt).toLocaleDateString(uiLocale(), { day: '2-digit', month: '2-digit', year: 'numeric', hour: '2-digit', minute: '2-digit' })} />
          {app.reviewNote && <Row label={t('admin.characterApplication.reviewNote')} value={app.reviewNote} />}
        </div>
      </div>

      {/* Beschreibung */}
      <div className="bg-admin-surface rounded-lg border border-admin-border p-5 max-md:p-4 mb-5">
        <h2 className="text-[1rem] font-semibold mb-3 text-admin-muted">{t('admin.characterApplication.descriptionTitle')}</h2>
        <div  className="text-[0.9rem] text-admin-text leading-relaxed break-words" dangerouslySetInnerHTML={{ __html: DOMPurify.sanitize(app.description),}}/>
      </div>

      {/* Bilder */}
      {images.length > 0 && (
        <div className="bg-admin-surface rounded-lg border border-admin-border p-5 max-md:p-4 mb-5">
          <h2 className="text-[1rem] font-semibold mb-3 text-admin-muted">{t('admin.characterApplication.imagesTitle')}</h2>
          <div className="flex gap-4 flex-wrap">
            {images.map((url, i) => (
              <button key={i} onClick={() => setLightboxUrl(url)}
                className="p-0 border-0 bg-transparent cursor-zoom-in">
                <img src={url} alt={t('admin.characterApplication.imageAlt', { index: i + 1 })}
                  className="w-[200px] h-[200px] max-md:w-[8.5rem] max-md:h-[8.5rem] object-cover rounded-lg border border-admin-border hover:opacity-80 transition-opacity" />
              </button>
            ))}
          </div>
        </div>
      )}

      {/* Lightbox */}
      {lightboxUrl && (
        <div
          className="fixed inset-0 z-50 flex items-center justify-center"
          style={{ background: 'rgba(0,0,0,0.85)' }}
          onClick={() => setLightboxUrl(null)}>
          <img src={lightboxUrl} alt=""
            className="max-w-[90vw] max-h-[90vh] rounded-lg shadow-2xl object-contain"
            onClick={e => e.stopPropagation()} />
          <button
            onClick={() => setLightboxUrl(null)}
            className="absolute top-4 right-6 text-white text-[2rem] leading-none bg-transparent border-0 cursor-pointer opacity-70 hover:opacity-100">
            ×
          </button>
        </div>
      )}

      {/* Review-Aktionen */}
      <div className="bg-admin-surface rounded-lg border border-admin-border p-5 max-md:p-4">
        <h2 className="text-[1rem] font-semibold mb-4 text-admin-muted">{t('admin.characterApplication.decisionTitle')}</h2>

        {app.status !== 'Pending' && (
          <p className="text-[0.88rem] mb-3" style={{ color: stColor }}>
            {app.status === 'Rejected' ? '✗' : '✓'} {stLabel}
            {app.reviewNote && <span className="text-admin-muted ml-2">— {app.reviewNote}</span>}
          </p>
        )}
        <ApplicationDecision app={app} otherAdmitted={!!app.otherAdmitted} hasBooking={!!app.registrationId}
          busy={decisionMutation.isPending}
          onDecide={(decision, options) => decisionMutation.mutate({ decision, ...options })}
          onAdmission={admitted => decisionMutation.mutate({ admitted })} />

        {decisionMutation.isError && (
          <p role="alert" className="mt-3 mb-0 text-[0.88rem] text-[color:var(--acf-ff6666,#ff6666)]">
            {errorText(decisionMutation.error) ?? t('admin.characterApplication.reviewFailed')}
          </p>
        )}
      </div>
    </div>
  )
}

function Row({ label, value }: { label: string; value: string }) {
  return (
    // Handy: Beschriftung über dem Wert
    <div className="flex max-md:flex-col gap-2 max-md:gap-0">
      <span className="text-admin-muted min-w-[120px] shrink-0 max-md:text-[0.78rem]">{label}:</span>
      <span className="text-admin-text min-w-0 break-words">{value}</span>
    </div>
  )
}
