import { useEffect, useState } from 'react'
import { createPortal } from 'react-dom'
import { useQuery } from '@tanstack/react-query'
import { useTranslation } from 'react-i18next'
import { apiClient } from '../../api/client'
import { closeInfoModal } from '../../components/admin/InfoModal'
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
    <div className="mt-4 pt-4 border-t border-[color:var(--ac-2a2a2a,#2a2a2a)]" data-testid="mail-log">
      <div className="flex items-center gap-3 mb-3">
        <span className="text-[0.8rem] text-[color:var(--acf-888888,#888888)] uppercase tracking-wide">{t('admin.eventTickets.mailLogLabel')}</span>
        <button onClick={() => setOpen(o => !o)}
          className="text-[0.78rem] text-[color:var(--acf-88aaff,#88aaff)] bg-transparent border border-[color:var(--ac-333344,#333344)] rounded px-2 py-0.5 cursor-pointer">
          {open ? t('admin.eventTickets.close') : t('admin.eventTickets.show')}
        </button>
      </div>
      {open && (
        isLoading ? <p className="text-[0.82rem] text-[color:var(--acf-666666,#666666)]">{t('admin.common.loading')}</p>
          : isError ? <p className="text-[0.82rem] text-[color:var(--acf-ff8888,#ff8888)]">{t('admin.eventTickets.mailLogLoadError')}</p>
            : !mails?.length ? <p className="text-[0.82rem] text-[color:var(--acf-666666,#666666)]">{t('admin.eventTickets.mailLogEmpty')}</p>
              : (
                <table className="w-full text-[0.82rem]" style={{ borderCollapse: 'collapse' }}>
                  <thead>
                    <tr className="text-left text-[color:var(--acf-777777,#777777)]">
                      <th className="font-normal pb-1">{t('admin.eventTickets.mailLogTitle')}</th>
                      <th className="font-normal pb-1 text-right">{t('admin.eventTickets.mailLogDate')}</th>
                    </tr>
                  </thead>
                  <tbody>
                    {mails.map(m => (
                      <tr key={m.id} data-mail={m.title} onClick={() => { closeInfoModal(); setMailId(m.id) }}
                        className="cursor-pointer hover:bg-[color:var(--ac-1c1c1c,#1c1c1c)] border-t border-[color:var(--ac-222222,#222222)]" title={m.subject}>
                        <td className="py-1.5 pr-3" style={{ color: 'var(--acf-88aaff,#88aaff)' }}>
                          {m.title}
                          {statusNote(m.status) && (
                            <span className="ml-2 text-[0.72rem]" style={{ color: m.status === 'Failed' ? 'var(--acf-ff8888,#ff8888)' : 'var(--acf-c9a227,#c9a227)' }}>
                              ({statusNote(m.status)})
                            </span>
                          )}
                        </td>
                        <td className="py-1.5 text-right whitespace-nowrap text-[color:var(--acf-bbbbbb,#bbbbbb)]">{when(m.sentAt ?? m.createdAt)}</td>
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

  useEffect(() => {
    const onKey = (e: KeyboardEvent) => { if (e.key === 'Escape') onClose() }
    window.addEventListener('keydown', onKey)
    return () => window.removeEventListener('keydown', onKey)
  }, [onClose])

  return createPortal(
    <div className="fixed inset-0 z-[1000] flex items-center justify-center p-4" style={{ background: 'rgba(0,0,0,0.6)' }}
      onClick={onClose}>
      <div role="dialog" aria-modal="true" aria-label={data?.subject ?? t('admin.eventTickets.mailLogLabel')}
        className="w-full max-w-[760px] max-h-[90vh] flex flex-col rounded-lg border border-[color:var(--ac-333333,#333333)]"
        style={{ background: 'var(--ac-141414,#141414)', color: 'var(--acf-e0dcd4,#e0dcd4)' }} onClick={e => e.stopPropagation()}>
        <div className="flex items-start gap-3 px-4 py-3 border-b border-[color:var(--ac-2a2a2a,#2a2a2a)]">
          <div className="flex-1 min-w-0">
            <p className="font-semibold break-words">{data?.subject ?? '…'}</p>
            {data && (
              <p className="text-[0.75rem] text-[color:var(--acf-888888,#888888)] mt-0.5 [overflow-wrap:anywhere]">
                {t('admin.eventTickets.mailLogTo')} {data.to} · {when(data.sentAt ?? data.createdAt)}
                {data.status === 'Pending' && ` · ${t('admin.eventTickets.mailLogPending')}`}
                {data.status === 'Failed' && ` · ${t('admin.eventTickets.mailLogFailed')}`}
                {data.status === 'Sending' && ` · ${t('admin.eventTickets.mailLogSending')}`}
                {data.status === 'Unclear' && ` · ${t('admin.eventTickets.mailLogUnclear')}`}
              </p>
            )}
          </div>
          <button onClick={onClose} aria-label={t('admin.eventTickets.close')}
            className="text-[color:var(--acf-aaaaaa,#aaaaaa)] bg-transparent border-0 cursor-pointer text-lg leading-none px-1">✕</button>
        </div>
        <div className="p-3 overflow-auto">
          {isLoading && <p className="text-[0.82rem] text-[color:var(--acf-666666,#666666)]">{t('admin.common.loading')}</p>}
          {isError && <p className="text-[0.82rem] text-[color:var(--acf-ff8888,#ff8888)]">{t('admin.eventTickets.mailLogLoadError')}</p>}
          {/* Mail-HTML nur abgeschottet anzeigen (keine Skripte, keine Formulare, kein Zugriff auf die Seite) */}
          {data && (
            <iframe sandbox="" title={data.subject} className="w-full rounded bg-white border-0" style={{ height: '65vh' }}
              srcDoc={`<style>body{margin:12px;font:14px sans-serif;color:#111}</style>${data.html}`} />
          )}
        </div>
      </div>
    </div>,
    document.body,
  )
}
