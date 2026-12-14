import { useState } from 'react'
import { useQuery } from '@tanstack/react-query'
import { useTranslation } from 'react-i18next'
import { apiClient } from '../../api/client'
import { closeInfoModal } from '../../components/admin/InfoModal'
import Modal from '../../components/ui/Modal'
import { uiLocale } from '../../utils/format'

interface MailEntry {
  id: string
  title: string
  subject: string
  status: string
  createdAt: string
  sentAt?: string | null
}

interface MailDetail {
  subject: string
  html: string
  to: string
  status: string
  createdAt: string
  sentAt?: string | null
}

// Protokoll der Mails einer Anmeldung aus dem Postausgang: Titel und Datum, ein Klick zeigt den verschickten Text.
// Noch wartende und fehlgeschlagene Mails stehen mit Hinweis dabei, zurückgezogene fehlen.
export function RegistrationMailLog({ slug, registrationId }: { slug: string; registrationId: string }) {
  const { t } = useTranslation()
  const [open, setOpen] = useState(false)
  const [mailId, setMailId] = useState<string | null>(null)

  const { data: mails, isLoading, isError } = useQuery<MailEntry[]>({
    queryKey: ['registration-mails', slug, registrationId],
    queryFn: () => apiClient.get<MailEntry[]>(`/events/${slug}/registrations/${registrationId}/emails`).then(r => r.data),
    enabled: open,
  })

  const when = (iso: string) => new Date(iso).toLocaleString(uiLocale(), { dateStyle: 'medium', timeStyle: 'short' })
  const statusNote = (status: string) =>
    status === 'Pending' ? t('admin.eventTickets.mailLogPending')
      : status === 'Failed' ? t('admin.eventTickets.mailLogFailed')
        : status === 'Sending' ? t('admin.eventTickets.mailLogSending')
          : status === 'Unclear' ? t('admin.eventTickets.mailLogUnclear')
            : null

  return (
    <div className="mt-4 pt-4 border-t border-ac-line-soft" data-testid="mail-log">
      <div className="flex items-center gap-3 mb-3">
        <span className="text-[0.8rem] text-fg-muted uppercase tracking-wide">{t('admin.eventTickets.mailLogLabel')}</span>
        <button onClick={() => setOpen(o => !o)}
          className="text-[0.78rem] text-fg-info bg-transparent border border-ac-indigo-line rounded px-2 py-0.5 cursor-pointer">
          {open ? t('admin.eventTickets.close') : t('admin.eventTickets.show')}
        </button>
      </div>
      {open && (
        isLoading ? <p className="text-[0.82rem] text-fg-subtle">{t('admin.common.loading')}</p>
          : isError ? <p className="text-[0.82rem] text-fg-danger">{t('admin.eventTickets.mailLogLoadError')}</p>
            : !mails?.length ? <p className="text-[0.82rem] text-fg-subtle">{t('admin.eventTickets.mailLogEmpty')}</p>
              : (
                <table className="w-full text-[0.82rem] border-collapse">
                  <thead>
                    <tr className="text-left text-fg-muted">
                      <th className="font-normal pb-1">{t('admin.eventTickets.mailLogTitle')}</th>
                      <th className="font-normal pb-1 text-right">{t('admin.eventTickets.mailLogDate')}</th>
                    </tr>
                  </thead>
                  <tbody>
                    {mails.map(m => (
                      <tr key={m.id} data-mail={m.title} onClick={() => { closeInfoModal(); setMailId(m.id) }}
                        className="cursor-pointer hover:bg-ac-raised border-t border-ac-overlay" title={m.subject}>
                        <td className="py-1.5 pr-3 text-fg-info">
                          {m.title}
                          {statusNote(m.status) && (
                            <span className="ml-2 text-[0.72rem]" style={{ color: m.status === 'Failed' ? 'var(--ac-fg-danger)' : 'var(--ac-fg-warning-dim)' }}>
                              ({statusNote(m.status)})
                            </span>
                          )}
                        </td>
                        <td className="py-1.5 text-right whitespace-nowrap text-fg-normal">{when(m.sentAt ?? m.createdAt)}</td>
                      </tr>
                    ))}
                  </tbody>
                </table>
              )
      )}
      {mailId && <MailModal slug={slug} registrationId={registrationId} mailId={mailId} when={when} onClose={() => setMailId(null)} />}
    </div>
  )
}

function MailModal({ slug, registrationId, mailId, when, onClose }: {
  slug: string
  registrationId: string
  mailId: string
  when: (iso: string) => string
  onClose: () => void
}) {
  const { t } = useTranslation()
  const { data, isLoading, isError } = useQuery<MailDetail>({
    queryKey: ['registration-mail', slug, registrationId, mailId],
    queryFn: () => apiClient.get<MailDetail>(`/events/${slug}/registrations/${registrationId}/emails/${mailId}`).then(r => r.data),
  })

  return (
    <Modal onClose={onClose} size="lg"
      title={<>
        <span className="break-words">{data?.subject ?? '…'}</span>
        {data && (
          <span className="block text-[0.75rem] font-normal text-fg-muted mt-0.5 [overflow-wrap:anywhere]">
            {t('admin.eventTickets.mailLogTo')} {data.to} · {when(data.sentAt ?? data.createdAt)}
            {data.status === 'Pending' && ` · ${t('admin.eventTickets.mailLogPending')}`}
            {data.status === 'Failed' && ` · ${t('admin.eventTickets.mailLogFailed')}`}
            {data.status === 'Sending' && ` · ${t('admin.eventTickets.mailLogSending')}`}
            {data.status === 'Unclear' && ` · ${t('admin.eventTickets.mailLogUnclear')}`}
          </span>
        )}
      </>}>
      <div>
        {isLoading && <p className="text-[0.82rem] text-fg-subtle">{t('admin.common.loading')}</p>}
        {isError && <p className="text-[0.82rem] text-fg-danger">{t('admin.eventTickets.mailLogLoadError')}</p>}
        {/* Mail-HTML nur abgeschottet anzeigen (keine Skripte, keine Formulare, kein Zugriff auf die Seite) */}
        {data && (
          <iframe sandbox="" title={data.subject} className="w-full rounded bg-white border-0 h-[65vh]"
            srcDoc={`<style>body{margin:12px;font:14px sans-serif;color:#111}</style>${data.html}`} />
        )}
      </div>
    </Modal>
  )
}
